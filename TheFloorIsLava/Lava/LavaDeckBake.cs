// Merges same-height walkable colliders into one lava deck with a single outline.

using System.Collections.Generic;
using UnityEngine;

namespace TheFloorIsLava.Lava;

/// <summary>Collider ids that received a lava deck. Solid decks damage anywhere on the collider.</summary>
internal static class LavaCoverage
{
    private static readonly Dictionary<int, bool> Solid = new();

    public static void Set(int colliderId, bool solid) => Solid[colliderId] = solid;

    public static void Remove(int colliderId) => Solid.Remove(colliderId);

    public static bool TryGet(int colliderId, out bool solid) => Solid.TryGetValue(colliderId, out solid);

    public static bool PuddleCovers(Vector3 world)
    {
        var blob = Mathf.PerlinNoise(world.x * 0.09f + 2.2f, world.z * 0.09f + 6.4f);
        var streak = Mathf.PerlinNoise(world.x * 0.045f + world.z * 0.012f, world.z * 0.03f + 1.7f);
        return blob > 0.34f || streak > 0.7f;
    }
}

/// <summary>
/// One mesh per connected same-height cluster. The outline is a marching-squares
/// contour, so a curved rim is one sheet with one texture flow instead of stair-step tiles.
/// </summary>
internal static class LavaDeckBake
{
    private const float BandJoin = 1.8f;
    private const float XzPad = 1.15f;
    private const float Step = 0.28f;
    private const int MaxCells = 14000;

    public static int Bake(List<Collider> colliders, float minUp, Material material, LavaOverlayRoot root,
        Config cfg, Color tint)
    {
        if (colliders == null || colliders.Count == 0 || root == null)
            return 0;

        var pieces = new List<Piece>(colliders.Count * 2);
        for (var i = 0; i < colliders.Count; i++)
        {
            var col = colliders[i];
            if (col == null)
                continue;
            var b = col.bounds;
            pieces.Add(new Piece(col, b.max.y, b, LevelGeom.IsStructureVolume(col)));
        }

        if (pieces.Count == 0)
            return 0;

        var parent = new int[pieces.Count];
        for (var i = 0; i < parent.Length; i++)
            parent[i] = i;

        for (var i = 0; i < pieces.Count; i++)
        {
            for (var j = i + 1; j < pieces.Count; j++)
            {
                if (Mathf.Abs(pieces[i].BandY - pieces[j].BandY) > BandJoin)
                    continue;
                if (!XzOverlap(pieces[i].Bounds, pieces[j].Bounds, XzPad))
                    continue;
                Union(parent, i, j);
            }
        }

        var groups = new Dictionary<int, List<int>>();
        for (var i = 0; i < pieces.Count; i++)
        {
            var r = Find(parent, i);
            if (!groups.TryGetValue(r, out var list))
            {
                list = new List<int>();
                groups[r] = list;
            }
            list.Add(i);
        }

        var decks = 0;
        foreach (var group in groups.Values)
        {
            if (BuildDeck(pieces, group, minUp, material, root, cfg, tint))
                decks++;
        }
        return decks;
    }

