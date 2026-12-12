using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.InputSystem;

[RequireComponent(typeof(CharacterController))]
public class FirstPersonMover : MonoBehaviour
{
    [Header("�߼Ҹ�")]
    public AudioClip[] footstepSounds;                 // ���� �� ������ ���� ���
    [Range(0f, 1f)] public float walkStepVolume = 0.5f;
    [Range(0f, 1f)] public float runStepVolume = 0.8f;
    [Range(0f, 1f)] public float crouchStepVolume = 0.2f;
    public Vector2 pitchRange = new Vector2(0.95f, 1.05f);   // �����̸� ��¦ �������� (�ݺ��� ����)
    public AudioMixerGroup sfxGroup;
    private AudioSource stepSource;
    private int lastStepIndex;
    private int lastClipIndex = -1;

    [Header("�̵�")]
    public float walkSpeed = 4f;
    public float runSpeed = 7f;
    public float crouchSpeed = 2f;
    public float lookSpeed = 0.1f;
    public Transform cam;
    public bool canMove = true;

    [Header("Ű ���� (Input Actions ���ʿ�)")]
    public Key runKey = Key.LeftShift;
    public Key crouchKey = Key.LeftCtrl;
    public Key jumpKey = Key.Space;

    [Header("���� / ����")]
    public float acceleration = 12f;
    public float deceleration = 14f;
    public float airControl = 0.3f;

    [Header("���� / �߷�")]
    public float jumpHeight = 1.0f;
    public float gravity = -20f;

    [Header("�ɱ�")]
    public float standHeight = 1.8f;
    public float crouchHeight = 1.0f;
    public float crouchTransitionSpeed = 8f;
    public float standCamY = 1.6f;
    public float crouchCamY = 0.9f;

    [Header("��鸲 - �ȱ�")]
    public bool enableBob = true;
    public float walkBobFrequency = 1.6f;   // ���� �ֱ� (Ŭ���� ������ ��鸲)
    public float walkBobY = 0.025f;         // ���� ũ��
    public float walkBobX = 0.015f;         // �¿� ũ��
    public float walkBobRoll = 0.4f;        // �¿� ����(��)

    [Header("��鸲 - �޸���")]
    public float runBobFrequency = 1.9f;
    public float runBobY = 0.05f;
    public float runBobX = 0.03f;
    public float runBobRoll = 0.9f;

    [Header("��鸲 - ����")]
    public float bobBlendSpeed = 10f;       // ��鸲 ũ�Ⱑ �ٲ�� �ε巯��
    public float bobReturnSpeed = 8f;       // ������ �� ����ġ�� ���ƿ��� �ӵ�

    [Header("�޸��� �þ߰�(FOV)")]
    public Camera cameraComponent;          // ����θ� cam���� �ڵ� �˻�
    public float walkFov = 60f;
    public float runFov = 68f;
    public float fovSpeed = 8f;

    [Header("���� ����")]
    public float coyoteTime = 0.1f;
    public float jumpBufferTime = 0.1f;

    [Header("���� ���")]
    public float landDipMax = 0.08f;
    public float landDipRecovery = 10f;

    private CharacterController cc;
    private Vector2 moveInput;
    private Vector2 lookInput;
    private float pitch;

    private Vector3 horizontalVelocity;
    private float verticalVelocity;
    private float coyoteTimer;
    private float jumpBufferTimer;

    private bool crouchHeld;
    private bool runHeld;
    private bool isRunning;

    private float bobTimer;
    private float bobY, bobX, bobRoll;      // ���� ���� ���� ��鸲 ��
    private float currentBaseCamY;

    private bool wasGrounded;
    private float lastFallSpeed;
    private float landDip;

    private void Awake()
    {
        stepSource = gameObject.AddComponent<AudioSource>();
        stepSource.playOnAwake = false;
        stepSource.loop = false;
        stepSource.spatialBlend = 0f;   // 2D (�÷��̾� ���� �Ҹ�)
        stepSource.outputAudioMixerGroup = sfxGroup;

        cc = GetComponent<CharacterController>();
        cc.height = standHeight;
        cc.center = new Vector3(0f, standHeight * 0.5f, 0f);
        currentBaseCamY = standCamY;

        if (cameraComponent == null && cam != null)
            cameraComponent = cam.GetComponent<Camera>();
        if (cameraComponent != null)
            walkFov = cameraComponent.fieldOfView; // ���� FOV�� �ȱ� �������� ���
    }

