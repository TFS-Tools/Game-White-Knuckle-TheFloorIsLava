// Floor-deck lava only: Collider.Raycast heightfields, locked to the level root.
// Walls / tall panels are rejected; only dense walkable Y-bands are kept.

using System.Collections.Generic;
using UnityEngine;

namespace TheFloorIsLava.Lava;

internal static class LavaSurfaceProject
{
    private const float Lift = 0.006f;
    private const float SampleStep = 0.18f;
    private const int MaxSampleAxis = 96;
    private const float BandSize = 0.55f;

    public enum Path
    {
        None,
        RayTop,
        MultiBand,
        BoxTop,
        FlatBounds,
    }

    public enum Fail
    {
        None,
        TallShell,
        WallLike,
        RayEmpty,
        BoxTopTilt,
        TooSmall,
    }

    public static bool TryAttach(
        Collider col,
        float minUp,
        Material material,
        LavaOverlayRoot root,
        Config cfg,
        out Path path,
        out Fail fail)
    {
        path = Path.None;
        fail = Fail.None;
        if (col == null || material == null || root == null)
        {
            fail = Fail.RayEmpty;
            return false;
        }

        if (LevelGeom.IsWallLike(col))
        {
            fail = Fail.WallLike;
            return false;
        }

        if (LevelGeom.IsTallShell(col))
        {
            fail = Fail.TallShell;
            return false;
        }

        if (col is BoxCollider box && !IsThickVolume(box))
        {
            if (!TryBuildBoxTop(box, minUp, root.transform, cfg, out var boxMesh, out var boxLip, out var boxGlow) ||
                boxMesh == null)
            {
                fail = Fail.BoxTopTilt;
                return false;
            }

            Spawn(root, boxMesh, material, col.name, boxLip, boxGlow);
            path = Path.BoxTop;
            return true;
        }

        var deck = LevelGeom.IsFloorDeckName(col);
        if (TryBuildDeckRayTop(col, minUp, root.transform, deck, cfg, root, out var rayMesh, out var lipMesh,
                out var rayGlow, out var multi) &&
            rayMesh != null)
        {
            Spawn(root, rayMesh, material, col.name, lipMesh, rayGlow);
            path = multi ? Path.MultiBand : Path.RayTop;
            return true;
        }

        // Named decks / transition pads: AABB lid when rays miss (thin mesh tops, odd normals).
        if (deck || LooksLikeTransitionDeck(col))
        {
            if (TryBuildFlatBoundsTop(col, root.transform, cfg, out var flat, out var flatLip, out var flatGlow) &&
                flat != null)
            {
                Spawn(root, flat, material, col.name, flatLip, flatGlow);
                path = Path.FlatBounds;
                return true;
            }
        }

        fail = Fail.RayEmpty;
        return false;
    }

    private static bool LooksLikeTransitionDeck(Collider col)
    {
        if (col == null)
            return false;
        var n = col.name.ToLowerInvariant();
        if (!(n.Contains("transition") || n.Contains("entrance") || n.Contains("exit")))
            return false;
        var b = col.bounds;
        // Must be a flat pad — never a tall strut/shell AABB lid.
        return b.size.y < 3.5f && b.size.x * b.size.z > 8f;
    }

    private static bool IsThickVolume(BoxCollider box)
    {
        var h = box.bounds.size.y;
        var footprint = box.bounds.size.x * box.bounds.size.z;
        return h > 2.2f && footprint > 4f;
    }