    private static bool BuildDeck(List<Piece> pieces, List<int> group, float minUp, Material material,
        LavaOverlayRoot root, Config cfg, Color tint)
    {
        var min = new Vector3(float.MaxValue, 0f, float.MaxValue);
        var max = new Vector3(float.MinValue, 0f, float.MinValue);
        var ids = new HashSet<int>();
        var shells = new HashSet<int>();
        var yMin = float.MaxValue;
        var yMax = float.MinValue;
        for (var i = 0; i < group.Count; i++)
        {
            var p = pieces[group[i]];
            var b = p.Bounds;
            if (b.min.x < min.x) min.x = b.min.x;
            if (b.min.z < min.z) min.z = b.min.z;
            if (b.max.x > max.x) max.x = b.max.x;
            if (b.max.z > max.z) max.z = b.max.z;
            if (b.min.y < yMin) yMin = b.min.y;
            if (b.max.y > yMax) yMax = b.max.y;
            ids.Add(p.Col.GetInstanceID());
            if (p.Shell)
                shells.Add(p.Col.GetInstanceID());
        }

        var sizeX = max.x - min.x;
        var sizeZ = max.z - min.z;
        if (sizeX < 0.2f || sizeZ < 0.2f)
            return false;

        var step = Step;
        var nx = Mathf.CeilToInt(sizeX / step) + 1;
        var nz = Mathf.CeilToInt(sizeZ / step) + 1;
        if (nx * nz > MaxCells)
        {
            var scale = Mathf.Sqrt((nx * nz) / (float)MaxCells);
            step *= scale;
            nx = Mathf.CeilToInt(sizeX / step) + 1;
            nz = Mathf.CeilToInt(sizeZ / step) + 1;
        }

        var probeLift = 0.6f;
        var rayLen = (yMax - yMin) + probeLift + 0.4f;
        var buckets = new Dictionary<int, List<ColumnHit>>(8);

        for (var iz = 0; iz < nz; iz++)
        {
            var wz = min.z + iz * step;
            for (var ix = 0; ix < nx; ix++)
            {
                var wx = min.x + ix * step;
                var origin = new Vector3(wx, yMax + probeLift, wz);
                var count = Physics.RaycastNonAlloc(origin, Vector3.down, HitBuffer, rayLen, ~0,
                    QueryTriggerInteraction.Ignore);

                for (var h = 0; h < count; h++)
                {
                    var hit = HitBuffer[h];
                    if (hit.collider == null || !ids.Contains(hit.collider.GetInstanceID()))
                        continue;
                    if (hit.normal.y < minUp * 0.85f)
                        continue;
                    if (shells.Contains(hit.collider.GetInstanceID()) && CoveredByDedicated(count, hit.point.y, minUp))
                        continue;

                    var band = Mathf.FloorToInt(hit.point.y / 2f);
                    if (!buckets.TryGetValue(band, out var list))
                    {
                        list = new List<ColumnHit>(32);
                        buckets[band] = list;
                    }
                    list.Add(new ColumnHit(ix, iz, hit.point.y));
                }
            }
        }

        if (buckets.Count == 0)
            return false;

        var built = 0;
        foreach (var list in buckets.Values)
        {
            if (list.Count < 3)
                continue;
            var hits = new bool[nx * nz];
            var heights = new float[nx * nz];
            for (var i = 0; i < list.Count; i++)
            {
                var c = list[i];
                var idx = c.Iz * nx + c.Ix;
                if (idx < 0 || idx >= hits.Length)
                    continue;
                if (!hits[idx] || c.Y > heights[idx])
                {
                    hits[idx] = true;
                    heights[idx] = c.Y;
                }
            }

            BridgeGaps(hits, heights, nx, nz);
            var lips = new List<LipSeg>(64);
            if (!EmitSurface(hits, heights, nx, nz, min, step, root.transform, lips, out var mesh) || mesh == null)
                continue;
            SpawnDeck(mesh, lips, material, root, cfg);
            built++;
        }

        if (built == 0)
            return false;

        foreach (var id in ids)
            root.RememberCoverage(id, true);

        _ = tint;
        return true;
    }

    private static bool CoveredByDedicated(int count, float y, float minUp)
    {
        for (var h = 0; h < count; h++)
        {
            var other = HitBuffer[h];
            if (other.collider == null || other.collider.isTrigger)
                continue;
            if (other.normal.y < minUp * 0.85f)
                continue;
            if (LevelGeom.IsStructureVolume(other.collider))
                continue;
            if (Mathf.Abs(other.point.y - y) < 0.35f)
                return true;
        }
        return false;
    }

    private struct ColumnHit
    {
        public readonly int Ix;
        public readonly int Iz;
        public readonly float Y;
        public ColumnHit(int ix, int iz, float y)
        {
            Ix = ix;
            Iz = iz;
            Y = y;
        }
    }

    private static readonly RaycastHit[] HitBuffer = new RaycastHit[96];

