// Top-surface border splines extracted from level collider geometry.

using System.Collections.Generic;
using UnityEngine;

namespace TheFloorIsLava.Lava;

/// <summary>
/// Builds world-space polylines for the upward-facing rim of a floor collider.
/// Used to clamp lava to real platform footprints and to place oriented drips.
/// </summary>
internal static class ColliderTopBorder
{
    private const int MaxMeshTris = 12000;
    private const float SimplifyEpsilon = 0.08f;
    private const int EllipseSegments = 24;

    /// <summary>Cached border loops in world space (closed rings preferred).</summary>
    public sealed class BorderSet
    {
        public readonly List<List<Vector3>> Loops = new();
        public float AvgY;

        public bool HasLoops => Loops.Count > 0;
    }

    public static BorderSet Extract(Collider col, float minUp)
    {
        var set = new BorderSet();
        if (col == null)
            return set;

        switch (col)
        {
            case BoxCollider box:
                ExtractBox(box, set);
                break;
            case MeshCollider mesh when mesh.sharedMesh != null:
                ExtractMesh(mesh, minUp, set);
                break;
            case CapsuleCollider capsule:
                ExtractCapsuleTop(capsule, set);
                break;
            case SphereCollider sphere:
                ExtractSphereTop(sphere, set);
                break;
            default:
                ExtractBoundsFallback(col.bounds, set);
                break;
        }

        if (!set.HasLoops)
            ExtractBoundsFallback(col.bounds, set);

        Finalize(set);
        return set;
    }

    private static void ExtractBox(BoxCollider box, BorderSet set)
    {
        var t = box.transform;
        var c = box.center;
        var e = box.size * 0.5f;
        // Top face in local space ( +Y ).
        var local = new[]
        {
            new Vector3(c.x - e.x, c.y + e.y, c.z - e.z),
            new Vector3(c.x + e.x, c.y + e.y, c.z - e.z),
            new Vector3(c.x + e.x, c.y + e.y, c.z + e.z),
            new Vector3(c.x - e.x, c.y + e.y, c.z + e.z),
            new Vector3(c.x - e.x, c.y + e.y, c.z - e.z), // close
        };
        var loop = new List<Vector3>(5);
        for (var i = 0; i < local.Length; i++)
            loop.Add(t.TransformPoint(local[i]));
        set.Loops.Add(loop);
    }

    private static void ExtractCapsuleTop(CapsuleCollider cap, BorderSet set)
    {
        var t = cap.transform;
        var radius = Mathf.Max(cap.radius, 0.05f);
        // Top of capsule: center + height/2 along axis, then ring at radius.
        var axis = cap.direction switch
        {
            0 => Vector3.right,
            2 => Vector3.forward,
            _ => Vector3.up,
        };
        var topLocal = cap.center + axis * (cap.height * 0.5f - radius) + Vector3.up * radius;
        // Prefer world-up ring for walkable tops.
        var loop = new List<Vector3>(EllipseSegments + 1);
        for (var i = 0; i <= EllipseSegments; i++)
        {
            var a = i / (float)EllipseSegments * Mathf.PI * 2f;
            var local = topLocal + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
            loop.Add(t.TransformPoint(local));
        }
        set.Loops.Add(loop);
    }

    private static void ExtractSphereTop(SphereCollider sphere, BorderSet set)
    {
        var t = sphere.transform;
        var r = Mathf.Max(sphere.radius, 0.05f);
        var top = sphere.center + Vector3.up * r;
        var ringR = r * 0.35f;
        var loop = new List<Vector3>(EllipseSegments + 1);
        for (var i = 0; i <= EllipseSegments; i++)
        {
            var a = i / (float)EllipseSegments * Mathf.PI * 2f;
            var local = top + new Vector3(Mathf.Cos(a) * ringR, 0f, Mathf.Sin(a) * ringR);
            loop.Add(t.TransformPoint(local));
        }
        set.Loops.Add(loop);
    }

    private static void ExtractBoundsFallback(Bounds b, BorderSet set)
    {
        var y = b.max.y;
        set.Loops.Add(new List<Vector3>
        {
            new(b.min.x, y, b.min.z),
            new(b.max.x, y, b.min.z),
            new(b.max.x, y, b.max.z),
            new(b.min.x, y, b.max.z),
            new(b.min.x, y, b.min.z),
        });
    }

