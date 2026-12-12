using System.Collections.Generic;
using UnityEngine;

/// <summary>다리 1개. Cells 번호는 y * Width + x. Pivot은 격자 좌표(고관절 = 맨 윗줄 가운데의 위쪽 가장자리).</summary>
public sealed class BlockLeg
{
    public readonly List<int> Cells = new List<int>();
    public Vector2 Pivot;
    public float Phase;   // 라디안. 번갈아 반대 박자
}

/// <summary>
/// 정면 실루엣에서 다리만 자동으로 찾는다(팔/날개/꼬리는 찾지 않고 모두 몸통).
///  - 맨 아래 줄부터 위로, 가로로 2덩어리 이상이면서 새 덩어리가 늘어나지 않는 구간이 다리.
///  - 틈이 없고 키가 큰 모양이면 아래쪽을 반으로 나눠 다리 2개로 추정한다.
///  - 다리 구간 밖의 칸(떨어진 조각 포함)은 몸통. 떨어진 조각은 가장 가까운 칸의 부위에 붙는다.
/// 실루엣만 보므로 틀릴 수 있다. 다리를 못 찾으면 빈 목록(몸 전체가 정적).
/// </summary>
public static class BlockLegDetector
{
    private const int W = BlockCharacterData.Width;
    private const int H = BlockCharacterData.Height;

    public static List<BlockLeg> Detect(BlockCharacterData d, out bool estimated)
    {
        estimated = false;
        var legs = new List<BlockLeg>();
        if (d == null || d.Count == 0) return legs;

        bool[] filled = d.FilledMask();
        var comps = Components(filled, true);
        int mainIdx = 0;
        for (int i = 1; i < comps.Count; i++) if (comps[i].Count > comps[mainIdx].Count) mainIdx = i;
        var inMain = new bool[W * H];
        foreach (int c in comps[mainIdx]) inMain[c] = true;

        int minY = H, maxY = -1, bx0 = W, bx1 = -1;
        foreach (int c in comps[mainIdx])
        {
            int x = c % W, y = c / W;
            if (y < minY) minY = y; if (y > maxY) maxY = y;
            if (x < bx0) bx0 = x; if (x > bx1) bx1 = x;
        }

        var groups = new List<List<int>>();
        int legTop = minY - 1, prevRuns = 0;
        for (int y = minY; y <= maxY; y++)
        {
            int r = RunCount(inMain, y);
            if (r < 2 || (y > minY && r > prevRuns)) break;
            legTop = y; prevRuns = r;
        }

        if (legTop - minY + 1 >= 2 && legTop < maxY)
        {
            var legMask = new bool[W * H];
            foreach (int c in comps[mainIdx]) if (c / W <= legTop) legMask[c] = true;
            groups = Components(legMask, true);   // 8방향: 대각선으로만 닿은 칸도 같은 다리로 묶어 함께 움직인다
        }
        else
        {
            int height = maxY - minY + 1, width = bx1 - bx0 + 1;
            if (height >= 6 && height >= Mathf.CeilToInt(width * 1.2f))
            {
                int top = minY + Mathf.Max(2, Mathf.RoundToInt(height * 0.35f)) - 1;
                int x0 = W, x1 = -1;
                foreach (int c in comps[mainIdx]) if (c / W <= top) { x0 = Mathf.Min(x0, c % W); x1 = Mathf.Max(x1, c % W); }
                if (x1 > x0)
                {
                    int splitX = (x0 + x1) / 2;
                    var left = new List<int>(); var right = new List<int>();
                    foreach (int c in comps[mainIdx]) if (c / W <= top) (c % W <= splitX ? left : right).Add(c);
                    if (left.Count > 0 && right.Count > 0) { groups.Add(left); groups.Add(right); estimated = true; }
                }
            }
        }
        if (groups.Count == 0) return legs;

        var legOf = new int[W * H];
        for (int i = 0; i < legOf.Length; i++) legOf[i] = -1;
        for (int g = 0; g < groups.Count; g++) foreach (int c in groups[g]) legOf[c] = g;

        // 떨어진 조각: 가장 가까운 본체 칸이 다리면 그 다리에 붙인다.
        for (int i = 0; i < comps.Count; i++)
        {
            if (i == mainIdx) continue;
            foreach (int c in comps[i])
            {
                int best = -1, bestDist = int.MaxValue;
                foreach (int m in comps[mainIdx])
                {
                    int dist = Mathf.Abs(m % W - c % W) + Mathf.Abs(m / W - c / W);
                    if (dist < bestDist) { bestDist = dist; best = m; }
                }
                if (legOf[best] >= 0) groups[legOf[best]].Add(c);
            }
        }

        foreach (var cells in groups)
        {
            var leg = new BlockLeg();
            leg.Cells.AddRange(cells);
            int ty = -1;
            foreach (int c in cells) ty = Mathf.Max(ty, c / W);
            float sx = 0f; int n = 0;
            foreach (int c in cells) if (c / W == ty) { sx += c % W; n++; }
            leg.Pivot = new Vector2(sx / n, ty + 0.5f);
            legs.Add(leg);
        }
        legs.Sort((a, b) => a.Pivot.x.CompareTo(b.Pivot.x));
        for (int i = 0; i < legs.Count; i++) legs[i].Phase = (i % 2) * Mathf.PI;
        return legs;
    }

