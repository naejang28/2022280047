using Fusion;
using UnityEngine;

// 모두가 같이 치는 공. 물리는 State Authority(마스터)만 계산하고, 나머지는 위치를 받아 따라간다.
[RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
public class NetBall : NetworkBehaviour
{
    [SerializeField] private float basePush = 3.5f;
    [SerializeField] private float speedPush = 1.2f;
    [SerializeField] private float lift = 0.8f;
    [SerializeField] private float maxSpeed = 14f;
    [SerializeField] private float resetDistance = 40f;

    [Networked] private Vector3 NetPosition { get; set; }
    [Networked] private Quaternion NetRotation { get; set; }

    private Rigidbody _rb;
    private SphereCollider _col;
    private Vector3 _home;
    private float _nextHit;
    private CharacterController _player;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _col = GetComponent<SphereCollider>();
        _home = transform.position;
        _rb.isKinematic = true;
    }

    public override void Spawned()
    {
        if (!HasStateAuthority) return;
        NetPosition = transform.position;
        NetRotation = transform.rotation;
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority) return;
        if (_rb.position.y < _home.y - 10f || (_rb.position - _home).sqrMagnitude > resetDistance * resetDistance)
        {
            _rb.position = _home;
            _rb.linearVelocity = _rb.angularVelocity = Vector3.zero;
        }
        NetPosition = _rb.position;
        NetRotation = _rb.rotation;
    }

    public override void Render()
    {
        if (HasStateAuthority) return;
        float t = 1f - Mathf.Exp(-20f * Time.deltaTime);
        bool far = (transform.position - NetPosition).sqrMagnitude > 25f;
        transform.SetPositionAndRotation(
            far ? NetPosition : Vector3.Lerp(transform.position, NetPosition, t),
            Quaternion.Slerp(transform.rotation, NetRotation, t));
    }

    private void Update()
    {
        if (Object == null || !Object.IsValid) return;
        _rb.isKinematic = !HasStateAuthority;

        if (Time.time < _nextHit) return;
        if (_player == null)
        {
            var go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) _player = go.GetComponent<CharacterController>();
            if (_player == null) return;
        }

        // 내 플레이어 캡슐과 공이 닿았는지 검사
        Bounds b = _player.bounds;
        float r = _player.radius;
        Vector3 center = transform.position;
        var closest = new Vector3(b.center.x, Mathf.Clamp(center.y, b.min.y + r, Mathf.Max(b.min.y + r, b.max.y - r)), b.center.z);
        float ballRadius = _col.radius * transform.lossyScale.x;
        Vector3 offset = center - closest;
        if (offset.magnitude > ballRadius + r + 0.15f) return;

        _nextHit = Time.time + 0.25f;
        float speed = _player.velocity.magnitude;
        RPC_Hit((offset.normalized + Vector3.up * lift).normalized * (basePush + speed * speedPush));
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_Hit(Vector3 velocityChange)
    {
        _rb.isKinematic = false;
        _rb.linearVelocity = Vector3.ClampMagnitude(_rb.linearVelocity * 0.3f + velocityChange, maxSpeed);
        _rb.AddTorque(Vector3.Cross(Vector3.up, velocityChange), ForceMode.VelocityChange);
    }
}