    /// <summary>
    /// Boundary edges of upward-facing mesh triangles — the real top-surface silhouette.
    /// </summary>
    private static void ExtractMesh(MeshCollider mc, float minUp, BorderSet set)
    {
        var mesh = mc.sharedMesh;
        if (mesh == null)
        {
            ExtractByFloorRaygrid(mc, minUp, set);
            return;
        }

        Vector3[]? verts = null;
        int[]? tris = null;
        try
        {
            if (mesh.isReadable)
            {
                verts = mesh.vertices;
                tris = mesh.triangles;
            }
        }
        catch
        {
            verts = null;
            tris = null;
        }

        if (verts == null || tris == null || tris.Length < 3)
        {
            // Built game meshes are often non-readable — sample the real collision top instead.
            ExtractByFloorRaygrid(mc, minUp, set);
            return;
        }

        var triCount = tris.Length / 3;
        if (triCount > MaxMeshTris)
        {
            ExtractByFloorRaygrid(mc, minUp, set);
            return;
        }

        var xf = mc.transform;
        var floorEdgeCount = new Dictionary<long, int>(triCount);
        var edgeA = new Dictionary<long, Vector3>(triCount);
        var edgeB = new Dictionary<long, Vector3>(triCount);

        for (var t = 0; t < tris.Length; t += 3)
        {
            var i0 = tris[t];
            var i1 = tris[t + 1];
            var i2 = tris[t + 2];
            var w0 = xf.TransformPoint(verts[i0]);
            var w1 = xf.TransformPoint(verts[i1]);
            var w2 = xf.TransformPoint(verts[i2]);
            var n = Vector3.Cross(w1 - w0, w2 - w0);
            if (n.sqrMagnitude < 1e-10f)
                continue;
            n.Normalize();
            if (n.y < minUp)
                continue;

            AddEdge(floorEdgeCount, edgeA, edgeB, i0, i1, w0, w1);
            AddEdge(floorEdgeCount, edgeA, edgeB, i1, i2, w1, w2);
            AddEdge(floorEdgeCount, edgeA, edgeB, i2, i0, w2, w0);
        }

        var pieces = new List<(Vector3 a, Vector3 b)>(64);
        foreach (var kvp in floorEdgeCount)
        {
            if (kvp.Value != 1)
                continue;
            pieces.Add((edgeA[kvp.Key], edgeB[kvp.Key]));
        }

        if (pieces.Count == 0)
        {
            ExtractByFloorRaygrid(mc, minUp, set);
            return;
        }

        foreach (var loop in ChainWorldEdges(pieces))
        {
            if (loop.Count >= 4)
                set.Loops.Add(SimplifyLoop(loop, SimplifyEpsilon));
        }
    }

    /// <summary>
    /// One-shot raygrid over the collider bounds — finds where THIS collider actually has
    /// an upward floor, then traces that occupancy border. Used when mesh data isn't readable.
    /// </summary>
    private static void ExtractByFloorRaygrid(Collider col, float minUp, BorderSet set)
    {
        var b = col.bounds;
        var step = Mathf.Clamp(Mathf.Min(b.size.x, b.size.z) / 40f, 0.12f, 0.35f);
        var nx = Mathf.Clamp(Mathf.CeilToInt(b.size.x / step) + 1, 4, 64);
        var nz = Mathf.Clamp(Mathf.CeilToInt(b.size.z / step) + 1, 4, 64);
        var solid = new bool[nx * nz];
        var height = new float[nx * nz];
        var probeY = b.max.y + 0.75f;
        var rayLen = b.size.y + 3f;

        for (var j = 0; j < nz; j++)
        {
            var wz = Mathf.Lerp(b.min.z, b.max.z, j / (float)(nz - 1));
            for (var i = 0; i < nx; i++)
            {
                var wx = Mathf.Lerp(b.min.x, b.max.x, i / (float)(nx - 1));
                var idx = j * nx + i;
                if (!Physics.Raycast(new Vector3(wx, probeY, wz), Vector3.down, out var hit, rayLen, ~0,
                        QueryTriggerInteraction.Ignore))
                    continue;
                if (hit.collider != col &&
                    !hit.collider.transform.IsChildOf(col.transform) &&
                    !col.transform.IsChildOf(hit.collider.transform))
                    continue;
                if (hit.normal.y < minUp)
                    continue;
                solid[idx] = true;
                height[idx] = hit.point.y;
            }
        }

        var pieces = new List<(Vector3 a, Vector3 b)>(128);
        bool S(int i, int j) => i >= 0 && i < nx && j >= 0 && j < nz && solid[j * nx + i];
        Vector3 P(int i, int j)
        {
            var wx = Mathf.Lerp(b.min.x, b.max.x, i / (float)(nx - 1));
            var wz = Mathf.Lerp(b.min.z, b.max.z, j / (float)(nz - 1));
            return new Vector3(wx, height[j * nx + i], wz);
        }

        var hx = step * 0.5f;
        var hz = step * 0.5f;
        for (var j = 0; j < nz; j++)
        {
            for (var i = 0; i < nx; i++)
            {
                if (!S(i, j))
                    continue;
                var c = P(i, j);
                if (!S(i + 1, j))
                    pieces.Add((c + new Vector3(hx, 0f, -hz), c + new Vector3(hx, 0f, hz)));
                if (!S(i - 1, j))
                    pieces.Add((c + new Vector3(-hx, 0f, hz), c + new Vector3(-hx, 0f, -hz)));
                if (!S(i, j + 1))
                    pieces.Add((c + new Vector3(-hx, 0f, hz), c + new Vector3(hx, 0f, hz)));
                if (!S(i, j - 1))
                    pieces.Add((c + new Vector3(hx, 0f, -hz), c + new Vector3(-hx, 0f, -hz)));
            }
        }

        if (pieces.Count == 0)
        {
            ExtractBoundsFallback(b, set);
            return;
        }

        foreach (var loop in ChainWorldEdges(pieces))
        {
            if (loop.Count >= 4)
                set.Loops.Add(SimplifyLoop(loop, SimplifyEpsilon));
        }
    }

