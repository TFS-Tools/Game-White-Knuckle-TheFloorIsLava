// Lip curtains from deck-mesh rims. Chains each deck's boundary, then bridges
// nearby OPEN ends only (does not weld every rim point — that collapsed curtains).

using System.Collections.Generic;
using UnityEngine;

namespace TheFloorIsLava.Lava;

internal static class LavaLipMerge
{
    public static int AttachMergedLips(
        LavaOverlayRoot root,
        IReadOnlyList<Collider> floors,
        float minUp,
        Material material,
        Config cfg)
    {
        if (root == null || material == null || !cfg.LipEnabled.Value)
            return 0;

        StripOldLips(root);

        var bridge = Mathf.Clamp(cfg.LipMergeBridge.Value, 0.05f, 2.5f);
        var bandH = Mathf.Clamp(cfg.LipMergeBandHeight.Value, 0.25f, 4f);
        var resample = Mathf.Clamp(cfg.LipMergeStep.Value, 0.08f, 0.6f);
        // Snap for chaining verts that already touch (same mesh / abutting decks).
        const float touchEps = 0.04f;

        var edges = new List<RimEdge>(512);
        CollectDeckBoundaryEdges(root, edges);
        if (edges.Count == 0)
        {
            Plugin.LogInfo("Lava lip merge: no deck boundary edges (check LavaOverlay_* meshes).");
            return 0;
        }

        var bands = new Dictionary<int, List<RimEdge>>(8);
        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            var y = 0.5f * (e.A.y + e.B.y);
            var key = Mathf.RoundToInt(y / bandH);
            if (!bands.TryGetValue(key, out var list))
            {
                list = new List<RimEdge>(64);
                bands[key] = list;
            }
            list.Add(e);
        }

        var built = 0;
        var pathCount = 0;
        foreach (var kvp in bands)
        {
            var paths = ChainAndBridge(kvp.Value, touchEps, bridge, resample);
            pathCount += paths.Count;
            for (var p = 0; p < paths.Count; p++)
            {
                var path = paths[p];
                if (path.Count < 2)
                    continue;
                OrientOutwards(path, root);
                var lip = LavaSurfaceProject.ExtrudeLipPolyline(path, root.transform, cfg);
                if (lip == null || lip.vertexCount < 3)
                    continue;

                root.AddOwnedMesh(lip);
                var go = new GameObject($"LavaLip_Merged_{kvp.Key}_{p}");
                go.transform.SetParent(root.transform, false);
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = lip;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = material;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                root.TrackRenderer(mr);
                built++;
            }
        }

        Plugin.LogInfo(
            $"Lava lip rim: bands={bands.Count} edges={edges.Count} paths={pathCount} " +
            $"curtains={built} bridge={bridge:F2}m");

        // If welding produced nothing visible, fall back to per-deck rims (still continuous per piece).
        if (built == 0)
            built = AttachPerDeckRims(root, material, cfg, touchEps, resample);