    private static void SpawnDeck(Mesh mesh, List<LipSeg> lips, Material material, LavaOverlayRoot root, Config cfg)
    {
        var go = new GameObject("LavaDeck");
        go.transform.SetParent(root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        root.AddOwnedMesh(mesh);
        root.TrackRenderer(mr);

        var glowMat = LavaMaterials.GetGlow();
        if (glowMat != null)
        {
            var glowGo = new GameObject("LavaGlow_Deck");
            glowGo.transform.SetParent(go.transform, false);
            glowGo.transform.localPosition = new Vector3(0f, 0.0015f, 0f);
            glowGo.AddComponent<MeshFilter>().sharedMesh = mesh;
            var gmr = glowGo.AddComponent<MeshRenderer>();
            gmr.sharedMaterial = glowMat;
            gmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            gmr.receiveShadows = false;
            root.TrackRenderer(gmr);
        }

        var hazeMat = LavaMaterials.GetHaze();
        if (hazeMat != null)
        {
            var hazeGo = new GameObject("LavaHaze_Deck");
            hazeGo.transform.SetParent(go.transform, false);
            hazeGo.transform.localPosition = new Vector3(0f, 0.45f, 0f);
            hazeGo.AddComponent<MeshFilter>().sharedMesh = mesh;
            var hmr = hazeGo.AddComponent<MeshRenderer>();
            hmr.sharedMaterial = hazeMat;
            hmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            hmr.receiveShadows = false;
            root.TrackRenderer(hmr);
        }

        if (cfg.LipEnabled.Value)
            BuildLips(lips, root.transform, material, root);
        BuildDrips(lips, root.transform, root);
    }

    private static void BridgeGaps(bool[] hits, float[] heights, int nx, int nz)
    {
        var add = new List<int>(32);
        var hy = new List<float>(32);
        for (var iz = 0; iz < nz; iz++)
        {
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (hits[idx])
                    continue;

                var ok = false;
                var h = 0f;
                if (ix > 0 && ix < nx - 1 && hits[idx - 1] && hits[idx + 1] &&
                    Mathf.Abs(heights[idx - 1] - heights[idx + 1]) < 0.7f)
                {
                    ok = true;
                    h = (heights[idx - 1] + heights[idx + 1]) * 0.5f;
                }
                else if (iz > 0 && iz < nz - 1 && hits[idx - nx] && hits[idx + nx] &&
                         Mathf.Abs(heights[idx - nx] - heights[idx + nx]) < 0.7f)
                {
                    ok = true;
                    h = (heights[idx - nx] + heights[idx + nx]) * 0.5f;
                }

                if (!ok)
                    continue;
                add.Add(idx);
                hy.Add(h);
            }
        }

        for (var i = 0; i < add.Count; i++)
        {
            hits[add[i]] = true;
            heights[add[i]] = hy[i];
        }
    }

    private readonly struct LipSeg
    {
        public readonly Vector3 A;
        public readonly Vector3 B;
        public readonly Vector3 Outward;
        public LipSeg(Vector3 a, Vector3 b, Vector3 outward)
        {
            A = a;
            B = b;
            Outward = outward;
        }
    }

