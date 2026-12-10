using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 1관/2관(서로 다른 Photon App ID) 사이에서 공유해야 하는 데이터를 Firebase Realtime Database(REST)로 합산한다.
/// 공식 Firebase SDK 대신 UnityWebRequest만 사용하므로 WebGL 빌드에서 그대로 동작한다.
///
/// ── 데이터 구조 (DB_URL = firebaseDatabaseUrl) ──
///   /likes/{artworkId}                 : 정수 누적 좋아요 (서버 increment로 원자적 +1)
///   /presence/hall1/{clientId}         : 마지막 하트비트 서버 시각(ms)
///   /presence/hall2/{clientId}         : 마지막 하트비트 서버 시각(ms)
///
/// ── 사용하는 REST 호출 ──
///   GET    DB_URL/likes.json                         → 전체 좋아요 폴링 {"a":3,"b":5}
///   PUT    DB_URL/likes/{id}.json  {".sv":{"increment":1}} → 좋아요 +1 (응답: 증가된 값)
///   GET    DB_URL/presence/hall1.json, hall2.json    → 관별 접속자 폴링
///   PUT    DB_URL/presence/hallN/{clientId}.json {".sv":"timestamp"} → 하트비트(응답: 서버 시각)
///   DELETE DB_URL/presence/hallN/{clientId}.json     → 퇴장/관 이동
///
/// firebaseDatabaseUrl이 비어 있거나 요청이 실패하면 로컬 폴백(Mock)으로 안전하게 동작한다.
///   - 좋아요: 이 기기(PlayerPrefs)에만 누적, 접속자: 현재 Photon 세션 인원만 표시
/// </summary>
public class ExhibitionBackend : MonoBehaviour
{
    public static ExhibitionBackend Instance { get; private set; }

    [Header("Firebase Realtime Database")]
    [Tooltip("예: https://popupbookexhibition-default-rtdb.firebaseio.com  (비워 두면 로컬 폴백)")]
    [SerializeField] private string firebaseDatabaseUrl = "https://popupbookexhibition-default-rtdb.firebaseio.com";
    [SerializeField] private float requestTimeoutSeconds = 5f;

    [Header("Polling")]
    [Tooltip("좋아요/접속자 동기화 폴링 주기(초)")]
    [SerializeField] private float pollInterval = 2f;
    [Tooltip("접속 하트비트 주기(초)")]
    [SerializeField] private float heartbeatInterval = 10f;
    [Tooltip("이 시간(초) 이상 하트비트가 없는 접속자는 집계에서 제외")]
    [SerializeField] private float presenceStaleSeconds = 30f;
    [Tooltip("이 시간(초) 이상 오래된 유령 접속 기록은 삭제를 시도")]
    [SerializeField] private float presenceCleanupSeconds = 180f;

    /// <summary>좋아요 수가 바뀌면 (artworkId, count).</summary>
    public event Action<string, int> LikeCountChanged;
    /// <summary>관별 접속자 수가 갱신되면.</summary>
    public event Action PresenceChanged;

    public bool IsMock => string.IsNullOrWhiteSpace(_dbUrl) || _serverDown;
    public string ClientId { get; private set; }

    /// <summary>Firebase에서 받은 최신 관별 접속자 수가 있는지(없으면 현재 세션 인원만 표시).</summary>
    public bool HasLivePresence => !IsMock && _presenceOkTime > 0f && Time.unscaledTime - _presenceOkTime < presenceStaleSeconds;

    private readonly Dictionary<string, int> _likeCounts = new Dictionary<string, int>();
    private readonly Dictionary<string, int> _registered = new Dictionary<string, int>();     // artworkId → 등록한 팻말 수
    private readonly Dictionary<string, string> _safeToRaw = new Dictionary<string, string>(); // Firebase 키 → artworkId
    private readonly Dictionary<string, int> _pendingLikes = new Dictionary<string, int>();    // 전송 중인 +1 개수
    private readonly int[] _hallCounts = new int[2];
    private readonly bool[] _hallOk = new bool[2];

    private string _dbUrl;
    private int _presenceHall;          // 0 = 없음, 1 = 1관, 2 = 2관
    private bool _serverDown;
    private float _serverRetryAt;
    private float _presenceOkTime;
    private long _serverOffsetMs;       // 서버 시각 - 로컬 시각
    private Coroutine _syncLoop, _heartbeatLoop;

    /// <summary>씬에 없으면 기본값으로 자동 생성한다.</summary>
    public static ExhibitionBackend GetOrCreate()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("[ExhibitionBackend]");
        return go.AddComponent<ExhibitionBackend>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        if (transform.parent == null) DontDestroyOnLoad(gameObject);

        ClientId = PlayerPrefs.GetString("exhibition_client_id", "");
        if (string.IsNullOrEmpty(ClientId))
        {
            ClientId = Guid.NewGuid().ToString("N");
            PlayerPrefs.SetString("exhibition_client_id", ClientId);
        }