    private void Start()
    {
        Cursor.lockState = CursorLockMode.Locked;
    }

    private void Update()
    {
        if (!canMove || InputLock.IsLocked)
        {
            // 메뉴/채팅 중에는 입력만 막고, 중력과 감속은 계속 적용(공중에서 멈춰 있지 않게)
            HoldStill();
            return;
        }

        ReadKeys();
        HandleLook();
        HandleCrouch();
        HandleMove();
        HandleBob();
        HandleFov();
    }

    void HoldStill()
    {
        var savedMove = moveInput;
        moveInput = Vector2.zero;
        runHeld = false;
        jumpBufferTimer = 0f;
        HandleMove();
        moveInput = savedMove;
    }

    void ReadKeys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;

        crouchHeld = kb[crouchKey].isPressed;
        runHeld = kb[runKey].isPressed;
        if (kb[jumpKey].wasPressedThisFrame) jumpBufferTimer = jumpBufferTime;
    }

    void HandleLook()
    {
        transform.Rotate(0f, lookInput.x * lookSpeed, 0f);
        pitch = Mathf.Clamp(pitch - lookInput.y * lookSpeed, -60f, 60f);
        // ȸ���� HandleBob���� roll�� �Բ� ����
    }

    void HandleCrouch()
    {
        float targetHeight = crouchHeld ? crouchHeight : standHeight;

        if (!crouchHeld && cc.height < standHeight - 0.01f)
        {
            float radius = cc.radius * 0.95f;
            Vector3 origin = transform.position + Vector3.up * cc.height;
            float checkDist = standHeight - cc.height;
            if (Physics.SphereCast(origin - Vector3.up * radius, radius,
                Vector3.up, out _, checkDist, ~0, QueryTriggerInteraction.Ignore))
            {
                targetHeight = cc.height;
            }
        }

        cc.height = Mathf.Lerp(cc.height, targetHeight, Time.deltaTime * crouchTransitionSpeed);
        cc.center = new Vector3(0f, cc.height * 0.5f, 0f);

        float targetCamY = crouchHeld ? crouchCamY : standCamY;
        currentBaseCamY = Mathf.Lerp(currentBaseCamY, targetCamY, Time.deltaTime * crouchTransitionSpeed);
    }

    void HandleMove()
    {
        bool grounded = cc.isGrounded;

        // �ڿ��� Ÿ�� / ���� ����
        if (grounded) coyoteTimer = coyoteTime;
        else coyoteTimer -= Time.deltaTime;
        jumpBufferTimer -= Time.deltaTime;

        if (grounded && verticalVelocity < 0f)
            verticalVelocity = -2f;

        if (jumpBufferTimer > 0f && coyoteTimer > 0f && !crouchHeld)
        {
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            jumpBufferTimer = 0f;
            coyoteTimer = 0f;
        }

        verticalVelocity += gravity * Time.deltaTime;

        // �޸���: ������ �̵� ���� ����, ���� ���¿����� �Ұ�
        isRunning = runHeld && !crouchHeld && moveInput.y > 0.1f;

        float speed = crouchHeld ? crouchSpeed : (isRunning ? runSpeed : walkSpeed);
        Vector3 dir = transform.forward * moveInput.y + transform.right * moveInput.x;
        dir = Vector3.ClampMagnitude(dir, 1f);

        bool hasInput = dir.sqrMagnitude > 0.01f;
        float accel = hasInput ? acceleration : deceleration;
        if (!grounded) accel *= airControl;

        horizontalVelocity = Vector3.MoveTowards(
            horizontalVelocity, dir * speed, accel * Time.deltaTime);

        cc.Move((horizontalVelocity + Vector3.up * verticalVelocity) * Time.deltaTime);

        // ���� ��� ���
        if (!wasGrounded && cc.isGrounded && lastFallSpeed < -4f)
            landDip = Mathf.Clamp(-lastFallSpeed * 0.01f, 0f, landDipMax);
        lastFallSpeed = verticalVelocity;
        wasGrounded = cc.isGrounded;
        landDip = Mathf.Lerp(landDip, 0f, Time.deltaTime * landDipRecovery);
    }
    void PlayFootstep()
    {
        if (footstepSounds == null || footstepSounds.Length == 0) return;

        // ���� �Ҹ��� �������� ������ �ʰ� ����
        int idx = Random.Range(0, footstepSounds.Length);
        if (footstepSounds.Length > 1 && idx == lastClipIndex)
            idx = (idx + 1) % footstepSounds.Length;
        lastClipIndex = idx;

        float vol = crouchHeld ? crouchStepVolume : (isRunning ? runStepVolume : walkStepVolume);
        stepSource.pitch = Random.Range(pitchRange.x, pitchRange.y);
        stepSource.PlayOneShot(footstepSounds[idx], vol);
    }
    void HandleBob()
    {
        float planarSpeed = new Vector2(horizontalVelocity.x, horizontalVelocity.z).magnitude;
        bool moving = enableBob && planarSpeed > 0.2f && cc.isGrounded;

        float targetY = 0f, targetX = 0f, targetRoll = 0f;

        if (moving)
        {
            float t = Mathf.InverseLerp(walkSpeed, runSpeed, planarSpeed); // 0=�ȱ�, 1=�޸���
            float freq = Mathf.Lerp(walkBobFrequency, runBobFrequency, t);
            float ampY = Mathf.Lerp(walkBobY, runBobY, t);
            float ampX = Mathf.Lerp(walkBobX, runBobX, t);
            float ampRoll = Mathf.Lerp(walkBobRoll, runBobRoll, t);

            // ���� �̵� �Ÿ��� ����� ���� ���� �� ������ ������ ������
            bobTimer += planarSpeed * freq * Time.deltaTime;
            // ���� ��� ����(bobTimer�� �� ���� ������) �߼Ҹ�
            int stepIndex = Mathf.FloorToInt(bobTimer / Mathf.PI);
            if (stepIndex != lastStepIndex)
            {
                lastStepIndex = stepIndex;
                PlayFootstep();
            }
            // �� ����(��/��)���� �� ���� �ⷷ��. abs�� ���� ���� �� ���� ����
            float step = Mathf.Sin(bobTimer * 2f);
            targetY = -Mathf.Abs(Mathf.Sin(bobTimer)) * ampY * 2f + ampY;
            targetX = Mathf.Cos(bobTimer) * ampX;
            targetRoll = Mathf.Cos(bobTimer) * ampRoll;
        }

        // ���� �� �ε巴�� Ŀ����, ���� �� �ε巴�� 0���� ����
        float blend = moving ? bobBlendSpeed : bobReturnSpeed;
        bobY = Mathf.Lerp(bobY, targetY, Time.deltaTime * blend);
        bobX = Mathf.Lerp(bobX, targetX, Time.deltaTime * blend);
        bobRoll = Mathf.Lerp(bobRoll, targetRoll, Time.deltaTime * blend);

        cam.localPosition = new Vector3(bobX, currentBaseCamY + bobY - landDip, 0f);
        cam.localRotation = Quaternion.Euler(pitch, 0f, bobRoll);
    }

    void HandleFov()
    {
        if (cameraComponent == null) return;
        float target = (isRunning && horizontalVelocity.sqrMagnitude > 1f) ? runFov : walkFov;
        cameraComponent.fieldOfView = Mathf.Lerp(
            cameraComponent.fieldOfView, target, Time.deltaTime * fovSpeed);
    }

    // --- Input System �޽��� (�̵�/������ ���) ---
    public void OnMove(InputValue value) { moveInput = value.Get<Vector2>(); }
    public void OnLook(InputValue value) { lookInput = value.Get<Vector2>(); }

    public void OnAttack(InputValue value)
    { if (canMove && !InputLock.IsLocked) Cursor.lockState = CursorLockMode.Locked; }
}