    private static bool EmitSurface(bool[] hits, float[] heights, int nx, int nz, Vector3 min, float step,
        Transform space, List<LipSeg> lips, out Mesh? mesh)
    {
        mesh = null;
        var verts = new List<Vector3>(256);
        var worlds = new List<Vector3>(256);
        var uvs = new List<Vector2>(256);
        var cols = new List<Color>(256);
        var tris = new List<int>(512);
        var map = new Dictionary<long, int>(256);
        var meters = Mathf.Max(1f, LavaTexture.MetersPerTile);
        var white = Color.white;

        bool Hit(int x, int z) => x >= 0 && z >= 0 && x < nx && z < nz && hits[z * nx + x];

        Vector3 At(int x, int z)
        {
            var y = Hit(x, z) ? heights[z * nx + x] : 0f;
            return new Vector3(min.x + x * step, y, min.z + z * step);
        }

        int Add(Vector3 world, long key)
        {
            if (map.TryGetValue(key, out var id))
                return id;
            id = verts.Count;
            map[key] = id;
            worlds.Add(world);
            verts.Add(space.InverseTransformPoint(world + new Vector3(0f, 0.03f, 0f)));
            uvs.Add(new Vector2(world.x / meters, world.z / meters));
            cols.Add(white);
            return id;
        }

        int Corner(int x, int z)
        {
            if (!Hit(x, z))
                return -1;
            return Add(At(x, z), ((long)x << 32) ^ (uint)z);
        }

        int Boundary(int ax, int az, int bx, int bz)
        {
            var ha = Hit(ax, az);
            var hb = Hit(bx, bz);
            if (ha == hb)
                return -1;
            var hit = ha ? At(ax, az) : At(bx, bz);
            var mx = ha ? bx : ax;
            var mz = ha ? bz : az;
            var miss = new Vector3(min.x + mx * step, hit.y, min.z + mz * step);
            var p = Vector3.Lerp(hit, miss, 0.42f);
            int x0 = ax, z0 = az, x1 = bx, z1 = bz;
            if (x1 < x0 || (x1 == x0 && z1 < z0))
            {
                var tx = x0; var tz = z0;
                x0 = x1; z0 = z1; x1 = tx; z1 = tz;
            }
            var key = ((long)x0 << 42) ^ ((long)z0 << 21) ^ (uint)(x1 + z1 * 5 + 3);
            return Add(p, key);
        }

        void Tri(int a, int b, int c)
        {
            if (a < 0 || b < 0 || c < 0)
                return;
            tris.Add(a); tris.Add(b); tris.Add(c);
        }

        void EdgeLip(int va, int vb, Vector3 outward)
        {
            if (va < 0 || vb < 0)
                return;
            if (outward.sqrMagnitude < 0.0001f)
                return;
            lips.Add(new LipSeg(worlds[va], worlds[vb], outward.normalized));
        }

        void AddSilhouetteLips()
        {
            lips.Clear();
            bool H(int x, int z) => x >= 0 && z >= 0 && x < nx && z < nz && hits[z * nx + x];
            for (var iz = 0; iz < nz; iz++)
            {
                for (var ix = 0; ix < nx; ix++)
                {
                    if (!H(ix, iz))
                        continue;
                    var y = heights[iz * nx + ix];
                    var p = new Vector3(min.x + ix * step, y, min.z + iz * step);

                    void Side(int ox, int oz, Vector3 outward)
                    {
                        var nx2 = ix + ox;
                        var nz2 = iz + oz;
                        var open = !H(nx2, nz2);
                        var lower = H(nx2, nz2) && y > heights[nz2 * nx + nx2] + 0.45f;
                        if (!open && !lower)
                            return;
                        var along = ox != 0 ? new Vector3(0f, 0f, step) : new Vector3(step, 0f, 0f);
                        lips.Add(new LipSeg(p, p + along, outward));
                    }

                    Side(-1, 0, Vector3.left);
                    Side(1, 0, Vector3.right);
                    Side(0, -1, Vector3.back);
                    Side(0, 1, Vector3.forward);
                }
            }
        }

        for (var iz = 0; iz < nz - 1; iz++)
        {
            for (var ix = 0; ix < nx - 1; ix++)
            {
                var sw = Corner(ix, iz);
                var se = Corner(ix + 1, iz);
                var ne = Corner(ix + 1, iz + 1);
                var nw = Corner(ix, iz + 1);
                var mask = (sw >= 0 ? 1 : 0) | (se >= 0 ? 2 : 0) | (ne >= 0 ? 4 : 0) | (nw >= 0 ? 8 : 0);
                if (mask == 0 || mask == 15)
                {
                    if (mask == 15)
                    {
                        var y0 = heights[iz * nx + ix];
                        var y1 = heights[iz * nx + ix + 1];
                        var y2 = heights[(iz + 1) * nx + ix];
                        var y3 = heights[(iz + 1) * nx + ix + 1];
                        var span = Mathf.Max(Mathf.Max(y0, y1), Mathf.Max(y2, y3)) -
                                   Mathf.Min(Mathf.Min(y0, y1), Mathf.Min(y2, y3));
                        if (span > 2.2f)
                            continue;
                        Tri(sw, nw, se);
                        Tri(se, nw, ne);
                    }
                    continue;
                }

                int E(int ax, int az, int bx, int bz) => Boundary(ax, az, bx, bz);

                switch (mask)
                {
                    case 1:
                    {
                        var a = E(ix, iz, ix + 1, iz);
                        var b = E(ix, iz, ix, iz + 1);
                        Tri(sw, b, a);
                        EdgeLip(a, b, new Vector3(1f, 0f, 1f));
                        break;
                    }
                    case 2:
                    {
                        var a = E(ix, iz, ix + 1, iz);
                        var b = E(ix + 1, iz, ix + 1, iz + 1);
                        Tri(a, se, b);
                        EdgeLip(a, b, new Vector3(-1f, 0f, 1f));
                        break;
                    }
                    case 4:
                    {
                        var a = E(ix + 1, iz, ix + 1, iz + 1);
                        var b = E(ix, iz + 1, ix + 1, iz + 1);
                        Tri(a, ne, b);
                        EdgeLip(a, b, new Vector3(-1f, 0f, -1f));
                        break;
                    }
                    case 8:
                    {
                        var a = E(ix, iz + 1, ix + 1, iz + 1);
                        var b = E(ix, iz, ix, iz + 1);
                        Tri(b, nw, a);
                        EdgeLip(a, b, new Vector3(1f, 0f, -1f));
                        break;
                    }
                    case 3:
                    {
                        var a = E(ix, iz, ix, iz + 1);
                        var b = E(ix + 1, iz, ix + 1, iz + 1);
                        Tri(sw, a, se);
                        Tri(se, a, b);
                        EdgeLip(a, b, Vector3.forward);
                        break;
                    }
                    case 6:
                    {
                        var a = E(ix, iz, ix + 1, iz);
                        var b = E(ix, iz + 1, ix + 1, iz + 1);
                        Tri(a, se, ne);
                        Tri(a, ne, b);
                        EdgeLip(a, b, Vector3.left);
                        break;
                    }
                    case 12:
                    {
                        var a = E(ix + 1, iz, ix + 1, iz + 1);
                        var b = E(ix, iz, ix, iz + 1);
                        Tri(b, nw, ne);
                        Tri(b, ne, a);
                        EdgeLip(a, b, Vector3.back);
                        break;
                    }
                    case 9:
                    {
                        var a = E(ix, iz, ix + 1, iz);
                        var b = E(ix, iz + 1, ix + 1, iz + 1);
                        Tri(sw, nw, a);
                        Tri(a, nw, b);
                        EdgeLip(a, b, Vector3.right);
                        break;
                    }
                    case 7:
                    {
                        var a = E(ix, iz, ix, iz + 1);
                        var b = E(ix, iz + 1, ix + 1, iz + 1);
                        Tri(sw, a, se);
                        Tri(se, a, ne);
                        Tri(a, b, ne);
                        EdgeLip(a, b, new Vector3(0f, 0f, 1f));
                        break;
                    }
                    case 14:
                    {
                        var a = E(ix, iz, ix + 1, iz);
                        var b = E(ix, iz, ix, iz + 1);
                        Tri(a, se, ne);
                        Tri(a, ne, nw);
                        Tri(a, nw, b);
                        EdgeLip(a, b, new Vector3(1f, 0f, 0f));
                        break;
                    }
                    case 13:
                    {
                        var a = E(ix, iz, ix + 1, iz);
                        var b = E(ix + 1, iz, ix + 1, iz + 1);
                        Tri(sw, nw, a);
                        Tri(a, nw, ne);
                        Tri(a, ne, b);
                        EdgeLip(a, b, new Vector3(0f, 0f, -1f));
                        break;
                    }
                    case 11:
                    {
                        var a = E(ix + 1, iz, ix + 1, iz + 1);
                        var b = E(ix, iz + 1, ix + 1, iz + 1);
                        Tri(sw, nw, se);
                        Tri(se, nw, b);
                        Tri(se, b, a);
                        EdgeLip(a, b, new Vector3(-1f, 0f, 0f));
                        break;
                    }
                    case 5:
                    {
                        var a = E(ix, iz, ix + 1, iz);
                        var b = E(ix, iz, ix, iz + 1);
                        var c = E(ix + 1, iz, ix + 1, iz + 1);
                        var d = E(ix, iz + 1, ix + 1, iz + 1);
                        Tri(sw, b, a);
                        Tri(c, ne, d);
                        break;
                    }
                    case 10:
                    {
                        var a = E(ix, iz, ix + 1, iz);
                        var b = E(ix + 1, iz, ix + 1, iz + 1);
                        var c = E(ix, iz + 1, ix + 1, iz + 1);
                        var d = E(ix, iz, ix, iz + 1);
                        Tri(a, se, b);
                        Tri(d, nw, c);
                        break;
                    }
                }
            }
        }

        if (tris.Count < 3)
            return false;

        AddSilhouetteLips();

        mesh = new Mesh { name = "TheFloorIsLava_Deck" };
        if (verts.Count > 65000)
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.SetUVs(1, uvs);
        mesh.SetColors(cols);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return true;
    }

