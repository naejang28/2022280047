using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HUD 하트 리액션 버튼 + 내가 보낸 하트의 화면 피드백.
///  - 1인칭이라 내 아바타의 머리 위 하트는 내 화면에 보이지 않으므로, 하트를 보내면(H 키/버튼 모두)
///    버튼 위에 ♥가 잠깐 떠올라 전송됐음을 알려 준다.
///  - 버튼은 Alt를 누른 상태(커서 표시)에서 클릭할 수 있다.
/// </summary>
public class HeartHudButton : MonoBehaviour
{
    [SerializeField] private Button button;
    [Tooltip("버튼 위로 떠오르는 ♥ 텍스트(선택)")]
    [SerializeField] private TMP_Text popText;
    [SerializeField] private CanvasGroup popGroup;
    [SerializeField] private float popSeconds = 1f;
    [SerializeField] private float popRise = 50f;

    private float _remain;
    private Vector2 _popBase;

    private void Awake()
    {
        if (button != null) button.onClick.AddListener(OnClick);
        if (popText != null)
        {
            _popBase = popText.rectTransform.anchoredPosition;
            popText.text = "\u2665";
        }
        if (popGroup != null) popGroup.alpha = 0f;
    }

    private void OnEnable()
    {
        NetAvatar.LocalHeartSent += OnLocalHeartSent;
    }

    private void OnDisable()
    {
        NetAvatar.LocalHeartSent -= OnLocalHeartSent;
    }

    private void Update()
    {
        if (button != null) button.interactable = NetAvatar.Local != null;

        if (_remain <= 0f || popText == null) return;

        _remain -= Time.unscaledDeltaTime;
        float n = 1f - Mathf.Clamp01(_remain / Mathf.Max(0.1f, popSeconds));
        popText.rectTransform.anchoredPosition = _popBase + new Vector2(0f, n * popRise);
        if (popGroup != null) popGroup.alpha = 1f - n * n;
        if (_remain <= 0f && popGroup != null) popGroup.alpha = 0f;
    }

    private void OnClick()
    {
        if (NetAvatar.Local != null) NetAvatar.Local.SendHeart();
    }

    private void OnLocalHeartSent()
    {
        _remain = popSeconds;
        if (popText != null) popText.rectTransform.anchoredPosition = _popBase;
        if (popGroup != null) popGroup.alpha = 1f;
    }
}
