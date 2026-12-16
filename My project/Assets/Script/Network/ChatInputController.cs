using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 화면 중앙 하단 채팅 입력 바.
///  - 평소: "[Y] 채팅 입력" 바만 작게 표시(클릭해도 열림)
///  - Y: 입력창 열기 + 즉시 포커스 / Enter: 전송 후 닫기 / Esc: 전송 없이 닫기
///  - 입력창이 열려 있는 동안 InputLock으로 이동·상호작용·메뉴 단축키를 잠근다.
///  - 전송된 메시지는 NetAvatar RPC를 통해 내 아바타 머리 위 말풍선으로 모두에게 표시된다.
///  - WebGL에서는 WebGLImeInputField가 HTML 입력창을 겹쳐 한글(IME) 입력을 처리한다.
/// </summary>
public class ChatInputController : MonoBehaviour
{
    public static ChatInputController Instance { get; private set; }

    [Header("UI")]
    [Tooltip("닫혀 있을 때 보이는 '[Y] 채팅 입력' 바(버튼)")]
    [SerializeField] private Button collapsedBar;
    [Tooltip("열렸을 때 보이는 입력 영역 루트")]
    [SerializeField] private GameObject inputRoot;
    [SerializeField] private TMP_InputField inputField;
    [Tooltip("내가 보낸 메시지를 바 위에 잠깐 보여주는 텍스트(1인칭이라 내 말풍선은 안 보이므로). 없어도 됨")]
    [SerializeField] private TMP_Text sentEchoText;

    [Header("Options")]
    [SerializeField] private Key openKey = Key.Y;
    [SerializeField] private int maxLength = 60;
    [SerializeField] private float sendCooldown = 0.5f;
    [SerializeField] private float echoSeconds = 3f;

    public bool IsOpen { get; private set; }

    private WebGLImeInputField _ime;
    private float _nextSendTime;
    private float _echoRemain;
    private int _openedFrame = -1;

    private void Awake()
    {
        Instance = this;
        inputField.characterLimit = maxLength;
        inputField.lineType = TMP_InputField.LineType.SingleLine;
        inputField.richText = false;
        inputField.onSubmit.AddListener(OnSubmit);

        _ime = inputField.GetComponent<WebGLImeInputField>();
        if (_ime != null) _ime.Canceled += OnImeCanceled;

        if (collapsedBar != null) collapsedBar.onClick.AddListener(Open);

        inputRoot.SetActive(false);
        if (sentEchoText != null) sentEchoText.gameObject.SetActive(false);
        BuildKeyHints();
        BuildChatLog();
    }

    private void BuildChatLog()
    {
        if (collapsedBar == null) return;
        var src = collapsedBar.GetComponentInChildren<TMP_Text>(true);
        var area = collapsedBar.transform.parent as RectTransform;
        if (src == null || area == null || area.parent == null) return;
        ChatLogPanel.Create((RectTransform)area.parent, src.font, area.anchoredPosition + new Vector2(0f, area.sizeDelta.y + 10f));
    }

    private GameObject _hints;

    // 채팅 바 오른쪽에 조작 키 안내 표시 (바와 같은 폰트/색 사용)
private void BuildKeyHints()
    {
        if (collapsedBar == null) return;
        var src = collapsedBar.GetComponentInChildren<TMP_Text>(true);
        if (src == null) return;

        _hints = new GameObject("KeyHints", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        _hints.layer = collapsedBar.gameObject.layer;
        var rt = (RectTransform)_hints.transform;
        rt.SetParent(collapsedBar.transform.parent.parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-16f, 16f);
        var bg = _hints.GetComponent<Image>();
        UiStyle.Rounded(bg, new Color(0.08f, 0.09f, 0.12f, 0.72f), 12f);
        bg.raycastTarget = false;

        // 카테고리(행) 사이에 구분선을 두는 세로 배치. 패널 크기는 내용에 맞춰 자동 결정.
        var vlg = _hints.GetComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(16, 16, 11, 11);
        vlg.spacing = 7f;
        vlg.childAlignment = TextAnchor.UpperLeft;
        vlg.childControlWidth = vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        var fit = _hints.GetComponent<ContentSizeFitter>();
        fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        string K(string key, string name) => "<color=#FFD94C>" + key + "</color> <color=#D5DAE3>" + name + "</color>";
        string Row(string title, params string[] keys) => "<b><color=#AAB3C2>" + title + "</color></b><pos=52>" + string.Join("    ", keys);

        string[] rows =
        {
            Row("이동", K("WASD", "이동"), K("Shift", "달리기"), K("Ctrl", "앉기"), K("Space", "점프")),
            Row("시점", K("V", "1/3인칭"), K("Z", "어깨"), K("휠", "거리")),
            Row("메뉴", K("C", "캐릭터 설정"), K("Esc/Tab", "메뉴"), K("Alt", "커서")),
        };

        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0)
            {
                var line = new GameObject("Divider", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
                line.layer = _hints.layer;
                line.transform.SetParent(rt, false);
                var li = line.GetComponent<Image>();
                li.color = new Color(1f, 1f, 1f, 0.12f);
                li.raycastTarget = false;
                var le = line.GetComponent<LayoutElement>();
                le.minHeight = le.preferredHeight = 2f;   // 1px은 해상도에 따라 한 줄만 사라지는 경우가 있어 2px + 옅은 색
            }

            var tmp = Instantiate(src.gameObject, rt).GetComponent<TMP_Text>();
            tmp.name = "Row" + i;
            tmp.text = rows[i];
            tmp.color = Color.white;
            tmp.richText = true;
            tmp.enableAutoSizing = false;
            tmp.fontSize = 16f;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.alignment = TextAlignmentOptions.MidlineLeft;
            tmp.raycastTarget = false;
        }

        LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
    }