        return built;
    }

    private static int AttachPerDeckRims(
        LavaOverlayRoot root, Material material, Config cfg, float touchEps, float resample)
    {
        var filters = root.GetComponentsInChildren<MeshFilter>(true);
        var built = 0;
        var edgeUse = new Dictionary<EdgeKey, EdgeAcc>(128);
        for (var f = 0; f < filters.Length; f++)
        {
            var mf = filters[f];
            if (mf == null || mf.sharedMesh == null || !mf.gameObject.name.StartsWith("LavaOverlay_"))
                continue;

            var mesh = mf.sharedMesh;
            var verts = mesh.vertices;
            var tris = mesh.triangles;
            if (verts == null || tris == null || tris.Length < 3)
                continue;

            edgeUse.Clear();
            var xform = mf.transform;
            for (var t = 0; t < tris.Length; t += 3)
            {
                AddEdge(edgeUse, tris[t], tris[t + 1], verts, xform);
                AddEdge(edgeUse, tris[t + 1], tris[t + 2], verts, xform);
                AddEdge(edgeUse, tris[t + 2], tris[t], verts, xform);
            }

            var edges = new List<RimEdge>(64);
            foreach (var kvp in edgeUse)
            {
                if (kvp.Value.Count == 1)
                    edges.Add(new RimEdge { A = kvp.Value.Wa, B = kvp.Value.Wb });
            }

            if (edges.Count < 3)
                continue;

            var paths = ChainAndBridge(edges, touchEps, bridgeDist: touchEps, resample);
            for (var p = 0; p < paths.Count; p++)
            {
                var path = paths[p];
                if (path.Count < 2)
                    continue;
                OrientOutwards(path, root);
                var lip = LavaSurfaceProject.ExtrudeLipPolyline(path, root.transform, cfg);
                if (lip == null || lip.vertexCount < 3)
                    continue;
                root.AddOwnedMesh(lip);
                var go = new GameObject($"LavaLip_Deck_{mf.gameObject.name}_{p}");
                go.transform.SetParent(root.transform, false);
                var lmf = go.AddComponent<MeshFilter>();
                lmf.sharedMesh = lip;
                var lmr = go.AddComponent<MeshRenderer>();
                lmr.sharedMaterial = material;
                lmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lmr.receiveShadows = false;
                lmr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                lmr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                root.TrackRenderer(lmr);
                built++;
            }
        }

        Plugin.LogInfo($"Lava lip fallback: per-deck rims → {built} curtains");
        return built;
    }

    private struct RimEdge
    {
        public Vector3 A;
        public Vector3 B;
    }

    private static void CollectDeckBoundaryEdges(LavaOverlayRoot root, List<RimEdge> into)
    {
        var filters = root.GetComponentsInChildren<MeshFilter>(true);
        var edgeUse = new Dictionary<EdgeKey, EdgeAcc>(256);

        for (var f = 0; f < filters.Length; f++)
        {
            var mf = filters[f];
            if (mf == null || mf.sharedMesh == null)
                continue;
            var go = mf.gameObject;
            if (!go.name.StartsWith("LavaOverlay_"))
                continue;

            var mesh = mf.sharedMesh;
            var verts = mesh.vertices;
            var tris = mesh.triangles;
            if (verts == null || tris == null || tris.Length < 3)
                continue;

            var xform = mf.transform;
            edgeUse.Clear();
            for (var t = 0; t < tris.Length; t += 3)
            {
                AddEdge(edgeUse, tris[t], tris[t + 1], verts, xform);
                AddEdge(edgeUse, tris[t + 1], tris[t + 2], verts, xform);
                AddEdge(edgeUse, tris[t + 2], tris[t], verts, xform);
            }

            foreach (var kvp in edgeUse)
            {
                if (kvp.Value.Count != 1)
                    continue;
                into.Add(new RimEdge { A = kvp.Value.Wa, B = kvp.Value.Wb });
            }
        }
    }

    private struct EdgeKey : System.IEquatable<EdgeKey>
    {
        public int Lo;
        public int Hi;
        public bool Equals(EdgeKey o) => Lo == o.Lo && Hi == o.Hi;
        public override bool Equals(object obj) => obj is EdgeKey e && Equals(e);
        public override int GetHashCode() => Lo * 397 ^ Hi;
    }

    private struct EdgeAcc
    {
        public int Count;
        public Vector3 Wa;
        public Vector3 Wb;
    }

    private static void AddEdge(
        Dictionary<EdgeKey, EdgeAcc> map, int i0, int i1, Vector3[] local, Transform xform)
    {
        var lo = i0 < i1 ? i0 : i1;
        var hi = i0 < i1 ? i1 : i0;
        var key = new EdgeKey { Lo = lo, Hi = hi };
        var wa = xform.TransformPoint(local[i0]);
        var wb = xform.TransformPoint(local[i1]);
        if (!map.TryGetValue(key, out var acc))
        {
            map[key] = new EdgeAcc { Count = 1, Wa = wa, Wb = wb };
            return;
        }

        acc.Count++;
        map[key] = acc;
    }

    /// <summary>
    /// Soft-snap only for touching verts, chain polylines, then bridge open ends within bridgeDist.
    /// </summary>
    private static List<List<LipPathPoint>> ChainAndBridge(
        List<RimEdge> edges, float touchEps, float bridgeDist, float resample)
    {
        var result = new List<List<LipPathPoint>>(8);
        if (edges.Count == 0)
            return result;

        var pts = new List<Vector3>(edges.Count * 2);
        var parent = new List<int>(edges.Count * 2);

        int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        void Union(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a != b)
                parent[b] = a;
        }

        int AddPt(Vector3 p)
        {
            var id = pts.Count;
            pts.Add(p);
            parent.Add(id);
            return id;
        }

        var links = new List<(int a, int b)>(edges.Count);
        for (var i = 0; i < edges.Count; i++)
        {
            links.Add((AddPt(edges[i].A), AddPt(edges[i].B)));
        }

        // Weld ONLY nearly-coincident verts (touching mesh corners), not the whole bridge radius.
        var touchSq = touchEps * touchEps;
        var cell = Mathf.Max(0.02f, touchEps);
        var grid = new Dictionary<long, List<int>>(pts.Count);
        long CellKey(Vector3 p)
        {
            var ix = (long)Mathf.FloorToInt(p.x / cell);
            var iz = (long)Mathf.FloorToInt(p.z / cell);
            return ix * 73856093L ^ iz * 19349663L;
        }

        for (var i = 0; i < pts.Count; i++)
        {
            var k = CellKey(pts[i]);
            if (!grid.TryGetValue(k, out var bucket))
            {
                bucket = new List<int>(4);
                grid[k] = bucket;
            }
            bucket.Add(i);
        }

        for (var i = 0; i < pts.Count; i++)
        {
            var p = pts[i];
            var ix = Mathf.FloorToInt(p.x / cell);
            var iz = Mathf.FloorToInt(p.z / cell);
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                var k = (long)(ix + dx) * 73856093L ^ (long)(iz + dz) * 19349663L;
                if (!grid.TryGetValue(k, out var bucket))
                    continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var j = bucket[b];
                    if (j <= i)
                        continue;
                    var d = pts[i] - pts[j];
                    d.y *= 0.5f;
                    if (d.sqrMagnitude <= touchSq)
                        Union(i, j);
                }
            }
        }

        var sum = new Dictionary<int, Vector3>(pts.Count);
        var cnt = new Dictionary<int, int>(pts.Count);
        for (var i = 0; i < pts.Count; i++)
        {
            var r = Find(i);
            if (!sum.ContainsKey(r))
            {
                sum[r] = Vector3.zero;
                cnt[r] = 0;
            }
            sum[r] += pts[i];
            cnt[r]++;
        }

        var repPos = new Dictionary<int, Vector3>(sum.Count);
        foreach (var kvp in sum)
            repPos[kvp.Key] = kvp.Value / cnt[kvp.Key];

        var adj = new Dictionary<int, List<int>>(repPos.Count);
        var seenEdge = new HashSet<long>();
        void Link(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a == b)
                return;
            var lo = a < b ? a : b;
            var hi = a < b ? b : a;
            var ek = (long)lo * 1000003L + hi;
            if (!seenEdge.Add(ek))
                return;
            if (!adj.TryGetValue(a, out var la))
            {
                la = new List<int>(2);
                adj[a] = la;
            }
            if (!adj.TryGetValue(b, out var lb))
            {
                lb = new List<int>(2);
                adj[b] = lb;
            }
            la.Add(b);
            lb.Add(a);
        }

        for (var i = 0; i < links.Count; i++)
            Link(links[i].a, links[i].b);

        // Walk chains before bridging (each connected rim piece).
        var chains = WalkChains(adj, repPos);
        if (chains.Count == 0)
            return result;

        // Bridge open ends within bridgeDist — only endpoints, one best match each.
        BridgeOpenEnds(chains, repPos, adj, bridgeDist);
        // Re-walk after bridges.
        chains = WalkChains(adj, repPos);

        for (var c = 0; c < chains.Count; c++)
        {
            var path = ResampleChain(chains[c], repPos, resample);
            if (path.Count >= 2)
                result.Add(path);
        }

        return result;
    }

    private static List<List<int>> WalkChains(
        Dictionary<int, List<int>> adj, Dictionary<int, Vector3> repPos)
    {
        var result = new List<List<int>>(8);
        var used = new HashSet<long>();

        foreach (var kvp in adj)
        {
            var start = kvp.Key;
            foreach (var firstNext in kvp.Value)
            {
                var ek0 = EdgeId(start, firstNext);
                if (!used.Add(ek0))
                    continue;

                var chain = new List<int> { start, firstNext };
                var prev = start;
                var cur = firstNext;
                var guard = 0;
                while (guard++ < adj.Count + 4)
                {
                    if (!adj.TryGetValue(cur, out var nbrs))
                        break;
                    var next = -1;
                    for (var n = 0; n < nbrs.Count; n++)
                    {
                        var cand = nbrs[n];
                        if (cand == prev)
                            continue;
                        if (used.Contains(EdgeId(cur, cand)))
                            continue;
                        next = cand;
                        break;
                    }

                    if (next < 0)
                        break;
                    used.Add(EdgeId(cur, next));
                    chain.Add(next);
                    if (next == start)
                        break;
                    prev = cur;
                    cur = next;
                }

                if (chain.Count >= 2)
                    result.Add(chain);
            }
        }

        return result;
    }

    private static void BridgeOpenEnds(
        List<List<int>> chains,
        Dictionary<int, Vector3> repPos,
        Dictionary<int, List<int>> adj,
        float bridgeDist)
    {
        // Collect degree-1 nodes.
        var ends = new List<(int node, int chainIdx)>(16);
        for (var c = 0; c < chains.Count; c++)
        {
            var ch = chains[c];
            if (ch.Count < 2)
                continue;
            var closed = ch[0] == ch[ch.Count - 1];
            if (closed)
                continue;
            ends.Add((ch[0], c));
            ends.Add((ch[ch.Count - 1], c));
        }

        var bridgeSq = bridgeDist * bridgeDist;
        var paired = new HashSet<int>();
        for (var i = 0; i < ends.Count; i++)
        {
            var a = ends[i].node;
            if (paired.Contains(a))
                continue;
            var best = -1;
            var bestD = bridgeSq;
            for (var j = 0; j < ends.Count; j++)
            {
                if (i == j)
                    continue;
                var b = ends[j].node;
                if (a == b || paired.Contains(b))
                    continue;
                // Prefer bridging different chains; same-chain ends only if far apart along path.
                if (ends[i].chainIdx == ends[j].chainIdx && ends.Count > 2)
                    continue;

                if (!repPos.TryGetValue(a, out var pa) || !repPos.TryGetValue(b, out var pb))
                    continue;
                var d = pa - pb;
                d.y *= 0.35f;
                var sq = d.sqrMagnitude;
                if (sq <= bestD)
                {
                    bestD = sq;
                    best = b;
                }
            }

            if (best < 0)
                continue;

            // Insert undirected link into adj for re-walk.
            if (!adj.TryGetValue(a, out var la))
            {
                la = new List<int>(2);
                adj[a] = la;
            }
            if (!adj.TryGetValue(best, out var lb))
            {
                lb = new List<int>(2);
                adj[best] = lb;
            }
            if (!la.Contains(best))
                la.Add(best);
            if (!lb.Contains(a))
                lb.Add(a);
            paired.Add(a);
            paired.Add(best);
        }
    }

    private static long EdgeId(int a, int b)
    {
        var lo = a < b ? a : b;
        var hi = a < b ? b : a;
        return (long)lo * 1000003L + hi;
    }

    private static List<LipPathPoint> ResampleChain(
        List<int> chain, Dictionary<int, Vector3> pos, float spacing)
    {
        var raw = new List<Vector3>(chain.Count);
        for (var i = 0; i < chain.Count; i++)
        {
            if (!pos.TryGetValue(chain[i], out var p))
                continue;
            raw.Add(p);
        }

        var closed = raw.Count >= 3 && (raw[0] - raw[raw.Count - 1]).sqrMagnitude < 1e-6f;
        var n = closed ? raw.Count - 1 : raw.Count;
        if (n < 2)
            return new List<LipPathPoint>();

        var path = new List<LipPathPoint>(n * 2);
        var segCount = closed ? n : n - 1;
        for (var i = 0; i < segCount; i++)
        {
            var a = raw[i];
            var b = closed ? raw[(i + 1) % n] : raw[i + 1];
            var delta = b - a;
            var len = new Vector2(delta.x, delta.z).magnitude;
            if (len < 1e-5f)
                continue;
            var steps = Mathf.Max(1, Mathf.CeilToInt(len / spacing));
            for (var s = 0; s < steps; s++)
            {
                var u = s / (float)steps;
                var p = Vector3.Lerp(a, b, u);
                var tng = b - a;
                tng.y = 0f;
                tng.Normalize();
                var outward = Vector3.Cross(Vector3.up, tng);
                path.Add(new LipPathPoint { P = p, Outward = outward, Y = p.y });
            }
        }

        if (!closed)
        {
            var p = raw[n - 1];
            var outward = path.Count > 0 ? path[path.Count - 1].Outward : Vector3.right;
            path.Add(new LipPathPoint { P = p, Outward = outward, Y = p.y });
        }
        else if (path.Count >= 3)
        {
            path.Add(path[0]);
        }

        return path;
    }

    private static void OrientOutwards(List<LipPathPoint> path, LavaOverlayRoot root)
    {
        var center = root.BoundsCenter;
        for (var i = 0; i < path.Count; i++)
        {
            var pt = path[i];
            var o = pt.Outward;
            o.y = 0f;
            if (o.sqrMagnitude < 1e-8f)
            {
                // Derive from neighbors if missing.
                var i1 = Mathf.Min(i + 1, path.Count - 1);
                var i0 = Mathf.Max(i - 1, 0);
                var tng = path[i1].P - path[i0].P;
                tng.y = 0f;
                o = Vector3.Cross(Vector3.up, tng);
            }
            if (o.sqrMagnitude < 1e-8f)
                continue;
            o.Normalize();

            // Always hang away from the lava/deck cluster center.
            var away = pt.P - center;
            away.y = 0f;
            if (away.sqrMagnitude > 1e-6f && Vector3.Dot(o, away) < 0f)
                o = -o;

            pt.Outward = o;
            path[i] = pt;
        }
    }

    private static void StripOldLips(LavaOverlayRoot root)
    {
        var victims = new List<GameObject>(16);
        CollectLips(root.transform, victims);
        for (var i = 0; i < victims.Count; i++)
        {
            if (victims[i] != null)
                Object.Destroy(victims[i]);
        }
    }

    private static void CollectLips(Transform t, List<GameObject> into)
    {
        if (t.name.StartsWith("LavaLip_"))
            into.Add(t.gameObject);
        for (var i = 0; i < t.childCount; i++)
            CollectLips(t.GetChild(i), into);
    }
}

/// <summary>World-space lip path sample used by rim extrude.</summary>
internal struct LipPathPoint
{
    public Vector3 P;
    public Vector3 Outward;
    public float Y;
}
