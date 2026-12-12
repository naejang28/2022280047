using System;
using System.IO;
using System.Threading.Tasks;
using Fusion;
using Fusion.Photon.Realtime;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>입력한 닉네임을 씬 간에 전달하기 위한 저장소.</summary>
public static class PlayerProfile
{
    public static string Nickname = "";

    /// <summary>닉네임 정리: 제어문자/리치텍스트(&lt; &gt;) 제거, 공백 정리, 길이 제한. 결과가 비면 null.</summary>
    public static string Sanitize(string raw, int maxLength = 12)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var sb = new System.Text.StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (char.IsControl(c) || c == '<' || c == '>') continue;
            sb.Append(c);
            if (sb.Length >= maxLength) break;
        }

        string s = sb.ToString().Trim();
        return s.Length == 0 ? null : s;
    }

}

public enum JoinResult
{
    Success,
    AllSessionsFull,
    NetworkError
}

public enum SwitchResult
{
    Success,
    AlreadyThere,
    Busy,
    TargetFull,
    Failed,
    RestoreFailed
}

/// <summary>
/// Fusion 2 Shared 모드 세션 매니저 (씬이 바뀌어도 유지되는 싱글톤).
///
/// ■ 1관/2관 분산 접속 (20 CCU 무료 App ID 2개)
///  - 1관: appIdHall1 + sessionNameHall1, 2관: appIdHall2 + sessionNameHall2
///  - 기본 PhotonAppSettings 에셋은 건드리지 않고, 런타임 복사본(GetCopy)의 AppIdFusion만 바꿔
///    StartGameArgs.CustomPhotonAppSettings로 전달한다.
///  - 입장 시 1관 → (만석/CCU 초과/실패) → 2관 순서로 자동 시도한다.
///
/// ■ 세션 이름: appendSceneToSessionName이 켜져 있으면 "{세션 이름}_{씬 이름}" (예: ExhibitionHall_1_Outside)
///  - 같은 관 안에서도 씬(야외/실내)마다 세션이 따로이므로, 같은 씬에 있는 사람끼리만 서로 보인다.
///  - 문/책 등으로 씬을 이동하면(SceneFader 훅) 같은 관의 다음 씬 세션으로 다시 접속한다.
///
/// ■ 관 전환(SwitchHallAsync): 현재 Runner를 Shutdown → 대상 관 접속 → 실패 시 원래 관으로 복구.
///    같은 씬을 다시 시작하므로 Fusion의 Scene Take-Over로 씬을 다시 로드하지 않고 현재 위치를 유지한다.
/// </summary>
public class NetworkSessionManager : MonoBehaviour
{
    public static NetworkSessionManager Instance { get; private set; }

    public const int HallCount = 2;

    [Header("1관 (Hall 1)")]
    [Tooltip("1관용 Photon Fusion App ID. 비워 두면 PhotonAppSettings 에셋의 기본 App ID를 사용합니다.")]
    [SerializeField] private string appIdHall1 = "";
    [SerializeField] private string sessionNameHall1 = "ExhibitionHall_1";
    [SerializeField] private int maxPlayersHall1 = 20;

    [Header("2관 (Hall 2)")]
    [Tooltip("2관용 Photon Fusion App ID. 비워 두면 PhotonAppSettings 에셋의 기본 App ID를 사용합니다(테스트용).")]
    [SerializeField] private string appIdHall2 = "";
    [SerializeField] private string sessionNameHall2 = "ExhibitionHall_2";
    [SerializeField] private int maxPlayersHall2 = 10;

    [Header("Session")]
    [Tooltip("true: 세션 이름 뒤에 씬 이름을 붙여 씬별로 세션을 분리합니다. (예: ExhibitionHall_1_Outside)")]
    [SerializeField] private bool appendSceneToSessionName = true;
    [Tooltip("1관·2관 모두 실패했을 때 자동 재시도 횟수")]
    [SerializeField] private int joinRetryCount = 1;
    [SerializeField] private float joinRetryDelay = 3f;

