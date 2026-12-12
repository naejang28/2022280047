using Fusion;
using TMPro;
using UnityEngine;

/// <summary>
/// 네트워크 아바타(다른 관람객에게 보이는 몸체 + 머리 위 닉네임).
///
/// 이동/카메라는 기존 1인칭 Player(FirstPersonMover)가 그대로 담당한다.
/// StateAuthority(= 본인)는 이 아바타를 로컬 Player의 위치/방향에 맞춰 움직이고,
/// NetworkTransform이 그 값을 다른 클라이언트에 전달한다.
/// 본인 화면에서는 몸체/닉네임을 숨긴다(1인칭 카메라 가림 방지).
/// </summary>
public class NetAvatar : NetworkBehaviour
{
    [Header("Visual")]
    [Tooltip("몸체와 닉네임 Canvas를 모두 포함한 자식 루트. 본인 화면에서는 꺼진다.")]
    [SerializeField] private GameObject visualRoot;
    [SerializeField] private TMP_Text nicknameText;

    [Header("Chat")]
    [Tooltip("닉네임 위쪽 말풍선. 본인 화면에서는 visualRoot와 함께 숨겨진다.")]
    [SerializeField] private ChatBubble chatBubble;
    [SerializeField] private int maxChatLength = 60;

    [Header("Heart Reaction")]
    [Tooltip("닉네임/말풍선 위에 떠오르는 ♥ (HeartReaction)")]
    [SerializeField] private HeartReaction heartReaction;
    [SerializeField] private UnityEngine.InputSystem.Key heartKey = UnityEngine.InputSystem.Key.H;
    [SerializeField] private float heartCooldown = 1f;

    /// <summary>이 클라이언트가 조작하는(StateAuthority) 아바타. 세션 전환 시 Despawned에서 비워진다.</summary>
    public static NetAvatar Local { get; private set; }

    /// <summary>채팅 수신 시 (보낸 사람 닉네임, 메시지). 로그 UI 등을 붙일 때 사용.</summary>
    public static event System.Action<string, string> ChatReceived;

    /// <summary>내가 하트를 보냈을 때(1인칭이라 내 아바타가 안 보이므로 HUD 피드백용).</summary>
    public static event System.Action LocalHeartSent;

    [Networked, OnChangedRender(nameof(OnNicknameChanged))]
    public NetworkString<_32> Nickname { get; set; }

    // ── 내가 그린 캐릭터 동기화(블록마다 NetworkObject 없이 압축 바이트 1묶음) ──
    [Networked, Capacity(BlockCharacterPacker.MaxPacked)]
    public NetworkArray<byte> CustomBlocks => default;

    /// <summary>CustomBlocks에서 실제로 쓰는 길이. 0이면 기본 캐릭터.</summary>
    [Networked] public int CustomLength { get; set; }

    /// <summary>캐릭터를 다시 보낼 때마다 증가. 바뀌면 상대 화면이 캐릭터를 다시 만든다.</summary>
    [Networked, OnChangedRender(nameof(OnCustomChanged))] public int CustomVersion { get; set; }

    private float _origCanvasY;   // 기본 상태 닉네임 캔버스 높이(원격 아바타의 캐릭터 복구용)

    private Transform _localPlayer;

    // 3인칭: 몸이 이동 방향을 향하도록 부드럽게 회전시키는 상태값
    private float _faceYaw;
    private Vector3 _lastFacePos;
    private bool _facingInit;
    private const float FaceTurnSpeed = 720f;   // 도/초
    private const float FaceMinSpeed = 0.3f;    // m/초 이상 움직일 때만 방향 갱신


    public override void Spawned()
    {
        var cv = transform.Find("VisualRoot/NicknameCanvas");
        _origCanvasY = cv != null ? cv.localPosition.y : 0f;

        if (HasStateAuthority)
        {
            Nickname = PlayerProfile.Nickname;
            gameObject.name = "NetAvatar (Local)";
            Local = this;
            SyncLocalVisibility();
        }
        else
        {
            gameObject.name = "NetAvatar (Remote)";
        }

        // 늦게 입장한 클라이언트도 현재 닉네임이 바로 보이도록 최초 1회 수동 갱신
        UpdateNicknameLabel();

        // 늦게 입장한 클라이언트: 이미 설정된 상대 캐릭터가 있으면 바로 적용
        if (!HasStateAuthority && CustomLength > 0) ApplyRemoteCustom();
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        if (Local == this) Local = null;
        if (chatBubble != null) chatBubble.HideImmediate();
        if (heartReaction != null) heartReaction.HideImmediate();
    }

    // ───────────────────────── 채팅 ─────────────────────────

    /// <summary>내 아바타 머리 위 말풍선으로 메시지를 보낸다(같은 세션 전원에게 RPC).</summary>
    public bool SendChat(string message)
    {
        if (!HasStateAuthority || Object == null || !Object.IsValid) return false;

        message = SanitizeChat(message, maxChatLength);
        if (string.IsNullOrEmpty(message)) return false;

        RPC_Chat(message);
        return true;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Chat(string message)
    {
        message = SanitizeChat(message, maxChatLength);
        if (string.IsNullOrEmpty(message)) return;

        if (chatBubble != null) chatBubble.Show(message);
        ChatReceived?.Invoke(Nickname.ToString(), message);
    }

    public static string SanitizeChat(string message, int maxLength)
    {
        if (string.IsNullOrEmpty(message)) return "";
        message = message.Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (maxLength > 0 && message.Length > maxLength) message = message.Substring(0, maxLength);
        return message;
    }

    // ───────────────────────── 하트(♥) 리액션 ─────────────────────────

    private float _nextHeartTime;

    private void Update()
    {
        SyncLocalVisibility();

        if (!HasStateAuthority || Object == null || !Object.IsValid) return;
        if (InputLock.IsLocked || GameMenu.IsOpen) return;

        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null && kb[heartKey].wasPressedThisFrame) SendHeart();
    }