    private void OnEnable()
    {
        var mgr = NetworkSessionManager.Instance;
        if (mgr != null) mgr.SessionEnding += ForceClose;
    }

    private void OnDisable()
    {
        var mgr = NetworkSessionManager.Instance;
        if (mgr != null) mgr.SessionEnding -= ForceClose;
        ForceClose();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_ime != null) _ime.Canceled -= OnImeCanceled;
    }

    private bool CanChat => NetAvatar.Local != null && !GameMenu.IsOpen;

    private void Update()
    {
        UpdateEcho();

        // 메뉴가 열려 있으면 바를 숨겨 메뉴와 겹치지 않게 한다.
        if (collapsedBar != null)
        {
            bool showBar = !IsOpen && !GameMenu.IsOpen;
            if (collapsedBar.gameObject.activeSelf != showBar) collapsedBar.gameObject.SetActive(showBar);
            if (_hints != null && _hints.activeSelf != showBar) _hints.SetActive(showBar);
        }

        var kb = Keyboard.current;
        if (kb == null) return;

        if (!IsOpen)
        {
            // 다른 UI(메뉴/다른 입력)가 키를 쓰는 중이면 열지 않는다.
            if (kb[openKey].wasPressedThisFrame && !InputLock.IsLocked) Open();
            return;
        }

        if (!CanChat)
        {
            ForceClose();
            return;
        }

        // 에디터/PC: Esc로 닫기 (WebGL에서는 HTML 입력창이 Esc를 받아 Canceled 이벤트로 처리)
        if (Time.frameCount != _openedFrame && kb.escapeKey.wasPressedThisFrame) Close();
    }

    // ───────────────────────── 열기/닫기 ─────────────────────────

    public void Open()
    {
        if (IsOpen || !CanChat) return;

        IsOpen = true;
        _openedFrame = Time.frameCount;
        InputLock.Acquire(this);

        if (collapsedBar != null) collapsedBar.gameObject.SetActive(false);
        inputRoot.SetActive(true);
        inputField.text = "";

        // 입력 중에는 마우스로 클릭할 수 있게 커서를 풀어 준다.
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        // Y 키 입력이 그대로 입력창에 들어가지 않도록 한 프레임 뒤에 포커스
        StopAllCoroutines();
        StartCoroutine(FocusNextFrame());
    }

    private IEnumerator FocusNextFrame()
    {
        yield return null;
        if (!IsOpen) yield break;

        inputField.text = "";
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(inputField.gameObject);
        if (_ime != null) _ime.Focus();
        else
        {
            inputField.Select();
            inputField.ActivateInputField();
        }
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        StopAllCoroutines();

        if (_ime != null) _ime.CloseOverlay();
        inputField.DeactivateInputField();
        if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == inputField.gameObject)
            EventSystem.current.SetSelectedGameObject(null);

        inputField.text = "";
        inputRoot.SetActive(false);
        if (collapsedBar != null) collapsedBar.gameObject.SetActive(!GameMenu.IsOpen);

        InputLock.Release(this);

        // 메뉴가 열려 있지 않으면 1인칭 조작으로 복귀
        if (!GameMenu.IsOpen)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    /// <summary>세션 전환/종료 시 강제로 닫는다.</summary>
    public void ForceClose()
    {
        if (IsOpen) Close();
        InputLock.Release(this);
    }

    // ───────────────────────── 전송 ─────────────────────────

    private void OnSubmit(string text)
    {
        if (!IsOpen) return;

        string message = NetAvatar.SanitizeChat(text, maxLength);
        if (!string.IsNullOrEmpty(message) && Time.unscaledTime >= _nextSendTime && NetAvatar.Local != null)
        {
            if (NetAvatar.Local.SendChat(message))
            {
                _nextSendTime = Time.unscaledTime + sendCooldown;
                ShowEcho(message);
            }
        }

        Close();
    }

    private void OnImeCanceled()
    {
        if (IsOpen) Close();
    }

    private void ShowEcho(string message)
    {
        return;   // 채팅 로그가 대신 표시하므로 '나: ...' 에코는 쓰지 않는다.
#pragma warning disable CS0162
        if (sentEchoText == null) return;
        sentEchoText.text = $"나: {message}";
        sentEchoText.gameObject.SetActive(true);
        sentEchoText.alpha = 1f;
        _echoRemain = echoSeconds;
    }

    private void UpdateEcho()
    {
        if (sentEchoText == null || _echoRemain <= 0f) return;
        _echoRemain -= Time.unscaledDeltaTime;
        sentEchoText.alpha = Mathf.Clamp01(_echoRemain / 0.4f);
        if (_echoRemain <= 0f) sentEchoText.gameObject.SetActive(false);
    }
}