    [Header("Scenes (Build Settings에 등록된 씬 이름)")]
    [SerializeField] private string titleScene = "Title";
    [SerializeField] private string firstWorldScene = "Outside";
    [SerializeField] private string[] worldScenes = { "Outside", "SampleScene" };

    [Header("Avatar")]
    [SerializeField] private NetworkObject avatarPrefab;

    [Header("UI")]
    [Tooltip("채팅 입력 바 / 현황 뱃지 / 안내 토스트가 들어 있는 HUD 프리팹 (씬이 바뀌어도 유지)")]
    [SerializeField] private GameObject hudPrefab;

    /// <summary>접속에 성공해 관이 정해질 때마다(최초 입장, 씬 이동, 관 전환) 호출. 인자: 관 인덱스(0=1관, 1=2관)</summary>
    public event Action<int> HallChanged;
    /// <summary>현재 세션을 종료하기 직전에 호출(채팅창 닫기, 입력 잠금 해제 등 정리용).</summary>
    public event Action SessionEnding;
    /// <summary>화면 안내 문구(토스트).</summary>
    public event Action<string> Notice;

    public bool IsJoining { get; private set; }
    public bool InSession => _inSession;
    public bool IsSwitching => _switching;
    public bool IsBusy => IsJoining || _traveling || _switching;
    public int CurrentHall => _hall;
    public NetworkRunner Runner => _runner;
    public bool IsInWorld => IsWorldScene(SceneManager.GetActiveScene().name);

    /// <summary>현재 접속한 Photon 세션(같은 관·같은 씬)의 인원 수.</summary>
    public int CurrentSessionPlayerCount
    {
        get
        {
            if (_runner == null || !_runner.IsRunning || _runner.SessionInfo == null || !_runner.SessionInfo.IsValid) return 0;
            return _runner.SessionInfo.PlayerCount;
        }
    }

    private enum AttemptResult { Ok, Full, CcuLimit, Error }

    private NetworkRunner _runner;
    private GameObject _hud;
    private bool _inSession;
    private bool _traveling;
    private bool _switching;
    private int _hall;
    private string _pendingMessage;

    private void Awake()
    {
        // 타이틀 씬으로 돌아오면 씬에 배치된 매니저가 또 생기므로, 먼저 있던 것만 남긴다.
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        SceneFader.LoadOverride = HandleSceneChange;

        if (hudPrefab != null)
        {
            _hud = Instantiate(hudPrefab);
            _hud.name = hudPrefab.name;
            DontDestroyOnLoad(_hud);
        }

        if (string.IsNullOrWhiteSpace(appIdHall1) || string.IsNullOrWhiteSpace(appIdHall2))
            Debug.LogWarning("[Session] appIdHall1/appIdHall2 중 비어 있는 값은 PhotonAppSettings 기본 App ID로 접속합니다.");
    }

    private void Start()
    {
        if (ExhibitionBackend.Instance == null) ExhibitionBackend.GetOrCreate();
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        SceneFader.LoadOverride = null;
        if (_hud != null) Destroy(_hud);
    }

    /// <summary>타이틀 화면에 보여줄 안내 문구(연결 끊김 등)를 한 번만 꺼내 준다.</summary>
    public string ConsumeMessage()
    {
        string m = _pendingMessage;
        _pendingMessage = null;
        return m;
    }

    /// <summary>화면에 표시하는 이름. 인덱스 0 = 1서버, 1 = 2서버.</summary>
    public string GetHallDisplayName(int hall) => hall == 1 ? "2서버" : "1서버";
    public int GetHallMaxPlayers(int hall) => hall == 1 ? maxPlayersHall2 : maxPlayersHall1;

    // ───────────────────────── 최초 입장 (타이틀 → 첫 월드 씬) ─────────────────────────

