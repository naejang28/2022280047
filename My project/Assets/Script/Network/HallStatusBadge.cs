using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 우상단 현황 뱃지: 현재 관 + 전체 동시 접속자 수(1관+2관) + [다른 관 이동] 버튼.
///  - 전체 인원은 ExhibitionBackend(REST)의 관별 집계를 사용한다.
///    서버가 없거나 응답이 없으면 현재 Photon 세션 인원만 "현재 관 N명"으로 표시한다.
///  - 버튼은 Alt를 누른 상태(커서 표시)에서 클릭할 수 있다.
/// </summary>
public class HallStatusBadge : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private TMP_Text hallLabel;     // 예: "1관 관람 중"
    [SerializeField] private TMP_Text countLabel;    // 예: "전체 23명 · 1관 18 / 2관 5"
    [SerializeField] private Button switchButton;
    [SerializeField] private TMP_Text switchButtonLabel;

    [Header("Options")]
    [SerializeField] private float refreshInterval = 0.5f;
    [SerializeField] private Color hall1Color = new Color(0.45f, 0.78f, 1f);
    [SerializeField] private Color hall2Color = new Color(1f, 0.72f, 0.4f);

    private float _nextRefresh;
    private CanvasGroup _group;
    private bool _hidden;

    private void Awake()
    {
        if (switchButton != null) switchButton.onClick.AddListener(OnSwitchClicked);
        // 우측 상단 모서리에 딱 붙임 (프리팹 오프셋 -24 무시)
        var rt = transform as RectTransform;
        if (rt != null)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = Vector2.zero;
        }
        _group = GetComponent<CanvasGroup>();
        if (_group == null) _group = gameObject.AddComponent<CanvasGroup>();
    }

    private void OnEnable()
    {
        _nextRefresh = 0f;
    }

    private void Update()
    {
        // 게임 메뉴가 열려 있을 때만 보인다. 캐릭터 설정 패널(전체 화면)이 열려 있는 동안은 오른쪽 위 버튼을 가리므로 숨긴다.
        bool hide = !GameMenu.IsOpen || CharacterSettingsMenu.IsPanelOpen;
        if (hide != _hidden)
        {
            _hidden = hide;
            _group.alpha = hide ? 0f : 1f;
            _group.interactable = !hide;
            _group.blocksRaycasts = !hide;
        }

        if (Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + refreshInterval;
        Refresh();
    }

    private void Refresh()
    {
        var mgr = NetworkSessionManager.Instance;
        if (mgr == null) return;

        int hall = mgr.CurrentHall;
        int other = 1 - hall;
        bool busy = mgr.IsBusy;

        if (hallLabel != null)
        {
            hallLabel.text = busy && !mgr.InSession ? "이동 중..." : $"{mgr.GetHallDisplayName(hall)} 관람 중";
            hallLabel.color = hall == 0 ? hall1Color : hall2Color;
        }

        if (countLabel != null)
        {
            var backend = ExhibitionBackend.Instance;
            if (backend != null && backend.HasLivePresence)
            {
                int c1 = backend.GetHallCount(1);
                int c2 = backend.GetHallCount(2);
                countLabel.text = $"{mgr.GetHallDisplayName(0)} {c1}명 / {mgr.GetHallDisplayName(1)} {c2}명";
            }
            else
            {
                int n = mgr.CurrentSessionPlayerCount;
                countLabel.text = n > 0 ? $"현재 서버 {n}명 (합산 집계 미연결)" : "인원 확인 중...";
            }
        }

        if (switchButton != null) switchButton.interactable = mgr.InSession && !busy;
        if (switchButtonLabel != null) switchButtonLabel.text = busy ? "이동 중" : $"{mgr.GetHallDisplayName(other)}로 이동";
    }

    private async void OnSwitchClicked()
    {
        var mgr = NetworkSessionManager.Instance;
        if (mgr == null || !mgr.InSession || mgr.IsBusy) return;

        // 열려 있는 채팅창은 닫고 이동
        if (ChatInputController.Instance != null) ChatInputController.Instance.ForceClose();
        if (switchButton != null) switchButton.interactable = false;

        try
        {
            await mgr.SwitchHallAsync(1 - mgr.CurrentHall);
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
        }

        _nextRefresh = 0f;
    }
}
