using UnityEngine;
using UnityEngine.Audio;

public class PopupBookProximity : MonoBehaviour
{
    [Header("대상")]
    public Animator bookAnimator;
    public Transform player;
    public Transform distancePoint;
    public float openDistance = 20f;

    [Header("Animator 스테이트 이름")]
    public string bookStateName = "Book_Open";

    [Header("클립 길이(초). 0이면 자동으로 읽음")]
    public float bookClipLength = 0f;

    [Header("애니메이션 속도 조절")]
    public float bookOpenSpeed = 1f;
    public float bookCloseSpeed = 1f;

    [Header("열림 사운드")]
    public AudioClip openSound;
    [Range(0f, 1f)] public float openSoundVolume = 1f;
    [Tooltip("0 = 2D(어디서나 같은 크기), 1 = 3D(책에서 멀어지면 작아짐)")]
    [Range(0f, 1f)] public float openSoundSpatialBlend = 0f;
    [Tooltip("열리는 도중에 나갔다 들어와도 다시 재생할지")]
    public bool replayOnReopen = true;
    public AudioMixerGroup sfxGroup;

    // 0 = 닫힘, 1 = 열림
    private float bookProgress;
    private bool isOpen;
    private bool wasOpen;
    private AudioSource sfxSource;

    void Start()
    {
        if (bookAnimator != null)
        {
            bookAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Apply(0f);
        }

        // 효과음 전용 AudioSource 자동 생성
        sfxSource = gameObject.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        sfxSource.loop = false;
        sfxSource.spatialBlend = openSoundSpatialBlend;
        sfxSource.outputAudioMixerGroup = sfxGroup;
    }

    void Update()
    {
        if (player == null || bookAnimator == null) return;

        Vector3 targetPosition = distancePoint != null
            ? distancePoint.position
            : transform.position;

        isOpen = Vector3.Distance(player.position, targetPosition) <= openDistance;

        // 닫힘 -> 열림으로 바뀐 순간에만 사운드 재생
        if (isOpen && !wasOpen) PlayOpenSound();
        wasOpen = isOpen;

        Step();
    }

    void Step()
    {
        float target = isOpen ? 1f : 0f;
        if (Mathf.Approximately(bookProgress, target)) return;

        float speed = Mathf.Max(isOpen ? bookOpenSpeed : bookCloseSpeed, 0.01f);
        float delta = (Time.deltaTime * speed) / ResolveLength();
        bookProgress = Mathf.MoveTowards(bookProgress, target, delta);

        Apply(bookProgress);
    }

    void Apply(float progress)
    {
        bookAnimator.speed = 0f;   // 재생은 스크립트가 직접 제어
        bookAnimator.Play(bookStateName, 0, Mathf.Clamp01(progress));
        bookAnimator.Update(0f);   // 지정한 위치의 포즈를 즉시 반영
    }

    void PlayOpenSound()
    {
        if (openSound == null || sfxSource == null) return;
        if (sfxSource.isPlaying && !replayOnReopen) return;

        sfxSource.Stop();
        sfxSource.PlayOneShot(openSound, openSoundVolume);
    }

    float ResolveLength()
    {
        if (bookClipLength > 0.01f) return bookClipLength;

        // 자동: 컨트롤러 안의 클립 중 가장 긴 것을 기준으로 사용
        if (bookAnimator.runtimeAnimatorController != null)
        {
            float longest = 0f;
            foreach (var c in bookAnimator.runtimeAnimatorController.animationClips)
                longest = Mathf.Max(longest, c.length);
            if (longest > 0.01f) return longest;
        }
        return 2f; // 읽기 실패 시 기본값
    }
}