using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// 3인칭 궤도 카메라. FirstPersonMover는 수정하지 않고 그 위에 얹는다.
///
/// - 마우스 시점(yaw/pitch)은 기존 FirstPersonMover가 계산한 값을 그대로 읽는다.
///   (yaw = Player 루트 회전, pitch = 카메라 localRotation.x) → 감도 슬라이더/이동 방향이 그대로 유지된다.
///   이동이 카메라 기준이라 W = 카메라가 보는 방향으로 전진.
/// - 카메라는 LateUpdate에서 Player 뒤쪽으로 배치하고, 벽에 막히면 앞으로 당긴다.
/// - 씬 파일을 수정하지 않도록, 씬이 로드될 때 FirstPersonMover가 있는 Player에 자동 부착된다.
///
/// 조작: 마우스/오른쪽 스틱 = 시점, 휠 또는 패드 L1/R1 = 거리, Z = 어깨 좌/우, V = 1/3인칭 전환(기본 1인칭).
/// </summary>
[DefaultExecutionOrder(-100)] // 닉네임/표시판 빌보드(LateUpdate)보다 먼저 카메라를 확정한다.
[RequireComponent(typeof(FirstPersonMover))]
public class ThirdPersonCamera : MonoBehaviour
{
    /// <summary>현재 3인칭 시점인가. NetAvatar가 로컬 몸체 표시/방향 계산에 사용한다.</summary>
    public static bool IsActive { get; private set; }

    [Header("거리")]
    public float distance = 8f;   // 기본값 = 최대 축소(가장 멀리서 보는 거리)
    public float minDistance = 1.5f;
    public float maxDistance = 8f;
    public float zoomStep = 0.5f;
    public float padZoomSpeed = 4f;

    [Header("높이 (어깨 위 추가 높이)")]
    public float heightOffset = 0.4f;
    public float minHeightOffset = -0.5f;
    public float maxHeightOffset = 2f;
    public float heightSpeed = 1.5f;

    [Header("어깨 너머 오프셋 (정면이 아니라 한쪽으로 치우친 구도)")]
    [Tooltip("카메라를 옆으로 옮기는 거리. 캐릭터가 화면 반대쪽에 보인다.")]
    public float shoulderOffset = 1.0f;


    [Header("시점 범위(도, +는 아래를 봄)")]
    public float minPitch = -25f;
    public float maxPitch = 70f;

    [Header("게임패드 오른쪽 스틱")]
    public float stickYawSpeed = 150f;
    public float stickPitchSpeed = 100f;

    [Header("충돌")]
    public float collisionRadius = 0.1f;
    [Tooltip("벽과 카메라 사이에 남길 여유 거리(3인칭).")]
    public float wallMargin = 0.3f;

    [Header("벽 투시 방지")]
    [Tooltip("Player 콜라이더가 얇아(월드 반지름 ≈0.1) 벽에 붙으면 near plane이 벽을 뚫는다. 벽에 가까울수록 near를 자동으로 줄일 때의 하한값(평소엔 카메라 원래 near).")]
    public float minNearClip = 0.03f;
    [Tooltip("카메라를 시선 반대로 살짝 물려 벽과의 거리를 확보한다(월드 m, 1/3인칭 공통).")]
    public float viewBackOffset = 0.12f;
    public float returnSpeed = 8f;

    private const string PrefDist = "tp_dist_v2";
    private const string PrefHeight = "tp_height_v2";
    private const string PrefSide = "tp_side_v2";

    // 시점은 저장하지 않고 '세션 동안'만 유지한다(씬을 옮겨도 유지, 앱을 다시 켜면 1인칭으로 시작).
    private static bool s_third = false;
    private static float s_side = 1f;   // +1 오른쪽 어깨, -1 왼쪽 어깨
    private static float s_dist = -1f;  // 세션 동안 휠 거리 유지. 앱을 켜면 최대 축소(maxDistance)로 시작

    private FirstPersonMover _mover;
    private CharacterController _cc;
    private Transform _cam;
    private Camera _camComp;
    private float _maxNear = 0.3f;   // 카메라 원래 near(벽이 멀 때 이 값으로 복귀)

