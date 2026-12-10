using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

/// <summary>
/// 네트워크 HUD 루트(채팅 입력 바 + 현황 뱃지 + 안내 토스트).
/// NetworkSessionManager가 프리팹을 한 번 생성해 DontDestroyOnLoad로 유지한다.
///  - 월드 씬(Outside/SampleScene)에서만 보이고 타이틀에서는 숨긴다.
///  - Alt를 누르고 있는 동안 커서를 풀어 뱃지 버튼/채팅 바를 마우스로 누를 수 있게 한다(그동안 이동 잠금).
///  - NetworkSessionManager.Notice 문구를 상단 토스트로 보여 준다.
/// </summary>
public class NetworkHUD : MonoBehaviour
{
    [Header("Root")]
    [Tooltip("월드 씬에서만 켜질 실제 UI 루트(Canvas 자식)")]
    [SerializeField] private GameObject contentRoot;

    [Header("Toast")]
    [SerializeField] private CanvasGroup toastGroup;
    [SerializeField] private TMP_Text toastText;
    [SerializeField] private float toastSeconds = 3.5f;

    [Header("Cursor")]
    [Tooltip("누르고 있는 동안 커서를 보이게 해 HUD를 클릭할 수 있게 하는 키")]
    [SerializeField] private Key freeCursorKey = Key.LeftAlt;

    private float _toastRemain;
    private bool _cursorFreed;
    private NetworkSessionManager _subscribed;

    private void Start()
    {
        if (toastGroup != null) toastGroup.alpha = 0f;
        TrySubscribe();
    }

    private void OnDestroy()
    {
        if (_subscribed != null) _subscribed.Notice -= ShowToast;
        InputLock.Release(this);
    }

    private void TrySubscribe()
    {
        var mgr = NetworkSessionManager.Instance;
        if (mgr == null || mgr == _subscribed) return;
        if (_subscribed != null) _subscribed.Notice -= ShowToast;
        _subscribed = mgr;
        mgr.Notice += ShowToast;
    }

    private void Update()
    {
        TrySubscribe();

        var mgr = NetworkSessionManager.Instance;
        bool show = mgr != null && mgr.IsInWorld && (mgr.InSession || mgr.IsBusy);
        if (contentRoot != null && contentRoot.activeSelf != show) contentRoot.SetActive(show);

        if (show) EnsureEventSystem();
        UpdateFreeCursor(show);
        UpdateToast();
    }

    // ───────────────────────── 토스트 ─────────────────────────

    public void ShowToast(string message)
    {
        if (toastText == null || string.IsNullOrEmpty(message)) return;
        toastText.text = message;
        _toastRemain = toastSeconds;
        if (toastGroup != null) toastGroup.alpha = 1f;
    }

    private void UpdateToast()
    {
        if (toastGroup == null || _toastRemain <= 0f) return;
        _toastRemain -= Time.unscaledDeltaTime;
        toastGroup.alpha = Mathf.Clamp01(_toastRemain / 0.5f);
    }

    // ───────────────────────── Alt 커서 ─────────────────────────

    private void UpdateFreeCursor(bool hudVisible)
    {
        var kb = Keyboard.current;
        bool chatOpen = ChatInputController.Instance != null && ChatInputController.Instance.IsOpen;
        bool want = hudVisible && kb != null && kb[freeCursorKey].isPressed && !GameMenu.IsOpen && !chatOpen;

        if (want && !_cursorFreed)
        {
            _cursorFreed = true;
            InputLock.Acquire(this);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        else if (!want && _cursorFreed)
        {
            _cursorFreed = false;
            InputLock.Release(this);

            // 채팅창이 열렸거나(바 클릭) 메뉴가 열렸으면 커서를 그대로 둔다.
            bool chatNowOpen = ChatInputController.Instance != null && ChatInputController.Instance.IsOpen;
            if (!GameMenu.IsOpen && !chatNowOpen)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }
    }

    private static void EnsureEventSystem()
    {
        if (EventSystem.current != null) return;
        var go = new GameObject("EventSystem (HUD)");
        go.AddComponent<EventSystem>();
        go.AddComponent<InputSystemUIInputModule>();
    }
}