    private sealed class EdgeChain
    {
        public readonly List<Vector3> Points = new();
        public Vector3 Outward;
    }

    private static List<EdgeChain> ChainEdges(List<LipSeg> lips)
    {
        var used = new bool[lips.Count];
        var chains = new List<EdgeChain>();
        const float join = 0.2f;
        for (var i = 0; i < lips.Count; i++)
        {
            if (used[i])
                continue;
            used[i] = true;
            var chain = new EdgeChain();
            chain.Outward = lips[i].Outward;
            chain.Points.Add(lips[i].A);
            chain.Points.Add(lips[i].B);
            var grew = true;
            while (grew)
            {
                grew = false;
                for (var j = 0; j < lips.Count; j++)
                {
                    if (used[j] || Vector3.Dot(lips[j].Outward, chain.Outward) < 0.75f)
                        continue;
                    var head = chain.Points[0];
                    var tail = chain.Points[chain.Points.Count - 1];
                    var a = lips[j].A;
                    var b = lips[j].B;
                    if ((a - tail).sqrMagnitude <= join * join)
                    {
                        chain.Points.Add(b);
                        used[j] = true;
                        grew = true;
                        break;
                    }
                    if ((b - tail).sqrMagnitude <= join * join)
                    {
                        chain.Points.Add(a);
                        used[j] = true;
                        grew = true;
                        break;
                    }
                    if ((b - head).sqrMagnitude <= join * join)
                    {
                        chain.Points.Insert(0, a);
                        used[j] = true;
                        grew = true;
                        break;
                    }
                    if ((a - head).sqrMagnitude <= join * join)
                    {
                        chain.Points.Insert(0, b);
                        used[j] = true;
                        grew = true;
                        break;
                    }
                }
            }
            if (chain.Points.Count >= 2)
                chains.Add(chain);
        }
        return chains;
    }