    private static void AddEdge(
        Dictionary<long, int> counts,
        Dictionary<long, Vector3> edgeA,
        Dictionary<long, Vector3> edgeB,
        int i0, int i1, Vector3 w0, Vector3 w1)
    {
        var lo = i0 < i1 ? i0 : i1;
        var hi = i0 < i1 ? i1 : i0;
        var key = ((long)lo << 32) | (uint)hi;
        if (!counts.TryGetValue(key, out var c))
        {
            counts[key] = 1;
            edgeA[key] = w0;
            edgeB[key] = w1;
        }
        else
            counts[key] = c + 1;
    }

    private static List<List<Vector3>> ChainWorldEdges(List<(Vector3 a, Vector3 b)> pieces)
    {
        const float keyScale = 25f; // 4cm snap
        long Key(Vector3 p) =>
            ((long)Mathf.Round(p.x * keyScale) << 42) ^
            ((long)Mathf.Round(p.y * keyScale) << 21) ^
            (uint)Mathf.Round(p.z * keyScale);

        var used = new bool[pieces.Count];
        var at = new Dictionary<long, List<int>>();
        void Index(long k, int idx)
        {
            if (!at.TryGetValue(k, out var list))
            {
                list = new List<int>(2);
                at[k] = list;
            }
            list.Add(idx);
        }

        for (var i = 0; i < pieces.Count; i++)
        {
            Index(Key(pieces[i].a), i);
            Index(Key(pieces[i].b), i);
        }

        var loops = new List<List<Vector3>>();
        for (var start = 0; start < pieces.Count; start++)
        {
            if (used[start])
                continue;

            var loop = new List<Vector3>(32);
            var cur = start;
            var fromA = true;
            var guard = pieces.Count + 2;

            while (guard-- > 0 && cur >= 0 && !used[cur])
            {
                used[cur] = true;
                var e = pieces[cur];
                var p0 = fromA ? e.a : e.b;
                var p1 = fromA ? e.b : e.a;
                if (loop.Count == 0)
                    loop.Add(p0);
                loop.Add(p1);

                var k = Key(p1);
                var next = -1;
                var nextFromA = true;
                if (at.TryGetValue(k, out var cand))
                {
                    for (var c = 0; c < cand.Count; c++)
                    {
                        var idx = cand[c];
                        if (used[idx])
                            continue;
                        var pe = pieces[idx];
                        if (Key(pe.a) == k)
                        {
                            next = idx;
                            nextFromA = true;
                            break;
                        }
                        if (Key(pe.b) == k)
                        {
                            next = idx;
                            nextFromA = false;
                            break;
                        }
                    }
                }
                if (next < 0)
                    break;
                cur = next;
                fromA = nextFromA;
            }

            if (loop.Count >= 4)
                loops.Add(loop);
        }

        return loops;
    }

