// Builds the lava skin mesh for one level renderer from its real triangles:
// upward triangles → connected pieces → small pieces dropped → split and raised by height noise
// → curtains that run over real drop-offs and hug the side faces below.

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheFloorIsLava.Lava;

internal struct SkinSettings
{
    public float MinUpDot;      // cos(max tilt)
    public float Lift;          // meters above the source surface
    public float HeightNoise;   // meters of extra noise height on top of Lift
    public float CurtainLength; // meters; 0 = no curtains
    public float MinPieceArea;  // m²; smaller pieces are skipped unless long
    public float MinPieceWidth; // meters; narrower pieces are skipped
    public Vector3 SafeCenter;  // no lava inside this sphere (starting floor)
    public float SafeRadius;    // 0 = off
}

/// <summary>
/// Builds lava skins. Each <see cref="LavaField"/> owns one builder; a build runs in steps
/// (<see cref="Build"/> is an iterator) and pauses when the frame budget is used up.
/// </summary>
internal sealed class LavaPatchBuilder
{
    private const float MinTriangleArea = 1e-4f;
    private const float WeldStep = 0.004f;
    private const float TargetEdge = 0.6f;       // split pieces until edges are about this long
    private const int MaxSplitLevel = 3;         // 4^3 = 64 pieces per source triangle
    private const int MaxTrianglesPerSkin = 40000;
    private const float LongPiece = 2.5f;        // a piece this long counts as a beam, area does not matter
    private const float MinHeadroom = 1.3f;      // less free space above: nobody stands there, no lava
    private const float MinPropArea = 8f;        // decor props ("Prop_…") need this much top area
    private const float CurtainOut = 0.012f;     // gap between a curtain and the face behind it
    private const float CurtainColumn = 0.1f;    // meters between curtain columns
    private const float CurtainTile = 2f;        // curtain texture meters per tile
    private const float HugReach = 0.45f;        // how far out a curtain looks for a side face
    private const float PushReach = 1.2f;        // how far out a curtain looks for the outer face of a solid it is in
    private static readonly RaycastHit[] DownHits = new RaycastHit[16];

    // Reused per build to avoid garbage.
    private readonly List<Vector3> Cand = new();
    private readonly List<int> Parent = new();
    private readonly Dictionary<Vector3Int, int> VertOwner = new();
    private readonly Dictionary<(Vector3Int, Vector3Int), int> CandEdges = new();
    private readonly Dictionary<int, Piece> Pieces = new();
    private readonly List<Vector3> Sides = new();
    private readonly Dictionary<Vector2Int, List<int>> SideGrid = new();
    private readonly List<Vector3> WorldTris = new();
    private readonly List<Vector3> Verts = new();
    private readonly List<Vector2> Uvs = new();
    private readonly List<Color32> Colors = new();
    private readonly List<int> TopIdx = new();
    private readonly List<int> CurtainIdx = new();
    private readonly Dictionary<Vector3Int, int> Weld = new();
    private readonly Dictionary<long, int> EdgeUse = new();
    private readonly List<(int a, int b)> Edges = new();
    private readonly List<Vector3> Keys = new(); // unlifted world position per vertex
    private readonly Dictionary<int, int[]> PieceBest = new();
    private readonly Stack<List<int>> ListPool = new();
    private Bounds _bounds;
    private bool _hasBounds;
    private float _noise;
    private Transform? _src;
    private int _work;

    /// <summary>Stopwatch timestamp; a running build pauses after it.</summary>
    public long Deadline = long.MaxValue;

    /// <summary>The finished patch (or null) after <see cref="Build"/> ends.</summary>
    public LavaPatch? Result { get; private set; }

    private struct Piece
    {
        public float Area;
        public float Perimeter;
        public float MaxEdge;
        public int Count;
        public Vector3 Min;
        public Vector3 Max;
        public int Level;
    }

    /// <summary>Counters for the level report.</summary>
    public int PiecesSkipped { get; private set; }

    public void ResetCounters() => PiecesSkipped = 0;

    /// <summary>True every <paramref name="mask"/>+1 calls when the frame budget is used up.</summary>
    private bool Pause(int mask) => (++_work & mask) == 0 && System.Diagnostics.Stopwatch.GetTimestamp() > Deadline;



