using UnityEngine;

/// <summary>
/// 저장한 블록 캐릭터를 내 NetAvatar에 적용한다.
///
/// - NetAvatar.cs / NetAvatar.prefab / 씬은 수정하지 않는다. 씬 로드 후 자동 생성되어 NetAvatar.Local을 감시한다.
/// - 기본 Body는 지우지 않고 숨기기만 한다. 되돌리기 = CustomBody 삭제 + Body 다시 표시 + 닉네임 위치 복구.
/// - 재접속/씬 이동으로 새 아바타가 생기면 저장 설정(PlayerPrefs)에 따라 자동 재적용한다.
/// - 다른 플레이어에게 보이게 하는 동기화는 NetAvatar와 BlockCharacterPacker가 담당한다.
/// </summary>
public sealed class BlockCharacterApplier : MonoBehaviour
{
    /// <summary>기본 몸체(Capsule) 높이(m). 그려진 캐릭터의 키(세로 칸 수)를 이 높이에 맞춘다. 가로는 MaxBodyWidth를 넘지 않게만 제한한다.</summary>
    public const float DefaultBodyHeight = 2f;
    public const float MaxBodyWidth = 2f;

    /// <summary>그린 영역(칸 수 가로 x 세로)을 기본 몸체 크기에 맞추는 블록 1칸의 월드 크기(m). 세로 또는 가로 중 먼저 꽉 차는 쪽에 맞춘다.</summary>
    public static float FitBlockSize(int drawnWidth, int drawnHeight)
    {
        drawnWidth = Mathf.Max(1, drawnWidth); drawnHeight = Mathf.Max(1, drawnHeight);
        return Mathf.Min(DefaultBodyHeight / drawnHeight, MaxBodyWidth / drawnWidth);
    }
    private const float NameGap = 0.4f;                 // 캐릭터 머리 위 ~ 닉네임 간격(기본 몸체 2.0 / 닉네임 2.4와 동일)
    private const string BodyName = "CustomBody";

    private static BlockCharacterApplier _inst;
    private static Material _mat;

