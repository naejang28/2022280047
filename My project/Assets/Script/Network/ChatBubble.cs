using TMPro;
using UnityEngine;

/// <summary>
/// 아바타 머리 위(닉네임 위쪽) 말풍선.
///  - NicknameCanvas(World Space, NicknameBillboard로 카메라를 향함)의 자식으로 두면 빌보드가 자동 적용된다.
///  - Show()를 다시 호출하면 내용이 바뀌고 표시 시간이 처음부터 다시 시작된다.
///  - 일정 시간 뒤 페이드아웃, 멀리 있는 아바타의 말풍선은 숨겨 시야를 가리지 않는다.
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class ChatBubble : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private RectTransform background; // 말풍선 배경(Image). 텍스트 크기에 맞춰 자동 조절
    [SerializeField] private TMP_Text messageText;
    [SerializeField] private CanvasGroup canvasGroup;

    [Header("Timing")]
    [SerializeField] private float showSeconds = 4.5f;
    [SerializeField] private float fadeSeconds = 0.35f;

    [Header("Layout (Canvas 단위)")]
    [SerializeField] private float maxTextWidth = 380f;
    [SerializeField] private Vector2 padding = new Vector2(18f, 10f);

    [Header("Visibility")]
    [Tooltip("이 거리(m)보다 멀면 말풍선을 숨긴다. 0이면 항상 표시")]
    [SerializeField] private float maxVisibleDistance = 25f;

    private float _remain;
    private Camera _cam;

    private void Awake()
    {
        if (canvasGroup == null) canvasGroup = GetComponent<CanvasGroup>();
        if (canvasGroup == null) canvasGroup = gameObject.AddComponent<CanvasGroup>();
        canvasGroup.blocksRaycasts = false;
        canvasGroup.interactable = false;
        if (messageText != null) messageText.richText = false; // 태그 주입 방지
        HideImmediate();
    }

    public void Show(string message)
    {
        if (messageText == null) return;

        messageText.text = message;
        Resize(message);

        _remain = showSeconds;
        gameObject.SetActive(true);
        canvasGroup.alpha = 1f;
        UpdateVisibility();
    }

    public void HideImmediate()
    {
        _remain = 0f;
        if (canvasGroup != null) canvasGroup.alpha = 0f;
        gameObject.SetActive(false);
    }

    private void Update()
    {
        _remain -= Time.deltaTime;
        if (_remain <= 0f)
        {
            HideImmediate();
            return;
        }

        float fade = fadeSeconds > 0f ? Mathf.Clamp01(_remain / fadeSeconds) : 1f;
        canvasGroup.alpha = fade * DistanceFactor();
    }

    private void UpdateVisibility()
    {
        canvasGroup.alpha = DistanceFactor();
    }

    private float DistanceFactor()
    {
        if (maxVisibleDistance <= 0f) return 1f;
        if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
        if (_cam == null) return 1f;

        float d = Vector3.Distance(_cam.transform.position, transform.position);
        return d > maxVisibleDistance ? 0f : 1f;
    }

    /// <summary>텍스트 길이에 맞춰 배경 크기를 정한다(최대 폭을 넘으면 줄바꿈).</summary>
    private void Resize(string message)
    {
        Vector2 pref = messageText.GetPreferredValues(message, maxTextWidth, 0f);
        float width = Mathf.Min(pref.x, maxTextWidth);
        float height = messageText.GetPreferredValues(message, width, 0f).y;

        var textRect = messageText.rectTransform;
        textRect.sizeDelta = new Vector2(width, height);

        if (background != null)
            background.sizeDelta = new Vector2(width + padding.x * 2f, height + padding.y * 2f);
    }
}