    private static void Spawn(LavaOverlayRoot root, Mesh mesh, Material material, string name,
        Mesh? lipMesh = null, Mesh? glowMesh = null)
    {
        var go = new GameObject($"LavaOverlay_{name}");
        go.transform.SetParent(root.transform, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
        root.AddOwnedMesh(mesh);

        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        root.TrackRenderer(mr);

        // Additive glow on flat deck only when a skirt exists; otherwise the full deck mesh.
        var glowMat = LavaMaterials.GetGlow();
        var glowSrc = glowMesh != null && glowMesh.vertexCount >= 3 ? glowMesh : mesh;
        if (glowMat != null && glowMat != material && glowSrc != null && glowSrc.vertexCount >= 3)
        {
            if (glowSrc != mesh)
                root.AddOwnedMesh(glowSrc);
            var glowGo = new GameObject($"LavaGlow_{name}");
            glowGo.transform.SetParent(go.transform, false);
            // Keep glow almost coplanar — larger lift made a second silhouette / zigzag.
            glowGo.transform.localPosition = new Vector3(0f, 0.0015f, 0f);
            glowGo.transform.localRotation = Quaternion.identity;
            glowGo.transform.localScale = Vector3.one;
            var gmf = glowGo.AddComponent<MeshFilter>();
            gmf.sharedMesh = glowSrc;
            var gmr = glowGo.AddComponent<MeshRenderer>();
            gmr.sharedMaterial = glowMat;
            gmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            gmr.receiveShadows = false;
            gmr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            gmr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            root.TrackRenderer(gmr);
        }

        if (lipMesh != null && lipMesh.vertexCount >= 3)
        {
            root.AddOwnedMesh(lipMesh);
            var lipGo = new GameObject($"LavaLip_{name}");
            lipGo.transform.SetParent(go.transform, false);
            lipGo.transform.localPosition = Vector3.zero;
            lipGo.transform.localRotation = Quaternion.identity;
            lipGo.transform.localScale = Vector3.one;
            var lmf = lipGo.AddComponent<MeshFilter>();
            lmf.sharedMesh = lipMesh;
            var lmr = lipGo.AddComponent<MeshRenderer>();
            lmr.sharedMaterial = material;
            lmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lmr.receiveShadows = false;
            lmr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            lmr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            root.TrackRenderer(lmr);
        }
    }

    private static Mesh? BuildGlowDeckMesh(
        List<Vector3> verts, List<Vector2> uvs, List<Color> colors, List<int> tris,
        int deckVertCount, int deckTriCount, string meshName)
    {
        if (deckTriCount < 3 || deckVertCount < 3 || deckTriCount >= tris.Count)
            return null;

        var gVerts = verts.GetRange(0, deckVertCount);
        var gUvs = uvs.GetRange(0, deckVertCount);
        var gCols = colors.GetRange(0, deckVertCount);
        var gTris = tris.GetRange(0, deckTriCount);
        var glow = new Mesh { name = meshName };
        if (gVerts.Count > 65000)
            glow.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        glow.SetVertices(gVerts);
        glow.SetTriangles(gTris, 0);
        glow.SetUVs(0, gUvs);
        glow.SetUVs(1, gUvs);
        glow.SetColors(gCols);
        glow.RecalculateNormals();
        glow.RecalculateBounds();
        return glow;
    }

    /// <summary>
    /// Ray-sample walkable tops. Thick room/shell colliders use multi-slice rays so every
    /// height deck is painted (first-hit-only left lower floors bare).
    /// </summary>
    private static bool TryBuildDeckRayTop(Collider col, float minUp, Transform rootSpace, bool deckName,
        Config cfg, LavaOverlayRoot root, out Mesh? mesh, out Mesh? lipMesh, out Mesh? glowMesh, out bool multiBand)
    {
        mesh = null;
        lipMesh = null;
        glowMesh = null;
        multiBand = false;
        var b = col.bounds;
        if (b.size.x < 0.08f || b.size.z < 0.08f)
            return false;

        var thick = b.size.y > 4.5f;
        var small = Mathf.Max(b.size.x, b.size.z) < 4.5f;
        // Only multi-slice big named decks (room GEO / structures) — not every tall prop.
        var multiCandidate = thick && deckName && b.size.x * b.size.z > 40f;
        var dense = deckName || small;
        var step = dense ? 0.11f : 0.15f;
        // Thick shaft/room decks are large circles — need the same axis budget as dense pads
        // or the hit mask stair-steps into big sawteeth from above.
        var maxAxis = multiCandidate ? 96 : (dense ? 96 : MaxSampleAxis);
        var nx = Mathf.Clamp(Mathf.CeilToInt(b.size.x / step) + 1, 2, maxAxis);
        var nz = Mathf.Clamp(Mathf.CeilToInt(b.size.z / step) + 1, 2, maxAxis);
        step = Mathf.Max(b.size.x / (nx - 1), 0.05f);
        var stepZ = Mathf.Max(b.size.z / (nz - 1), 0.05f);

        var originY = b.max.y + 0.5f;
        var maxDist = b.size.y + 1.8f;
        var normalMin = minUp * 0.72f;

        // Thick named decks: a few Collider.Raycast slices so lower floors aren't hidden.
        if (multiCandidate)
        {
            var slices = Mathf.Clamp(Mathf.CeilToInt(b.size.y / 2.5f), 2, 5);
            var samples = new List<(int ix, int iz, float y)>(nx * nz);
            for (var s = 0; s < slices; s++)
            {
                var oy = b.max.y + 0.35f - s * (b.size.y / slices);
                var dist = oy - b.min.y + 0.8f;
                if (dist < 0.4f)
                    continue;
                for (var iz = 0; iz < nz; iz++)
                {
                    var z = b.min.z + iz * stepZ;
                    for (var ix = 0; ix < nx; ix++)
                    {
                        var x = b.min.x + ix * step;
                        if (!col.Raycast(new Ray(new Vector3(x, oy, z), Vector3.down), out var hit, dist))
                            continue;
                        if (hit.normal.y < normalMin)
                            continue;
                        samples.Add((ix, iz, hit.point.y + Lift));
                    }
                }
            }

            if (samples.Count < 3)
                return false;

            return BuildMultiBandMesh(samples, nx, nz, b, step, stepZ, rootSpace, deckName, col, cfg, root,
                out mesh, out lipMesh, out glowMesh, out multiBand);
        }

        var heights = new float[nx * nz];
        var hits = new bool[nx * nz];
        var hitCount = 0;

        for (var iz = 0; iz < nz; iz++)
        {
            var z = b.min.z + iz * stepZ;
            for (var ix = 0; ix < nx; ix++)
            {
                var x = b.min.x + ix * step;
                if (!col.Raycast(new Ray(new Vector3(x, originY, z), Vector3.down), out var hit, maxDist))
                    continue;
                if (hit.normal.y < normalMin)
                    continue;

                var idx = iz * nx + ix;
                heights[idx] = hit.point.y + Lift;
                hits[idx] = true;
                hitCount++;
            }
        }

        if (hitCount < 3)
            return false;

        FilterToWalkableBands(hits, heights, nx, nz, b, deckName, out hitCount);
        if (hitCount < 3)
            return false;

        return FinishHeightfield(hits, heights, nx, nz, b, step, stepZ, rootSpace, col, cfg, deckName,
            normalMin, out mesh, out lipMesh, out glowMesh);
    }

    /// <summary>
    /// Soften + prune, then mesh. If morph/prune wipes a thin deck, rebuild from the raw hits.
    /// </summary>
    private static bool FinishHeightfield(
        bool[] hits, float[] heights, int nx, int nz, Bounds b, float step, float stepZ,
        Transform rootSpace, Collider col, Config cfg, bool deckName, float normalMin,
        out Mesh? mesh, out Mesh? lipMesh, out Mesh? glowMesh)
    {
        mesh = null;
        lipMesh = null;
        glowMesh = null;

        var backupHits = (bool[])hits.Clone();
        var backupH = (float[])heights.Clone();

        SoftenSilhouette(hits, heights, nx, nz, deckName);
        PruneUnsupportedHits(col, hits, heights, nx, nz, b, step, stepZ, normalMin);

        var hc = 0;
        for (var i = 0; i < hits.Length; i++)
            if (hits[i]) hc++;

        if (hc >= 3 &&
            BuildMeshFromHits(hits, heights, nx, nz, b, step, stepZ, rootSpace, col, cfg, out mesh, out lipMesh,
                out glowMesh))
            return true;

        // Soften/prune deleted a thin floor — use the filtered ray hits as-is.
        System.Array.Copy(backupHits, hits, hits.Length);
        System.Array.Copy(backupH, heights, heights.Length);
        return BuildMeshFromHits(hits, heights, nx, nz, b, step, stepZ, rootSpace, col, cfg, out mesh, out lipMesh,
            out glowMesh);
    }

    private static bool BuildMultiBandMesh(
        List<(int ix, int iz, float y)> samples, int nx, int nz, Bounds b, float step, float stepZ,
        Transform rootSpace, bool deckName, Collider col, Config cfg, LavaOverlayRoot root,
        out Mesh? mesh, out Mesh? lipMesh, out Mesh? glowMesh, out bool multiBand)
    {
        mesh = null;
        lipMesh = null;
        glowMesh = null;
        multiBand = false;
        var yMin = float.PositiveInfinity;
        var yMax = float.NegativeInfinity;
        for (var i = 0; i < samples.Count; i++)
        {
            yMin = Mathf.Min(yMin, samples[i].y);
            yMax = Mathf.Max(yMax, samples[i].y);
        }

        if (yMax < yMin)
            return false;

        // Single thin stack — one heightfield is enough.
        if (yMax - yMin <= BandSize * 1.5f)
        {
            var heights = new float[nx * nz];
            var hits = new bool[nx * nz];
            for (var i = 0; i < samples.Count; i++)
            {
                var (ix, iz, y) = samples[i];
                var idx = iz * nx + ix;
                if (!hits[idx] || y > heights[idx])
                {
                    heights[idx] = y;
                    hits[idx] = true;
                }
            }

            FilterToWalkableBands(hits, heights, nx, nz, b, deckName, out var hc);
            if (hc < 3)
                return false;
            return FinishHeightfield(hits, heights, nx, nz, b, step, stepZ, rootSpace, col, cfg, deckName,
                0.35f, out mesh, out lipMesh, out glowMesh);
        }

        var bandCount = Mathf.Max(1, Mathf.CeilToInt((yMax - yMin) / BandSize) + 1);
        var bandHits = new int[bandCount];
        var bandMinX = new float[bandCount];
        var bandMaxX = new float[bandCount];
        var bandMinZ = new float[bandCount];
        var bandMaxZ = new float[bandCount];
        for (var i = 0; i < bandCount; i++)
        {
            bandMinX[i] = float.PositiveInfinity;
            bandMaxX[i] = float.NegativeInfinity;
            bandMinZ[i] = float.PositiveInfinity;
            bandMaxZ[i] = float.NegativeInfinity;
        }

        for (var i = 0; i < samples.Count; i++)
        {
            var (ix, iz, y) = samples[i];
            var bi = Mathf.Clamp(Mathf.FloorToInt((y - yMin) / BandSize), 0, bandCount - 1);
            bandHits[bi]++;
            var wx = b.min.x + ix * step;
            var wz = b.min.z + iz * stepZ;
            bandMinX[bi] = Mathf.Min(bandMinX[bi], wx);
            bandMaxX[bi] = Mathf.Max(bandMaxX[bi], wx);
            bandMinZ[bi] = Mathf.Min(bandMinZ[bi], wz);
            bandMaxZ[bi] = Mathf.Max(bandMaxZ[bi], wz);
        }

        var minBandHits = deckName ? 3 : 4;
        var keep = new bool[bandCount];
        var keepN = 0;
        for (var i = 0; i < bandCount; i++)
        {
            if (bandHits[i] < minBandHits)
                continue;
            var spanX = bandMaxX[i] - bandMinX[i];
            var spanZ = bandMaxZ[i] - bandMinZ[i];
            if (Mathf.Min(spanX, spanZ) < 0.3f && Mathf.Max(spanX, spanZ) > 3f)
                continue; // wall lip
            if (spanX * spanZ < 0.3f)
                continue;
            keep[i] = true;
            keepN++;
        }

        if (keepN == 0)
            return false;

        multiBand = keepN > 1;
        var combine = new List<CombineInstance>(keepN);
        var combineLip = new List<CombineInstance>(keepN);
        var combineGlow = new List<CombineInstance>(keepN);
        for (var bi = 0; bi < bandCount; bi++)
        {
            if (!keep[bi])
                continue;

            var heights = new float[nx * nz];
            var hits = new bool[nx * nz];
            for (var i = 0; i < samples.Count; i++)
            {
                var (ix, iz, y) = samples[i];
                var bIdx = Mathf.Clamp(Mathf.FloorToInt((y - yMin) / BandSize), 0, bandCount - 1);
                if (bIdx != bi)
                    continue;
                var idx = iz * nx + ix;
                if (!hits[idx] || y > heights[idx])
                {
                    heights[idx] = y;
                    hits[idx] = true;
                }
            }

            var backupHits = (bool[])hits.Clone();
            var backupH = (float[])heights.Clone();

            SoftenSilhouette(hits, heights, nx, nz, deckName);
            PruneUnsupportedHits(col, hits, heights, nx, nz, b, step, stepZ, 0.35f);

            if (!BuildMeshFromHits(hits, heights, nx, nz, b, step, stepZ, rootSpace, col, cfg, out var piece,
                    out var pieceLip, out var pieceGlow) ||
                piece == null)
            {
                System.Array.Copy(backupHits, hits, hits.Length);
                System.Array.Copy(backupH, heights, heights.Length);
                if (!BuildMeshFromHits(hits, heights, nx, nz, b, step, stepZ, rootSpace, col, cfg, out piece,
                        out pieceLip, out pieceGlow) ||
                    piece == null)
                    continue;
            }

            combine.Add(new CombineInstance { mesh = piece, transform = Matrix4x4.identity });
            if (pieceLip != null && pieceLip.vertexCount >= 3)
                combineLip.Add(new CombineInstance { mesh = pieceLip, transform = Matrix4x4.identity });
            if (pieceGlow != null && pieceGlow.vertexCount >= 3)
                combineGlow.Add(new CombineInstance { mesh = pieceGlow, transform = Matrix4x4.identity });
        }

        if (combine.Count == 0)
            return false;

        if (combine.Count == 1)
        {
            mesh = combine[0].mesh;
            lipMesh = combineLip.Count > 0 ? combineLip[0].mesh : null;
            glowMesh = combineGlow.Count > 0 ? combineGlow[0].mesh : null;
            return true;
        }

        var merged = new Mesh { name = "TheFloorIsLava_MultiBand" };
        merged.CombineMeshes(combine.ToArray(), true, false);
        for (var i = 0; i < combine.Count; i++)
            Object.Destroy(combine[i].mesh);
        mesh = merged;

        if (combineLip.Count == 1)
            lipMesh = combineLip[0].mesh;
        else if (combineLip.Count > 1)
        {
            var mergedLip = new Mesh { name = "TheFloorIsLava_MultiBandLip" };
            mergedLip.CombineMeshes(combineLip.ToArray(), true, false);
            for (var i = 0; i < combineLip.Count; i++)
                Object.Destroy(combineLip[i].mesh);
            lipMesh = mergedLip;
        }

        if (combineGlow.Count == 1)
            glowMesh = combineGlow[0].mesh;
        else if (combineGlow.Count > 1)
        {
            var mergedGlow = new Mesh { name = "TheFloorIsLava_MultiBandGlow" };
            mergedGlow.CombineMeshes(combineGlow.ToArray(), true, false);
            for (var i = 0; i < combineGlow.Count; i++)
                Object.Destroy(combineGlow[i].mesh);
            glowMesh = mergedGlow;
        }

        return mesh.vertexCount >= 3;
    }

    private static bool TryBuildFlatBoundsTop(Collider col, Transform rootSpace, Config cfg, out Mesh? mesh,
        out Mesh? lipMesh, out Mesh? glowMesh)
    {
        mesh = null;
        lipMesh = null;
        glowMesh = null;
        var b = col.bounds;
        if (b.size.x < 0.2f || b.size.z < 0.2f)
            return false;

        var y = b.max.y + Lift;
        return BuildFadedWorldGrid(
            rootSpace,
            b.min.x, b.max.x, b.min.z, b.max.z, y,
            segs: 8, cfg, out mesh, out lipMesh, out glowMesh);
    }

    /// <summary>
    /// World-space XZ pad + separate lip mesh (no glow on lip).
    /// </summary>
    private static bool BuildFadedWorldGrid(
        Transform rootSpace, float minX, float maxX, float minZ, float maxZ, float y, int segs, Config cfg,
        out Mesh? mesh, out Mesh? lipMesh, out Mesh? glowMesh)
    {
        mesh = null;
        lipMesh = null;
        glowMesh = null;
        segs = Mathf.Clamp(segs, 2, 24);
        var nx = segs + 1;
        var nz = segs + 1;

        var deckInset = Mathf.Max(0f, cfg.LipDeckInset.Value - Mathf.Max(0f, cfg.LipEdgePush.Value));
        deckInset = Mathf.Clamp(deckInset, 0f, 0.2f);
        var dMinX = minX + deckInset;
        var dMaxX = maxX - deckInset;
        var dMinZ = minZ + deckInset;
        var dMaxZ = maxZ - deckInset;
        if (dMaxX - dMinX < 0.05f || dMaxZ - dMinZ < 0.05f)
            return false;

        var verts = new List<Vector3>(nx * nz);
        var uvs = new List<Vector2>(nx * nz);
        var colors = new List<Color>(nx * nz);
        var tris = new List<int>((segs * segs) * 6);
        var indexOf = new int[nx * nz];

        for (var iz = 0; iz < nz; iz++)
        {
            var tz = iz / (float)segs;
            var z = Mathf.Lerp(dMinZ, dMaxZ, tz);
            for (var ix = 0; ix < nx; ix++)
            {
                var tx = ix / (float)segs;
                var x = Mathf.Lerp(dMinX, dMaxX, tx);
                var idx = iz * nx + ix;
                indexOf[idx] = verts.Count;
                verts.Add(rootSpace.InverseTransformPoint(new Vector3(x, y, z)));
                uvs.Add(LavaTexture.WorldToUv(x, z));
                colors.Add(Color.white);
            }
        }

        for (var iz = 0; iz < segs; iz++)
        {
            for (var ix = 0; ix < segs; ix++)
            {
                var i00 = indexOf[iz * nx + ix];
                var i10 = indexOf[iz * nx + ix + 1];
                var i01 = indexOf[(iz + 1) * nx + ix];
                var i11 = indexOf[(iz + 1) * nx + ix + 1];
                tris.Add(i00); tris.Add(i11); tris.Add(i10);
                tris.Add(i00); tris.Add(i01); tris.Add(i11);
            }
        }

        // Skirt into the same mesh when BakeIntoFloor; else legacy separate lip below.
        var deckVertCount = verts.Count;
        var deckTriCount = tris.Count;
        if (cfg.LipEnabled.Value && cfg.LipBakeIntoFloor.Value)
        {
            AppendRectSkirt(verts, uvs, colors, tris, indexOf, nx, nz, segs,
                dMinX, dMaxX, dMinZ, dMaxZ, y, rootSpace, cfg);
        }

        mesh = new Mesh { name = "TheFloorIsLava_FadedGrid" };
        if (verts.Count > 65000)
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.SetUVs(1, uvs);
        mesh.SetColors(colors);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        glowMesh = BuildGlowDeckMesh(verts, uvs, colors, tris, deckVertCount, deckTriCount,
            "TheFloorIsLava_FadedGlow");

        if (!cfg.LipEnabled.Value || cfg.LipBakeIntoFloor.Value || cfg.LipMergeNeighbors.Value)
            return mesh.vertexCount >= 3;

        // Legacy separate lip (only if BakeIntoFloor is off).
        var lipSegs = Mathf.Clamp(cfg.LipProfileSegs.Value, 3, 16);
        var outRadius = Mathf.Max(0.02f, cfg.LipOutRadius.Value);
        var downRadius = Mathf.Max(0.05f, cfg.LipDownRadius.Value);
        var cornerYaw = Mathf.Max(1, cfg.LipCornerArc.Value + 1);
        var seam = Mathf.Max(0f, cfg.LipSeam.Value);
        var endAlpha = Mathf.Clamp01(cfg.LipEndAlpha.Value);
        var yLip = y + cfg.LipYOffset.Value;
        var lipVerts = new List<Vector3>(segs * 4 * (lipSegs + 1) * 2 + 4 * (cornerYaw + 1) * (lipSegs + 1));
        var lipUvs = new List<Vector2>(lipVerts.Capacity);
        var lipColors = new List<Color>(lipVerts.Capacity);
        var lipTris = new List<int>();

        void EmitLip(Vector3 a, Vector3 b, Vector3 outward)
        {
            outward.y = 0f;
            outward.Normalize();
            var start = lipVerts.Count;
            for (var s = 0; s <= lipSegs; s++)
            {
                var t = s / (float)lipSegs;
                EvalHang90(t, outRadius, downRadius, seam, out var outAmt, out var downAmt);
                var col = new Color(1f, 1f, 1f, 1f);
                var pa = a + outward * outAmt;
                var pb = b + outward * outAmt;
                pa.y -= downAmt;
                pb.y -= downAmt;
                lipVerts.Add(rootSpace.InverseTransformPoint(pa));
                lipVerts.Add(rootSpace.InverseTransformPoint(pb));
                lipUvs.Add(LavaTexture.WorldToUv(pa.x, pa.z));
                lipUvs.Add(LavaTexture.WorldToUv(pb.x, pb.z));
                lipColors.Add(col);
                lipColors.Add(col);
            }

            for (var s = 0; s < lipSegs; s++)
            {
                var i = start + s * 2;
                lipTris.Add(i); lipTris.Add(i + 1); lipTris.Add(i + 3);
                lipTris.Add(i); lipTris.Add(i + 3); lipTris.Add(i + 2);
            }
        }

        void EmitCorner(Vector3 pivot, Vector3 outA, Vector3 outB, float yy)
        {
            outA.y = 0f;
            outB.y = 0f;
            outA.Normalize();
            outB.Normalize();
            var start = lipVerts.Count;
            for (var yi = 0; yi <= cornerYaw; yi++)
            {
                var u = yi / (float)cornerYaw;
                var outward = Vector3.Slerp(outA, outB, u).normalized;
                for (var s = 0; s <= lipSegs; s++)
                {
                    var t = s / (float)lipSegs;
                    EvalHang90(t, outRadius, downRadius, seam, out var outAmt, out var downAmt);
                    var p = new Vector3(pivot.x, yy, pivot.z) + outward * outAmt;
                    p.y -= downAmt;
                    lipVerts.Add(rootSpace.InverseTransformPoint(p));
                    lipUvs.Add(LavaTexture.WorldToUv(p.x, p.z));
                    lipColors.Add(new Color(1f, 1f, 1f, 1f));
                }
            }

            for (var yi = 0; yi < cornerYaw; yi++)
            {
                for (var s = 0; s < lipSegs; s++)
                {
                    var i00 = start + yi * (lipSegs + 1) + s;
                    var i10 = start + (yi + 1) * (lipSegs + 1) + s;
                    var i01 = i00 + 1;
                    var i11 = i10 + 1;
                    lipTris.Add(i00); lipTris.Add(i10); lipTris.Add(i11);
                    lipTris.Add(i00); lipTris.Add(i11); lipTris.Add(i01);
                }
            }
        }

        for (var i = 0; i < segs; i++)
        {
            var t0 = i / (float)segs;
            var t1 = (i + 1) / (float)segs;
            var x0 = Mathf.Lerp(dMinX, dMaxX, t0);
            var x1 = Mathf.Lerp(dMinX, dMaxX, t1);
            var z0 = Mathf.Lerp(dMinZ, dMaxZ, t0);
            var z1 = Mathf.Lerp(dMinZ, dMaxZ, t1);
            EmitLip(new Vector3(x0, yLip, dMinZ), new Vector3(x1, yLip, dMinZ), Vector3.back);
            EmitLip(new Vector3(x1, yLip, dMaxZ), new Vector3(x0, yLip, dMaxZ), Vector3.forward);
            EmitLip(new Vector3(dMinX, yLip, z1), new Vector3(dMinX, yLip, z0), Vector3.left);
            EmitLip(new Vector3(dMaxX, yLip, z0), new Vector3(dMaxX, yLip, z1), Vector3.right);
        }

        EmitCorner(new Vector3(dMinX, yLip, dMinZ), Vector3.back, Vector3.left, yLip);
        EmitCorner(new Vector3(dMaxX, yLip, dMinZ), Vector3.right, Vector3.back, yLip);
        EmitCorner(new Vector3(dMaxX, yLip, dMaxZ), Vector3.forward, Vector3.right, yLip);
        EmitCorner(new Vector3(dMinX, yLip, dMaxZ), Vector3.left, Vector3.forward, yLip);

        if (lipTris.Count >= 3)
        {
            lipMesh = new Mesh { name = "TheFloorIsLava_Lip" };
            lipMesh.SetVertices(lipVerts);
            lipMesh.SetTriangles(lipTris, 0);
            lipMesh.SetUVs(0, lipUvs);
            lipMesh.SetUVs(1, lipUvs);
            lipMesh.SetColors(lipColors);
            lipMesh.RecalculateNormals();
            lipMesh.RecalculateBounds();
        }

        return mesh.vertexCount >= 3;
    }

    private static void AppendRectSkirt(
        List<Vector3> verts, List<Vector2> uvs, List<Color> colors, List<int> tris,
        int[] indexOf, int nx, int nz, int segs,
        float dMinX, float dMaxX, float dMinZ, float dMaxZ, float y,
        Transform rootSpace, Config cfg)
    {
        var poly = new List<(Vector3 p, Vector3 outward)>(segs + 1);

        void Edge(float ax, float az, float bx, float bz, Vector3 outward)
        {
            poly.Clear();
            for (var i = 0; i <= segs; i++)
            {
                var t = i / (float)segs;
                poly.Add((new Vector3(Mathf.Lerp(ax, bx, t), y, Mathf.Lerp(az, bz, t)), outward));
            }
            EmitInverseDropletsAlong(verts, uvs, colors, tris, poly, rootSpace, cfg);
        }

        Edge(dMinX, dMinZ, dMaxX, dMinZ, Vector3.back);
        Edge(dMaxX, dMinZ, dMaxX, dMaxZ, Vector3.right);
        Edge(dMaxX, dMaxZ, dMinX, dMaxZ, Vector3.forward);
        Edge(dMinX, dMaxZ, dMinX, dMinZ, Vector3.left);
    }

    private static void FilterToWalkableBands(
        bool[] hits, float[] heights, int nx, int nz, Bounds b, bool deckName, out int hitCount)
    {
        hitCount = 0;
        var yMin = float.PositiveInfinity;
        var yMax = float.NegativeInfinity;
        for (var i = 0; i < hits.Length; i++)
        {
            if (!hits[i])
                continue;
            yMin = Mathf.Min(yMin, heights[i]);
            yMax = Mathf.Max(yMax, heights[i]);
            hitCount++;
        }

        if (hitCount < 3 || yMax < yMin)
            return;

        // Thin collider: whole hit set is one deck — keep all.
        if (b.size.y <= 3.2f || yMax - yMin <= BandSize * 1.5f)
            return;

        var bandCount = Mathf.Max(1, Mathf.CeilToInt((yMax - yMin) / BandSize) + 1);
        var bandHits = new int[bandCount];
        var bandMinX = new float[bandCount];
        var bandMaxX = new float[bandCount];
        var bandMinZ = new float[bandCount];
        var bandMaxZ = new float[bandCount];
        for (var i = 0; i < bandCount; i++)
        {
            bandMinX[i] = float.PositiveInfinity;
            bandMaxX[i] = float.NegativeInfinity;
            bandMinZ[i] = float.PositiveInfinity;
            bandMaxZ[i] = float.NegativeInfinity;
        }

        for (var iz = 0; iz < nz; iz++)
        {
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (!hits[idx])
                    continue;
                var bi = Mathf.Clamp(Mathf.FloorToInt((heights[idx] - yMin) / BandSize), 0, bandCount - 1);
                bandHits[bi]++;
                var wx = b.min.x + ix * (b.size.x / Mathf.Max(1, nx - 1));
                var wz = b.min.z + iz * (b.size.z / Mathf.Max(1, nz - 1));
                bandMinX[bi] = Mathf.Min(bandMinX[bi], wx);
                bandMaxX[bi] = Mathf.Max(bandMaxX[bi], wx);
                bandMinZ[bi] = Mathf.Min(bandMinZ[bi], wz);
                bandMaxZ[bi] = Mathf.Max(bandMaxZ[bi], wz);
            }
        }

        var minBandHits = deckName ? 3 : 5;
        var minSpan = deckName ? 0.45f : 0.75f;
        var keep = new bool[bandCount];
        var any = false;
        for (var i = 0; i < bandCount; i++)
        {
            if (bandHits[i] < minBandHits)
                continue;
            var spanX = bandMaxX[i] - bandMinX[i];
            var spanZ = bandMaxZ[i] - bandMinZ[i];
            // Wall ledge: long in one axis, tiny in the other.
            if (Mathf.Min(spanX, spanZ) < 0.35f && Mathf.Max(spanX, spanZ) > 2.5f)
                continue;
            if (spanX < minSpan && spanZ < minSpan)
                continue;
            // Need real area, not a line of hits on a panel top.
            if (spanX * spanZ < (deckName ? 0.35f : 0.7f))
                continue;
            keep[i] = true;
            any = true;
        }

        if (!any)
        {
            // Fall back: keep the single densest band if it spans enough.
            var best = -1;
            var bestN = 0;
            for (var i = 0; i < bandCount; i++)
            {
                if (bandHits[i] > bestN)
                {
                    bestN = bandHits[i];
                    best = i;
                }
            }

            if (best >= 0 && bestN >= minBandHits)
            {
                var spanX = bandMaxX[best] - bandMinX[best];
                var spanZ = bandMaxZ[best] - bandMinZ[best];
                if (spanX * spanZ >= 0.5f && Mathf.Min(spanX, spanZ) >= 0.3f)
                    keep[best] = true;
                else
                {
                    System.Array.Clear(hits, 0, hits.Length);
                    hitCount = 0;
                    return;
                }
            }
            else
            {
                System.Array.Clear(hits, 0, hits.Length);
                hitCount = 0;
                return;
            }
        }

        hitCount = 0;
        for (var iz = 0; iz < nz; iz++)
        {
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (!hits[idx])
                    continue;
                var bi = Mathf.Clamp(Mathf.FloorToInt((heights[idx] - yMin) / BandSize), 0, bandCount - 1);
                if (!keep[bi])
                {
                    hits[idx] = false;
                    continue;
                }

                hitCount++;
            }
        }
    }

    private static bool BuildMeshFromHits(
        bool[] hits, float[] heights, int nx, int nz, Bounds b, float step, float stepZ,
        Transform rootSpace, Collider host, Config cfg, out Mesh? mesh, out Mesh? lipMesh, out Mesh? glowMesh)
    {
        mesh = null;
        lipMesh = null;
        glowMesh = null;

        // Grid centers + seat rim on host (DeckInset / EdgePush). Dense multi-band sampling
        // (maxAxis 96) is what softens circular stair-teeth — keep seating for coverage.
        var gx = new float[nx * nz];
        var gz = new float[nx * nz];
        var px = new float[nx * nz];
        var pz = new float[nx * nz];
        var py = new float[nx * nz];
        var deckInset = cfg.LipDeckInset.Value;
        var edgePush = cfg.LipEdgePush.Value;
        for (var iz = 0; iz < nz; iz++)
        {
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (!hits[idx])
                    continue;
                gx[idx] = b.min.x + ix * step;
                gz[idx] = b.min.z + iz * stepZ;
                px[idx] = gx[idx];
                pz[idx] = gz[idx];
                py[idx] = heights[idx];

                var ox = 0f;
                var oz = 0f;
                if (ix == 0 || !hits[idx - 1]) ox -= 1f;
                if (ix == nx - 1 || !hits[idx + 1]) ox += 1f;
                if (iz == 0 || !hits[idx - nx]) oz -= 1f;
                if (iz == nz - 1 || !hits[idx + nx]) oz += 1f;
                if (ox * ox + oz * oz < 0.01f)
                    continue;

                var reach = Mathf.Max(step, stepZ) * 1.35f;
                if (ExpandToHostEdge(host, gx[idx], py[idx], gz[idx], ox, oz, reach, edgePush: 0f,
                        out var ex, out var ey, out var ez))
                {
                    var outward = new Vector3(ox, 0f, oz).normalized;
                    var inset = Mathf.Clamp(deckInset - edgePush, -0.12f, 0.22f);
                    px[idx] = ex - outward.x * inset;
                    pz[idx] = ez - outward.z * inset;
                    py[idx] = ey;
                }
            }
        }

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var colors = new List<Color>();
        var indexOf = new int[nx * nz];
        for (var i = 0; i < indexOf.Length; i++)
            indexOf[i] = -1;

        for (var iz = 0; iz < nz; iz++)
        {
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (!hits[idx])
                    continue;
                indexOf[idx] = verts.Count;
                verts.Add(rootSpace.InverseTransformPoint(new Vector3(px[idx], py[idx], pz[idx])));
                uvs.Add(LavaTexture.WorldToUv(px[idx], pz[idx]));
                colors.Add(Color.white);
            }
        }

        var tris = new List<int>();
        for (var iz = 0; iz < nz - 1; iz++)
        {
            for (var ix = 0; ix < nx - 1; ix++)
            {
                var i00 = indexOf[iz * nx + ix];
                var i10 = indexOf[iz * nx + ix + 1];
                var i01 = indexOf[(iz + 1) * nx + ix];
                var i11 = indexOf[(iz + 1) * nx + ix + 1];
                if (i00 >= 0 && i10 >= 0 && i11 >= 0)
                {
                    tris.Add(i00);
                    tris.Add(i11);
                    tris.Add(i10);
                }
                if (i00 >= 0 && i11 >= 0 && i01 >= 0)
                {
                    tris.Add(i00);
                    tris.Add(i01);
                    tris.Add(i11);
                }
            }
        }

        if (tris.Count < 3)
            return false;

        // Skirt baked into the floor mesh — seamless hangover, no separate lip objects.
        if (cfg.LipEnabled.Value && cfg.LipBakeIntoFloor.Value)
            AppendOccupancySkirt(verts, uvs, colors, tris, hits, indexOf, px, py, pz, nx, nz, rootSpace, cfg);

        mesh = new Mesh { name = "TheFloorIsLava_Deck" };
        if (verts.Count > 65000)
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.SetUVs(1, uvs);
        mesh.SetColors(colors);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        // Glow the full crust mesh (Spawn falls back when null) so baked ledges match floor
        // brightness instead of a pale translucent apron around a glowing center.
        glowMesh = null;

        // Legacy separate lip mesh only when not baking into floor and not using merge pass.
        if (cfg.LipEnabled.Value && !cfg.LipBakeIntoFloor.Value && !cfg.LipMergeNeighbors.Value)
            lipMesh = BuildLipMesh(hits, px, py, pz, nx, nz, step, stepZ, rootSpace, cfg);
        return true;
    }

    /// <summary>
    /// Inverse-droplet hangs along the deck rim: thick cooled mass at the ledge,
    /// tapering to faded tips (reference drip-curtain silhouettes).
    /// </summary>
    private static void AppendOccupancySkirt(
        List<Vector3> verts, List<Vector2> uvs, List<Color> colors, List<int> tris,
        bool[] hits, int[] indexOf, float[] px, float[] py, float[] pz,
        int nx, int nz, Transform rootSpace, Config cfg)
    {
        bool MissE(int ix, int iz) => ix + 1 >= nx || !hits[iz * nx + ix + 1];
        bool MissW(int ix, int iz) => ix == 0 || !hits[iz * nx + ix - 1];
        bool MissN(int ix, int iz) => iz + 1 >= nz || !hits[(iz + 1) * nx + ix];
        bool MissS(int ix, int iz) => iz == 0 || !hits[(iz - 1) * nx + ix];

        var poly = new List<(Vector3 p, Vector3 outward)>(64);

        void Flush()
        {
            if (poly.Count >= 1)
                EmitInverseDropletsAlong(verts, uvs, colors, tris, poly, rootSpace, cfg);
            poly.Clear();
        }

        void Add(int ix, int iz, Vector3 outward)
        {
            var idx = iz * nx + ix;
            if (!hits[idx] || indexOf[idx] < 0)
            {
                Flush();
                return;
            }
            poly.Add((new Vector3(px[idx], py[idx], pz[idx]), outward));
        }

        // East / west runs (walk Z).
        for (var ix = 0; ix < nx; ix++)
        {
            for (var iz = 0; iz < nz; iz++)
            {
                var idx = iz * nx + ix;
                if (hits[idx] && MissE(ix, iz))
                    Add(ix, iz, Vector3.right);
                else
                    Flush();
            }
            Flush();
            for (var iz = 0; iz < nz; iz++)
            {
                var idx = iz * nx + ix;
                if (hits[idx] && MissW(ix, iz))
                    Add(ix, iz, Vector3.left);
                else
                    Flush();
            }
            Flush();
        }

        // North / south runs (walk X).
        for (var iz = 0; iz < nz; iz++)
        {
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (hits[idx] && MissN(ix, iz))
                    Add(ix, iz, Vector3.forward);
                else
                    Flush();
            }
            Flush();
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (hits[idx] && MissS(ix, iz))
                    Add(ix, iz, Vector3.back);
                else
                    Flush();
            }
            Flush();
        }
    }

    /// <summary>
    /// Place overlapping inverse-droplet lobes along a rim polyline.
    /// </summary>
    private static void EmitInverseDropletsAlong(
        List<Vector3> verts, List<Vector2> uvs, List<Color> colors, List<int> tris,
        List<(Vector3 p, Vector3 outward)> poly, Transform rootSpace, Config cfg)
    {
        if (poly == null || poly.Count == 0 || rootSpace == null || cfg == null)
            return;

        var outShelf = Mathf.Clamp(cfg.LipOutRadius.Value, 0.005f, 0.65f);
        var downRadius = Mathf.Clamp(cfg.LipDownRadius.Value, 0.08f, 1.5f);
        var seam = Mathf.Clamp(cfg.LipSeam.Value, 0f, 0.35f);
        var endAlpha = Mathf.Clamp01(cfg.LipEndAlpha.Value);
        var yOff = cfg.LipYOffset.Value;
        var downSegs = Mathf.Clamp(cfg.LipProfileSegs.Value, 4, 16);
        const int acrossSegs = 6;

        // Arc-length table.
        var n = poly.Count;
        var dist = new float[n];
        for (var i = 1; i < n; i++)
            dist[i] = dist[i - 1] + Vector3.Distance(
                new Vector3(poly[i - 1].p.x, 0f, poly[i - 1].p.z),
                new Vector3(poly[i].p.x, 0f, poly[i].p.z));
        var total = dist[n - 1];
        if (n == 1)
            total = 0f;

        // Sample position / outward / tangent at arc length s.
        void SampleAt(float s, out Vector3 p, out Vector3 outward, out Vector3 along)
        {
            if (n == 1)
            {
                p = poly[0].p;
                outward = poly[0].outward;
                outward.y = 0f;
                if (outward.sqrMagnitude < 1e-8f)
                    outward = Vector3.right;
                outward.Normalize();
                along = Vector3.Cross(Vector3.up, outward).normalized;
                return;
            }

            s = Mathf.Clamp(s, 0f, total);
            var i = 1;
            while (i < n - 1 && dist[i] < s)
                i++;
            var d0 = dist[i - 1];
            var d1 = dist[i];
            var u = d1 > d0 + 1e-6f ? (s - d0) / (d1 - d0) : 0f;
            p = Vector3.Lerp(poly[i - 1].p, poly[i].p, u);
            outward = Vector3.Slerp(poly[i - 1].outward, poly[i].outward, u);
            outward.y = 0f;
            if (outward.sqrMagnitude < 1e-8f)
                outward = poly[i].outward;
            outward.y = 0f;
            outward.Normalize();
            var tang = poly[i].p - poly[i - 1].p;
            tang.y = 0f;
            along = tang.sqrMagnitude > 1e-8f
                ? tang.normalized
                : Vector3.Cross(Vector3.up, outward).normalized;
        }

        var cursor = 0f;
        var guard = 0;
        while (guard++ < 64)
        {
            var mid = total <= 1e-4f ? 0f : cursor;
            SampleAt(mid, out var center, out var outward, out var along);
            var n1 = Mathf.PerlinNoise(center.x * 0.71f + 3.1f, center.z * 0.71f + 8.4f);
            var n2 = Mathf.PerlinNoise(center.x * 1.3f + 1.7f, center.z * 1.3f + 4.2f);
            var n3 = Mathf.PerlinNoise(center.x * 0.35f + 9.9f, center.z * 0.35f + 2.2f);

            // Soft gaps so lobes read as separate drips, not one slab.
            if (n3 > 0.78f && total > 0.35f)
            {
                cursor += Mathf.Lerp(0.12f, 0.28f, n1);
                if (cursor > total + 0.01f)
                    break;
                continue;
            }

            var halfW = Mathf.Lerp(0.10f, 0.32f, n1) * Mathf.Lerp(0.85f, 1.25f, Mathf.Clamp01(outShelf / 0.25f));
            halfW = Mathf.Clamp(halfW, 0.08f, 0.42f);
            var hang = downRadius * Mathf.Lerp(0.45f, 1.35f, n2);
            // Occasional long needle drip.
            if (n2 > 0.82f)
                hang *= 1.35f;

            EmitInverseDroplet(
                verts, uvs, colors, tris, rootSpace,
                center, outward, along, halfW, hang, outShelf, seam, yOff,
                downSegs, acrossSegs, endAlpha);

            if (total <= 1e-4f)
                break;

            // Overlap a bit so the top mass reads continuous along the ledge.
            cursor += halfW * Mathf.Lerp(1.05f, 1.55f, n1);
            if (cursor > total + halfW * 0.25f)
                break;
        }
    }

    /// <summary>
    /// Single inverse-droplet lobe in the vertical plane of the ledge (wide at top, point + fade at tip).
    /// </summary>
    private static void EmitInverseDroplet(
        List<Vector3> verts, List<Vector2> uvs, List<Color> colors, List<int> tris,
        Transform rootSpace,
        Vector3 center, Vector3 outward, Vector3 along,
        float halfWidth, float hangLen, float outShelf, float seam, float yOff,
        int downSegs, int acrossSegs, float endAlpha)
    {
        outward.y = 0f;
        along.y = 0f;
        if (outward.sqrMagnitude < 1e-8f)
            outward = Vector3.right;
        if (along.sqrMagnitude < 1e-8f)
            along = Vector3.Cross(Vector3.up, outward);
        outward.Normalize();
        along.Normalize();

        hangLen = Mathf.Max(0.06f, hangLen);
        halfWidth = Mathf.Max(0.05f, halfWidth);
        var start = verts.Count;

        for (var i = 0; i <= downSegs; i++)
        {
            var v = i / (float)downSegs;

            // Inverse droplet half-width: plump near top, needle tip.
            var plump = 1f + 0.22f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(v * 1.15f));
            var hw = halfWidth * Mathf.Pow(1f - v, 0.52f) * plump;
            if (v > 0.88f)
                hw *= Mathf.Clamp01((1f - v) / 0.12f);

            // Drop under the rim first, then shelf out. A horizontal OutRadius apron at deck
            // height reads as a washed/transparent "ledge layer" from above (ZWrite off).
            var shelfT = Mathf.Clamp01((v - 0.28f) / 0.22f);
            var outAmt = outShelf * shelfT;
            var downAmt = hangLen * Mathf.Pow(v, 0.9f);

            // Same vertex tint as the lava floor so baked hangs merge instead of a pale film.
            var col = Color.white;

            for (var j = 0; j <= acrossSegs; j++)
            {
                var u = (j / (float)acrossSegs) * 2f - 1f;
                var edgeRound = Mathf.Sqrt(Mathf.Max(0f, 1f - u * u));
                var lat = along * (u * hw);
                var wp = center + lat + outward * (outAmt + 0.01f * (1f - edgeRound) * (1f - v));
                wp.y = center.y + yOff - downAmt;

                verts.Add(rootSpace.InverseTransformPoint(wp));
                uvs.Add(LavaTexture.WorldToUv(wp.x, wp.z));
                colors.Add(col);
            }
        }

        for (var i = 0; i < downSegs; i++)
        {
            for (var j = 0; j < acrossSegs; j++)
            {
                var i00 = start + i * (acrossSegs + 1) + j;
                var i10 = i00 + 1;
                var i01 = i00 + (acrossSegs + 1);
                var i11 = i01 + 1;
                // Cull-off already shows both sides — duplicate opposite winding z-fights with ZWrite.
                tris.Add(i00); tris.Add(i01); tris.Add(i11);
                tris.Add(i00); tris.Add(i11); tris.Add(i10);
            }
        }
    }

    /// <summary>90° L hang for legacy separate-lip paths. t in [0,1].</summary>
    private static void EvalHang90(float t, float outRadius, float downRadius, float seam,
        out float outAmt, out float downAmt)
    {
        const float corner = 0.28f;
        t = Mathf.Clamp01(t);
        if (t <= corner)
        {
            var u = corner > 1e-6f ? t / corner : 1f;
            outAmt = -seam + (outRadius + seam) * u;
            downAmt = 0f;
        }
        else
        {
            outAmt = outRadius;
            downAmt = downRadius * ((t - corner) / (1f - corner));
        }
    }

    /// <summary>
    /// Walk outward from a rim sample until the host top ends — seats lava on the real lip.
    /// </summary>
    private static bool ExpandToHostEdge(
        Collider host, float x, float y, float z, float ox, float oz, float maxReach, float edgePush,
        out float ex, out float ey, out float ez)
    {
        ex = x;
        ey = y;
        ez = z;
        if (host == null)
            return false;

        var outward = new Vector3(ox, 0f, oz);
        if (outward.sqrMagnitude < 0.01f)
            return false;
        outward.Normalize();

        var bestX = x;
        var bestY = y;
        var bestZ = z;
        var found = false;
        var step = 0.02f;
        for (var d = step; d <= maxReach; d += step)
        {
            var px = x + outward.x * d;
            var pz = z + outward.z * d;
            var origin = new Vector3(px, y + 0.45f, pz);
            if (!host.Raycast(new Ray(origin, Vector3.down), out var hit, 1.4f))
                break;
            if (hit.normal.y < 0.35f)
                break;

            bestX = hit.point.x;
            bestY = hit.point.y + Lift;
            bestZ = hit.point.z;
            found = true;
        }

        if (!found)
            return false;

        bestX += outward.x * edgePush;
        bestZ += outward.z * edgePush;
        ex = bestX;
        ey = bestY;
        ez = bestZ;
        return true;
    }

    /// <summary>
    /// Extrude a welded world-space rim polyline into a lip curtain mesh.
    /// </summary>
    public static Mesh? ExtrudeLipPolyline(List<LipPathPoint> path, Transform rootSpace, Config cfg)
    {
        if (path == null || path.Count < 2 || rootSpace == null || cfg == null)
            return null;

        var profileSegs = Mathf.Clamp(cfg.LipProfileSegs.Value, 3, 16);
        var seam = Mathf.Max(0f, cfg.LipSeam.Value);
        var outRadius = Mathf.Max(0.02f, cfg.LipOutRadius.Value);
        var downRadius = Mathf.Max(0.05f, cfg.LipDownRadius.Value);
        var endAlpha = Mathf.Clamp01(cfg.LipEndAlpha.Value);
        var yOff = cfg.LipYOffset.Value;
        var cornerArc = Mathf.Clamp(cfg.LipCornerArc.Value, 0, 8);

        var closed = path.Count >= 3 &&
                     (path[0].P - path[path.Count - 1].P).sqrMagnitude < 1e-4f;
        var nPts = closed ? path.Count - 1 : path.Count;
        if (nPts < 2)
            return null;

        // Optional corner rounding on sharp turns.
        var smooth = new List<LipPathPoint>(nPts * 2);
        for (var i = 0; i < nPts; i++)
        {
            var prev = path[(i - 1 + nPts) % nPts];
            var cur = path[i];
            var next = path[(i + 1) % nPts];
            if (!closed && (i == 0 || i == nPts - 1))
            {
                smooth.Add(cur);
                continue;
            }

            var d0 = cur.P - prev.P;
            var d1 = next.P - cur.P;
            d0.y = 0f;
            d1.y = 0f;
            if (d0.sqrMagnitude < 1e-8f || d1.sqrMagnitude < 1e-8f ||
                cornerArc <= 0 || Vector3.Dot(d0.normalized, d1.normalized) > 0.92f)
            {
                smooth.Add(cur);
                continue;
            }

            for (var k = 0; k <= cornerArc; k++)
            {
                var u = k / (float)cornerArc;
                var o = Vector3.Slerp(cur.Outward.normalized, next.Outward.normalized, u);
                if (o.sqrMagnitude < 1e-6f)
                    o = cur.Outward;
                o.Normalize();
                smooth.Add(new LipPathPoint { P = cur.P, Outward = o, Y = cur.Y });
            }
        }

        if (smooth.Count < 2)
            return null;

        var verts = new List<Vector3>(smooth.Count * (profileSegs + 1));
        var uvs = new List<Vector2>(verts.Capacity);
        var colors = new List<Color>(verts.Capacity);
        var tris = new List<int>(smooth.Count * profileSegs * 6);
        var start = 0;
        var colCount = smooth.Count;

        for (var i = 0; i < colCount; i++)
        {
            var pt = smooth[i];
            var outward = pt.Outward;
            outward.y = 0f;
            if (outward.sqrMagnitude < 1e-6f)
            {
                var i1 = Mathf.Min(i + 1, colCount - 1);
                var i0 = Mathf.Max(i - 1, 0);
                var tng = smooth[i1].P - smooth[i0].P;
                tng.y = 0f;
                outward = Vector3.Cross(Vector3.up, tng);
            }
            outward.Normalize();

            for (var s = 0; s <= profileSegs; s++)
            {
                var t = s / (float)profileSegs;
                EvalHang90(t, outRadius, downRadius, seam, out var outAmt, out var downAmt);
                var wp = new Vector3(pt.P.x, pt.Y + yOff, pt.P.z) + outward * outAmt;
                wp.y -= downAmt;
                verts.Add(rootSpace.InverseTransformPoint(wp));
                uvs.Add(LavaTexture.WorldToUv(wp.x, wp.z));
                colors.Add(new Color(1f, 1f, 1f, 1f));
            }
        }

        var segs = closed ? colCount : colCount - 1;
        for (var i = 0; i < segs; i++)
        {
            var iNext = closed ? (i + 1) % colCount : i + 1;
            for (var s = 0; s < profileSegs; s++)
            {
                var i00 = start + i * (profileSegs + 1) + s;
                var i10 = start + iNext * (profileSegs + 1) + s;
                tris.Add(i00); tris.Add(i10); tris.Add(i10 + 1);
                tris.Add(i00); tris.Add(i10 + 1); tris.Add(i00 + 1);
            }
        }

        if (tris.Count < 3)
            return null;

        var lip = new Mesh { name = "TheFloorIsLava_LipMerged" };
        if (verts.Count > 65000)
            lip.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        EnsureLipHangsOutAndDown(verts, colCount, profileSegs + 1, rootSpace);
        lip.SetVertices(verts);
        lip.SetTriangles(tris, 0);
        lip.SetUVs(0, uvs);
        lip.SetUVs(1, uvs);
        lip.SetColors(colors);
        lip.RecalculateNormals();
        lip.RecalculateBounds();
        return lip;
    }

    private static void EnsureLipHangsOutAndDown(
        List<Vector3> localVerts, int columns, int rows, Transform rootSpace) =>
        EnsureLipHangsOutAndDown(localVerts, 0, columns, rows, rootSpace);

    private static void EnsureLipHangsOutAndDown(
        List<Vector3> localVerts, int start, int columns, int rows, Transform rootSpace)
    {
        if (localVerts == null || columns < 1 || rows < 2 ||
            start + columns * rows > localVerts.Count)
            return;

        var centerSum = Vector3.zero;
        for (var c = 0; c < columns; c++)
            centerSum += rootSpace.TransformPoint(localVerts[start + c * rows]);
        var center = centerSum / columns;

        for (var c = 0; c < columns; c++)
        {
            var i0 = start + c * rows;
            var iTip = i0 + rows - 1;
            var root = rootSpace.TransformPoint(localVerts[i0]);
            var tip = rootSpace.TransformPoint(localVerts[iTip]);

            var rootFlat = new Vector3(root.x, 0f, root.z);
            var tipFlat = new Vector3(tip.x, 0f, tip.z);
            var centerFlat = new Vector3(center.x, 0f, center.z);
            var rootDist = (rootFlat - centerFlat).sqrMagnitude;
            var tipDist = (tipFlat - centerFlat).sqrMagnitude;

            var flipOut = tipDist + 1e-4f < rootDist;
            var flipDown = tip.y > root.y + 0.001f;

            if (!flipOut && !flipDown)
                continue;

            for (var r = 1; r < rows; r++)
            {
                var iw = rootSpace.TransformPoint(localVerts[i0 + r]);
                if (flipOut)
                {
                    iw.x = root.x - (iw.x - root.x);
                    iw.z = root.z - (iw.z - root.z);
                }
                if (flipDown || iw.y > root.y)
                    iw.y = root.y - Mathf.Abs(iw.y - root.y);
                localVerts[i0 + r] = rootSpace.InverseTransformPoint(iw);
            }
        }
    }

    /// <summary>
    /// Continuous lip curtain from a world XZ occupancy mask (used by per-piece lips).
    /// </summary>
    public static Mesh? BuildLipMeshPublic(
        bool[] hits, float[] rx, float[] ry, float[] rz, int nx, int nz, float step, float stepZ,
        Transform rootSpace, Config cfg) =>
        BuildLipMesh(hits, rx, ry, rz, nx, nz, step, stepZ, rootSpace, cfg);

    /// <summary>
    /// Continuous lip curtain from the snapped deck rim, extruded out+down.
    /// Rim verts are the same XZ as the pool edge so there is no air gap.
    /// </summary>
    private static Mesh? BuildLipMesh(
        bool[] hits, float[] rx, float[] ry, float[] rz, int nx, int nz, float step, float stepZ,
        Transform rootSpace, Config cfg)
    {
        var profileSegs = Mathf.Clamp(cfg.LipProfileSegs.Value, 3, 16);
        var seam = Mathf.Max(0f, cfg.LipSeam.Value);
        var baseOut = Mathf.Max(0.02f, cfg.LipOutRadius.Value);
        var baseDown = Mathf.Max(0.05f, cfg.LipDownRadius.Value);
        var outRadius = Mathf.Clamp(Mathf.Min(step, stepZ) * cfg.LipOutScale.Value,
            baseOut * 0.8f, baseOut * 1.2f);
        var downRadius = Mathf.Clamp(Mathf.Min(step, stepZ) * cfg.LipDownScale.Value,
            baseDown * 0.8f, baseDown * 1.2f);
        var endAlpha = Mathf.Clamp01(cfg.LipEndAlpha.Value);
        var yOff = cfg.LipYOffset.Value;
        var cornerArc = Mathf.Clamp(cfg.LipCornerArc.Value, 0, 8);
        var hx = step * 0.5f;
        var hz = stepZ * 0.5f;

        // Directed silhouette edges in world XZ (a → b), with outward and heights.
        var edges = new List<(Vector3 a, Vector3 b, Vector3 outward, float ya, float yb)>(256);

        bool MissE(int ix, int iz) => ix + 1 >= nx || !hits[iz * nx + ix + 1];
        bool MissW(int ix, int iz) => ix == 0 || !hits[iz * nx + ix - 1];
        bool MissN(int ix, int iz) => iz + 1 >= nz || !hits[(iz + 1) * nx + ix];
        bool MissS(int ix, int iz) => iz == 0 || !hits[(iz - 1) * nx + ix];

        for (var iz = 0; iz < nz; iz++)
        {
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (!hits[idx])
                    continue;
                // rx/rz are snapped deck rim positions for border cells.
                var cx = rx[idx];
                var cz = rz[idx];
                var cy = ry[idx];

                // Edges sit on the deck rim. Corner cells share the snapped (cx,cz)
                // so polylines chain without gaps (same join topology as cell faces).
                if (MissE(ix, iz))
                {
                    var zA = MissS(ix, iz) ? cz : cz - hz;
                    var zB = MissN(ix, iz) ? cz : cz + hz;
                    edges.Add((new Vector3(cx, 0f, zA), new Vector3(cx, 0f, zB),
                        Vector3.right, cy, cy));
                }

                if (MissN(ix, iz))
                {
                    var xA = MissE(ix, iz) ? cx : cx + hx;
                    var xB = MissW(ix, iz) ? cx : cx - hx;
                    edges.Add((new Vector3(xA, 0f, cz), new Vector3(xB, 0f, cz),
                        Vector3.forward, cy, cy));
                }

                if (MissW(ix, iz))
                {
                    var zA = MissN(ix, iz) ? cz : cz + hz;
                    var zB = MissS(ix, iz) ? cz : cz - hz;
                    edges.Add((new Vector3(cx, 0f, zA), new Vector3(cx, 0f, zB),
                        Vector3.left, cy, cy));
                }

                if (MissS(ix, iz))
                {
                    var xA = MissW(ix, iz) ? cx : cx - hx;
                    var xB = MissE(ix, iz) ? cx : cx + hx;
                    edges.Add((new Vector3(xA, 0f, cz), new Vector3(xB, 0f, cz),
                        Vector3.back, cy, cy));
                }
            }
        }

        if (edges.Count == 0)
            return null;

        // Chain edges into polylines by matching endpoints.
        var used = new bool[edges.Count];
        var loops = new List<List<(Vector3 p, Vector3 outward, float y)>>(8);
        const float joinEps = 0.0025f; // ~5 cm — snapped rims aren't exact grid.

        for (var start = 0; start < edges.Count; start++)
        {
            if (used[start])
                continue;

            var loop = new List<(Vector3 p, Vector3 outward, float y)>(32);
            var ei = start;
            used[ei] = true;
            var (a0, b0, o0, ya0, yb0) = edges[ei];
            loop.Add((a0, o0, ya0));
            loop.Add((b0, o0, yb0));
            var cursor = b0;
            var guard = 0;

            while (guard++ < edges.Count + 2)
            {
                // Closed back to start?
                if (loop.Count >= 3 && (cursor - a0).sqrMagnitude <= joinEps)
                {
                    // Smooth the closing joint.
                    var n = loop.Count - 1;
                    var oAvg = loop[n].outward + o0;
                    oAvg.y = 0f;
                    if (oAvg.sqrMagnitude > 1e-6f)
                        loop[n] = (loop[n].p, oAvg.normalized, loop[n].y);
                    break;
                }

                var found = -1;
                var bestDot = -2f;
                for (var j = 0; j < edges.Count; j++)
                {
                    if (used[j])
                        continue;
                    var (a, b, o, ya, yb) = edges[j];
                    if ((a - cursor).sqrMagnitude > joinEps)
                        continue;
                    var prevDir = cursor - loop[loop.Count - 2].p;
                    prevDir.y = 0f;
                    var nextDir = b - a;
                    nextDir.y = 0f;
                    var dot = prevDir.sqrMagnitude > 1e-8f && nextDir.sqrMagnitude > 1e-8f
                        ? Vector3.Dot(prevDir.normalized, nextDir.normalized)
                        : 1f;
                    if (dot > bestDot)
                    {
                        bestDot = dot;
                        found = j;
                    }
                }

                if (found < 0)
                    break;

                used[found] = true;
                var (fa, fb, fo, fya, fyb) = edges[found];
                // Smooth outward at the shared vertex.
                var joint = loop.Count - 1;
                var mix = loop[joint].outward + fo;
                mix.y = 0f;
                if (mix.sqrMagnitude > 1e-6f)
                    loop[joint] = (loop[joint].p, mix.normalized, 0.5f * (loop[joint].y + fya));
                loop.Add((fb, fo, fyb));
                cursor = fb;
            }

            if (loop.Count >= 2)
                loops.Add(loop);
        }

        if (loops.Count == 0)
            return null;

        var verts = new List<Vector3>(512);
        var uvs = new List<Vector2>(512);
        var colors = new List<Color>(512);
        var tris = new List<int>(1024);

        foreach (var loop in loops)
        {
            // Drop duplicate closing point for open extrusion; keep if closed for wrap.
            var closed = loop.Count >= 3 &&
                         (loop[0].p - loop[loop.Count - 1].p).sqrMagnitude <= joinEps;
            var nPts = closed ? loop.Count - 1 : loop.Count;
            if (nPts < 2)
                continue;

            // Chaikin-ish corner round: insert arc samples at sharp turns.
            var path = new List<(Vector3 p, Vector3 outward, float y)>(nPts * 2);
            for (var i = 0; i < nPts; i++)
            {
                var prev = loop[(i - 1 + nPts) % nPts];
                var cur = loop[i];
                var next = loop[(i + 1) % nPts];
                if (!closed && (i == 0 || i == nPts - 1))
                {
                    path.Add(cur);
                    continue;
                }

                var d0 = cur.p - prev.p;
                var d1 = next.p - cur.p;
                d0.y = 0f;
                d1.y = 0f;
                if (d0.sqrMagnitude < 1e-8f || d1.sqrMagnitude < 1e-8f)
                {
                    path.Add(cur);
                    continue;
                }

                d0.Normalize();
                d1.Normalize();
                var turn = Vector3.Dot(d0, d1);
                if (turn > 0.92f)
                {
                    path.Add(cur); // nearly straight
                    continue;
                }

                // Round the corner with a few samples (fills gaps between axis lips).
                var arc = cornerArc;
                if (arc <= 0)
                {
                    path.Add(cur);
                    continue;
                }

                for (var k = 0; k <= arc; k++)
                {
                    var u = k / (float)arc;
                    var o = Vector3.Slerp(cur.outward.normalized, next.outward.normalized, u);
                    if (o.sqrMagnitude < 1e-6f)
                        o = cur.outward;
                    o.Normalize();
                    // Keep corner on the rim (no outward bulge that opens a seam).
                    path.Add((cur.p, o, cur.y));
                }
            }

            if (path.Count < 2)
                continue;

            var colCount = path.Count;
            var start = verts.Count;
            for (var i = 0; i < colCount; i++)
            {
                var (p, outward, y) = path[i];
                outward.y = 0f;
                if (outward.sqrMagnitude < 1e-6f)
                {
                    // Fallback from path tangent.
                    var i1 = Mathf.Min(i + 1, colCount - 1);
                    var i0 = Mathf.Max(i - 1, 0);
                    var tng = path[i1].p - path[i0].p;
                    tng.y = 0f;
                    outward = Vector3.Cross(Vector3.up, tng);
                }
                outward.Normalize();

                for (var s = 0; s <= profileSegs; s++)
                {
                    var t = s / (float)profileSegs;
                    EvalHang90(t, outRadius, downRadius, seam, out var outAmt, out var downAmt);
                    var wp = new Vector3(p.x, y + yOff, p.z) + outward * outAmt;
                    wp.y -= downAmt;
                    verts.Add(rootSpace.InverseTransformPoint(wp));
                    uvs.Add(LavaTexture.WorldToUv(wp.x, wp.z));
                    colors.Add(new Color(1f, 1f, 1f, 1f));
                }
            }

            EnsureLipHangsOutAndDown(verts, start, colCount, profileSegs + 1, rootSpace);

            var cols = closed ? colCount : colCount - 1;
            for (var i = 0; i < cols; i++)
            {
                var iNext = closed ? (i + 1) % colCount : i + 1;
                for (var s = 0; s < profileSegs; s++)
                {
                    var i00 = start + i * (profileSegs + 1) + s;
                    var i10 = start + iNext * (profileSegs + 1) + s;
                    var i01 = i00 + 1;
                    var i11 = i10 + 1;
                    tris.Add(i00); tris.Add(i10); tris.Add(i11);
                    tris.Add(i00); tris.Add(i11); tris.Add(i01);
                }
            }
        }

        if (tris.Count < 3)
            return null;

        var lip = new Mesh { name = "TheFloorIsLava_Lip" };
        if (verts.Count > 65000)
            lip.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        lip.SetVertices(verts);
        lip.SetTriangles(tris, 0);
        lip.SetUVs(0, uvs);
        lip.SetUVs(1, uvs);
        lip.SetColors(colors);
        lip.RecalculateNormals();
        lip.RecalculateBounds();
        Plugin.LogInfo($"Lava lip: loops={loops.Count} verts={verts.Count} tris={tris.Count / 3}");
        return lip;
    }

    /// <summary>
    /// Mild close + hole fill — rounder pools without bridging open air between beams.
    /// </summary>
    private static void SoftenSilhouette(bool[] hits, float[] heights, int nx, int nz, bool deckName)
    {
        MorphClose(hits, heights, nx, nz);
        FillHoles(hits, heights, nx, nz, passes: deckName ? 2 : 1);
    }

    /// <summary>
    /// Drop heightfield cells that no longer hit the host collider (MorphClose air-fill).
    /// </summary>
    private static void PruneUnsupportedHits(
        Collider col, bool[] hits, float[] heights, int nx, int nz, Bounds b,
        float step, float stepZ, float normalMin)
    {
        if (col == null)
            return;
        var originY = b.max.y + 0.55f;
        var maxDist = b.size.y + 2.2f;
        for (var iz = 0; iz < nz; iz++)
        {
            var z = b.min.z + iz * stepZ;
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (!hits[idx])
                    continue;
                var x = b.min.x + ix * step;
                if (!col.Raycast(new Ray(new Vector3(x, originY, z), Vector3.down), out var hit, maxDist) ||
                    hit.normal.y < normalMin)
                {
                    hits[idx] = false;
                    continue;
                }

                // Keep height locked to real surface.
                heights[idx] = hit.point.y + Lift;
            }
        }
    }

    /// <summary>
    /// Morphological close (dilate then erode) — fills concave stair-steps so pools read rounder.
    /// Cheap O(n) on the existing sample grid; no extra raycasts.
    /// </summary>
    private static void MorphClose(bool[] hits, float[] heights, int nx, int nz)
    {
        DilateMask(hits, heights, nx, nz, minNeighbors: 3);
        ErodeMask(hits, heights, nx, nz, minNeighbors: 2);
    }

    private static void DilateMask(bool[] hits, float[] heights, int nx, int nz, int minNeighbors)
    {
        var nextHits = (bool[])hits.Clone();
        var nextH = (float[])heights.Clone();
        for (var iz = 1; iz < nz - 1; iz++)
        {
            for (var ix = 1; ix < nx - 1; ix++)
            {
                var idx = iz * nx + ix;
                if (hits[idx])
                    continue;
                var n = 0;
                var sum = 0f;
                void Acc(int j)
                {
                    if (!hits[j]) return;
                    n++;
                    sum += heights[j];
                }
                Acc(idx - 1); Acc(idx + 1); Acc(idx - nx); Acc(idx + nx);
                Acc(idx - nx - 1); Acc(idx - nx + 1); Acc(idx + nx - 1); Acc(idx + nx + 1);
                if (n < minNeighbors)
                    continue;
                nextHits[idx] = true;
                nextH[idx] = sum / n;
            }
        }
        System.Array.Copy(nextHits, hits, hits.Length);
        System.Array.Copy(nextH, heights, heights.Length);
    }

    private static void ErodeMask(bool[] hits, float[] heights, int nx, int nz, int minNeighbors)
    {
        var nextHits = (bool[])hits.Clone();
        for (var iz = 1; iz < nz - 1; iz++)
        {
            for (var ix = 1; ix < nx - 1; ix++)
            {
                var idx = iz * nx + ix;
                if (!hits[idx])
                    continue;
                var n = 0;
                if (hits[idx - 1]) n++;
                if (hits[idx + 1]) n++;
                if (hits[idx - nx]) n++;
                if (hits[idx + nx]) n++;
                // Only trim thin spikes / stair ears — keep solid rim.
                if (n < minNeighbors)
                    nextHits[idx] = false;
            }
        }
        System.Array.Copy(nextHits, hits, hits.Length);
        _ = heights;
    }

    /// <summary>Chamfer distance (ortho=1, diag≈1.414) — rounder iso-alpha than Chebyshev.</summary>
    private static float[] ComputeChamferDistance(bool[] hits, int nx, int nz)
    {
        var dist = new float[hits.Length];
        const float inf = 1e6f;
        const float diag = 1.41421356f;
        for (var i = 0; i < dist.Length; i++)
            dist[i] = hits[i] ? inf : 0f;

        for (var iz = 0; iz < nz; iz++)
        {
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (!hits[idx])
                {
                    dist[idx] = 0f;
                    continue;
                }

                var d = dist[idx];
                if (ix == 0 || iz == 0 || ix == nx - 1 || iz == nz - 1)
                    d = 0f;
                else
                {
                    d = Mathf.Min(d, dist[idx - 1] + 1f);
                    d = Mathf.Min(d, dist[idx - nx] + 1f);
                    d = Mathf.Min(d, dist[idx - nx - 1] + diag);
                    d = Mathf.Min(d, dist[idx - nx + 1] + diag);
                }

                dist[idx] = d;
            }
        }

        for (var iz = nz - 1; iz >= 0; iz--)
        {
            for (var ix = nx - 1; ix >= 0; ix--)
            {
                var idx = iz * nx + ix;
                if (!hits[idx])
                {
                    dist[idx] = 0f;
                    continue;
                }

                var d = dist[idx];
                if (ix == 0 || iz == 0 || ix == nx - 1 || iz == nz - 1)
                    d = 0f;
                else
                {
                    d = Mathf.Min(d, dist[idx + 1] + 1f);
                    d = Mathf.Min(d, dist[idx + nx] + 1f);
                    d = Mathf.Min(d, dist[idx + nx + 1] + diag);
                    d = Mathf.Min(d, dist[idx + nx - 1] + diag);
                }

                dist[idx] = d;
            }
        }

        return dist;
    }

    /// <summary>Chebyshev distance (in cells) from each hit to the nearest miss / border.</summary>
    private static float[] ComputeEdgeDistance(bool[] hits, int nx, int nz)
    {
        return ComputeChamferDistance(hits, nx, nz);
    }

    private static int FillHoles(bool[] hits, float[] heights, int nx, int nz, int passes)
    {
        var count = 0;
        for (var i = 0; i < hits.Length; i++)
        {
            if (hits[i])
                count++;
        }

        for (var pass = 0; pass < passes; pass++)
        {
            var nextHits = (bool[])hits.Clone();
            var nextH = (float[])heights.Clone();
            for (var iz = 1; iz < nz - 1; iz++)
            {
                for (var ix = 1; ix < nx - 1; ix++)
                {
                    var idx = iz * nx + ix;
                    if (hits[idx])
                        continue;

                    var n = 0;
                    var sum = 0f;
                    void Acc(int j)
                    {
                        if (!hits[j])
                            return;
                        n++;
                        sum += heights[j];
                    }

                    Acc(idx - 1);
                    Acc(idx + 1);
                    Acc(idx - nx);
                    Acc(idx + nx);
                    Acc(idx - nx - 1);
                    Acc(idx - nx + 1);
                    Acc(idx + nx - 1);
                    Acc(idx + nx + 1);

                    if (n < 3)
                        continue;

                    nextHits[idx] = true;
                    nextH[idx] = sum / n;
                    count++;
                }
            }

            System.Array.Copy(nextHits, hits, hits.Length);
            System.Array.Copy(nextH, heights, heights.Length);
        }

        count = 0;
        for (var i = 0; i < hits.Length; i++)
        {
            if (hits[i])
                count++;
        }
        return count;
    }

    private static bool TryBuildBoxTop(BoxCollider box, float minUp, Transform rootSpace, Config cfg, out Mesh? mesh,
        out Mesh? lipMesh, out Mesh? glowMesh)
    {
        mesh = null;
        lipMesh = null;
        glowMesh = null;
        var t = box.transform;
        var ax = t.TransformDirection(Vector3.right);
        var ay = t.TransformDirection(Vector3.up);
        var az = t.TransformDirection(Vector3.forward);
        var c = box.center;
        var e = box.size * 0.5f;

        Vector3[] localCorners;
        if (Mathf.Abs(ay.y) >= Mathf.Abs(ax.y) && Mathf.Abs(ay.y) >= Mathf.Abs(az.y))
        {
            if (Mathf.Abs(ay.y) < minUp)
                return false;
            var y = ay.y >= 0f ? c.y + e.y : c.y - e.y;
            localCorners = new[]
            {
                new Vector3(c.x - e.x, y, c.z - e.z),
                new Vector3(c.x + e.x, y, c.z - e.z),
                new Vector3(c.x + e.x, y, c.z + e.z),
                new Vector3(c.x - e.x, y, c.z + e.z),
            };
            if (ay.y < 0f)
                System.Array.Reverse(localCorners);
        }
        else if (Mathf.Abs(ax.y) >= Mathf.Abs(az.y))
        {
            if (Mathf.Abs(ax.y) < minUp)
                return false;
            var x = ax.y >= 0f ? c.x + e.x : c.x - e.x;
            localCorners = new[]
            {
                new Vector3(x, c.y - e.y, c.z - e.z),
                new Vector3(x, c.y + e.y, c.z - e.z),
                new Vector3(x, c.y + e.y, c.z + e.z),
                new Vector3(x, c.y - e.y, c.z + e.z),
            };
            if (ax.y < 0f)
                System.Array.Reverse(localCorners);
        }
        else
        {
            if (Mathf.Abs(az.y) < minUp)
                return false;
            var z = az.y >= 0f ? c.z + e.z : c.z - e.z;
            localCorners = new[]
            {
                new Vector3(c.x - e.x, c.y - e.y, z),
                new Vector3(c.x + e.x, c.y - e.y, z),
                new Vector3(c.x + e.x, c.y + e.y, z),
                new Vector3(c.x - e.x, c.y + e.y, z),
            };
            if (az.y < 0f)
                System.Array.Reverse(localCorners);
        }

        var world = new Vector3[4];
        for (var i = 0; i < 4; i++)
            world[i] = t.TransformPoint(localCorners[i]) + Vector3.up * Lift;

        var area = Vector3.Cross(world[1] - world[0], world[2] - world[0]).magnitude * 0.5f;
        if (area < 0.05f)
            return false;

        // Axis-aligned faded grid covering the top face footprint.
        var minX = world[0].x;
        var maxX = world[0].x;
        var minZ = world[0].z;
        var maxZ = world[0].z;
        var topY = world[0].y;
        for (var i = 1; i < 4; i++)
        {
            minX = Mathf.Min(minX, world[i].x);
            maxX = Mathf.Max(maxX, world[i].x);
            minZ = Mathf.Min(minZ, world[i].z);
            maxZ = Mathf.Max(maxZ, world[i].z);
            topY = Mathf.Max(topY, world[i].y);
        }

        return BuildFadedWorldGrid(rootSpace, minX, maxX, minZ, maxZ, topY, segs: 6, cfg, out mesh, out lipMesh,
            out glowMesh);
    }
}
