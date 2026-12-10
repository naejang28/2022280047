using TMPro;
using UnityEngine;

/// <summary>
/// 아바타 머리 위 하트(♥) 리액션.
///  - NicknameCanvas(World Space, NicknameBillboard로 카메라를 향함)의 자식으로 두면 빌보드가 자동 적용된다.
///  - Play()를 호출하면 하트가 떠오르며 duration 뒤 사라진다. 연속 호출하면 처음부터 다시 재생된다.
///  - 멀리 있는 아바타의 하트는 숨겨 시야를 가리지 않는다.
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class HeartReaction : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private TMP_Text heartText;     // "♥"
    [SerializeField] private CanvasGroup canvasGroup;

    [Header("Motion (Canvas 단위)")]
    [SerializeField] private float duration = 2f;
    [SerializeField] private Vector2 startOffset = new Vector2(120f, 70f);
    [SerializeField] private float riseDistance = 90f;
    [SerializeField] private float popScale = 1.35f;

    [Header("Visibility")]
    [Tooltip("이 거리(m)보다 멀면 숨긴다. 0이면 항상 표시")]
    [SerializeField] private float maxVisibleDistance = 25f;

    private RectTransform _rect;
    private float _t = -1f;
    private Camera _cam;

    private void Awake()
    {
        _rect = (RectTransform)transform;
        if (canvasGroup == null) canvasGroup = GetComponent<CanvasGroup>();
        if (canvasGroup == null) canvasGroup = gameObject.AddComponent<CanvasGroup>();
        canvasGroup.blocksRaycasts = false;
        canvasGroup.interactable = false;
        if (heartText != null) heartText.text = "\u2665";
        HideImmediate();
    }

    public void Play()
    {
        _t = 0f;
        gameObject.SetActive(true);
        Apply(0f);
    }

    public void HideImmediate()
    {
        _t = -1f;
        if (canvasGroup != null) canvasGroup.alpha = 0f;
        gameObject.SetActive(false);
    }

    private void Update()
    {
        if (_t < 0f) return;

        _t += Time.deltaTime;
        float n = _t / Mathf.Max(0.1f, duration);
        if (n >= 1f)
        {
            HideImmediate();
            return;
        }

        Apply(n);
    }

    private void Apply(float n)
    {
        // 위로 떠오르며(ease-out) 처음에 살짝 커졌다 줄어들고, 끝에서 페이드아웃
        float rise = 1f - (1f - n) * (1f - n);
        _rect.anchoredPosition = startOffset + new Vector2(Mathf.Sin(n * Mathf.PI * 2f) * 8f, rise * riseDistance);

        float pop = n < 0.15f ? Mathf.Lerp(0.4f, popScale, n / 0.15f) : Mathf.Lerp(popScale, 1f, Mathf.Clamp01((n - 0.15f) / 0.2f));
        _rect.localScale = Vector3.one * pop;

        float fade = n < 0.7f ? 1f : 1f - (n - 0.7f) / 0.3f;
        canvasGroup.alpha = fade * DistanceFactor();
    }

    private float DistanceFactor()
    {
        if (maxVisibleDistance <= 0f) return 1f;
        if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
        if (_cam == null) return 1f;
        return Vector3.Distance(_cam.transform.position, transform.position) > maxVisibleDistance ? 0f : 1f;
    }
}
