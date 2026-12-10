using System;
using System.IO;
using System.Threading.Tasks;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>입력한 닉네임을 씬 간에 전달하기 위한 저장소.</summary>
public static class PlayerProfile
{
    public static string Nickname = "";
}

public enum JoinResult
{
    Success,
    AllSessionsFull,
    NetworkError
}

/// <summary>
/// Fusion 2 Shared 모드 세션 매니저 (씬이 바뀌어도 유지되는 싱글톤).
///
/// 세션 구조: "{홀 이름}_{씬 이름}" 단위로 분리 (예: ExhibitionHall_1_Outside).
///  - 같은 홀 안에서도 씬(야외/실내)마다 세션이 따로이므로, 같은 씬에 있는 사람끼리만 서로 보인다.
///  - 홀 1이 만석이거나 실패하면 홀 2로 시도한다.
///  - 문/책 등으로 씬을 이동하면(SceneFader 훅) 기존 세션을 종료하고, 같은 홀의 다음 씬 세션에 다시 접속한다.
/// </summary>
public class NetworkSessionManager : MonoBehaviour
{
    public static NetworkSessionManager Instance { get; private set; }

    [Header("Session")]
    [SerializeField] private string[] hallNames = { "ExhibitionHall_1", "ExhibitionHall_2" };
    [SerializeField] private int maxPlayersPerSession = 20;

    [Header("Scenes (Build Settings에 등록된 씬 이름)")]
    [SerializeField] private string titleScene = "Title";
    [SerializeField] private string firstWorldScene = "Outside";
    [SerializeField] private string[] worldScenes = { "Outside", "SampleScene" };

    [Header("Avatar")]
    [SerializeField] private NetworkObject avatarPrefab;

    public bool IsJoining { get; private set; }
    public bool InSession => _inSession;

    private NetworkRunner _runner;
    private bool _inSession;
    private bool _traveling;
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
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        SceneFader.LoadOverride = null;
    }

    /// <summary>타이틀 화면에 보여줄 안내 문구(연결 끊김 등)를 한 번만 꺼내 준다.</summary>
    public string ConsumeMessage()
    {
        string m = _pendingMessage;
        _pendingMessage = null;
        return m;
    }

    // ───────────────────────── 최초 입장 (타이틀 → 첫 월드 씬) ─────────────────────────

    public async Task<JoinResult> JoinAsync(Action<string> onStatus)
    {
        if (IsJoining || _inSession || _traveling) return JoinResult.NetworkError;
        return await ConnectAsync(firstWorldScene, 0, onStatus);
    }

    // ───────────────────────── 씬 이동 (SceneFader 훅) ─────────────────────────

    /// <summary>SceneFader가 씬을 로드하기 직전에 호출. true를 반환하면 SceneFader는 직접 LoadScene을 하지 않는다.</summary>
    private bool HandleSceneChange(string sceneName)
    {
        if (_traveling) return true;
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
            NetworkRunner old = _runner;
            _runner = null;
            _inSession = false;
            await ShutdownRunnerAsync(old);

            JoinResult result = await ConnectAsync(sceneName, hall, null);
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

    /// <param name="preferredHall">먼저 시도할 홀 인덱스. 실패하면 다음 홀로 넘어간다.</param>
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
            bool ccuReached = false;

            for (int i = 0; i < hallNames.Length; i++)
            {
                int hall = (preferredHall + i) % hallNames.Length;
                string sessionName = $"{hallNames[hall]}_{sceneName}";
                onStatus?.Invoke($"{hallNames[hall]} 접속 중...");

                // 실패한 Runner는 재사용할 수 없으므로 시도마다 새로 만든다.
                NetworkRunner runner = CreateRunner();
                StartGameResult result;

                try
                {
                    result = await runner.StartGame(BuildArgs(runner, sessionName, sceneIndex));
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    DestroyRunner(runner);
                    continue;
                }

                if (result.Ok)
                {
                    _runner = runner;
                    _hall = hall;
                    _inSession = true;

                    await WaitForSceneAsync(runner, sceneName);
                    SpawnLocalAvatar(runner);
                    return JoinResult.Success;
                }

                Debug.LogWarning($"[Session] {sessionName} 접속 실패: {result.ShutdownReason} / {result.ErrorMessage}");
                DestroyRunner(runner);

                if (result.ShutdownReason == ShutdownReason.GameIsFull)
                {
                    fullCount++;
                }
                else if (result.ShutdownReason == ShutdownReason.MaxCcuReached)
                {
                    // 앱 전체 동시접속(CCU) 한도 초과: 다른 홀을 시도해도 의미가 없다.
                    ccuReached = true;
                    break;
                }
            }

            return (ccuReached || fullCount == hallNames.Length) ? JoinResult.AllSessionsFull : JoinResult.NetworkError;
        }
        finally
        {
            IsJoining = false;
        }
    }

    private NetworkRunner CreateRunner()
    {
        var go = new GameObject("NetworkRunner");
        DontDestroyOnLoad(go);
        var runner = go.AddComponent<NetworkRunner>();
        runner.ProvideInput = false; // 이동은 기존 FirstPersonMover가 담당하므로 Fusion Input 불필요
        return runner;
    }

    private StartGameArgs BuildArgs(NetworkRunner runner, string sessionName, int sceneIndex)
    {
        // 세션이 "씬 하나"에 고정되므로 Fusion이 해당 씬을 로드하게 한다.
        var sceneInfo = new NetworkSceneInfo();
        sceneInfo.AddSceneRef(SceneRef.FromIndex(sceneIndex), LoadSceneMode.Single);

        return new StartGameArgs
        {
            GameMode = GameMode.Shared,
            SessionName = sessionName,
            PlayerCount = maxPlayersPerSession,
            Scene = sceneInfo,
            SceneManager = runner.gameObject.AddComponent<NetworkSceneManagerDefault>()
        };
    }

    /// <summary>Fusion의 씬 로드가 끝나고 목표 씬이 활성화될 때까지 기다린다(최대 20초).</summary>
    private async Task WaitForSceneAsync(NetworkRunner runner, string sceneName)
    {
        var sceneManager = runner.SceneManager as NetworkSceneManagerDefault;
        float waited = 0f;

        while (waited < 20f)
        {
            bool busy = sceneManager != null && sceneManager.IsBusy;
            if (!busy && SceneManager.GetActiveScene().name == sceneName) return;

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

        NetworkRunner r = _runner;
        _runner = null;
        _inSession = false;
        _ = ShutdownRunnerAsync(r);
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
        // 접속 중 연결이 끊기면 타이틀로 복귀
        if (!_inSession) return;

        if (_runner == null || _runner.IsShutdown)
        {
            _inSession = false;
            DestroyRunner(_runner);
            _runner = null;
            _pendingMessage = "서버와의 연결이 끊어졌습니다. 다시 입장해 주세요.";

            if (SceneManager.GetActiveScene().name != titleScene)
                SceneManager.LoadScene(titleScene);
        }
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
}
