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
        _hints = Instantiate(src.gameObject, collapsedBar.transform.parent.parent);
        _hints.name = "KeyHints";
        var rt = (RectTransform)_hints.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-28f, 28f);
        rt.sizeDelta = new Vector2(1300f, 90f);
        var tmp = _hints.GetComponent<TMP_Text>();
        string sep = "  <color=#6F7A8C>|</color>  ";
        string K(string name, string key) => name + " <b><color=#FFD94C>" + key + "</color></b>";
        tmp.text = string.Join(sep, K("이동", "WASD"), K("달리기", "Shift"), K("앉기", "Ctrl"), K("점프", "Space"), K("1인칭/3인칭", "V"))
            + "\n" + string.Join(sep, K("어깨 시점 변경", "Z"), K("시점 거리", "휠 업/다운"), K("캐릭터 설정", "C"), K("마우스 커서", "Alt"), K("메뉴", "Esc/Tab"));
        tmp.richText = true;
        tmp.enableAutoSizing = false;
        tmp.fontSize = 18f;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.alignment = TextAlignmentOptions.BottomRight;
        tmp.raycastTarget = false;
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