    private static void BuildLips(List<LipSeg> lips, Transform space, Material material, LavaOverlayRoot root)
    {
        if (lips.Count == 0)
            return;

        var chains = ChainEdges(lips);
        var verts = new List<Vector3>(lips.Count * 2);
        var tris = new List<int>(lips.Count * 6);
        var colors = new List<Color>(lips.Count * 2);
        foreach (var chain in chains)
        {
            var start = verts.Count;
            for (var i = 0; i < chain.Points.Count; i++)
            {
                var p = chain.Points[i];
                var n = Mathf.PerlinNoise(p.x * 0.15f, p.z * 0.15f);
                var hang = 0.08f + n * 0.16f;
                var bottom = p + chain.Outward * (0.06f + n * 0.08f) + Vector3.down * hang;
                verts.Add(space.InverseTransformPoint(p + Vector3.up * 0.02f));
                verts.Add(space.InverseTransformPoint(bottom));
                colors.Add(new Color(1f, 0.8f, 0.35f, 0.95f));
                colors.Add(new Color(1f, 0.4f, 0.08f, 0.45f));
            }
            for (var i = 0; i < chain.Points.Count - 1; i++)
            {
                var a = start + i * 2;
                tris.Add(a);
                tris.Add(a + 1);
                tris.Add(a + 2);
                tris.Add(a + 2);
                tris.Add(a + 1);
                tris.Add(a + 3);
            }
        }

        if (tris.Count < 3)
            return;

        var mesh = new Mesh { name = "TheFloorIsLava_Lip" };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetColors(colors);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        var go = new GameObject("LavaLip_Deck");
        go.transform.SetParent(root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = LavaMaterials.GetHang() ?? material;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        root.AddOwnedMesh(mesh);
        root.TrackRenderer(mr);
    }

    private static void BuildDrips(List<LipSeg> lips, Transform space, LavaOverlayRoot root)
    {
        var dripMat = LavaMaterials.GetHang() ?? LavaMaterials.GetDrip();
        if (dripMat == null || lips.Count == 0)
            return;

        var chains = ChainEdges(lips);
        var made = 0;
        foreach (var chain in chains)
        {
            if (made >= 6)
                break;
            var cursor = 0f;
            var next = 3.2f + Mathf.PerlinNoise(chain.Points[0].x, chain.Points[0].z) * 2.4f;
            for (var i = 1; i < chain.Points.Count && made < 6; i++)
            {
                var a = chain.Points[i - 1];
                var b = chain.Points[i];
                var seg = b - a;
                var segLen = seg.magnitude;
                if (segLen < 0.01f)
                    continue;
                cursor += segLen;
                if (cursor < next)
                    continue;
                cursor = 0f;
                next = 4.0f + Mathf.PerlinNoise(b.x * 0.2f, b.z * 0.2f) * 3.5f;
                if (Mathf.PerlinNoise(b.x * 0.11f + 3f, b.z * 0.13f) < 0.45f)
                    continue;
                SpawnHoneyDrip(b, chain.Outward, space, dripMat, root);
                made++;
            }
        }
    }

    private static void SpawnHoneyDrip(Vector3 origin, Vector3 outward, Transform space, Material dripMat, LavaOverlayRoot root)
    {
        var len = Mathf.Lerp(2.2f, 5.5f, Mathf.PerlinNoise(origin.x * 0.05f, origin.z * 0.08f));
        var seed = origin.x * 0.37f + origin.z * 0.21f;
        var fat = Mathf.PerlinNoise(origin.x * 0.3f + 8f, origin.z * 0.3f);
        var baseWidth = Mathf.Lerp(0.06f, 0.28f, fat * fat);
        const int rungs = 12;
        var verts = new Vector3[rungs * 2];
        var uvs = new Vector2[verts.Length];
        var colors = new Color[verts.Length];
        var tris = new int[(rungs - 1) * 6];
        var sideDir = Vector3.Cross(Vector3.up, outward);
        if (sideDir.sqrMagnitude < 0.0001f)
            sideDir = Vector3.right;
        sideDir.Normalize();

        for (var r = 0; r < rungs; r++)
        {
            var t = r / (float)(rungs - 1);
            var bulb = Mathf.Exp(-Mathf.Pow((t - 0.9f) * 6f, 2f));
            var pinch = 0.55f + 0.45f * Mathf.PerlinNoise(seed + t * 3.7f, 0.4f);
            var width = baseWidth * Mathf.Lerp(1f, 0.2f, t * t) * pinch * (1f + bulb * 1.6f);
            var sway = (Mathf.PerlinNoise(seed, t * 2.2f) - 0.5f) * (0.15f + 0.7f * t);
            var world = origin
                        + outward * (0.05f + t * 0.15f)
                        + Vector3.down * (len * t)
                        + sideDir * sway;
            var side = space.InverseTransformVector(sideDir * width);
            var local = space.InverseTransformPoint(world);
            verts[r * 2] = local - side;
            verts[r * 2 + 1] = local + side;
            uvs[r * 2] = new Vector2(0.2f, t);
            uvs[r * 2 + 1] = new Vector2(0.8f, t);
            var alpha = Mathf.Lerp(1f, 0.4f, t);
            colors[r * 2] = new Color(1f, 0.88f, 0.5f, alpha);
            colors[r * 2 + 1] = colors[r * 2];
        }

        var k = 0;
        for (var r = 0; r < rungs - 1; r++)
        {
            var a = r * 2;
            tris[k++] = a;
            tris[k++] = a + 2;
            tris[k++] = a + 1;
            tris[k++] = a + 1;
            tris[k++] = a + 2;
            tris[k++] = a + 3;
        }

        var mesh = new Mesh { name = "TheFloorIsLava_Drip" };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.colors = colors;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        SpawnRibbon(mesh, dripMat, root);
    }

    private static void SpawnRibbon(Mesh mesh, Material dripMat, LavaOverlayRoot root)
    {
        var go = new GameObject("LavaDrip_Deck");
        go.transform.SetParent(root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = dripMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        root.AddOwnedMesh(mesh);
        root.TrackRenderer(mr);
    }

    private static bool XzOverlap(Bounds a, Bounds b, float pad)
    {
        return a.min.x - pad <= b.max.x && a.max.x + pad >= b.min.x &&
               a.min.z - pad <= b.max.z && a.max.z + pad >= b.min.z;
    }

    private static int Find(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }
        return i;
    }

    private static void Union(int[] parent, int a, int b)
    {
        var ra = Find(parent, a);
        var rb = Find(parent, b);
        if (ra != rb)
            parent[rb] = ra;
    }

    private readonly struct Piece
    {
        public readonly Collider Col;
        public readonly float BandY;
        public readonly Bounds Bounds;

        public readonly bool Shell;

        public Piece(Collider col, float bandY, Bounds bounds, bool shell)
        {
            Col = col;
            BandY = bandY;
            Bounds = bounds;
            Shell = shell;
        }
    }
}