    public async Task<JoinResult> JoinAsync(Action<string> onStatus)
    {
        if (IsBusy || _inSession) return JoinResult.NetworkError;

        JoinResult result = JoinResult.NetworkError;
        for (int attempt = 0; attempt <= Mathf.Max(0, joinRetryCount); attempt++)
        {
            if (attempt > 0)
            {
                string reason = result == JoinResult.AllSessionsFull
                    ? $"{GetHallDisplayName(0)}·{GetHallDisplayName(1)}가 모두 만석입니다."
                    : "연결에 실패했습니다.";
                onStatus?.Invoke($"{reason}\n{joinRetryDelay:0}초 후 다시 시도합니다... ({attempt}/{joinRetryCount})");
                await DelayRealtime(joinRetryDelay);
            }

            result = await ConnectAsync(firstWorldScene, 0, onStatus);
            if (result == JoinResult.Success) return result;
        }

        return result;
    }

    // ───────────────────────── 관 전환 (1관 ↔ 2관) ─────────────────────────

    /// <param name="targetHall">0 = 1관, 1 = 2관</param>
    public async Task<SwitchResult> SwitchHallAsync(int targetHall)
    {
        if (targetHall < 0 || targetHall >= HallCount) return SwitchResult.Failed;
        if (!_inSession || IsBusy) return SwitchResult.Busy;
        if (targetHall == _hall) return SwitchResult.AlreadyThere;

        string targetName = GetHallDisplayName(targetHall);

        // 백엔드 현황상 이미 만석이면 현재 연결을 끊지 않고 바로 안내한다.
        ExhibitionBackend backend = ExhibitionBackend.Instance;
        if (backend != null && backend.HasLivePresence &&
            backend.GetHallCount(targetHall + 1) >= GetHallMaxPlayers(targetHall))
        {
            Notice?.Invoke($"{targetName}가 만석이라 이동할 수 없습니다.");
            return SwitchResult.TargetFull;
        }

        _switching = true;
        int fromHall = _hall;
        string fromName = GetHallDisplayName(fromHall);
        string sceneName = SceneManager.GetActiveScene().name;
        int sceneIndex = GetBuildIndex(sceneName);

        try
        {
            Notice?.Invoke($"{targetName}로 이동하는 중입니다...");
            await ShutdownCurrentAsync();

            AttemptResult r = await TryConnectHallAsync(targetHall, sceneName, sceneIndex);
            if (r == AttemptResult.Ok)
            {
                Notice?.Invoke($"{targetName}에 입장했습니다.");
                return SwitchResult.Success;
            }

            bool full = r == AttemptResult.Full || r == AttemptResult.CcuLimit;
            string reason = full ? $"{targetName}가 만석입니다." : $"{targetName} 연결에 실패했습니다.";
            Notice?.Invoke($"{reason} {fromName}로 돌아갑니다...");

            // 원래 관으로 복구
            AttemptResult back = await TryConnectHallAsync(fromHall, sceneName, sceneIndex);
            if (back == AttemptResult.Ok)
            {
                Notice?.Invoke($"{reason} {fromName}에 그대로 머무릅니다.");
                return full ? SwitchResult.TargetFull : SwitchResult.Failed;
            }

            // 원래 관도 실패하면 어느 관이든 다시 시도
            JoinResult any = await ConnectAsync(sceneName, fromHall, s => Notice?.Invoke(s));
            if (any == JoinResult.Success) return SwitchResult.Failed;

            _pendingMessage = "서버 이동 중 연결이 끊어졌습니다. 다시 입장해 주세요.";
            SceneManager.LoadScene(titleScene);
            return SwitchResult.RestoreFailed;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            _pendingMessage = "알 수 없는 오류로 연결이 종료되었습니다. 다시 입장해 주세요.";
            SceneManager.LoadScene(titleScene);
            return SwitchResult.RestoreFailed;
        }
        finally
        {
            _switching = false;
        }
    }

    // ───────────────────────── 씬 이동 (SceneFader 훅) ─────────────────────────

    /// <summary>SceneFader가 씬을 로드하기 직전에 호출. true를 반환하면 SceneFader는 직접 LoadScene을 하지 않는다.</summary>
    private bool HandleSceneChange(string sceneName)
    {
        if (_traveling || _switching) return true;
        if (!_inSession) return false; // 접속 전이면 기존 동작 그대로

        if (!IsWorldScene(sceneName))
        {
            Disconnect(); // 타이틀 등으로 나가면 세션 종료 후 기존 로딩 진행
            return false;
        }

        _ = TravelAsync(sceneName);
        return true;
    }

