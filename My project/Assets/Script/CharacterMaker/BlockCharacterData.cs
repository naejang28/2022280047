using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 블록 캐릭터 데이터 (정면 그리드 20x20, 깊이는 항상 블록 1개). 블록마다 앞면 색, 뒷면 색(팔레트 인덱스 0~15).
/// 옆면/윗면/아랫면은 저장하지 않고 앞면·뒷면 색에서 자동으로 채운다(앞쪽 절반은 앞면 색, 뒤쪽 절반은 뒷면 색).
///
/// 좌표: 그리드 (x, y)는 '정면에서 본' 왼쪽 아래가 (0,0). 로컬 공간에서 캐릭터는 +Z 방향을 본다.
///   로컬 위치 = ( 9.5 - x, y + 0.5 - 10, 0 )   → 정면에서 본 화면 오른쪽 = x 증가.
/// 직렬화(v3): [버전][개수] + 블록당 [x][y][앞색][뒷색] = 4바이트 (최대 200개 = 802바이트).
/// </summary>
public sealed class BlockCharacterData
{
    public const int Width = 18;
    public const int Height = 18;
    public const int MaxBlocks = Width * Height;   // 격자를 꽉 채울 수 있다
    public const int PaletteSize = 16;
    public const float CenterY = Height * 0.5f;
    public const byte Version = 4;                  // v4: 개수 2바이트. v3(개수 1바이트)는 읽기만 호환

    /// <summary>메시용 면 방향. 로컬 법선: +Z, -Z, +X, -X, +Y, -Y</summary>
    public enum Face { Front = 0, Back = 1, Right = 2, Left = 3, Top = 4, Bottom = 5 }

    public static readonly Vector3[] Normals =
    {
        Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down
    };

    public static readonly Color32[] Palette =
    {
        new Color32(240, 240, 240, 255), new Color32(170, 170, 170, 255), new Color32(80, 80, 85, 255), new Color32(25, 25, 30, 255),
        new Color32(220, 50, 50, 255),   new Color32(240, 140, 40, 255),  new Color32(245, 215, 60, 255), new Color32(150, 210, 70, 255),
        new Color32(40, 150, 70, 255),   new Color32(50, 190, 190, 255),  new Color32(90, 160, 240, 255), new Color32(50, 80, 200, 255),
        new Color32(140, 80, 200, 255),  new Color32(240, 130, 180, 255), new Color32(130, 85, 50, 255),  new Color32(240, 200, 160, 255),
    };

    private const string PrefKey = "BlockCharacter.v3";

    private readonly bool[] _filled = new bool[Width * Height];
    private readonly byte[] _colors = new byte[Width * Height];       // 앞면 색
    private readonly byte[] _backColors = new byte[Width * Height];   // 뒷면 색

    public int Count { get; private set; }

    // ───────────────────────── 편집 ─────────────────────────

    private static int Idx(int x, int y) => y * Width + x;
    public static bool InRange(int x, int y) => x >= 0 && x < Width && y >= 0 && y < Height;

    public bool IsFilled(int x, int y) => InRange(x, y) && _filled[Idx(x, y)];

    public byte GetColor(int x, int y, bool back = false) => back ? _backColors[Idx(x, y)] : _colors[Idx(x, y)];

    /// <summary>블록을 놓는다. 범위 밖/중복/최대 개수 초과/잘못된 색이면 false.</summary>
    public bool Add(int x, int y, int color)
    {
        if (!InRange(x, y) || _filled[Idx(x, y)] || Count >= MaxBlocks || color < 0 || color >= PaletteSize) return false;
        _filled[Idx(x, y)] = true;
        _colors[Idx(x, y)] = (byte)color;
        _backColors[Idx(x, y)] = (byte)color;     // 새 블록은 앞/뒤 같은 색으로 시작
        Count++;
        return true;
    }

    public bool Remove(int x, int y)
    {
        if (!IsFilled(x, y)) return false;
        _filled[Idx(x, y)] = false;
        Count--;
        return true;
    }

