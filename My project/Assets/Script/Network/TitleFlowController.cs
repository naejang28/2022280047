using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Title 씬: '입장하기' 버튼 → 닉네임 입력 → 세션 입장 흐름.
/// 기존 타이틀 UI는 그대로 두고, 그 위에 닉네임 패널만 띄운다.
/// </summary>
public class TitleFlowController : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private Button startButton;        // 기존 StartButton
    [SerializeField] private GameObject nicknamePanel;  // 닉네임 입력 패널(기본 비활성)
    [SerializeField] private TMP_InputField nicknameInput;
    [SerializeField] private Button enterButton;
    [SerializeField] private Button backButton;
    [SerializeField] private TMP_Text statusText;

    [Header("Options")]
    [SerializeField] private int maxNicknameLength = 12;
    [Tooltip("true: 빈 닉네임이면 '관람객_숫자' 자동 부여 / false: 입력 안내 문구 표시")]
    [SerializeField] private bool autoAssignDefaultNickname = true;

    private bool _busy;

    private void Awake()
    {
        nicknamePanel.SetActive(false);
        nicknameInput.characterLimit = maxNicknameLength;

        startButton.onClick.AddListener(OpenPanel);
        enterButton.onClick.AddListener(OnEnterClicked);
        backButton.onClick.AddListener(ClosePanel);
        nicknameInput.onSubmit.AddListener(_ => OnEnterClicked()); // Enter 키로도 입장
    }

    private void Start()
    {
        var mgr = NetworkSessionManager.Instance;
        if (mgr == null) return;

        // 월드에서 타이틀로 돌아온 경우: 세션 정리 + 안내 문구(연결 끊김 등) 표시
        mgr.Disconnect();
        string message = mgr.ConsumeMessage();
        if (!string.IsNullOrEmpty(message))
        {
            OpenPanel();
            SetStatus(message);
        }
    }

    private void OpenPanel()
    {
        if (_busy) return;
        nicknamePanel.SetActive(true);
        if (string.IsNullOrEmpty(nicknameInput.text)) nicknameInput.text = PlayerProfile.Nickname;
        SetStatus("");
        nicknameInput.ActivateInputField();
    }

    private void ClosePanel()
    {
        if (_busy) return;
        nicknamePanel.SetActive(false);
        SetStatus("");
    }

    private async void OnEnterClicked()
    {
        if (_busy) return;

        var mgr = NetworkSessionManager.Instance;
        if (mgr == null)
        {
            SetStatus("네트워크 매니저를 찾을 수 없습니다. (씬에 [Network] 오브젝트 필요)");
            return;
        }

        string nick = PlayerProfile.Sanitize(nicknameInput.text, maxNicknameLength) ?? "";
        if (string.IsNullOrEmpty(nick))
        {
            if (autoAssignDefaultNickname)
            {
                nick = $"관람객_{Random.Range(1000, 10000)}";
                nicknameInput.text = nick;
            }
            else
            {
                SetStatus("닉네임을 입력해 주세요.");
                nicknameInput.ActivateInputField();
                return;
            }
        }

        if (nick.Length > maxNicknameLength) nick = nick.Substring(0, maxNicknameLength);
        PlayerProfile.Nickname = nick;

        SetBusy(true);
        SetStatus("접속을 준비하는 중...");

        try
        {
            JoinResult result = await mgr.JoinAsync(SetStatus);

            switch (result)
            {
                case JoinResult.Success:
                    // 씬 전환은 Fusion이 처리한다. 전환 직전까지 입력은 잠가 둔다.
                    SetStatus("전시장에 입장합니다...");
                    break;

                case JoinResult.AllSessionsFull:
                    SetStatus("전시장이 모두 가득 찼습니다.\n잠시 후 다시 시도해 주세요.");
                    SetBusy(false);
                    break;

                default:
                    SetStatus("네트워크 오류로 접속하지 못했습니다.\n인터넷 연결을 확인한 뒤 다시 시도해 주세요.");
                    SetBusy(false);
                    break;
            }
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
            SetStatus("알 수 없는 오류가 발생했습니다. 다시 시도해 주세요.");
            SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        _busy = value;
        enterButton.interactable = !value;
        backButton.interactable = !value;
        nicknameInput.interactable = !value;
    }

    private void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }
}