    private async Task TravelAsync(string sceneName)
    {
        _traveling = true;
        try
        {
            int hall = _hall;
            await ShutdownCurrentAsync();

            JoinResult result = await ConnectAsync(sceneName, hall, s => Notice?.Invoke(s));
            if (result != JoinResult.Success)
            {
                _pendingMessage = result == JoinResult.AllSessionsFull
                    ? "전시장이 가득 차서 이동하지 못했습니다. 잠시 후 다시 입장해 주세요."
                    : "네트워크 오류로 이동하지 못했습니다. 다시 입장해 주세요.";
                SceneManager.LoadScene(titleScene);
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            _pendingMessage = "알 수 없는 오류로 연결이 종료되었습니다. 다시 입장해 주세요.";
            SceneManager.LoadScene(titleScene);
        }
        finally
        {
            _traveling = false;
        }
    }

    // ───────────────────────── 접속 공통 로직 ─────────────────────────

    /// <summary>preferredHall부터 시도하고, 만석/CCU 초과/실패 시 다른 관으로 자동 전환한다.</summary>
    private async Task<JoinResult> ConnectAsync(string sceneName, int preferredHall, Action<string> onStatus)
    {
        IsJoining = true;
        try
        {
            int sceneIndex = GetBuildIndex(sceneName);
            if (sceneIndex < 0)
            {
                Debug.LogError($"[Session] Build Settings에 '{sceneName}' 씬이 없습니다.");
                return JoinResult.NetworkError;
            }

            int fullCount = 0;
            for (int i = 0; i < HallCount; i++)
            {
                int hall = (preferredHall + i) % HallCount;
                if (i == 0) onStatus?.Invoke($"{GetHallDisplayName(hall)} 접속 중...");

                AttemptResult r = await TryConnectHallAsync(hall, sceneName, sceneIndex);
                if (r == AttemptResult.Ok) return JoinResult.Success;

                bool full = r == AttemptResult.Full || r == AttemptResult.CcuLimit;
                if (full) fullCount++;

                if (i + 1 < HallCount)
                {
                    int next = (preferredHall + i + 1) % HallCount;
                    onStatus?.Invoke(full
                        ? $"{GetHallDisplayName(hall)}가 만석이어서 {GetHallDisplayName(next)}로 입장 중입니다..."
                        : $"{GetHallDisplayName(hall)} 연결에 실패하여 {GetHallDisplayName(next)}로 입장 중입니다...");
                }
            }

            return fullCount == HallCount ? JoinResult.AllSessionsFull : JoinResult.NetworkError;
        }
        finally
        {
            IsJoining = false;
        }
    }

    /// <summary>지정한 관 하나에만 접속을 시도한다. 성공하면 아바타까지 스폰한다.</summary>
    private async Task<AttemptResult> TryConnectHallAsync(int hall, string sceneName, int sceneIndex)
    {
        string baseName = hall == 1 ? sessionNameHall2 : sessionNameHall1;
        string sessionName = appendSceneToSessionName ? $"{baseName}_{sceneName}" : baseName;

        // 실패한 Runner는 재사용할 수 없으므로 시도마다 새로 만든다.
        NetworkRunner runner = CreateRunner(hall);
        StartGameResult result;

        try
        {
            result = await runner.StartGame(BuildArgs(runner, hall, sessionName, sceneIndex));
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            DestroyRunner(runner);
            return AttemptResult.Error;
        }

        if (result.Ok)
        {
            _runner = runner;
            _hall = hall;
            _inSession = true;

            await WaitForSceneAsync(runner, sceneName);
            if (_runner != runner || runner.IsShutdown)
            {
                Debug.LogWarning($"[Session] {sessionName} 접속 직후 연결이 끊어졌습니다.");
                return AttemptResult.Error;
            }

            SpawnLocalAvatar(runner);
            InputLock.ReleaseAll();
            ExhibitionBackend.Instance?.SetPresence(hall + 1);
            Debug.Log($"[Session] {GetHallDisplayName(hall)} / {sessionName} 접속 완료");
            HallChanged?.Invoke(hall);
            return AttemptResult.Ok;
        }

        Debug.LogWarning($"[Session] {sessionName} 접속 실패: {result.ShutdownReason} / {result.ErrorMessage}");
        DestroyRunner(runner);

        switch (result.ShutdownReason)
        {
            case ShutdownReason.GameIsFull: return AttemptResult.Full;
            case ShutdownReason.MaxCcuReached: return AttemptResult.CcuLimit; // 해당 App ID의 CCU 한도 초과 → 다른 관(App ID)은 가능
            default: return AttemptResult.Error;
        }
    }

    private NetworkRunner CreateRunner(int hall)
    {
        var go = new GameObject($"NetworkRunner ({GetHallDisplayName(hall)})");
        DontDestroyOnLoad(go);
        var runner = go.AddComponent<NetworkRunner>();
        runner.ProvideInput = false; // 이동은 기존 FirstPersonMover가 담당하므로 Fusion Input 불필요
        return runner;
    }

    private StartGameArgs BuildArgs(NetworkRunner runner, int hall, string sessionName, int sceneIndex)
    {
        // 세션이 "씬 하나"에 고정되므로 Fusion이 해당 씬을 로드하게 한다.
        // (이미 그 씬이 열려 있으면 Scene Take-Over로 다시 로드하지 않는다 → 관 전환 시 위치 유지)
        var sceneInfo = new NetworkSceneInfo();
        sceneInfo.AddSceneRef(SceneRef.FromIndex(sceneIndex), LoadSceneMode.Single);

        return new StartGameArgs
        {
            GameMode = GameMode.Shared,
            SessionName = sessionName,
            PlayerCount = GetHallMaxPlayers(hall),
            Scene = sceneInfo,
            SceneManager = runner.gameObject.AddComponent<NetworkSceneManagerDefault>(),
            CustomPhotonAppSettings = BuildAppSettings(hall)
        };
    }

    /// <summary>기본 PhotonAppSettings 에셋은 그대로 두고, 복사본의 AppIdFusion만 관별로 교체한다.</summary>
    private FusionAppSettings BuildAppSettings(int hall)
    {
        FusionAppSettings copy = PhotonAppSettings.Global.AppSettings.GetCopy();
        string appId = hall == 1 ? appIdHall2 : appIdHall1;
        if (!string.IsNullOrWhiteSpace(appId)) copy.AppIdFusion = appId.Trim();
        return copy;
    }

    /// <summary>Fusion의 씬 로드가 끝나고 목표 씬이 활성화될 때까지 기다린다(최대 20초).</summary>
    private async Task WaitForSceneAsync(NetworkRunner runner, string sceneName)
    {
        var sceneManager = runner.SceneManager as NetworkSceneManagerDefault;
        float waited = 0f;

        while (waited < 20f)
        {
            bool busy = sceneManager != null && sceneManager.IsBusy;
            if (!busy && SceneManager.GetActiveScene().name == sceneName)
            {
                // 관 전환처럼 같은 씬이 이미 열려 있는 경우, Fusion이 씬을 다시 로드하기 시작하는지 잠시 지켜본다.
                // (그 직전에 아바타를 스폰하면 씬 언로드와 함께 사라져 채팅/하트가 먹통이 된다)
                float settleEnd = Time.realtimeSinceStartup + 0.6f;
                bool stable = true;
                while (Time.realtimeSinceStartup < settleEnd)
                {
                    await Task.Yield();
                    if (runner == null || runner.IsShutdown) return;
                    if (sceneManager != null && sceneManager.IsBusy) { stable = false; break; }
                }
                if (stable) return;
            }

            await Task.Yield();
            waited += Time.unscaledDeltaTime;
        }

        Debug.LogWarning($"[Session] '{sceneName}' 씬 로드 대기 시간이 초과되었습니다.");
    }

    private void SpawnLocalAvatar(NetworkRunner runner)
    {
        if (avatarPrefab == null)
        {
            Debug.LogError("[Session] Avatar Prefab이 지정되지 않았습니다.");
            return;
        }

        NetAvatar.TryGetLocalPose(out Vector3 pos, out float yaw);
        runner.Spawn(avatarPrefab, pos, Quaternion.Euler(0f, yaw, 0f), runner.LocalPlayer);
    }

    // ───────────────────────── 종료/감시 ─────────────────────────

    public void Disconnect()
    {
        if (_runner == null) return;

        SessionEnding?.Invoke();
        InputLock.ReleaseAll();
        ExhibitionBackend.Instance?.SetPresence(0);

        NetworkRunner r = _runner;
        _runner = null;
        _inSession = false;
        _ = ShutdownRunnerAsync(r);
    }

    /// <summary>현재 세션을 정리하고 Runner가 완전히 종료될 때까지 기다린다(관 전환/씬 이동용).</summary>
    private async Task ShutdownCurrentAsync()
    {
        SessionEnding?.Invoke();
        InputLock.ReleaseAll();

        NetworkRunner old = _runner;
        _runner = null;
        _inSession = false;
        await ShutdownRunnerAsync(old);
    }

    private async Task ShutdownRunnerAsync(NetworkRunner runner)
    {
        if (runner == null) return;

        try
        {
            await runner.Shutdown();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Session] Shutdown 중 예외: {e.Message}");
        }

        DestroyRunner(runner);
    }

