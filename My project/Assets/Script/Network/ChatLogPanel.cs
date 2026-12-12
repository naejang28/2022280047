using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 채팅창 위에 쌓이는 채팅 로그. 기존 NetAvatar.ChatReceived 이벤트만 구독한다.
///  - 메시지 기록은 static이라 씬이 바뀌어도 유지(최대 MaxLines줄).
///  - 새 메시지가 오면 맨 아래로 스크롤. 위로 올려 보려면 Alt로 커서를 켜고 휠 사용.
///  - 메뉴가 열려 있는 동안은 숨긴다.
/// </summary>
public class ChatLogPanel : MonoBehaviour
{
    private const int MaxLines = 100;
    private const float ShowSeconds = 6f;
    private const float FadeSeconds = 0.4f;
    private static float s_showUntil;
    private static readonly List<string> s_lines = new List<string>();
    private static ChatLogPanel s_instance;

    private TMP_Text _text;
    private ScrollRect _scroll;
    private bool _dirty = true;
    private CanvasGroup _group;
    private bool _wasInputOpen;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        s_lines.Clear();
        s_instance = null;
        NetAvatar.ChatReceived -= OnChat;
        NetAvatar.ChatReceived += OnChat;
    }

    private static void OnChat(string nickname, string message)
    {
        // 서식 태그가 먹지 않게 '<'를 치환
        nickname = (nickname ?? "").Replace('<', '(');
        message = (message ?? "").Replace('<', '(');
        s_lines.Add($"<color=#8FD0FF>{nickname}</color>: {message}");
        if (s_lines.Count > MaxLines) s_lines.RemoveAt(0);
        s_showUntil = Time.unscaledTime + ShowSeconds;
        if (s_instance != null) s_instance._dirty = true;
    }

    public static void Create(RectTransform parent, TMP_FontAsset font, Vector2 pos)
    {
        if (parent.Find("ChatLog") != null) return;

        var go = new GameObject("ChatLog", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(ScrollRect), typeof(RectMask2D), typeof(CanvasGroup));
        go.layer = parent.gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(520f, 200f);
        go.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f);

        var tgo = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        tgo.layer = go.layer;
        var trt = (RectTransform)tgo.transform;
        trt.SetParent(rt, false);
        trt.anchorMin = new Vector2(0f, 0f);
        trt.anchorMax = new Vector2(1f, 0f);
        trt.pivot = new Vector2(0.5f, 0f);
        trt.offsetMin = new Vector2(10f, 0f);
        trt.offsetMax = new Vector2(-10f, 0f);
        var tmp = tgo.GetComponent<TextMeshProUGUI>();
        if (font != null) tmp.font = font;
        tmp.fontSize = 18f;
        tmp.color = Color.white;
        tmp.richText = true;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        tmp.alignment = TextAlignmentOptions.BottomLeft;
        var fit = tgo.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var sr = go.GetComponent<ScrollRect>();
        sr.content = trt;
        sr.viewport = rt;
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 20f;

        var panel = go.AddComponent<ChatLogPanel>();
        panel._text = tmp;
        panel._scroll = sr;
        panel._group = go.GetComponent<CanvasGroup>();
        panel._group.alpha = 0f;
        panel._group.blocksRaycasts = false;
        panel._group.interactable = false;
        s_instance = panel;
    }

    private void OnDestroy()
    {
        if (s_instance == this) s_instance = null;
    }

    private void Update()
    {
        // 기본은 숨김. 채팅 입력 중이거나 메시지 송수신 후 ShowSeconds 동안만 표시(페이드).
        var chat = ChatInputController.Instance;
        bool inputOpen = chat != null && chat.IsOpen;
        if (_wasInputOpen && !inputOpen) s_showUntil = Mathf.Max(s_showUntil, Time.unscaledTime + 3f);
        _wasInputOpen = inputOpen;

        bool show = !GameMenu.IsOpen && (inputOpen || Time.unscaledTime < s_showUntil);
        float target = show ? 1f : 0f;
        _group.alpha = Mathf.MoveTowards(_group.alpha, target, Time.unscaledDeltaTime / FadeSeconds);
        bool interact = show && inputOpen;   // 입력 중(커서 켜짐)에만 스크롤 입력 받음
        _group.blocksRaycasts = interact;
        _group.interactable = interact;
        if (!_dirty) return;
        _dirty = false;
        _text.text = string.Join("\n", s_lines);
        Canvas.ForceUpdateCanvases();
        _scroll.verticalNormalizedPosition = 0f;
    }
}
