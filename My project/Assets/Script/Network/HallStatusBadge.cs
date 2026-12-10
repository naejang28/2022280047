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

    private void Awake()
    {
        if (switchButton != null) switchButton.onClick.AddListener(OnSwitchClicked);
    }

    private void OnEnable()
    {
        _nextRefresh = 0f;
    }

    private void Update()
    {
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
                countLabel.text = $"전체 {c1 + c2}명 · {mgr.GetHallDisplayName(0)} {c1} / {mgr.GetHallDisplayName(1)} {c2}";
            }
            else
            {
                int n = mgr.CurrentSessionPlayerCount;
                countLabel.text = n > 0 ? $"현재 관 {n}명 (합산 서버 미연결)" : "인원 확인 중...";
            }
        }

        if (switchButton != null) switchButton.interactable = mgr.InSession && !busy;
        if (switchButtonLabel != null) switchButtonLabel.text = busy ? "이동 중" : $"{mgr.GetHallDisplayName(other)} 이동";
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