    /// <summary>내 아바타 머리 위에 하트를 띄운다(같은 세션 전원에게 RPC). 버튼 UI에서도 호출할 수 있다.</summary>
    public bool SendHeart()
    {
        if (!HasStateAuthority || Object == null || !Object.IsValid) return false;
        if (Time.unscaledTime < _nextHeartTime) return false;

        _nextHeartTime = Time.unscaledTime + heartCooldown;
        RPC_Heart();
        LocalHeartSent?.Invoke();
        return true;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Heart()
    {
        if (heartReaction != null) heartReaction.Play();
    }

public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority) return;

        // 3인칭에서는 LateUpdate가 프레임 단위로 위치/방향을 갱신한다(틱 단위 갱신은 로컬 몸체가 끊겨 보임).
        if (ThirdPersonCamera.IsActive) return;

        _facingInit = false;
        if (TryGetLocalPose(out Vector3 pos, out float yaw))
            transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
    }

private void LateUpdate()
    {
        if (!HasStateAuthority || Object == null || !Object.IsValid || !ThirdPersonCamera.IsActive) return;
        if (!TryGetLocalPose(out Vector3 pos, out float yaw)) return;

        float dt = Time.deltaTime;
        if (!_facingInit)
        {
            _faceYaw = yaw;
            _lastFacePos = pos;
            _facingInit = true;
        }
        else if (dt > 0f)
        {
            Vector3 d = pos - _lastFacePos;
            d.y = 0f;
            if (d.magnitude / dt > FaceMinSpeed)
                _faceYaw = Mathf.MoveTowardsAngle(_faceYaw, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, FaceTurnSpeed * dt);
            _lastFacePos = pos;
        }

        transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, _faceYaw, 0f));
    }

    /// <summary>내 아바타 몸체는 3인칭일 때만 보인다(1인칭에서는 카메라를 가리므로 숨김).</summary>
    private void SyncLocalVisibility()
    {
        if (!HasStateAuthority || visualRoot == null) return;
        // 내 닉네임은 숨긴다(말풍선/하트는 유지). 다른 플레이어의 닉네임은 그대로 보인다.
        if (nicknameText != null && nicknameText.enabled) nicknameText.enabled = false;
        bool show = ThirdPersonCamera.IsActive;
        if (visualRoot.activeSelf != show) visualRoot.SetActive(show);
    }


    // ───────────────────────── 내가 그린 캐릭터 동기화 ─────────────────────────

    /// <summary>내 캐릭터를 전송한다. null/빈 배열이면 기본 캐릭터로 되돌림. 본인(StateAuthority)만 가능.</summary>
    public void PublishCustomCharacter(byte[] packed)
    {
        if (!HasStateAuthority || Object == null || !Object.IsValid) return;

        if (packed == null || packed.Length == 0 || packed.Length > BlockCharacterPacker.MaxPacked)
        {
            if (CustomLength != 0) { CustomLength = 0; CustomVersion++; }
            return;
        }
        CustomBlocks.CopyFrom(packed, 0, packed.Length);
        CustomLength = packed.Length;
        CustomVersion++;
    }

    // [Networked] CustomVersion이 바뀌면 호출. 내 화면은 BlockCharacterApplier가 직접 처리하므로 상대 화면만 갱신.
    private void OnCustomChanged()
    {
        if (!HasStateAuthority) ApplyRemoteCustom();
    }

    private void ApplyRemoteCustom()
    {
        BlockCharacterData data = null;
        int len = CustomLength;
        if (len > 0 && len <= BlockCharacterPacker.MaxPacked)
        {
            byte[] all = CustomBlocks.ToArray();
            if (all.Length >= len)
            {
                var buf = new byte[len];
                System.Array.Copy(all, buf, len);
                data = BlockCharacterPacker.Unpack(buf, len);   // 검증 실패 시 null -> 기본 캐릭터
            }
        }
        BlockCharacterApplier.ApplyTo(this, data, _origCanvasY);
    }

    // [Networked] Nickname이 바뀌면 모든 클라이언트에서 호출됨
    private void OnNicknameChanged()
    {
        UpdateNicknameLabel();
    }

    private void UpdateNicknameLabel()
    {
        if (nicknameText != null) nicknameText.text = PlayerProfile.Sanitize(Nickname.ToString()) ?? "관람객";
    }

    /// <summary>현재 씬의 로컬 Player(Tag: Player)의 발 위치와 바라보는 방향(yaw)을 구한다.</summary>
    public static bool TryGetLocalPose(out Vector3 position, out float yaw)
    {
        position = Vector3.zero;
        yaw = 0f;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null) return false;

        // 발 위치: CharacterController 바운드의 바닥 기준
        var cc = player.GetComponent<CharacterController>();
        if (cc != null)
        {
            Bounds b = cc.bounds;
            position = new Vector3(b.center.x, b.min.y, b.center.z);
        }
        else
        {
            position = player.transform.position;
        }

        // 방향: 시점 카메라가 있으면 그 yaw, 없으면 Player 자체의 yaw
        var mover = player.GetComponent<FirstPersonMover>();
        yaw = (mover != null && mover.cam != null) ? mover.cam.eulerAngles.y : player.transform.eulerAngles.y;
        return true;
    }
}