        _dbUrl = NormalizeUrl(firebaseDatabaseUrl);
        if (string.IsNullOrEmpty(_dbUrl))
            Debug.LogWarning("[Backend] firebaseDatabaseUrl이 비어 있어 로컬 폴백(합산 없음)으로 동작합니다.");
    }

    private void OnEnable()
    {
        _syncLoop = StartCoroutine(SyncLoop());
        _heartbeatLoop = StartCoroutine(HeartbeatLoop());
    }

    private void OnDisable()
    {
        if (_syncLoop != null) StopCoroutine(_syncLoop);
        if (_heartbeatLoop != null) StopCoroutine(_heartbeatLoop);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        // 서버 장애로 로컬 폴백 중이면 30초 뒤 다시 서버 모드로 시도
        if (_serverDown && Time.unscaledTime >= _serverRetryAt) _serverDown = false;
    }

    private static string NormalizeUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        url = url.Trim().TrimEnd('/');
        if (url.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) url = url.Substring(0, url.Length - 5).TrimEnd('/');
        return url;
    }

    // Firebase 키에 쓸 수 없는 문자(. $ # [ ] /)는 '_'로 바꾼다.
    private static string SafeKey(string id)
    {
        var sb = new StringBuilder(id.Length);
        foreach (char c in id)
            sb.Append(c == '.' || c == '$' || c == '#' || c == '[' || c == ']' || c == '/' ? '_' : c);
        return sb.ToString();
    }

    // ───────────────────────── 좋아요 ─────────────────────────

    public void Register(string artworkId)
    {
        if (string.IsNullOrEmpty(artworkId)) return;
        _registered.TryGetValue(artworkId, out int n);
        _registered[artworkId] = n + 1;
        _safeToRaw[SafeKey(artworkId)] = artworkId;

        if (!_likeCounts.ContainsKey(artworkId))
        {
            _likeCounts[artworkId] = IsMock ? MockLoad(artworkId) : 0;
            if (!IsMock) StartCoroutine(FetchLikes());
        }
    }

    public void Unregister(string artworkId)
    {
        if (string.IsNullOrEmpty(artworkId) || !_registered.TryGetValue(artworkId, out int n)) return;
        if (n <= 1) _registered.Remove(artworkId);
        else _registered[artworkId] = n - 1;
    }

    public int GetLikes(string artworkId)
    {
        return _likeCounts.TryGetValue(artworkId, out int c) ? c : 0;
    }

    /// <summary>좋아요 +1. 화면에는 즉시 반영(낙관적 갱신)하고, Firebase가 돌려준 값으로 다시 맞춘다.</summary>
    public void AddLike(string artworkId)
    {
        if (string.IsNullOrEmpty(artworkId)) return;
        _safeToRaw[SafeKey(artworkId)] = artworkId;
        SetCount(artworkId, GetLikes(artworkId) + 1);

        if (IsMock)
        {
            MockSave(artworkId, GetLikes(artworkId));
            return;
        }

        StartCoroutine(PutLike(artworkId, 1));
    }

    /// <summary>좋아요 취소(-1). 0 아래로는 내려가지 않는다.</summary>
    public void RemoveLike(string artworkId)
    {
        if (string.IsNullOrEmpty(artworkId)) return;
        int current = GetLikes(artworkId);
        if (current <= 0) return;

        _safeToRaw[SafeKey(artworkId)] = artworkId;
        SetCount(artworkId, current - 1);

        if (IsMock)
        {
            MockSave(artworkId, GetLikes(artworkId));
            return;
        }

        StartCoroutine(PutLike(artworkId, -1));
    }

    private IEnumerator SyncLoop()
    {
        var wait = new WaitForSecondsRealtime(Mathf.Max(0.5f, pollInterval));
        while (true)
        {
            if (!IsMock)
            {
                if (_registered.Count > 0) yield return FetchLikes();
                if (_presenceHall != 0 && !IsMock) yield return FetchPresence();
            }
            yield return wait;
        }
    }

    private IEnumerator FetchLikes()
    {
        if (IsMock) yield break;

        using (UnityWebRequest req = UnityWebRequest.Get($"{_dbUrl}/likes.json"))
        {
            req.timeout = Mathf.CeilToInt(requestTimeoutSeconds);
            yield return req.SendWebRequest();
            if (!HandleResult(req, "GET likes")) yield break;

            var map = ParseNumberMap(req.downloadHandler.text);
            foreach (var kv in map)
            {
                if (!_safeToRaw.TryGetValue(kv.Key, out string raw)) continue;
                if (_pendingLikes.TryGetValue(raw, out int pending) && pending > 0) continue; // 내 +1이 반영 중이면 덮어쓰지 않음
                SetCount(raw, Mathf.Max(0, (int)kv.Value));
            }
        }
    }

    private IEnumerator PutLike(string artworkId, int delta)
    {
        _pendingLikes.TryGetValue(artworkId, out int p);
        _pendingLikes[artworkId] = p + 1;

        string url = $"{_dbUrl}/likes/{UnityWebRequest.EscapeURL(SafeKey(artworkId))}.json";
        using (UnityWebRequest req = SendJson(url, "PUT", "{\".sv\":{\"increment\":" + delta + "}}"))
        {
            yield return req.SendWebRequest();

            _pendingLikes[artworkId] = Mathf.Max(0, _pendingLikes[artworkId] - 1);

            if (!HandleResult(req, "PUT like"))
            {
                MockSave(artworkId, GetLikes(artworkId)); // 서버 실패: 로컬 값이라도 유지
                yield break;
            }

            if (_pendingLikes[artworkId] == 0 &&
                int.TryParse(req.downloadHandler.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                SetCount(artworkId, Mathf.Max(0, value));
        }
    }

    private void SetCount(string artworkId, int count)
    {
        if (_likeCounts.TryGetValue(artworkId, out int old) && old == count) return;
        _likeCounts[artworkId] = count;
        LikeCountChanged?.Invoke(artworkId, count);
    }

    private static int MockLoad(string id) => PlayerPrefs.GetInt("like_mock_" + id, 0);
    private static void MockSave(string id, int count) => PlayerPrefs.SetInt("like_mock_" + id, count);

    // ───────────────────────── 접속 현황 ─────────────────────────

    /// <summary>현재 내가 있는 관(0=없음, 1, 2). 바뀌면 이전 관 기록을 지우고 새 관에 즉시 하트비트를 보낸다.</summary>
    public void SetPresence(int hallNumber)
    {
        if (_presenceHall == hallNumber) return;

        int old = _presenceHall;
        _presenceHall = hallNumber;
        if (IsMock) return;

        if (old != 0) StartCoroutine(DeletePresence(old, ClientId));
        if (hallNumber != 0) StartCoroutine(SendHeartbeat());
    }

    /// <param name="hallNumber">1 또는 2</param>
    public int GetHallCount(int hallNumber)
    {
        return (hallNumber == 1 || hallNumber == 2) ? _hallCounts[hallNumber - 1] : 0;
    }

    public int TotalCount => _hallCounts[0] + _hallCounts[1];

    private IEnumerator HeartbeatLoop()
    {
        var wait = new WaitForSecondsRealtime(Mathf.Max(2f, heartbeatInterval));
        while (true)
        {
            yield return wait;
            if (!IsMock && _presenceHall != 0) yield return SendHeartbeat();
        }
    }

    private IEnumerator SendHeartbeat()
    {
        int hall = _presenceHall;
        if (IsMock || hall == 0) yield break;

        string url = $"{_dbUrl}/presence/hall{hall}/{ClientId}.json";
        long before = NowMs();
        using (UnityWebRequest req = SendJson(url, "PUT", "{\".sv\":\"timestamp\"}"))
        {
            yield return req.SendWebRequest();
            if (!HandleResult(req, "PUT presence")) yield break;

            // 응답 = 서버가 기록한 시각(ms). 로컬 시계와의 차이를 기억해 두었다가 오래된 접속자 판정에 쓴다.
            if (long.TryParse(req.downloadHandler.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long serverMs))
                _serverOffsetMs = serverMs - (before + NowMs()) / 2;
        }
    }

    private IEnumerator FetchPresence()
    {
        if (IsMock || _presenceHall == 0) yield break;

        for (int hall = 1; hall <= 2; hall++)
        {
            if (IsMock) yield break;

            using (UnityWebRequest req = UnityWebRequest.Get($"{_dbUrl}/presence/hall{hall}.json"))
            {
                req.timeout = Mathf.CeilToInt(requestTimeoutSeconds);
                yield return req.SendWebRequest();
                if (!HandleResult(req, $"GET presence/hall{hall}")) yield break;

                var map = ParseNumberMap(req.downloadHandler.text);
                long serverNow = NowMs() + _serverOffsetMs;
                long staleMs = (long)(presenceStaleSeconds * 1000f);
                long cleanupMs = (long)(presenceCleanupSeconds * 1000f);

                int count = 0, cleaned = 0;
                foreach (var kv in map)
                {
                    long age = serverNow - (long)kv.Value;
                    if (age <= staleMs) count++;
                    else if (age > cleanupMs && cleaned < 2 && kv.Key != ClientId)
                    {
                        cleaned++;
                        StartCoroutine(DeletePresence(hall, kv.Key)); // 비정상 종료로 남은 유령 기록 정리
                    }
                }

                _hallCounts[hall - 1] = count;
                _hallOk[hall - 1] = true;
            }
        }

        if (_hallOk[0] && _hallOk[1])
        {
            _presenceOkTime = Time.unscaledTime;
            PresenceChanged?.Invoke();
        }
    }

    private IEnumerator DeletePresence(int hall, string clientId)
    {
        if (IsMock || hall < 1 || hall > 2) yield break;
        using (UnityWebRequest req = UnityWebRequest.Delete($"{_dbUrl}/presence/hall{hall}/{clientId}.json"))
        {
            req.timeout = Mathf.CeilToInt(requestTimeoutSeconds);
            yield return req.SendWebRequest();
            // 실패해도 하트비트 만료로 자연스럽게 집계에서 빠지므로 무시
        }
    }

    private void OnApplicationQuit()
    {
        // 최선 노력(best-effort) 퇴장 알림. 실패해도 하트비트 만료로 정리된다.
        if (IsMock || _presenceHall == 0) return;
        int hall = _presenceHall;
        _presenceHall = 0;
        UnityWebRequest.Delete($"{_dbUrl}/presence/hall{hall}/{ClientId}.json").SendWebRequest();
    }

    // ───────────────────────── HTTP 공통 ─────────────────────────

    private UnityWebRequest SendJson(string url, string verb, string json)
    {
        var req = new UnityWebRequest(url, verb)
        {
            uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
            downloadHandler = new DownloadHandlerBuffer(),
            timeout = Mathf.CeilToInt(requestTimeoutSeconds)
        };
        req.SetRequestHeader("Content-Type", "application/json");
        return req;
    }

    /// <summary>요청 결과를 확인하고, 실패하면 일정 시간 로컬 폴백으로 전환했다가 재시도한다.</summary>
    private bool HandleResult(UnityWebRequest req, string label)
    {
        if (req.result == UnityWebRequest.Result.Success)
        {
            _serverDown = false;
            return true;
        }

        string hint = req.responseCode == 401 || req.responseCode == 403
            ? " (Firebase Database Rules에서 해당 경로의 read/write 허용 여부를 확인하세요)"
            : "";
        Debug.LogWarning($"[Backend] {label} 실패: {req.responseCode} {req.error}{hint}");

        if (!_serverDown)
        {
            _serverDown = true;
            _serverRetryAt = Time.unscaledTime + 30f;
        }
        return false;
    }

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>{"a":3,"b":5.0} 형태의 평평한 JSON 객체를 (키 → 숫자)로 파싱한다. null/빈 응답/숫자가 아닌 값은 무시.</summary>
    private static Dictionary<string, double> ParseNumberMap(string json)
    {
        var result = new Dictionary<string, double>();
        if (string.IsNullOrWhiteSpace(json)) return result;

        int i = json.IndexOf('{');
        if (i < 0) return result;
        i++;

        while (i < json.Length)
        {
            // 키
            int q1 = json.IndexOf('"', i);
            if (q1 < 0) break;
            var key = new StringBuilder();
            int j = q1 + 1;
            while (j < json.Length && json[j] != '"')
            {
                if (json[j] == '\\' && j + 1 < json.Length)
                {
                    j++;
                    char e = json[j];
                    if (e == 'u' && j + 4 < json.Length &&
                        int.TryParse(json.Substring(j + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp))
                    {
                        key.Append((char)cp);
                        j += 4;
                    }
                    else key.Append(e);
                }
                else key.Append(json[j]);
                j++;
            }
            if (j >= json.Length) break;

            int colon = json.IndexOf(':', j);
            if (colon < 0) break;

            // 값
            int k = colon + 1;
            while (k < json.Length && char.IsWhiteSpace(json[k])) k++;
            int start = k;

            if (k < json.Length && (json[k] == '{' || json[k] == '[' || json[k] == '"'))
            {
                // 중첩 객체/배열/문자열 값은 건너뜀
                int depth = 0;
                bool inStr = false;
                bool startsWithQuote = json[k] == '"';
                for (; k < json.Length; k++)
                {
                    char c = json[k];
                    if (inStr)
                    {
                        if (c == '\\') k++;
                        else if (c == '"')
                        {
                            inStr = false;
                            if (startsWithQuote && depth == 0) { k++; break; }
                        }
                        continue;
                    }
                    if (c == '"') { inStr = true; continue; }
                    if (c == '{' || c == '[') depth++;
                    else if (c == '}' || c == ']') { depth--; if (depth <= 0) { k++; break; } }
                }
            }
            else
            {
                while (k < json.Length && json[k] != ',' && json[k] != '}') k++;
                string token = json.Substring(start, k - start).Trim();
                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    result[key.ToString()] = v;
            }

            // 다음 항목
            while (k < json.Length && json[k] != ',' && json[k] != '}') k++;
            if (k >= json.Length || json[k] == '}') break;
            i = k + 1;
        }

        return result;
    }
}