    /// <summary>블록의 한 면(앞면 또는 뒷면)만 칠한다. 이미 같은 색이면 false(다시 만들 필요 없음).</summary>
    public bool Paint(int x, int y, int color, bool back)
    {
        if (!IsFilled(x, y) || color < 0 || color >= PaletteSize) return false;
        var arr = back ? _backColors : _colors;
        if (arr[Idx(x, y)] == color) return false;
        arr[Idx(x, y)] = (byte)color;
        return true;
    }

    public void Clear()
    {
        Array.Clear(_filled, 0, _filled.Length);
        Count = 0;
    }

    // ───────────────────────── 좌표 변환 ─────────────────────────

    public static Vector3 CellCenter(int x, int y) => new Vector3(Width * 0.5f - 0.5f - x, y + 0.5f - CenterY, 0f);

    /// <summary>로컬 점 → 그리드 칸. 범위 밖이어도 값은 돌려주므로 InRange로 확인한다.</summary>
    public static void CellFromLocal(Vector3 p, out int x, out int y)
    {
        x = Mathf.RoundToInt(Width * 0.5f - 0.5f - p.x);
        y = Mathf.FloorToInt(p.y + CenterY);
    }

    // ───────────────────────── 직렬화 ─────────────────────────

    public byte[] ToBytes()
    {
        var buf = new byte[3 + Count * 4];
        buf[0] = Version;
        buf[1] = (byte)(Count & 0xFF);
        buf[2] = (byte)(Count >> 8);
        int o = 3;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                if (!_filled[Idx(x, y)]) continue;
                buf[o++] = (byte)x;
                buf[o++] = (byte)y;
                buf[o++] = _colors[Idx(x, y)];
                buf[o++] = _backColors[Idx(x, y)];
            }
        return buf;
    }

    /// <summary>잘못된 데이터(버전/길이/범위/색/중복)는 null. 네트워크로 받은 데이터도 이 검증을 거친다.</summary>
    public static BlockCharacterData FromBytes(byte[] b)
    {
        if (b == null || b.Length < 2) return null;
        int hdr, n;
        if (b[0] == Version) { if (b.Length < 3) return null; hdr = 3; n = b[1] | (b[2] << 8); }
        else if (b[0] == 3) { hdr = 2; n = b[1]; }   // 구버전(개수 1바이트)
        else return null;
        if (n > MaxBlocks || b.Length != hdr + n * 4) return null;

        var d = new BlockCharacterData();
        int o = hdr;
        for (int i = 0; i < n; i++)
        {
            int x = b[o++], y = b[o++], c = b[o++], bc = b[o++];
            if (!InRange(x, y) || c >= PaletteSize || bc >= PaletteSize || d._filled[Idx(x, y)]) return null;
            d._filled[Idx(x, y)] = true;
            d._colors[Idx(x, y)] = (byte)c;
            d._backColors[Idx(x, y)] = (byte)bc;
            d.Count++;
        }
        return d;
    }

    public string ToBase64() => Convert.ToBase64String(ToBytes());

    public static BlockCharacterData FromBase64(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        try { return FromBytes(Convert.FromBase64String(s)); }
        catch (FormatException) { return null; }
    }

    // 에디터가 PlayerPrefs(WebGL은 IndexedDB)에 저장한다.
    public static BlockCharacterData LoadSaved() => FromBase64(PlayerPrefs.GetString(PrefKey, ""));

    // 저장한 캐릭터를 내 아바타에 쓸지 여부(기본 꺼짐 = 기본 캐릭터). 저장 시 켜지고, 메뉴 버튼으로 전환.
    private const string UseKey = "BlockCharacter.use";
    public static bool UseCustom
    {
        get => PlayerPrefs.GetInt(UseKey, 0) == 1;
        set { PlayerPrefs.SetInt(UseKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    public static void SaveToPrefs(BlockCharacterData d)
    {
        PlayerPrefs.SetString(PrefKey, d.ToBase64());
        PlayerPrefs.Save();
    }

    // ───────────────────────── 메시 ─────────────────────────
    // 색은 셰이더 없이 팔레트 텍스처(17x4)의 UV로 고른다: 열 = 팔레트 인덱스(16열째 = 격자선), 행 = 면 방향별 밝기.

    public const int TexW = PaletteSize + 1;
    public const int TexH = 4;
    private static readonly int[] FaceRow = { 0, 0, 2, 2, 1, 3 };           // 앞/뒤, 좌/우, 위, 아래
    private static readonly float[] RowShade = { 1f, 0.86f, 0.72f, 0.58f };

    public static Texture2D CreatePaletteTexture()
    {
        var tex = new Texture2D(TexW, TexH, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "BlockPalette"
        };
        for (int r = 0; r < TexH; r++)
        {
            for (int c = 0; c < PaletteSize; c++)
            {
                Color col = Palette[c];
                tex.SetPixel(c, r, new Color(col.r * RowShade[r], col.g * RowShade[r], col.b * RowShade[r], 1f));
            }
            tex.SetPixel(PaletteSize, r, new Color(0.50f, 0.53f, 0.60f, 1f));
        }
        tex.Apply(false, false);
        return tex;
    }

    private static readonly List<Vector3> sVerts = new List<Vector3>();
    private static readonly List<Vector3> sNorms = new List<Vector3>();
    private static readonly List<Vector2> sUvs = new List<Vector2>();
    private static readonly List<int> sTris = new List<int>();

    /// <summary>
    /// 전체를 메시 1개로 만든다. inset &lt; 1이면 블록 사이에 틈(편집용), 1이면 꽉 채우고 가려진 면은 생략한다.
    /// </summary>
    public Mesh BuildMesh(float inset, Mesh mesh) => BuildInternal(inset, mesh, null, Vector3.zero);

    /// <summary>부위 메시: mask가 true인 칸만, pivot(로컬 좌표)을 원점으로 꽉 채워 만든다(다리 분리용).</summary>
    public Mesh BuildPartMesh(bool[] mask, Vector3 pivot, Mesh mesh) => BuildInternal(1f, mesh, mask, pivot);

    /// <summary>채워진 칸 복사본(번호 = y * Width + x).</summary>
    public bool[] FilledMask() { var m = new bool[Width * Height]; Array.Copy(_filled, m, m.Length); return m; }

    /// <summary>격자 좌표(칸 중심 단위, 소수 가능) -> 로컬 좌표. 칸 (x,y)의 중심은 CellCenter(x,y)와 같다.</summary>
    public static Vector3 GridToLocal(Vector2 g) => new Vector3(Width * 0.5f - 0.5f - g.x, g.y + 0.5f - CenterY, 0f);

    private Mesh BuildInternal(float inset, Mesh mesh, bool[] mask, Vector3 pivot)
    {
        sVerts.Clear(); sNorms.Clear(); sUvs.Clear(); sTris.Clear();
        float h = 0.5f * inset;
        bool cull = inset >= 0.999f;
        bool[] src = mask ?? _filled;

        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                if (!src[Idx(x, y)]) continue;
                Vector3 c = CellCenter(x, y) - pivot;
                for (int f = 0; f < 6; f++)
                {
                    if (cull && Neighbor(src, x, y, (Face)f)) continue;
                    AddFace(c, f, h, _colors[Idx(x, y)], _backColors[Idx(x, y)]);
                }
            }

        if (mesh == null) mesh = new Mesh { name = "BlockCharacter" };
        mesh.Clear();
        mesh.SetVertices(sVerts);
        mesh.SetNormals(sNorms);
        mesh.SetUVs(0, sUvs);
        mesh.SetTriangles(sTris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static bool Has(bool[] src, int x, int y) => InRange(x, y) && src[Idx(x, y)];

    private static bool Neighbor(bool[] src, int x, int y, Face f)
    {
        switch (f)
        {
            case Face.Right: return Has(src, x - 1, y);   // +X = x 감소 방향
            case Face.Left: return Has(src, x + 1, y);
            case Face.Top: return Has(src, x, y + 1);
            case Face.Bottom: return Has(src, x, y - 1);
            default: return false;                         // 앞/뒤는 한 겹이라 가려지지 않는다
        }
    }

    // 앞/뒤 면은 해당 색 1장. 옆/위/아래 면은 z=0에서 반으로 나눠 앞쪽 절반은 앞면 색, 뒤쪽 절반은 뒷면 색으로 채운다.
    private static void AddFace(Vector3 center, int f, float h, int frontColor, int backColor)
    {
        if (f == (int)Face.Front) AddQuad(center, f, h, frontColor, 0);
        else if (f == (int)Face.Back) AddQuad(center, f, h, backColor, 0);
        else
        {
            AddQuad(center, f, h, frontColor, 1);
            AddQuad(center, f, h, backColor, -1);
        }
    }

    // half: 0 = 전체, 1 = z>=0 쪽 절반(앞), -1 = z<=0 쪽 절반(뒤)
    private static void AddQuad(Vector3 center, int f, float h, int color, int half)
    {
        Vector3 n = Normals[f];
        Vector3 u, v;
        if (f < 2) { u = Vector3.right; v = Vector3.up; }
        else if (f < 4) { u = Vector3.forward; v = Vector3.up; }
        else { u = Vector3.right; v = Vector3.forward; }

        Vector3 m = center + n * h;
        Vector3 p0 = m + (-u - v) * h, p1 = m + (-u + v) * h, p2 = m + (u + v) * h, p3 = m + (u - v) * h;
        if (half != 0)
        {
            p0 = ClampZ(p0, center.z, half); p1 = ClampZ(p1, center.z, half);
            p2 = ClampZ(p2, center.z, half); p3 = ClampZ(p3, center.z, half);
        }

        int b = sVerts.Count;
        sVerts.Add(p0); sVerts.Add(p1); sVerts.Add(p2); sVerts.Add(p3);
        var uv = new Vector2((color + 0.5f) / TexW, (FaceRow[f] + 0.5f) / TexH);
        for (int i = 0; i < 4; i++) { sNorms.Add(n); sUvs.Add(uv); }

        // 법선 방향이 바깥을 향하도록 감는 순서를 계산으로 정한다.
        if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), n) >= 0f)
        { sTris.Add(b); sTris.Add(b + 1); sTris.Add(b + 2); sTris.Add(b); sTris.Add(b + 2); sTris.Add(b + 3); }
        else
        { sTris.Add(b); sTris.Add(b + 2); sTris.Add(b + 1); sTris.Add(b); sTris.Add(b + 3); sTris.Add(b + 2); }
    }

    private static Vector3 ClampZ(Vector3 p, float centerZ, int half)
    {
        p.z = half > 0 ? Mathf.Max(p.z, centerZ) : Mathf.Min(p.z, centerZ);
        return p;
    }

    /// <summary>z=0 평면의 격자선(편집 보조). 블록 사이 틈과 빈 칸에서 보인다.</summary>
    public static Mesh BuildGridMesh()
    {
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var idx = new List<int>();
        float hw = Width * 0.5f;

        void Line(Vector3 a, Vector3 b)
        {
            idx.Add(verts.Count); idx.Add(verts.Count + 1);
            verts.Add(a); verts.Add(b);
            var uv = new Vector2((PaletteSize + 0.5f) / TexW, 0.5f / TexH);
            uvs.Add(uv); uvs.Add(uv);
        }

        for (int i = 0; i <= Width; i++) Line(new Vector3(hw - i, -CenterY, 0f), new Vector3(hw - i, CenterY, 0f));
        for (int j = 0; j <= Height; j++) Line(new Vector3(-hw, j - CenterY, 0f), new Vector3(hw, j - CenterY, 0f));

        var mesh = new Mesh { name = "BlockGrid" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetIndices(idx, MeshTopology.Lines, 0);
        mesh.RecalculateBounds();
        return mesh;
    }
}