    private void Update()
    {
        // 접속 중 연결이 끊기면 타이틀로 복귀 (전환/이동 중에는 각 흐름이 직접 처리)
        if (!_inSession || _switching || _traveling) return;

        if (_runner == null || _runner.IsShutdown)
        {
            _inSession = false;
            SessionEnding?.Invoke();
            InputLock.ReleaseAll();
            ExhibitionBackend.Instance?.SetPresence(0);
            DestroyRunner(_runner);
            _runner = null;
            _pendingMessage = "서버와의 연결이 끊어졌습니다. 다시 입장해 주세요.";

            if (SceneManager.GetActiveScene().name != titleScene)
                SceneManager.LoadScene(titleScene);
            return;
        }

        EnsureLocalAvatar();
    }

    private float _avatarMissingSince = -1f;

    /// <summary>세션 중인데 내 아바타가 없으면(씬 재로드 등으로 사라진 경우) 다시 스폰한다.</summary>
    private void EnsureLocalAvatar()
    {
        if (IsBusy || _runner == null || !_runner.IsRunning) { _avatarMissingSince = -1f; return; }
        if (NetAvatar.Local != null) { _avatarMissingSince = -1f; return; }

        var sm = _runner.SceneManager as NetworkSceneManagerDefault;
        if ((sm != null && sm.IsBusy) || !IsWorldScene(SceneManager.GetActiveScene().name)) { _avatarMissingSince = -1f; return; }

        if (_avatarMissingSince < 0f) { _avatarMissingSince = Time.unscaledTime; return; }
        if (Time.unscaledTime - _avatarMissingSince < 1f) return;

        Debug.LogWarning("[Session] 내 아바타가 없어 다시 스폰합니다.");
        _avatarMissingSince = -1f;
        SpawnLocalAvatar(_runner);
    }

    private void DestroyRunner(NetworkRunner runner)
    {
        if (runner != null) Destroy(runner.gameObject);
    }

    // ───────────────────────── 유틸 ─────────────────────────

    private bool IsWorldScene(string sceneName)
    {
        foreach (string s in worldScenes)
            if (s == sceneName) return true;
        return false;
    }

    private static int GetBuildIndex(string sceneName)
    {
        for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
        {
            string path = SceneUtility.GetScenePathByBuildIndex(i);
            if (Path.GetFileNameWithoutExtension(path) == sceneName) return i;
        }
        return -1;
    }

    /// <summary>WebGL에서도 동작하는 대기(Task.Delay는 WebGL 스레드 제약으로 사용하지 않음).</summary>
    private static async Task DelayRealtime(float seconds)
    {
        float end = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < end) await Task.Yield();
    }
}