    private NetAvatar _applied;
    private bool _dirty = true;
    private float _origCanvasY;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (_inst != null) return;
        var go = new GameObject("BlockCharacterApplier");
        DontDestroyOnLoad(go);
        _inst = go.AddComponent<BlockCharacterApplier>();
    }

    /// <summary>저장/전환 후 다음 프레임에 내 아바타를 다시 적용하라고 알린다.</summary>
    public static void Refresh()
    {
        if (_inst != null) _inst._dirty = true;
    }

    private void Update()
    {
        NetAvatar av = NetAvatar.Local;
        if (av == null) { _applied = null; return; }

        if (av != _applied)
        {
            _applied = av;
            _dirty = true;
            Transform c = FindCanvas(av);
            _origCanvasY = c != null ? c.localPosition.y : 0f;   // 새 아바타는 아직 기본 위치
        }
        if (!_dirty) return;
        _dirty = false;
        Apply(av);
    }

    private static Transform FindCanvas(NetAvatar av) => av.transform.Find("VisualRoot/NicknameCanvas");

    // 내 아바타: 저장 설정을 읽어 적용하고, 결과를 네트워크로 보낸다.
    private void Apply(NetAvatar av)
    {
        BlockCharacterData data = null;
        if (BlockCharacterData.UseCustom)
        {
            try { data = BlockCharacterData.LoadSaved(); } catch { data = null; }
        }
        if (data != null && data.Count == 0) data = null;

        if (!ApplyTo(av, data, _origCanvasY)) return;
        av.PublishCustomCharacter(data != null ? BlockCharacterPacker.Pack(data) : null);
    }

    /// <summary>
    /// 아바타 하나에 캐릭터를 적용한다(내 아바타와 상대 아바타 공용). data가 null이면 기본 캐릭터로 복구.
    /// origCanvasY는 기본 상태의 닉네임 캔버스 localY. 구조를 못 찾으면 false.
    /// </summary>
    public static bool ApplyTo(NetAvatar av, BlockCharacterData data, float origCanvasY)
    {
        Transform root = av.transform.Find("VisualRoot");
        Transform body = root != null ? root.Find("Body") : null;
        if (root == null || body == null)
        {
            Debug.LogWarning("[BlockCharacterApplier] NetAvatar 구조(VisualRoot/Body)를 찾지 못해 적용하지 않습니다.");
            return false;
        }

        Transform canvas = FindCanvas(av);
        Transform custom = root.Find(BodyName);
        var bodyRenderer = body.GetComponent<Renderer>();

        if (data == null || data.Count == 0)
        {
            if (custom != null) Destroy(custom.gameObject);
            if (bodyRenderer != null) bodyRenderer.enabled = true;
            if (canvas != null) SetY(canvas, origCanvasY);
            return true;
        }

        // 그려진 영역(가장 낮은/높은 줄, 좌우 범위)
        GetBounds(data, out int minX, out int maxX, out int minY, out int maxY);

        float bs = FitBlockSize(maxX - minX + 1, maxY - minY + 1);   // 작게 그려도 기본 캐릭터 크기에 맞춘다

        // 이전 CustomBody는 바로 치우고 새로 만든다(몸통 + 다리 구조가 바뀔 수 있다).
        if (custom != null)
        {
            custom.name = BodyName + "_old";
            custom.gameObject.SetActive(false);
            Destroy(custom.gameObject);
        }
        var cgo = new GameObject(BodyName);
        cgo.layer = body.gameObject.layer;
        custom = cgo.transform;
        custom.SetParent(root, false);

        // 발바닥(가장 낮은 블록)이 아바타 원점(바닥)에 오고, 좌우는 그려진 영역 중앙에 맞춘다.
        custom.localScale = Vector3.one * bs;
        custom.localRotation = Quaternion.identity;
        custom.localPosition = FootOffset(minX, maxX, minY) * bs;

        // 다리(자동 감지)만 따로 움직이고, 나머지는 모두 몸통 메시 1개.
        BuildParts(data, custom, GetMaterial(), out Transform[] legTs, out float[] phases, out Mesh[] meshes, out _);
        cgo.AddComponent<BlockCharacterLegs>().Init(legTs, phases, meshes);   // 다리가 없어도 메시 정리용으로 붙인다
        if (bodyRenderer != null) bodyRenderer.enabled = false;
        if (canvas != null) SetY(canvas, (maxY + 1 - minY) * bs + NameGap);
        return true;
    }

    /// <summary>그려진 영역(가장 낮은/높은 줄, 좌우 범위). 비어 있으면 false.</summary>
    public static bool GetBounds(BlockCharacterData data, out int minX, out int maxX, out int minY, out int maxY)
    {
        minX = int.MaxValue; maxX = int.MinValue; minY = int.MaxValue; maxY = int.MinValue;
        for (int y = 0; y < BlockCharacterData.Height; y++)
            for (int x = 0; x < BlockCharacterData.Width; x++)
                if (data.IsFilled(x, y))
                {
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                }
        return maxX >= minX;
    }

    /// <summary>발바닥(가장 낮은 블록)이 원점 높이에 오고 좌우는 그려진 영역 중앙에 오도록 하는 로컬 위치(블록 1칸 = 1 기준).</summary>
    public static Vector3 FootOffset(int minX, int maxX, int minY) =>
        new Vector3(-(BlockCharacterData.Width * 0.5f - 0.5f - (minX + maxX) * 0.5f), BlockCharacterData.CenterY - minY, 0f);

    /// <summary>parent 아래에 몸통(Torso)과 다리(Leg_n) 부위를 만든다. 게임 안 적용과 제작 화면의 다리 미리보기가 같은 코드를 쓴다. 메시는 호출한 쪽이 Destroy한다.</summary>
    public static void BuildParts(BlockCharacterData data, Transform parent, Material mat, out Transform[] legTs, out float[] phases, out Mesh[] meshes, out bool estimated)
    {
        var legs = BlockLegDetector.Detect(data, out estimated);
        bool[] bodyMask = data.FilledMask();
        foreach (var leg in legs) foreach (int c in leg.Cells) bodyMask[c] = false;

        var list = new System.Collections.Generic.List<Mesh>();
        MakePart("Torso", parent, data.BuildPartMesh(bodyMask, Vector3.zero, new Mesh { name = "Torso" }), Vector3.zero, list, mat);

        legTs = new Transform[legs.Count];
        phases = new float[legs.Count];
        for (int i = 0; i < legs.Count; i++)
        {
            var mask = new bool[bodyMask.Length];
            foreach (int c in legs[i].Cells) mask[c] = true;
            Vector3 pivot = BlockCharacterData.GridToLocal(legs[i].Pivot);
            legTs[i] = MakePart("Leg_" + i, parent, data.BuildPartMesh(mask, pivot, new Mesh { name = "Leg_" + i }), pivot, list, mat);
            phases[i] = legs[i].Phase;
        }
        meshes = list.ToArray();
    }

    private static Transform MakePart(string name, Transform parent, Mesh mesh, Vector3 localPos, System.Collections.Generic.List<Mesh> meshes, Material mat)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        meshes.Add(mesh);
        return go.transform;
    }
    private static void SetY(Transform t, float y)
    {
        Vector3 p = t.localPosition;
        p.y = y;
        t.localPosition = p;
    }

    private static Material GetMaterial()
    {
        if (_mat != null) return _mat;
        var baseMat = Resources.Load<Material>("BlockCharacterUnlit");
        _mat = new Material(baseMat);
        _mat.SetTexture("_BaseMap", BlockCharacterData.CreatePaletteTexture());
        return _mat;
    }
}