    private static List<Vector3> SimplifyLoop(List<Vector3> loop, float eps)
    {
        if (loop.Count <= 5)
            return loop;
        // RDP on open chain (drop duplicate close point, restore after).
        var closed = (loop[0] - loop[loop.Count - 1]).sqrMagnitude < 0.01f;
        var work = closed ? loop.GetRange(0, loop.Count - 1) : new List<Vector3>(loop);
        var keep = new bool[work.Count];
        keep[0] = true;
        keep[work.Count - 1] = true;
        Rdp(work, 0, work.Count - 1, eps * eps, keep);
        var simplified = new List<Vector3>();
        for (var i = 0; i < work.Count; i++)
        {
            if (keep[i])
                simplified.Add(work[i]);
        }
        if (closed && simplified.Count > 0)
            simplified.Add(simplified[0]);
        return simplified.Count >= 4 ? simplified : loop;
    }

    private static void Rdp(List<Vector3> pts, int first, int last, float epsSq, bool[] keep)
    {
        if (last <= first + 1)
            return;
        var a = pts[first];
        var b = pts[last];
        var ab = b - a;
        var abLenSq = ab.sqrMagnitude;
        var maxD = 0f;
        var maxI = -1;
        for (var i = first + 1; i < last; i++)
        {
            var d = DistPointSegSq(pts[i], a, b, ab, abLenSq);
            if (d > maxD)
            {
                maxD = d;
                maxI = i;
            }
        }
        if (maxI < 0 || maxD <= epsSq)
            return;
        keep[maxI] = true;
        Rdp(pts, first, maxI, epsSq, keep);
        Rdp(pts, maxI, last, epsSq, keep);
    }

