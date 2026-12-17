using System;
using Fusion;
using TMPro;
using UnityEngine;

// 모두가 같이 치는 풍선 공 (Fusion 2 Shared 모드).
//
// 흐름: Idle(숨김) -> 링에 들어가면 Countdown(3초) -> Playing -> 공이 바닥에 닿으면 Over(결과 3초) -> Idle
// - 링 밖에 나갔다가 다시 들어가야 새 게임이 시작된다.
// - 물리는 State Authority(씬 오브젝트는 마스터 클라이언트)만 계산한다. 나머지는 위치/속도를 받아 따라간다.
// - 플레이어는 네트워크 오브젝트가 아닌 로컬 CharacterController 이므로, 접촉/링 진입은 각 클라이언트가 직접 감지해서
//   권한자에게 RPC로 보낸다.
// - 최고 기록(Best)은 세션이 살아있는 동안 유지된다.
[RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
public class BalloonBall : NetworkBehaviour
{
    private const int Idle = 0, Countdown = 1, Playing = 2, Over = 3;
    private static readonly string[] VehicleNames = { "Hatchback", "Pickup", "Van", "Taxi" };

    [Header("Start")]
    [Tooltip("이 위치(XZ)의 링 안에 들어가면 게임이 시작된다. 비우면 바로 시작.")]
    [SerializeField] private Transform startZone;
    [SerializeField] private float zoneRadius = 5f;
    [SerializeField] private float countdownSeconds = 3f;
    [Tooltip("공이 떨어진 뒤 결과 글씨를 보여주는 시간")]
    [SerializeField] private float overSeconds = 5f;

    [Header("Feel")]
    [Tooltip("1이면 일반 중력. 작을수록 풍선처럼 천천히 떨어진다.")]
    [SerializeField] private float gravityScale = 0.7f;
    [SerializeField] private float hitSpeed = 7f;
    [SerializeField] private float upSpeed = 13f;
    [SerializeField] private float maxSpeed = 22f;
    [Tooltip("공 표면에서 이 거리 안으로 들어오면 친 것으로 본다.")]
    [SerializeField] private float hitReach = 0.5f;
    [SerializeField] private float hitCooldown = 0.3f;

    [Header("Out of bounds")]
    [SerializeField] private float respawnBelowY = -20f;
    [SerializeField] private float respawnDistance = 300f;

    [Header("Text (카운트다운 / 점수 / 결과 공용)")]
    [SerializeField] private TMP_Text scoreText;

    [Networked] public int Phase { get; set; }
    [Networked] public TickTimer PhaseTimer { get; set; }
    [Networked] public Vector3 NetPos { get; set; }
    [Networked] public Quaternion NetRot { get; set; }
    [Networked] public Vector3 NetVel { get; set; }
    [Networked] public int Rally { get; set; }
    [Networked] public int Best { get; set; }

    private Rigidbody _rb;
    private SphereCollider _col;
    private MeshRenderer _mr;
    private CharacterController _player;
    private Vector3 _spawnPos;
    private float _radius;
    private float _nextHitTime;
    private bool _wasInside;
    private int _ballShown = -1;
    private int _textShown = -1;
    private int _textKey = int.MinValue;
    private int _lastPhase = Idle;
    private ParticleSystem _burst;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _col = GetComponent<SphereCollider>();
        _mr = GetComponent<MeshRenderer>();
        _spawnPos = transform.position;
        _radius = _col.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z);

        // 네트워크 스폰 전에는 제자리에 고정.
        _rb.useGravity = false;
        _rb.isKinematic = true;
        _rb.mass = 0.5f;
        _rb.linearDamping = 0.2f;
        _rb.angularDamping = 0.5f;
        _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        _rb.interpolation = RigidbodyInterpolation.Interpolate;

        _col.sharedMaterial = new PhysicsMaterial("Balloon")
        {
            bounciness = 0.95f,
            dynamicFriction = 0.3f,
            staticFriction = 0.3f,
            bounceCombine = PhysicsMaterialCombine.Maximum,
        };

        // 시작 전에는 공도 글씨도 보이지 않는다.
        SetBallShown(false);
        SetTextShown(false);
        CreateBurst();
    }

    // 공이 터질 때 쓰는 파티클. 공의 메시/머티리얼을 그대로 써서 같은 색이 된다.
    // 공의 자식으로 두면 아웃라인이 파티클에도 붙을 수 있어 따로 만든다.
    private void CreateBurst()
    {
        _burst = new GameObject("BalloonBurst").AddComponent<ParticleSystem>();
        _burst.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = _burst.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 12f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.3f, 0.8f);
        main.gravityModifier = 1f;

        var emission = _burst.emission;
        emission.enabled = false;

        var shape = _burst.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = _radius * 0.5f;

        var size = _burst.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

        var psr = _burst.GetComponent<ParticleSystemRenderer>();
        psr.renderMode = ParticleSystemRenderMode.Mesh;
        psr.mesh = GetComponent<MeshFilter>().sharedMesh;
        psr.sharedMaterial = _mr.sharedMaterials[0];
        psr.enableGPUInstancing = false;
    }

    private void OnDestroy()
    {
        if (_burst != null) Destroy(_burst.gameObject);
    }

    public override void Spawned()
    {
        _spawnPos = transform.position;
        if (Object.HasStateAuthority)
        {
            WriteState();
            if (startZone == null) StartGame();
        }
        Refresh();
    }

    // 세션이 끝나거나 다른 씬으로 이동할 때 공/글씨(카운트다운 포함)를 숨긴다.
    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        SetBallShown(false);
        SetTextShown(false);
        _textKey = int.MinValue;
        _wasInside = false;
        _lastPhase = Idle;
    }

    private void SetBallShown(bool shown)
    {
        int s = shown ? 1 : 0;
        if (s == _ballShown) return;
        _ballShown = s;

        // 새로 보이는 순간, 따라가는 쪽은 슬라이드 없이 바로 위치를 맞춘다.
        if (shown && Object != null && Object.IsValid && !Object.HasStateAuthority)
            transform.SetPositionAndRotation(NetPos, NetRot);

        if (_mr != null) _mr.enabled = shown;
        if (_col != null) _col.enabled = shown;
    }

    private void SetTextShown(bool shown)
    {
        int s = shown ? 1 : 0;
        if (s == _textShown) return;
        _textShown = s;
        if (scoreText != null) scoreText.gameObject.SetActive(shown);
    }

    // 권한/단계에 맞춰 보이기 + 물리 계산 주체를 정한다. (권한자 + Playing 일 때만 시뮬레이션)
    private void Refresh()
    {
        int phase = Phase;
        SetBallShown(phase == Countdown || phase == Playing);
        SetTextShown(phase != Idle);

        bool simulate = Object.HasStateAuthority && phase == Playing;
        if (_rb.isKinematic == simulate)
        {
            _rb.isKinematic = !simulate;
            if (simulate)
            {
                _rb.position = transform.position;
                _rb.linearVelocity = NetVel;
                _rb.angularVelocity = Vector3.zero;
            }
        }
    }

    private void WriteState()
    {
        NetPos = _rb.position;
        NetRot = _rb.rotation;
        NetVel = _rb.linearVelocity;
    }

    private void FixedUpdate()
    {
        if (Object == null || !Object.IsValid || !Object.HasStateAuthority || _rb.isKinematic || Phase != Playing) return;

        _rb.AddForce(Physics.gravity * gravityScale, ForceMode.Acceleration);

        if (transform.position.y < respawnBelowY ||
            (transform.position - _spawnPos).sqrMagnitude > respawnDistance * respawnDistance)
        {
            EndGame();
        }
    }

    public override void FixedUpdateNetwork()
    {
        if (!Object.HasStateAuthority) return;

        if (Phase == Countdown && PhaseTimer.Expired(Runner))
        {
            Phase = Playing;
            PhaseTimer = default;
        }
        else if (Phase == Over && PhaseTimer.Expired(Runner))
        {
            Phase = Idle;
            PhaseTimer = default;
        }

        WriteState();
    }

    private void Update()
    {
        if (Object == null || !Object.IsValid) return;

        if (_player == null)
        {
            GameObject go = GameObject.FindWithTag("Player");
            if (go != null) _player = go.GetComponent<CharacterController>();
            return;
        }

        // 링 "진입" 순간만 시작으로 본다. (링 안에 계속 서 있으면 다시 시작되지 않는다)
        bool inside = IsInsideRing();
        bool entered = inside && !_wasInside;
        _wasInside = inside;

        int phase = Phase;
        if (phase == Idle)
        {
            if (entered)
            {
                if (Object.HasStateAuthority) StartGame();
                else RPC_StartGame();
            }
        }
        else if (phase == Playing)
        {
            CheckHit();
        }
    }

    private bool IsInsideRing()
    {
        if (startZone == null) return false;
        Vector3 d = _player.transform.position - startZone.position;
        if (Mathf.Abs(d.y) > 10f) return false;
        d.y = 0f;
        return d.sqrMagnitude <= zoneRadius * zoneRadius;
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    public void RPC_StartGame()
    {
        StartGame();
    }

    private void StartGame()
    {
        if (Phase != Idle) return;

        // Idle 에서는 kinematic 이라 위치만 옮기면 된다.
        transform.SetPositionAndRotation(_spawnPos, Quaternion.identity);
        _rb.position = _spawnPos;
        _rb.rotation = Quaternion.identity;
        Rally = 0;
        PhaseTimer = TickTimer.CreateFromSeconds(Runner, countdownSeconds);
        Phase = Countdown;
        WriteState();
    }

    private void EndGame()
    {
        if (Phase != Playing) return;
        Phase = Over;
        PhaseTimer = TickTimer.CreateFromSeconds(Runner, overSeconds);
    }

    // 내 화면의 시점에 맞는 판정 영역. 각 클라이언트가 자기 것을 판정해 RPC로 보내므로 시점/캐릭터가 달라도 된다.
    // 1인칭: 눈높이 기준인 Player 캡슐. 3인칭: 화면에 보이는 몸체(CustomBody, 없으면 기본 Body).
    private Bounds GetHitBounds()
    {
        Bounds p = _player.bounds;
        if (!ThirdPersonCamera.IsActive || NetAvatar.Local == null) return p;

        Transform root = NetAvatar.Local.transform.Find("VisualRoot");
        if (root == null) return p;
        Transform body = root.Find("CustomBody");
        if (body == null) body = root.Find("Body");
        if (body == null) return p;

        Renderer[] renderers = body.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return p;

        Bounds visual = renderers[0].bounds;
        foreach (Renderer r in renderers) visual.Encapsulate(r.bounds);

        // 납작한 블록 몸체라 방향에 따라 판정이 달라지지 않게 가로/깊이는 큰 쪽을 쓴다.
        float width = Mathf.Max(visual.size.x, visual.size.z);
        return new Bounds(
            new Vector3(p.center.x, p.min.y + visual.size.y * 0.5f, p.center.z),
            new Vector3(width, visual.size.y, width));
    }

    // 로컬 플레이어가 공 근처에 오면 친 것으로 처리.
    private void CheckHit()
    {
        // 판정은 GetHitBounds만 담당한다. 캡슐 물리 충돌은 물리를 계산하는 마스터에게만 적용되고
        // 보이는 크기와도 달라서(머리에 얹혀 게임 종료 등) 항상 끈다.
        Physics.IgnoreCollision(_col, _player, true);

        if (Time.time < _nextHitTime) return;

        Bounds body = GetHitBounds();
        Vector3 center = transform.position;
        Vector3 closest = body.ClosestPoint(center);
        Vector3 d = center - closest;
        float reach = _radius + hitReach;
        if (d.sqrMagnitude > reach * reach) return;

        _nextHitTime = Time.time + hitCooldown;

        Vector3 flat = new Vector3(d.x, 0f, d.z);
        if (flat.sqrMagnitude < 0.01f)
        {
            flat = center - _player.transform.position;
            flat.y = 0f;
        }
        if (flat.sqrMagnitude < 0.01f) flat = _player.transform.forward;

        Vector3 pv = _player.velocity;
        Vector3 v = flat.normalized * hitSpeed + Vector3.up * upSpeed + new Vector3(pv.x, 0f, pv.z) * 0.5f;

        if (Object.HasStateAuthority) ApplyHit(v);
        else RPC_Hit(v);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    public void RPC_Hit(Vector3 velocity)
    {
        ApplyHit(velocity);
    }

    private void ApplyHit(Vector3 velocity)
    {
        if (_rb.isKinematic || Phase != Playing) return;

        _rb.linearVelocity = Vector3.ClampMagnitude(velocity, maxSpeed);
        _rb.angularVelocity = UnityEngine.Random.insideUnitSphere * 3f;

        Rally++;
        if (Rally > Best) Best = Rally;
    }

    // 바닥(위를 향한 면)에 닿으면 게임 종료.
    private void OnCollisionEnter(Collision collision)
    {
        if (Object == null || !Object.IsValid || !Object.HasStateAuthority || Phase != Playing) return;

        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).normal.y > 0.7f)
            {
                if (IsVehicle(collision.collider.transform)) BounceOffVehicle();
                else EndGame();
                return;
            }
        }
    }

    // 차량 위에 떨어지면 터지지 않는다.
    private static bool IsVehicle(Transform t)
    {
        for (; t != null; t = t.parent)
        {
            foreach (string n in VehicleNames)
                if (t.name.StartsWith(n, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // 차 지붕에 공이 멈춰 게임이 끝나지 않는 일을 막기 위해 옆으로 살짝 튕긴다.
    private void BounceOffVehicle()
    {
        Vector2 side = UnityEngine.Random.insideUnitCircle.normalized * (hitSpeed * 0.5f);
        _rb.linearVelocity = new Vector3(side.x, upSpeed * 0.6f, side.y);
    }

    public override void Render()
    {
        Refresh();

        int phase = Phase;
        if (!Object.HasStateAuthority && (phase == Countdown || phase == Playing))
        {
            Vector3 target = NetPos + NetVel * 0.05f;
            if ((transform.position - target).sqrMagnitude > 100f)
            {
                transform.SetPositionAndRotation(target, NetRot);
            }
            else
            {
                float k = 1f - Mathf.Exp(-18f * Time.deltaTime);
                transform.position = Vector3.Lerp(transform.position, target, k);
                transform.rotation = Quaternion.Slerp(transform.rotation, NetRot, k);
            }
        }

        // 각 클라이언트가 Playing -> Over 전환을 보고 자기 화면에서 터뜨린다.
        if (_lastPhase == Playing && phase == Over && _burst != null)
        {
            _burst.transform.position = NetPos;
            _burst.Emit(40);
        }
        _lastPhase = phase;

        UpdateText(phase);
    }

    private void UpdateText(int phase)
    {
        if (scoreText == null || phase == Idle) return;

        int count = 0;
        if (phase == Countdown)
            count = Mathf.Clamp(Mathf.CeilToInt(PhaseTimer.RemainingTime(Runner) ?? 0f), 1, 9);

        int key = HashCode.Combine(phase, count, Rally, Best);
        if (key == _textKey) return;
        _textKey = key;

        switch (phase)
        {
            case Countdown:
                scoreText.fontSize = 20;
                scoreText.text = count.ToString();
                break;
            case Playing:
                scoreText.fontSize = 20;
                scoreText.text = $"랠리  {Rally}\n최고  {Best}";
                break;
            case Over:
                scoreText.fontSize = 20;
                scoreText.text = $"게임 종료\n랠리  {Rally}   최고  {Best}";
                break;
        }
    }
}
