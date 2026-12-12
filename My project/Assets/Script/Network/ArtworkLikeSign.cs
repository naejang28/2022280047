using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 작품 옆 World Space 좋아요 팻말(♥ 숫자).
///  - 작품 근처(interactDistance 이내)에서 F 키, 또는 팻말을 바라보고 좌클릭 / 커서가 보일 때 버튼 클릭으로 좋아요 +1
///  - 근처에 팻말이 여러 개면 가장 가까운 팻말 하나만 반응한다.
///  - 숫자는 ExhibitionBackend(REST)를 통해 1관·2관 모두 같은 누적값으로 동기화된다.
///  - artworkId는 작품마다 고유해야 하며, 1관/2관과 씬에 상관없이 같은 작품이면 같은 값을 쓴다.
/// </summary>
public class ArtworkLikeSign : MonoBehaviour
{
    private static readonly List<ArtworkLikeSign> All = new List<ArtworkLikeSign>();
    private static ArtworkLikeSign _focused;
    private static int _focusFrame = -1;

    [Header("Artwork")]
    [Tooltip("작품 고유 ID (예: popupbook_1). 서버 집계 키로 사용")]
    [SerializeField] private string artworkId = "artwork_1";

    [Header("UI")]
    [SerializeField] private TMP_Text countText;
    [Tooltip("가까이 가면 보이는 '[F] 좋아요' 안내(선택)")]
    [SerializeField] private GameObject keyHint;
    [Tooltip("커서가 보일 때 클릭할 수 있는 버튼(선택)")]
    [SerializeField] private Button likeButton;
    [Tooltip("화면 중앙 조준 클릭 판정용 콜라이더(선택). 없으면 조준 클릭은 비활성")]
    [SerializeField] private Collider clickCollider;
    [SerializeField] private RectTransform popTarget;

    [Header("Interaction")]
    [SerializeField] private Key likeKey = Key.F;
    [SerializeField] private float interactDistance = 4.5f;
    [Tooltip("true: 한 기기당 작품마다 1번만 좋아요 / false: 쿨다운마다 계속 누를 수 있음")]
    [SerializeField] private bool onePerVisitor = true;
    [SerializeField] private float cooldown = 1f;

    [Header("Look")]
    [SerializeField] private Color normalColor = Color.white;
    [SerializeField] private Color likedColor = new Color(1f, 0.42f, 0.55f);
    [Tooltip("체크: 플레이어(카메라) 쪽으로 Y축 회전  /  체크 해제: 회전하지 않고 씬에 배치한 방향 그대로 고정")]
    [UnityEngine.Serialization.FormerlySerializedAs("billboardYOnly")]
    [SerializeField] private bool rotateToFaceCamera = true;

    private Transform _player;
    private Camera _cam;
    private float _nextLikeTime;
    private float _pop;
    private ExhibitionBackend _backend;
    private TMP_Text _hintText;

    private string LikedKey => "liked_" + artworkId;
    private bool AlreadyLiked => onePerVisitor && PlayerPrefs.GetInt(LikedKey, 0) == 1;

    private void OnEnable()
    {
        All.Add(this);
        _backend = ExhibitionBackend.GetOrCreate();
        _backend.Register(artworkId);
        _backend.LikeCountChanged += OnCountChanged;
        if (likeButton != null) likeButton.onClick.AddListener(TryLike);
        if (keyHint != null) keyHint.SetActive(false);
        RefreshLabel(_backend.GetLikes(artworkId));
    }

    private void OnDisable()
    {
        All.Remove(this);
        if (_focused == this) _focused = null;
        if (_backend != null)
        {
            _backend.LikeCountChanged -= OnCountChanged;
            _backend.Unregister(artworkId);
        }
        if (likeButton != null) likeButton.onClick.RemoveListener(TryLike);
    }

    private void Update()
    {
        bool focused = GetFocused() == this;
        if (keyHint != null)
        {
            if (keyHint.activeSelf != focused) keyHint.SetActive(focused);
            if (focused)
            {
                if (_hintText == null) _hintText = keyHint.GetComponentInChildren<TMP_Text>(true);
                if (_hintText != null) _hintText.text = AlreadyLiked ? "[F] 좋아요 취소" : "[F] 좋아요";
            }
        }

        if (focused && !InputLock.IsLocked && !GameMenu.IsOpen)
        {
            var kb = Keyboard.current;
            if (kb != null && kb[likeKey].wasPressedThisFrame) TryLike();

            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && IsAimedAt()) TryLike();
        }

        if (_pop > 0f && popTarget != null)
        {
            _pop = Mathf.Max(0f, _pop - Time.deltaTime * 4f);
            popTarget.localScale = Vector3.one * (1f + Mathf.Sin(_pop * Mathf.PI) * 0.25f);
        }
    }

    private void LateUpdate()
    {
        if (!rotateToFaceCamera) return;
        if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
        if (_cam == null) return;

        Vector3 dir = transform.position - _cam.transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(dir);
    }

    // ───────────────────────── 좋아요 ─────────────────────────

    public void TryLike()
    {
        if (Time.unscaledTime < _nextLikeTime || _backend == null) return;
        if (AlreadyLiked)
        {
            // 이미 눌렀다면 다시 눌러 좋아요 취소
            _nextLikeTime = Time.unscaledTime + cooldown;
            PlayerPrefs.SetInt(LikedKey, 0);
            _backend.RemoveLike(artworkId);
            _pop = 0.5f;
            RefreshLabel(_backend.GetLikes(artworkId));
            return;
        }

        _nextLikeTime = Time.unscaledTime + cooldown;
        if (onePerVisitor) PlayerPrefs.SetInt(LikedKey, 1);

        _backend.AddLike(artworkId);
        _pop = 1f;
        RefreshLabel(_backend.GetLikes(artworkId));
    }

    private void OnCountChanged(string id, int count)
    {
        if (id == artworkId) RefreshLabel(count);
    }

    private void RefreshLabel(int count)
    {
        if (countText == null) return;
        countText.text = $"♥ {count:N0}";
        countText.color = AlreadyLiked ? likedColor : normalColor;
    }

    // ───────────────────────── 근접/조준 판정 ─────────────────────────

    /// <summary>플레이어와 가장 가까운(범위 안) 팻말 하나. 프레임당 한 번만 계산.</summary>
    private static ArtworkLikeSign GetFocused()
    {
        if (_focusFrame == Time.frameCount) return _focused;
        _focusFrame = Time.frameCount;
        _focused = null;

        float best = float.MaxValue;
        foreach (ArtworkLikeSign s in All)
        {
            Transform p = s.GetPlayer();
            if (p == null) continue;

            Vector3 d = s.transform.position - p.position;
            d.y = 0f;
            float dist = d.magnitude;
            if (dist <= s.interactDistance && dist < best)
            {
                best = dist;
                _focused = s;
            }
        }
        return _focused;
    }

    private Transform GetPlayer()
    {
        if (_player == null)
        {
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) _player = go.transform;
        }
        return _player;
    }

    private bool IsAimedAt()
    {
        if (clickCollider == null) return false;
        if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
        if (_cam == null) return false;

        Vector2 screen = Cursor.lockState == CursorLockMode.Locked
            ? new Vector2(Screen.width * 0.5f, Screen.height * 0.5f)
            : Mouse.current.position.ReadValue();

        Ray ray = _cam.ScreenPointToRay(screen);
        return clickCollider.Raycast(ray, out _, interactDistance + 6f);
    }
}