    /// <summary>
    /// Builds a <see cref="LavaPatch"/> under <paramref name="mr"/> in steps. Run it with MoveNext
    /// until it returns false; it pauses (returns true) when <see cref="Deadline"/> has passed.
    /// <see cref="Result"/> then holds the patch, or null when there is no large enough surface.
    /// </summary>
    public IEnumerator Build(MeshRenderer mr, MeshData data, int ownerId, SkinSettings s,
        List<(MeshRenderer, MeshData)>? neighbors = null)
    {
        Result = null;
        Cand.Clear();
        Sides.Clear();
        foreach (var list in SideGrid.Values)
        {
            list.Clear();
            ListPool.Push(list);
        }
        SideGrid.Clear();
        WorldTris.Clear();
        Verts.Clear();
        Uvs.Clear();
        Colors.Clear();
        TopIdx.Clear();
        CurtainIdx.Clear();
        Weld.Clear();
        EdgeUse.Clear();
        Edges.Clear();
        Keys.Clear();
        _noise = s.HeightNoise;

        var src = mr.transform;
        _src = src;
        // Static batches store world-space vertices in a shared combined mesh.
        var batched = mr.isPartOfStaticBatch;
        var toWorld = batched ? Matrix4x4.identity : src.localToWorldMatrix;
        var toLocal = src.worldToLocalMatrix;
        var flip = toWorld.determinant < 0f;
        var isProp = mr.name.StartsWith("Prop_", StringComparison.OrdinalIgnoreCase);

        var first = 0;
        var last = data.SubStart.Length - 1;
        if (batched)
        {
            first = mr.subMeshStartIndex;
            last = Mathf.Min(data.SubStart.Length - 1, first + mr.sharedMaterials.Length - 1);
        }

        // 1. Upward triangles become candidates; steep ones are kept as side faces for curtains.
        var pos = data.Positions;
        var tri = data.Triangles;
        for (var sub = first; sub <= last && sub >= 0; sub++)
        {
            var start = data.SubStart[sub];
            var end = start + data.SubCount[sub];
            for (var i = start; i + 2 < end; i += 3)
            {
                if (Pause(255))
                {
                    yield return null;
                    if (mr == null)
                        yield break;
                }
                var a = toWorld.MultiplyPoint3x4(pos[tri[i]]);
                var b = toWorld.MultiplyPoint3x4(pos[tri[i + 1]]);
                var c = toWorld.MultiplyPoint3x4(pos[tri[i + 2]]);
                // Unity front faces are clockwise, so the visible normal is (b - a) x (c - a).
                var n = Vector3.Cross(b - a, c - a);
                if (flip)
                    n = -n;
                var len = n.magnitude;
                if (len < MinTriangleArea * 2f)
                    continue;
                var up = n.y / len;
                if (up >= s.MinUpDot)
                {
                    Cand.Add(a);
                    Cand.Add(b);
                    Cand.Add(c);
                }
                else if (s.CurtainLength > 0.001f)
                {
                    // Store with the visible winding: (b - a) x (c - a) is the outside normal.
                    if (flip)
                        AddSide(a, c, b);
                    else
                        AddSide(a, b, c);
                }
            }
        }
        if (Cand.Count == 0)
            yield break;

        // 1b. Faces of the objects around and below (a frame, a band, a box under the plate):
        // curtains hug them and move out of them, so they do not cut through.
        if (neighbors != null && s.CurtainLength > 0.001f)
        {
            var mb = mr.bounds;
            var reach = s.CurtainLength * 4f + 0.5f;
            var region = new Bounds(mb.center + Vector3.down * (reach * 0.5f),
                mb.size + new Vector3(1.4f, reach + 0.6f, 1.4f));
            var copy = neighbors.ToArray(); // the list is reused by the next build
            foreach (var (other, od) in copy)
            {
                if (other == null)
                    continue;
                var nb = other.isPartOfStaticBatch;
                var m = nb ? Matrix4x4.identity : other.transform.localToWorldMatrix;
                var nflip = m.determinant < 0f;
                var f0 = nb ? other.subMeshStartIndex : 0;
                var f1 = nb ? Mathf.Min(od.SubStart.Length - 1, f0 + other.sharedMaterials.Length - 1) : od.SubStart.Length - 1;
                for (var sub = f0; sub <= f1 && sub >= 0; sub++)
                {
                    var start = od.SubStart[sub];
                    var end = start + od.SubCount[sub];
                    for (var i = start; i + 2 < end; i += 3)
                    {
                        if (Pause(255))
                        {
                            yield return null;
                            if (mr == null || other == null)
                                yield break;
                        }
                        var a = m.MultiplyPoint3x4(od.Positions[od.Triangles[i]]);
                        var b = m.MultiplyPoint3x4(od.Positions[od.Triangles[i + 1]]);
                        var c = m.MultiplyPoint3x4(od.Positions[od.Triangles[i + 2]]);
                        var tmin = Vector3.Min(a, Vector3.Min(b, c));
                        var tmax = Vector3.Max(a, Vector3.Max(b, c));
                        if (!region.Intersects(new Bounds((tmin + tmax) * 0.5f, tmax - tmin)))
                            continue;
                        var n = Vector3.Cross(b - a, c - a);
                        var len = n.magnitude;
                        if (len < MinTriangleArea * 2f)
                            continue;
                        if (nflip)
                            AddSide(a, c, b);
                        else
                            AddSide(a, b, c);
                    }
                }
            }
        }

        // 2. Connected pieces; skip the small and narrow ones (machine tops, sills, rails).
        var pieces = FindPieces();
        while (pieces.MoveNext())
        {
            yield return null;
            if (mr == null)
                yield break;
        }
        var lift = Vector3.up * s.Lift;
        var safeSq = s.SafeRadius * s.SafeRadius;
        _bounds = new Bounds();
        _hasBounds = false;

        var budget = MaxTrianglesPerSkin;
        foreach (var key in new List<int>(Pieces.Keys))
        {
            var p = Pieces[key];
            var size = p.Max - p.Min;
            var length = Mathf.Max(size.x, size.z);
            var width = p.Perimeter > 0f ? 2f * p.Area / p.Perimeter : 0f;
            var keep = width >= s.MinPieceWidth && (p.Area >= s.MinPieceArea || length >= LongPiece);
            // Machines and other decor ("Prop_…" in this game) are not floors, unless they are big.
            if (keep && isProp && p.Area < MinPropArea)
                keep = false;
            if (keep && !HasHeadroom(key))
                keep = false;
            if (!keep)
            {
                p.Level = -1;
                PiecesSkipped++;
            }
            else
            {
                // Same split level for the whole piece: shared edges split the same way, so no cracks.
                var level = 0;
                while (level < MaxSplitLevel && p.MaxEdge / (1 << level) > TargetEdge &&
                       p.Count * (1 << (2 * (level + 1))) <= budget)
                    level++;
                p.Level = s.HeightNoise > 0.0005f ? level : 0;
                budget = Mathf.Max(0, budget - p.Count * (1 << (2 * p.Level)));
            }
            Pieces[key] = p;
        }

        // 3. Emit kept triangles, split and raised.
        for (var t = 0; t < Cand.Count / 3; t++)
        {
            if (Pause(15))
            {
                yield return null;
                if (mr == null)
                    yield break;
            }
            var p = Pieces[Find(t)];
            if (p.Level < 0)
                continue;
            // The hit test needs only the source triangle; the split pieces only shape the mesh.
            WorldTris.Add(Cand[t * 3]);
            WorldTris.Add(Cand[t * 3 + 1]);
            WorldTris.Add(Cand[t * 3 + 2]);
            EmitSplit(Cand[t * 3], Cand[t * 3 + 1], Cand[t * 3 + 2], 1 << p.Level, lift, toLocal, s, safeSq);
        }

        if (TopIdx.Count == 0)
            yield break;

        if (s.CurtainLength > 0.001f)
        {
            var curtains = AddCurtains(s, toLocal);
            while (curtains.MoveNext())
            {
                yield return null;
                if (mr == null)
                    yield break;
            }
        }

        var mesh = new Mesh { name = "TheFloorIsLava_Skin" };
        if (Verts.Count > 65000)
            mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(Verts);
        mesh.SetUVs(0, Uvs);
        mesh.SetColors(Colors);
        mesh.subMeshCount = 4;
        mesh.SetTriangles(TopIdx, 0, false);
        mesh.SetTriangles(CurtainIdx, 1, false);
        mesh.SetTriangles(TopIdx, 2, false);
        mesh.SetTriangles(CurtainIdx, 3, false);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(markNoLongerReadable: true);

        var go = new GameObject("TheFloorIsLava_Skin");
        go.layer = mr.gameObject.layer;
        go.transform.SetParent(src, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        r.allowOcclusionWhenDynamic = false;
        ApplyMaterials(r);

        var patch = go.AddComponent<LavaPatch>();
        patch.Init(ownerId, mesh, r, mr, WorldTris, _bounds);
        Result = patch;
    }

    /// <summary>Submeshes: 0 crust, 1 curtain, 2 top glow, 3 curtain glow.</summary>
    public static void ApplyMaterials(MeshRenderer r)
    {
        var crust = LavaMaterials.GetCrust();
        if (crust == null)
        {
            r.enabled = false;
            return;
        }
        var curtain = LavaMaterials.GetCurtain() ?? crust;
        var glow = LavaMaterials.GetGlow();
        var curtainGlow = LavaMaterials.GetCurtainGlow();
        r.sharedMaterials = glow != null && curtainGlow != null
            ? new[] { crust, curtain, glow, curtainGlow }
            : new[] { crust, curtain };
    }

    // ---- pieces --------------------------------------------------------------------------

    private static Vector3Int Key(Vector3 p) => new(
        Mathf.RoundToInt(p.x / WeldStep), Mathf.RoundToInt(p.y / WeldStep), Mathf.RoundToInt(p.z / WeldStep));

    private int Find(int i)
    {
        while (Parent[i] != i)
        {
            Parent[i] = Parent[Parent[i]];
            i = Parent[i];
        }
        return i;
    }

    private void Union(int a, int b)
    {
        a = Find(a);
        b = Find(b);
        if (a != b)
            Parent[b] = a;
    }

    /// <summary>
    /// Groups candidate triangles that share a vertex, measures each group, and keeps its
    /// five largest triangles for the headroom test. Pauses when the frame budget is used up.
    /// </summary>
    private IEnumerator FindPieces()
    {
        var count = Cand.Count / 3;
        Parent.Clear();
        VertOwner.Clear();
        CandEdges.Clear();
        Pieces.Clear();
        PieceBest.Clear();
        for (var t = 0; t < count; t++)
            Parent.Add(t);

        for (var t = 0; t < count; t++)
        {
            if (Pause(255))
                yield return null;
            for (var k = 0; k < 3; k++)
            {
                var key = Key(Cand[t * 3 + k]);
                if (VertOwner.TryGetValue(key, out var other))
                    Union(t, other);
                else
                    VertOwner[key] = t;

                var e = EdgeKey(key, Key(Cand[t * 3 + (k + 1) % 3]));
                CandEdges.TryGetValue(e, out var used);
                CandEdges[e] = used + 1;
            }
        }

        for (var t = 0; t < count; t++)
        {
            if (Pause(255))
                yield return null;
            var a = Cand[t * 3];
            var b = Cand[t * 3 + 1];
            var c = Cand[t * 3 + 2];
            var root = Find(t);
            if (!Pieces.TryGetValue(root, out var p))
                p = new Piece { Min = a, Max = a };
            p.Count++;
            var area = Vector3.Cross(b - a, c - a).magnitude * 0.5f;
            p.Area += area;
            p.MaxEdge = Mathf.Max(p.MaxEdge, Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude)));
            p.Min = Vector3.Min(p.Min, Vector3.Min(a, Vector3.Min(b, c)));
            p.Max = Vector3.Max(p.Max, Vector3.Max(a, Vector3.Max(b, c)));
            for (var k = 0; k < 3; k++)
            {
                var u = Cand[t * 3 + k];
                var v = Cand[t * 3 + (k + 1) % 3];
                if (CandEdges[EdgeKey(Key(u), Key(v))] == 1)
                    p.Perimeter += (v - u).magnitude;
            }
            Pieces[root] = p;
            KeepLargest(root, t, area);
        }
    }

    /// <summary>Remembers the five largest triangles of a piece (slots hold t+1, 0 = empty).</summary>
    private void KeepLargest(int root, int t, float area)
    {
        if (!PieceBest.TryGetValue(root, out var best))
            PieceBest[root] = best = new int[5];
        var min = 0;
        for (var k = 0; k < 5; k++)
        {
            if (best[k] == 0)
            {
                best[k] = t + 1;
                return;
            }
            if (TriArea(best[k] - 1) < TriArea(best[min] - 1))
                min = k;
        }
        if (area > TriArea(best[min] - 1))
            best[min] = t + 1;
    }

    private float TriArea(int t)
    {
        var a = Cand[t * 3];
        return Vector3.Cross(Cand[t * 3 + 1] - a, Cand[t * 3 + 2] - a).magnitude * 0.5f;
    }

    /// <summary>
    /// True when a player fits on the piece: rays up from its largest triangles find
    /// at least <see cref="MinHeadroom"/> of free space over most of them.
    /// </summary>
    private bool HasHeadroom(int root)
    {
        if (!PieceBest.TryGetValue(root, out var best))
            return true;
        var n = 0;
        var blocked = 0;
        foreach (var slot in best)
        {
            if (slot == 0)
                continue;
            var t = slot - 1;
            n++;
            var c = (Cand[t * 3] + Cand[t * 3 + 1] + Cand[t * 3 + 2]) / 3f;
            if (Physics.Raycast(c + Vector3.up * 0.1f, Vector3.up, MinHeadroom, ~0, QueryTriggerInteraction.Ignore))
                blocked++;
        }
        return n == 0 || blocked * 5 < n * 3; // blocked over fewer than 60 %
    }

    private static (Vector3Int, Vector3Int) EdgeKey(Vector3Int a, Vector3Int b)
    {
        var aFirst = a.x < b.x || (a.x == b.x && (a.y < b.y || (a.y == b.y && a.z <= b.z)));
        return aFirst ? (a, b) : (b, a);
    }

    // ---- top surface ---------------------------------------------------------------------

    /// <summary>Splits a triangle into n×n pieces (same split on every shared edge) and adds them.</summary>
    private void EmitSplit(Vector3 a, Vector3 b, Vector3 c, int n, Vector3 lift, Matrix4x4 toLocal,
        in SkinSettings s, float safeSq)
    {
        var ab = (b - a) / n;
        var ac = (c - a) / n;
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n - i; j++)
            {
                var p0 = a + ab * i + ac * j;
                var p1 = p0 + ab;
                var p2 = p0 + ac;
                AddTopSafe(p0, p1, p2, lift, toLocal, s, safeSq);
                if (j < n - i - 1)
                    AddTopSafe(p1, p1 + ac, p2, lift, toLocal, s, safeSq);
            }
        }
    }

    private void AddTopSafe(Vector3 a, Vector3 b, Vector3 c, Vector3 lift, Matrix4x4 toLocal,
        in SkinSettings s, float safeSq)
    {
        if (safeSq > 0f && NearSphere(a, b, c, s.SafeCenter, s.SafeRadius))
            AddClipped(a, b, c, s.SafeCenter, safeSq, lift, toLocal, 0);
        else
            AddTop(a, b, c, lift, toLocal);
    }

    private void AddTop(Vector3 a, Vector3 b, Vector3 c, Vector3 lift, Matrix4x4 toLocal)
    {
        var ia = AddVertex(a, lift, toLocal);
        var ib = AddVertex(b, lift, toLocal);
        var ic = AddVertex(c, lift, toLocal);
        if (ia == ib || ib == ic || ia == ic)
            return;
        TopIdx.Add(ia);
        TopIdx.Add(ib);
        TopIdx.Add(ic);
        CountEdge(ia, ib);
        CountEdge(ib, ic);
        CountEdge(ic, ia);
        if (!_hasBounds)
        {
            _bounds = new Bounds(a, Vector3.zero);
            _hasBounds = true;
        }
        _bounds.Encapsulate(a);
        _bounds.Encapsulate(b);
        _bounds.Encapsulate(c);
    }

    /// <summary>
    /// Cuts a round lava-free spot (the run start) out of a triangle: splits the triangle
    /// into four until the pieces are small, then drops pieces whose center is inside.
    /// </summary>
    private void AddClipped(Vector3 a, Vector3 b, Vector3 c, Vector3 center, float radiusSq,
        Vector3 lift, Matrix4x4 toLocal, int depth)
    {
        var inA = (a - center).sqrMagnitude < radiusSq;
        var inB = (b - center).sqrMagnitude < radiusSq;
        var inC = (c - center).sqrMagnitude < radiusSq;
        if (inA && inB && inC)
            return;
        var r = Mathf.Sqrt(radiusSq);
        var maxEdge = Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude));
        if (depth >= 7 || maxEdge < 0.15f || !NearSphere(a, b, c, center, r))
        {
            if (((a + b + c) / 3f - center).sqrMagnitude >= radiusSq)
                AddTop(a, b, c, lift, toLocal);
            return;
        }
        var ab = (a + b) * 0.5f;
        var bc = (b + c) * 0.5f;
        var ca = (c + a) * 0.5f;
        AddClipped(a, ab, ca, center, radiusSq, lift, toLocal, depth + 1);
        AddClipped(ab, b, bc, center, radiusSq, lift, toLocal, depth + 1);
        AddClipped(ca, bc, c, center, radiusSq, lift, toLocal, depth + 1);
        AddClipped(ab, bc, ca, center, radiusSq, lift, toLocal, depth + 1);
    }

    /// <summary>True when the sphere touches the triangle (vertex inside, or an edge or the face passes near).</summary>
    private static bool NearSphere(Vector3 a, Vector3 b, Vector3 c, Vector3 center, float r)
    {
        var p = ClosestPointOnTriangle(center, a, b, c);
        return (p - center).sqrMagnitude < r * r;
    }

    private static Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        // Ericson, Real-Time Collision Detection, 5.1.5.
        var ab = b - a;
        var ac = c - a;
        var ap = p - a;
        var d1 = Vector3.Dot(ab, ap);
        var d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f) return a;
        var bp = p - b;
        var d3 = Vector3.Dot(ab, bp);
        var d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3) return b;
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        var d5 = Vector3.Dot(ab, cp);
        var d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6) return c;
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
        var va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
            return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
        var denom = 1f / (va + vb + vc);
        return a + ab * (vb * denom) + ac * (vc * denom);
    }

    /// <summary>Height noise 0..1 from world XZ: broad swells plus small ripples.</summary>
    private static float Height(Vector3 p)
    {
        var broad = Mathf.PerlinNoise(p.x * 0.35f + 31.7f, p.z * 0.35f + 7.3f);
        var ripple = Mathf.PerlinNoise(p.x * 1.6f + 3.1f, p.z * 1.6f + 19.4f);
        return Mathf.Clamp01(broad * 0.7f + ripple * 0.3f);
    }

    private int AddVertex(Vector3 world, Vector3 lift, Matrix4x4 toLocal)
    {
        var key = Key(world);
        if (Weld.TryGetValue(key, out var idx))
            return idx;
        idx = Verts.Count;
        var h = _noise > 0f ? Height(world) : 0f;
        Verts.Add(toLocal.MultiplyPoint3x4(world + lift + Vector3.up * (_noise * h)));
        Keys.Add(world + lift + Vector3.up * (_noise * h));
        Uvs.Add(LavaTexture.WorldToUv(world.x, world.z));
        // High crests are cooler (darker crust), low troughs glow: the relief shows on an unlit shader.
        var shade = (byte)Mathf.RoundToInt(Mathf.Lerp(255f, 150f, h));
        Colors.Add(new Color32(255, shade, (byte)Mathf.RoundToInt(shade * 0.92f), 255));
        Weld[key] = idx;
        return idx;
    }

    private void CountEdge(int a, int b)
    {
        var key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        if (EdgeUse.TryGetValue(key, out var n))
        {
            EdgeUse[key] = n + 1;
            return;
        }
        EdgeUse[key] = 1;
        Edges.Add((a, b));
    }

    // ---- curtains ------------------------------------------------------------------------

    private static Vector2Int Cell(float x, float z) => new(Mathf.FloorToInt(x * 2f), Mathf.FloorToInt(z * 2f));

    private void AddSide(Vector3 a, Vector3 b, Vector3 c)
    {
        var idx = Sides.Count / 3;
        Sides.Add(a);
        Sides.Add(b);
        Sides.Add(c);
        var min = Vector3.Min(a, Vector3.Min(b, c));
        var max = Vector3.Max(a, Vector3.Max(b, c));
        var c0 = Cell(min.x, min.z);
        var c1 = Cell(max.x, max.z);
        if ((c1.x - c0.x + 1) * (c1.y - c0.y + 1) > 1600)
            return; // huge wall triangles: curtains hang free in front of them
        for (var x = c0.x; x <= c1.x; x++)
        for (var z = c0.y; z <= c1.y; z++)
        {
            var cell = new Vector2Int(x, z);
            if (!SideGrid.TryGetValue(cell, out var list))
                SideGrid[cell] = list = ListPool.Count > 0 ? ListPool.Pop() : new List<int>(4);
            list.Add(idx);
        }
    }

    /// <summary>Nearest side face hit by a ray toward the surface (Möller–Trumbore).</summary>
    private bool HugSide(Vector3 origin, Vector3 dir, float reach, out Vector3 hit, out Vector3 normal)
    {
        hit = default;
        normal = default;
        var best = reach;
        var found = false;
        var end = origin + dir * reach;
        var c0 = Cell(Mathf.Min(origin.x, end.x), Mathf.Min(origin.z, end.z));
        var c1 = Cell(Mathf.Max(origin.x, end.x), Mathf.Max(origin.z, end.z));
        for (var x = c0.x; x <= c1.x; x++)
        for (var z = c0.y; z <= c1.y; z++)
        {
            if (!SideGrid.TryGetValue(new Vector2Int(x, z), out var list))
                continue;
            foreach (var i in list)
            {
                var a = Sides[i * 3];
                var e1 = Sides[i * 3 + 1] - a;
                var e2 = Sides[i * 3 + 2] - a;
                var pv = Vector3.Cross(dir, e2);
                var det = Vector3.Dot(e1, pv);
                if (Mathf.Abs(det) < 1e-8f)
                    continue;
                var inv = 1f / det;
                var tv = origin - a;
                var u = Vector3.Dot(tv, pv) * inv;
                if (u < 0f || u > 1f)
                    continue;
                var qv = Vector3.Cross(tv, e1);
                var v = Vector3.Dot(dir, qv) * inv;
                if (v < 0f || u + v > 1f)
                    continue;
                var t = Vector3.Dot(e2, qv) * inv;
                if (t <= 0f || t >= best)
                    continue;
                best = t;
                hit = origin + dir * t;
                normal = Vector3.Cross(e1, e2).normalized;
                if (Vector3.Dot(normal, dir) > 0f)
                    normal = -normal;
                found = true;
            }
        }
        return found;
    }

    /// <summary>
    /// Molten curtains along open edges that drop off (no floor right past the edge, no wall).
    /// A slow "flow" noise decides how much lava spills at each place: a short rolled lip where
    /// the flow is weak, a long overhanging sheet with tongues where it is strong.
    /// Each column rolls out over the rim, then follows the side face below or hangs free.
    /// </summary>
    private IEnumerator AddCurtains(SkinSettings s, Matrix4x4 toLocal)
    {
        const QueryTriggerInteraction ignore = QueryTriggerInteraction.Ignore;
        var safeSq = (s.SafeRadius + 0.3f) * (s.SafeRadius + 0.3f);
        // Vertex heights carry the lift and the noise; a floor counts as "just below" within 12 cm.
        var below = s.Lift + s.HeightNoise + 0.12f;
        // Rays must see the inside of mesh colliders: a ray that starts inside a solid then hits its
        // back face, so a curtain inside an object can be found and moved out.
        var backfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        foreach (var (a, b) in Edges)
        {
            if (Pause(7))
            {
                Physics.queriesHitBackfaces = backfaces;
                yield return null;
                Physics.queriesHitBackfaces = true;
            }
            var key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            if (EdgeUse[key] != 1)
                continue;

            var wa = Keys[a];
            var wb = Keys[b];
            var along = wb - wa;
            var edgeLen = along.magnitude;
            if (edgeLen < 0.02f)
                continue;
            var outward = Vector3.Cross(along / edgeLen, Vector3.up);
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.01f)
                continue;
            outward.Normalize();
            var mid = (wa + wb) * 0.5f;
            if (s.SafeRadius > 0f && (mid - s.SafeCenter).sqrMagnitude < safeSq)
                continue;

            // Solid material just past and under the edge: a wall or a thicker slab, no drop-off.
            // (A railing stands above the edge, so it does not stop the curtain.)
            if (Physics.CheckSphere(mid + outward * 0.07f + Vector3.down * (below + 0.05f), 0.03f, ~0, ignore))
                continue;
            // A floor just below the edge (a seam to the next floor, a small step): no curtain.
            if (FloorBelow(mid + outward * 0.1f + Vector3.up * 0.03f, below + 0.03f, out _))
                continue;

            var steps = Mathf.Clamp(Mathf.CeilToInt(edgeLen / CurtainColumn), 1, 32);
            var prev = -1;
            for (var k = 0; k <= steps; k++)
            {
                var top = Vector3.Lerp(wa, wb, k / (float)steps);
                // The skin edge can lie inside a solid (a raised rim, a box under the plate).
                // Move the start out to where the drop really begins; no such place: no column.
                if (!FindDropStart(top, outward, out top))
                {
                    prev = -1;
                    continue;
                }
                var flow = Flow(top);
                var length = s.CurtainLength * CurtainShape(top, flow);
                // Never through a floor below (the object's own lower parts do not count).
                if (FloorBelow(top + outward * 0.08f, length + 0.05f, out var floorDist))
                    length = Mathf.Max(0.05f, floorDist - 0.04f);
                var col = AddCurtainColumn(top, outward, length, flow, toLocal);
                if (prev >= 0)
                {
                    for (var r = 0; r < CurtainRows; r++)
                    {
                        var p0 = prev + r;
                        var c0 = col + r;
                        CurtainIdx.Add(p0);
                        CurtainIdx.Add(c0);
                        CurtainIdx.Add(p0 + 1);
                        CurtainIdx.Add(c0);
                        CurtainIdx.Add(c0 + 1);
                        CurtainIdx.Add(p0 + 1);
                    }
                }
                prev = col;
            }
        }
        Physics.queriesHitBackfaces = backfaces;
    }

    /// <summary>
    /// Nearest floor (an up-facing front face of another object) under <paramref name="from"/>
    /// within <paramref name="reach"/>. Back faces and the object's own parts do not count.
    /// </summary>
    private bool FloorBelow(Vector3 from, float reach, out float distance)
    {
        distance = float.MaxValue;
        var n = Physics.RaycastNonAlloc(from, Vector3.down, DownHits, reach, ~0, QueryTriggerInteraction.Ignore);
        for (var i = 0; i < n; i++)
        {
            var h = DownHits[i];
            if (h.normal.y > 0.3f && h.distance < distance && !IsOwn(h.collider))
                distance = h.distance;
        }
        return distance < float.MaxValue;
    }

    /// <summary>
    /// When <paramref name="p"/> is inside a solid, finds where the solid ends in the
    /// <paramref name="outward"/> direction: the first hit is then the back of its outer face.
    /// </summary>
    private static bool InsideSolid(Vector3 p, Vector3 outward, out Vector3 exit)
    {
        exit = p;
        if (!Physics.Raycast(p, outward, out var h, PushReach, ~0, QueryTriggerInteraction.Ignore))
            return false;
        if (Vector3.Dot(h.normal, outward) <= 0.2f)
            return false; // a front face ahead: p is outside
        exit = h.point;
        return true;
    }

    /// <summary>
    /// When <paramref name="p"/> is inside the skin's own mesh (behind a band, inside a slanted
    /// underside), finds the outer face in the <paramref name="outward"/> direction. The mesh is used,
    /// not physics, because colliders are often simpler than the visible mesh.
    /// </summary>
    private bool InsideMesh(Vector3 p, Vector3 outward, out Vector3 exit)
    {
        exit = p;
        if (!NearestFace(p, outward, PushReach, out var hit, out var outsideNormal))
            return false;
        if (Vector3.Dot(outsideNormal, outward) <= 0.1f)
            return false; // the face ahead looks at p: p is outside
        exit = hit;
        // A second wall right behind (a thin shell): go on to the last outer face.
        for (var k = 0; k < 3 && NearestFace(exit + outward * 0.005f, outward, PushReach, out var next, out var n2) &&
                        Vector3.Dot(n2, outward) > 0.1f && (next - hit).sqrMagnitude < 0.25f; k++)
            exit = next;
        return true;
    }

    /// <summary>
    /// Finds where a curtain can start: the first place out from the skin edge where a ray down does
    /// not start inside a solid (its first hit is not the back of a downward face). The search uses the
    /// faces of the object and of its neighbors.
    /// </summary>
    private bool FindDropStart(Vector3 top, Vector3 outward, out Vector3 start)
    {
        for (var d = 0.02f; d <= PushReach; d += 0.04f)
        {
            start = top + outward * d;
            if (!NearestFace(start, Vector3.down, 6f, out _, out var n) || n.y > -0.3f)
            {
                start = top + outward * Mathf.Max(0f, d - 0.02f);
                if (d > 0.03f)
                    start += outward * (CurtainOut + 0.02f); // past the rim corner
                return true;
            }
        }
        start = top;
        return false;
    }

    /// <summary>Nearest side face along a ray, with its real (outside) normal.</summary>
    private bool NearestFace(Vector3 origin, Vector3 dir, float reach, out Vector3 hit, out Vector3 normal)
    {
        hit = default;
        normal = default;
        var best = reach;
        var found = false;
        var end = origin + dir * reach;
        var c0 = Cell(Mathf.Min(origin.x, end.x), Mathf.Min(origin.z, end.z));
        var c1 = Cell(Mathf.Max(origin.x, end.x), Mathf.Max(origin.z, end.z));
        for (var x = c0.x; x <= c1.x; x++)
        for (var z = c0.y; z <= c1.y; z++)
        {
            if (!SideGrid.TryGetValue(new Vector2Int(x, z), out var list))
                continue;
            foreach (var i in list)
            {
                var a = Sides[i * 3];
                var e1 = Sides[i * 3 + 1] - a;
                var e2 = Sides[i * 3 + 2] - a;
                var pv = Vector3.Cross(dir, e2);
                var det = Vector3.Dot(e1, pv);
                if (Mathf.Abs(det) < 1e-8f)
                    continue;
                var inv = 1f / det;
                var tv = origin - a;
                var u = Vector3.Dot(tv, pv) * inv;
                if (u < 0f || u > 1f)
                    continue;
                var qv = Vector3.Cross(tv, e1);
                var v = Vector3.Dot(dir, qv) * inv;
                if (v < 0f || u + v > 1f)
                    continue;
                var t = Vector3.Dot(e2, qv) * inv;
                if (t <= 0.002f || t >= best)
                    continue;
                best = t;
                hit = origin + dir * t;
                normal = Vector3.Cross(e1, e2).normalized;
                found = true;
            }
        }
        return found;
    }

    /// <summary>True when the collider belongs to the object the skin is built for.</summary>
    private bool IsOwn(Collider c) =>
        _src != null && c != null && (c.transform == _src || c.transform.IsChildOf(_src) || _src.IsChildOf(c.transform));

    private const int CurtainRows = 8;
    private readonly float[] RowT = { 0f, 0.03f, 0.08f, 0.16f, 0.28f, 0.42f, 0.58f, 0.76f, 1f };
    private const float LipDrop = 0.09f;   // meters: the rim roll ends here
    private const float SettleDrop = 0.3f; // meters: below this the sheet keeps its gap

    /// <summary>Adds one curtain column (CurtainRows + 1 vertices) and returns the first index.</summary>
    private int AddCurtainColumn(Vector3 top, Vector3 outward, float length, float flow, Matrix4x4 toLocal)
    {
        var first = Verts.Count;
        var along = Vector3.Cross(Vector3.up, outward);
        var u = Vector3.Dot(top, along) / CurtainTile;
        var lip = 0.03f + 0.05f * flow;     // how far the rim roll sticks out
        var sheet = 0.015f + 0.025f * flow; // gap of the sheet in front of the face
        var baseXZ = top;                    // last face point (or the rim) the sheet hangs from
        for (var r = 0; r <= CurtainRows; r++)
        {
            var t = RowT[r];
            var drop = length * t;
            var offset = drop < LipDrop
                ? lip * Mathf.Sin(drop / LipDrop * Mathf.PI * 0.5f)
                : Mathf.Lerp(lip, sheet, Mathf.SmoothStep(0f, 1f, (drop - LipDrop) / (SettleDrop - LipDrop)));
            Vector3 p;
            if (r == 0)
            {
                p = top + Vector3.up * 0.005f;
            }
            else
            {
                var origin = top + outward * HugReach + Vector3.down * Mathf.Max(drop, 0.02f);
                // Hug a face below, but do not jump in under the rim (an I-beam web, a walkway frame).
                if (HugSide(origin, -outward, HugReach + 0.05f, out var hit, out var n) && n.y < 0.6f &&
                    Vector3.Dot(baseXZ - hit, outward) < 0.06f)
                {
                    p = hit + n * (CurtainOut + offset);
                    baseXZ = hit;
                }
                else
                {
                    // Nothing to hug: hang down from the last face point, with a slow sway.
                    var sway = (Mathf.PerlinNoise(u * 7.3f + 2.1f, drop * 1.3f + top.y) - 0.5f) * 0.08f *
                               Mathf.Clamp01(drop);
                    p = new Vector3(baseXZ.x, top.y - drop, baseXZ.z) + outward * (CurtainOut + offset + sway);
                }
            }
            if (r > 0 && (InsideMesh(p, outward, out var exit) || InsideSolid(p, outward, out exit)))
            {
                // Inside an object under the rim (a box beam, a walkway frame, a flange): move out in
                // front of its outer face and hang on from there, so the curtain runs down its outside.
                p = exit + outward * (CurtainOut + offset);
                p.y = top.y - drop;
                baseXZ = exit;
                if (r == 1)
                {
                    // The rim sticks out past the skin edge: lift the first row over its corner.
                    var corner = new Vector3(exit.x, top.y, exit.z) + Vector3.up * 0.03f;
                    Verts[first] = toLocal.MultiplyPoint3x4(Vector3.Lerp(top, corner, 0.5f) + Vector3.up * 0.02f);
                }
            }
            Verts.Add(toLocal.MultiplyPoint3x4(p));
            Uvs.Add(new Vector2(u, (top.y - p.y) / CurtainTile));
            // Hot and solid at the rim, darker lower down, fades out at the tip.
            var alpha = t < 0.72f ? 1f : Mathf.Lerp(1f, 0f, (t - 0.72f) / 0.28f);
            var g = (byte)Mathf.RoundToInt(Mathf.Lerp(240f, 165f, t));
            var bl = (byte)Mathf.RoundToInt(Mathf.Lerp(150f, 70f, t));
            Colors.Add(new Color32(255, g, bl, (byte)Mathf.RoundToInt(alpha * 255f)));
        }
        return first;
    }

    /// <summary>How much lava spills over the rim here, 0..1: slow, warped noise so spills come in patches.</summary>
    private static float Flow(Vector3 p)
    {
        var w = Mathf.PerlinNoise(p.x * 0.23f + 5.1f, p.z * 0.23f + 9.7f);
        var f = Mathf.PerlinNoise(p.x * 0.45f + w * 2.5f + p.y * 0.3f, p.z * 0.45f - w * 2.5f - p.y * 0.2f);
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.65f, f));
    }

    /// <summary>
    /// Curtain length factor 0.3..4: a short run where the flow is weak, long sheets where it is
    /// strong, and sparse thin tongues that hang far below the sheet.
    /// </summary>
    private static float CurtainShape(Vector3 p, float flow)
    {
        var sheet = 0.9f + 1.4f * Mathf.PerlinNoise(p.x * 0.9f + 3.3f, p.z * 0.9f - 7.1f + p.y * 0.4f);
        var tongue = Mathf.Max(0f, Mathf.PerlinNoise(p.x * 3.1f + 17.2f, p.z * 3.1f + 1.9f + p.y) - 0.62f) * 6f;
        return Mathf.Clamp(0.3f + flow * (sheet + tongue), 0.3f, 4f);
    }
}