    // near 평면 위 점들(가장자리 중점 4 + 모서리 4 + 중앙)의 상대 위치
    private static readonly Vector2[] NearProbe =
    {
        new Vector2(-1, 0), new Vector2(1, 0), new Vector2(0, -1), new Vector2(0, 1),
        new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1), new Vector2(0, 0)
    };

    private int _mask;

    private bool _third = true;
    private float _pitch = 10f;       // FirstPersonMover가 입력을 받는 동안의 마지막 pitch
    private float _stickPitch;        // 게임패드 스틱으로 더한 pitch
    private float _curDist;
    private bool _dirty;

    // ───────────────────────── 자동 부착 ─────────────────────────

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        AttachToMovers();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => AttachToMovers();

    private static void AttachToMovers()
    {
        foreach (var mover in FindObjectsByType<FirstPersonMover>(FindObjectsSortMode.None))
            if (mover.GetComponent<ThirdPersonCamera>() == null)
                mover.gameObject.AddComponent<ThirdPersonCamera>();
    }

    // ───────────────────────── 수명 ─────────────────────────

    private void Awake()
    {
        _mover = GetComponent<FirstPersonMover>();
        _cc = GetComponent<CharacterController>();
        _cam = _mover.cam;
        var camComp = _cam != null ? _cam.GetComponent<Camera>() : null;
        _camComp = camComp;
        if (_camComp != null) _maxNear = _camComp.nearClipPlane;

        // Outside 씬처럼 Player를 PlayerBody 레이어로 두고, 카메라가 그 레이어를 그리지 않게 한다.
        // (SampleScene은 Player가 Default 레이어 + 카메라가 모든 레이어를 그려서, Player 몸체가 보이고
        //  아래 충돌 마스크(자기 레이어 제외)가 Default 레이어의 벽 전체를 무시해 벽 투시 방지도 꺼져 있었다.)
        int bodyLayer = LayerMask.NameToLayer("PlayerBody");
        if (bodyLayer >= 0)
        {
            if (gameObject.layer != bodyLayer) gameObject.layer = bodyLayer;
            if (_camComp != null) _camComp.cullingMask &= ~(1 << bodyLayer);
        }

        _mask = ~(1 << gameObject.layer); // 자기 자신(PlayerBody 레이어)은 카메라 충돌에서 제외

        distance = Mathf.Clamp(s_dist < 0f ? maxDistance : s_dist, minDistance, maxDistance);   // 저장값 무시: 기본 = 최대 축소
        heightOffset = Mathf.Clamp(PlayerPrefs.GetFloat(PrefHeight, heightOffset), minHeightOffset, maxHeightOffset);
        _third = s_third;
        s_side = PlayerPrefs.GetFloat(PrefSide, 1f) < 0f ? -1f : 1f;
        _curDist = distance;
    }

    private void OnEnable() { IsActive = _third; }

    private void OnDisable()
    {
        IsActive = false;
        if (_dirty)
        {
            PlayerPrefs.SetFloat(PrefDist, distance);
            PlayerPrefs.SetFloat(PrefHeight, heightOffset);
            PlayerPrefs.SetFloat(PrefSide, s_side);
            PlayerPrefs.Save();
            _dirty = false;
        }
    }

    // ───────────────────────── 입력 ─────────────────────────

    private void Update()
    {
        // FirstPersonMover와 같은 조건: 메뉴/채팅/패널이 열려 있으면 카메라 조작도 막는다.
        if (!_mover.canMove || InputLock.IsLocked || GameMenu.IsOpen) return;

        float dt = Time.deltaTime;
        var kb = Keyboard.current;

        if (kb != null && kb.vKey.wasPressedThisFrame)
        {
            _third = !_third;
            s_third = _third;
            IsActive = _third;
            _dirty = true;
            _stickPitch = 0f;
            _curDist = distance;
        }

        if (!_third) return;

        if (kb != null)
        {
            if (kb.zKey.wasPressedThisFrame) { s_side = -s_side; _dirty = true; }  // Z: 어깨 좌/우 전환

        }

        var mouse = Mouse.current;
        if (mouse != null)
        {
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f) { distance -= Mathf.Sign(scroll) * zoomStep; _dirty = true; }
        }

        var pad = Gamepad.current;
        if (pad != null)
        {
            Vector2 stick = pad.rightStick.ReadValue();
            if (stick.sqrMagnitude > 0.04f)
            {
                transform.Rotate(0f, stick.x * stickYawSpeed * dt, 0f);
                _stickPitch = Mathf.Clamp(_stickPitch - stick.y * stickPitchSpeed * dt, -40f, 40f);
            }
            if (pad.rightShoulder.isPressed) { distance += padZoomSpeed * dt; _dirty = true; }
            if (pad.leftShoulder.isPressed) { distance -= padZoomSpeed * dt; _dirty = true; }
        }

        distance = Mathf.Clamp(distance, minDistance, maxDistance);
        s_dist = distance;
        heightOffset = Mathf.Clamp(heightOffset, minHeightOffset, maxHeightOffset);
    }

    // ───────────────────────── 카메라 배치 ─────────────────────────

