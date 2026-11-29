using UnityEngine;

[System.Serializable]
public class TrafficPhase
{
    public string name = "Red";
    public float duration = 5f;          // 이 단계가 유지되는 시간(초)

    [Header("텍스처/머티리얼 교체")]
    public Material material;            // 이 단계에서 쓸 머티리얼 (비워두면 교체 안 함)

    [Header("켜질 라이트들")]
    public Light[] lights;                // 이 단계에서만 켜질 라이트
    public GameObject[] objects;          // (선택) 이 단계에서만 켜질 오브젝트 (불빛 메시, 파티클 등)
}

public class TrafficLight : MonoBehaviour
{
    [Header("교체 대상")]
    public Renderer targetRenderer;       // 신호등 메시의 Renderer
    public int materialIndex = 0;         // 바꿀 머티리얼 슬롯 번호

    [Header("단계 목록 (위에서부터 순서대로 반복)")]
    public TrafficPhase[] phases;

    [Header("시작 설정")]
    public bool randomStartOffset = false; // 여러 신호등이 똑같이 깜빡이지 않게
    public bool useUnscaledTime = false;   // true면 메뉴로 시간이 멈춰도 계속 진행

    private int index;
    private float timer;

    void Start()
    {
        if (phases == null || phases.Length == 0) return;

        if (randomStartOffset)
        {
            index = Random.Range(0, phases.Length);
            timer = Random.Range(0f, phases[index].duration);
        }

        ApplyPhase(index);
    }

    void Update()
    {
        if (phases == null || phases.Length == 0) return;

        timer += useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;

        if (timer >= phases[index].duration)
        {
            timer = 0f;
            index = (index + 1) % phases.Length;
            ApplyPhase(index);
        }
    }

    void ApplyPhase(int i)
    {
        // 1. 모든 단계의 라이트/오브젝트를 먼저 끔
        foreach (var p in phases)
        {
            if (p.lights != null)
                foreach (var l in p.lights) if (l != null) l.enabled = false;
            if (p.objects != null)
                foreach (var o in p.objects) if (o != null) o.SetActive(false);
        }

        // 2. 현재 단계의 것만 켬
        var cur = phases[i];
        if (cur.lights != null)
            foreach (var l in cur.lights) if (l != null) l.enabled = true;
        if (cur.objects != null)
            foreach (var o in cur.objects) if (o != null) o.SetActive(true);

        // 3. 머티리얼 교체
        if (cur.material != null && targetRenderer != null)
        {
            var mats = targetRenderer.sharedMaterials;
            if (materialIndex >= 0 && materialIndex < mats.Length)
            {
                mats[materialIndex] = cur.material;
                targetRenderer.sharedMaterials = mats;
            }
        }
    }
}