    private static int RunCount(bool[] mask, int y)
    {
        int n = 0; bool prev = false;
        for (int x = 0; x < W; x++)
        {
            bool cur = mask[y * W + x];
            if (cur && !prev) n++;
            prev = cur;
        }
        return n;
    }

    private static List<List<int>> Components(bool[] mask, bool eight)
    {
        var result = new List<List<int>>();
        var seen = new bool[mask.Length];
        var queue = new Queue<int>();
        for (int s = 0; s < mask.Length; s++)
        {
            if (!mask[s] || seen[s]) continue;
            var list = new List<int>();
            seen[s] = true; queue.Enqueue(s);
            while (queue.Count > 0)
            {
                int c = queue.Dequeue();
                list.Add(c);
                int cx = c % W, cy = c / W;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if ((dx == 0 && dy == 0) || (!eight && dx != 0 && dy != 0)) continue;
                        int nx = cx + dx, ny = cy + dy;
                        if (nx < 0 || nx >= W || ny < 0 || ny >= H) continue;
                        int n = ny * W + nx;
                        if (mask[n] && !seen[n]) { seen[n] = true; queue.Enqueue(n); }
                    }
            }
            result.Add(list);
        }
        return result;
    }
}

/// <summary>
/// 다리 Transform을 이동 속도에 맞춰 앞뒤로 흔든다(걷기/뛰기), 공중이면 다리를 접는다(점프). 멈추면 제자리로 돌아온다.
/// 아바타의 실제 이동은 건드리지 않고 다리의 로컬 회전만 바꾼다. 속도는 월드 위치 변화에서 계산하므로
/// 내 아바타와 다른 사람의 아바타에 똑같이 쓸 수 있다. 블록별 Rigidbody/Joint/Collider 없음.
/// </summary>
[DefaultExecutionOrder(200)]
public sealed class BlockCharacterLegs : MonoBehaviour
{
    private const float MaxSwing = 55f;        // 도 (달리기)
    private const float FullSwingSpeed = 5f;   // m/s. 이 속도 이상이면 최대로 흔든다(걷기 4, 달리기 7)
    private const float IdleSpeed = 0.3f;
    private const float AirSpeedY = 1.5f;      // m/s. 이 이상 위/아래로 움직이면 공중

    private Transform[] _legs;
    private float[] _phase;
    private Mesh[] _meshes;
    private Vector3 _last;
    private bool _init;
    private float _speed, _amp, _air, _cycle;

    public int LegCount => _legs == null ? 0 : _legs.Length;
    public float CurrentAmplitude => _amp;

    public void Init(Transform[] legs, float[] phase, Mesh[] meshes)
    {
        _legs = legs; _phase = phase; _meshes = meshes;
    }

    private void LateUpdate()
    {
        if (_legs == null || _legs.Length == 0) return;
        float dt = Time.deltaTime;
        if (dt <= 1e-5f) return;   // 메뉴로 timeScale 0이면 그대로 멈춘다

        Vector3 p = transform.position;
        if (!_init) { _last = p; _init = true; return; }
        Vector3 v = (p - _last) / dt;
        _last = p;
        float planar = new Vector2(v.x, v.z).magnitude;
        if (planar > 40f) { _speed = 0f; return; }   // 순간이동(씬 전환/스폰)은 움직임으로 보지 않는다

        float k = 1f - Mathf.Exp(-12f * dt);
        _speed = Mathf.Lerp(_speed, planar, k);
        _air = Mathf.Lerp(_air, Mathf.Abs(v.y) > AirSpeedY ? 1f : 0f, 1f - Mathf.Exp(-16f * dt));
        float targetAmp = _speed < IdleSpeed ? 0f : MaxSwing * Mathf.Clamp01(_speed / FullSwingSpeed);
        _amp = Mathf.Lerp(_amp, targetAmp, k);
        _cycle += Mathf.Clamp(_speed * 2.5f, 0f, 18f) * dt;

        Pose(_legs, _phase, _amp, _cycle, _air);
    }

    /// <summary>다리 회전을 한 번에 정한다. 게임 안(속도 기반)과 제작 화면의 다리 미리보기가 같은 식을 쓴다.</summary>
    public static void Pose(Transform[] legs, float[] phase, float amp, float cycle, float air)
    {
        for (int i = 0; i < legs.Length; i++)
        {
            if (legs[i] == null) continue;
            float swing = amp * Mathf.Sin(cycle + phase[i]);
            float tuck = Mathf.Cos(phase[i]) > 0f ? -35f : -12f;   // 점프: 앞으로 접기
            legs[i].localRotation = Quaternion.Euler(Mathf.Lerp(swing, tuck, air), 0f, 0f);
        }
    }

    private void OnDestroy()
    {
        if (_meshes == null) return;
        foreach (var m in _meshes) if (m != null) Destroy(m);
    }
}