private void LateUpdate()
    {
        if (_cam == null) return;

        if (!_third)
        {
            // 1인칭: FirstPersonMover.Update가 방금 배치한 카메라를 시선 반대로 조금 물린다.
            // (Update가 돈 프레임에만 적용해야 메뉴 중에 위치가 누적해서 밀리지 않는다)
            // FirstPersonMover가 꺼진 동안(문/책 연출 등)에는 Update가 카메라를 다시 배치하지 않으므로,
            // 여기서 빼면 매 프레임 누적되어 카메라가 뒤로 계속 날아간다. 그래서 _mover.enabled일 때만 적용한다.
            if (_mover.enabled && _mover.canMove && !InputLock.IsLocked)
                _cam.position -= _cam.forward * viewBackOffset;
            AdaptNearClip();
            return;
        }

        // FirstPersonMover.Update가 돈 프레임에는 카메라 localRotation에 최신 pitch가 들어 있다.
        // 돌지 않은 프레임(메뉴 등)에는 직전 값을 유지해야 이전 배치 결과를 다시 읽는 누적 오류가 생기지 않는다.
        if (_mover.enabled && _mover.canMove && !InputLock.IsLocked)
        {
            float p = _cam.localEulerAngles.x;
            _pitch = p > 180f ? p - 360f : p;
        }

        float yaw = transform.eulerAngles.y;
        float pitch = Mathf.Clamp(_pitch + _stickPitch, minPitch, maxPitch);
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);

        // 앉기 높이는 CharacterController 높이 보간값을 그대로 따라간다(흔들림 없음).
        float t = Mathf.InverseLerp(_mover.crouchHeight, _mover.standHeight, _cc.height);
        float baseY = Mathf.Lerp(_mover.crouchCamY, _mover.standCamY, t);
        Vector3 head = transform.position + Vector3.up * (baseY + heightOffset);

        // 머리에서 '원하는 카메라 위치'까지 한 줄로 검사한다.
        // 머리는 항상 벽 바깥에 있으므로(콜라이더가 막아 줌) 이 선은 벽을 넘지 못한다.
        Vector3 side = Quaternion.Euler(0f, yaw, 0f) * Vector3.right * s_side;
        Vector3 desired = head + side * shoulderOffset + rot * Vector3.back * distance;
        Vector3 toCam = desired - head;
        float len = toCam.magnitude;
        Vector3 dir = toCam / len;

        float allowed = len;
        if (Physics.Raycast(head, dir, out RaycastHit hit, len + wallMargin, _mask, QueryTriggerInteraction.Ignore))
            allowed = Mathf.Min(allowed, hit.distance - wallMargin);
        if (Physics.SphereCast(head, collisionRadius, dir, out hit, len, _mask, QueryTriggerInteraction.Ignore))
            allowed = Mathf.Min(allowed, hit.distance);
        allowed = Mathf.Max(allowed, 0f); // 완전히 막히면 머리 위치(=1인칭 시점)까지 들어온다

        // 벽에 닿으면 즉시 당기고, 풀리면 부드럽게 되돌린다.
        _curDist = allowed < _curDist ? allowed : Mathf.MoveTowards(_curDist, allowed, returnSpeed * Time.unscaledDeltaTime);
        _curDist = Mathf.Min(_curDist, len);

        _cam.SetPositionAndRotation(head + dir * _curDist - rot * Vector3.forward * viewBackOffset, rot);
        AdaptNearClip();
    }

/// <summary>
    /// near 평면(모서리 포함)이 벽을 넘지 않도록 near를 자동 조절한다.
    /// 평면 위 9개 점 방향으로 짧은 레이를 쏴서, 가장 가까운 벽까지 들어가지 않는 최대 near를 구한다.
    /// 벽이 없으면 카메라 원래 near로 돌아가 먼 곳의 깊이 정밀도를 유지한다.
    /// </summary>
    private void AdaptNearClip()
    {
        if (_camComp == null) return;

        float ty = Mathf.Tan(_camComp.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float tx = ty * _camComp.aspect;
        Vector3 origin = _cam.position;
        float best = _maxNear;

        for (int i = 0; i < NearProbe.Length; i++)
        {
            // near = 1일 때 평면 위 점. 길이 vLen이 곧 'near 1당 그 점까지의 거리'.
            Vector3 v = new Vector3(NearProbe[i].x * tx, NearProbe[i].y * ty, 1f);
            float vLen = v.magnitude;
            Vector3 dir = _cam.TransformDirection(v / vLen);
            float reach = _maxNear * vLen;

            if (Physics.Raycast(origin, dir, out RaycastHit h, reach, _mask, QueryTriggerInteraction.Ignore))
                best = Mathf.Min(best, h.distance / vLen * 0.8f); // 0.8 = 안전 여유
        }

        float target = Mathf.Clamp(best, minNearClip, _maxNear);
        float cur = _camComp.nearClipPlane;
        // 벽에 다가갈 때는 즉시 줄이고, 멀어지면 부드럽게 복귀(깜빡임 방지)
        _camComp.nearClipPlane = target < cur ? target : Mathf.MoveTowards(cur, target, 2f * Time.unscaledDeltaTime);
    }

}