    private static float DistPointSegSq(Vector3 p, Vector3 a, Vector3 b, Vector3 ab, float abLenSq)
    {
        if (abLenSq < 1e-10f)
            return (p - a).sqrMagnitude;
        var t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / abLenSq);
        var proj = a + ab * t;
        return (p - proj).sqrMagnitude;
    }

    private static void Finalize(BorderSet set)
    {
        var ySum = 0f;
        var yCount = 0;
        foreach (var loop in set.Loops)
        {
            EnsureClosed(loop);
            for (var i = 0; i < loop.Count; i++)
            {
                ySum += loop[i].y;
                yCount++;
            }
        }
        set.AvgY = yCount > 0 ? ySum / yCount : 0f;
    }

    private static void EnsureClosed(List<Vector3> loop)
    {
        if (loop.Count < 3)
            return;
        if ((loop[0] - loop[loop.Count - 1]).sqrMagnitude > 0.0001f)
            loop.Add(loop[0]);
    }

    // ----- queries used by lava mesh + drips ---------------------------------------

    /// <summary>True if (x,z) lies inside any loop (XZ winding test).</summary>
    public static bool ContainsXZ(BorderSet set, float x, float z)
    {
        for (var i = 0; i < set.Loops.Count; i++)
        {
            if (PointInLoopXZ(set.Loops[i], x, z))
                return true;
        }
        return false;
    }

    public static bool PointInLoopXZ(List<Vector3> loop, float x, float z)
    {
        var inside = false;
        for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
        {
            var pi = loop[i];
            var pj = loop[j];
            var intersect = ((pi.z > z) != (pj.z > z)) &&
                (x < (pj.x - pi.x) * (z - pi.z) / (pj.z - pi.z + 1e-12f) + pi.x);
            if (intersect)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>
    /// Signed distance to nearest border edge in XZ. Positive = inside, negative = outside.
    /// Outward is the horizontal normal pointing out of the polygon at the nearest edge.
    /// </summary>
    public static float SignedDistToBorderXZ(BorderSet set, float x, float z,
        out Vector3 nearest, out Vector3 outward)
    {
        nearest = new Vector3(x, set.AvgY, z);
        outward = Vector3.forward;
        if (!set.HasLoops)
            return -999f;

        var bestSq = float.MaxValue;
        var bestInside = false;
        Vector3 bestNear = nearest;
        Vector3 bestOut = outward;

        for (var li = 0; li < set.Loops.Count; li++)
        {
            var loop = set.Loops[li];
            var inside = PointInLoopXZ(loop, x, z);
            for (var i = 0; i < loop.Count - 1; i++)
            {
                var a = loop[i];
                var b = loop[i + 1];
                var ab = new Vector3(b.x - a.x, 0f, b.z - a.z);
                var ap = new Vector3(x - a.x, 0f, z - a.z);
                var abLenSq = ab.sqrMagnitude;
                var t = abLenSq > 1e-8f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / abLenSq) : 0f;
                var proj = a + (b - a) * t;
                var dx = x - proj.x;
                var dz = z - proj.z;
                var dSq = dx * dx + dz * dz;
                if (dSq >= bestSq)
                    continue;
                bestSq = dSq;
                bestNear = new Vector3(proj.x, Mathf.Lerp(a.y, b.y, t), proj.z);
                // Edge tangent × up = candidate outward; flip so it points outside.
                var tangent = ab.sqrMagnitude > 1e-8f ? ab.normalized : Vector3.right;
                var n = Vector3.Cross(tangent, Vector3.up).normalized;
                var mid = new Vector3((a.x + b.x) * 0.5f + n.x * 0.05f, 0f, (a.z + b.z) * 0.5f + n.z * 0.05f);
                if (PointInLoopXZ(loop, mid.x, mid.z))
                    n = -n;
                bestOut = n;
                bestInside = inside;
            }
        }

        nearest = bestNear;
        outward = bestOut;
        var dist = Mathf.Sqrt(bestSq);
        return bestInside ? dist : -dist;
    }

    /// <summary>Sample random points along all loops for drip placement.</summary>
    public static void SampleDripAnchors(BorderSet set, int maxCount, float minSpacing,
        List<Vector3> outPos, List<Vector3> outOutward, List<Vector3> outTangent)
    {
        outPos.Clear();
        outOutward.Clear();
        outTangent.Clear();
        if (!set.HasLoops || maxCount <= 0)
            return;

        // Build arc-length table per loop.
        var candidates = new List<(Vector3 p, Vector3 outward, Vector3 tangent, float score)>();
        foreach (var loop in set.Loops)
        {
            if (loop.Count < 2)
                continue;
            var total = 0f;
            for (var i = 1; i < loop.Count; i++)
                total += Vector3.Distance(loop[i - 1], loop[i]);
            if (total < 0.4f)
                continue;

            var samples = Mathf.Max(2, Mathf.CeilToInt(total / Mathf.Max(minSpacing, 0.5f)));
            for (var s = 0; s < samples; s++)
            {
                var u = (s + 0.37f) / samples;
                var noise = Mathf.PerlinNoise(loop[0].x * 0.17f + s * 1.7f, loop[0].z * 0.19f + 11f);
                if (noise < 0.28f)
                    continue;
                if (!TrySampleAlong(loop, u * total, out var p, out var tangent))
                    continue;
                tangent.y = 0f;
                if (tangent.sqrMagnitude < 0.01f)
                    continue;
                tangent.Normalize();
                var outward = Vector3.Cross(tangent, Vector3.up).normalized;
                // Ensure outward leaves the polygon.
                var test = p + outward * 0.12f;
                if (PointInLoopXZ(loop, test.x, test.z))
                    outward = -outward;
                var score = noise;
                candidates.Add((p, outward, tangent, score));
            }
        }

        candidates.Sort((a, b) => b.score.CompareTo(a.score));
        var spacingSq = minSpacing * minSpacing;
        foreach (var c in candidates)
        {
            if (outPos.Count >= maxCount)
                break;
            var ok = true;
            for (var i = 0; i < outPos.Count; i++)
            {
                var d = outPos[i] - c.p;
                d.y = 0f;
                if (d.sqrMagnitude < spacingSq)
                {
                    ok = false;
                    break;
                }
            }
            if (!ok)
                continue;
            outPos.Add(c.p);
            outOutward.Add(c.outward);
            outTangent.Add(c.tangent);
        }
    }

    private static bool TrySampleAlong(List<Vector3> loop, float dist, out Vector3 p, out Vector3 tangent)
    {
        p = loop[0];
        tangent = Vector3.forward;
        var remain = dist;
        for (var i = 1; i < loop.Count; i++)
        {
            var a = loop[i - 1];
            var b = loop[i];
            var seg = Vector3.Distance(a, b);
            if (seg < 1e-5f)
                continue;
            if (remain <= seg)
            {
                var t = remain / seg;
                p = Vector3.Lerp(a, b, t);
                tangent = (b - a).normalized;
                return true;
            }
            remain -= seg;
        }
        p = loop[loop.Count - 1];
        if (loop.Count >= 2)
            tangent = (loop[loop.Count - 1] - loop[loop.Count - 2]).normalized;
        return true;
    }
}
