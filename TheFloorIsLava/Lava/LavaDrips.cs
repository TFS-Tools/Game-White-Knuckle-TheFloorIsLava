// Sparse lava drips hanging from pool ledges / corners (visual only, bake-time).

using System.Collections.Generic;
using UnityEngine;

namespace TheFloorIsLava.Lava;

internal static class LavaDrips
{
    private const int MaxPerPool = 3;
    private const float MinSpacing = 1.8f;
    private const float MinPlatformArea = 1.5f;
    private const float MinPlatformWidth = 0.55f;
    private const float MaxHangVisual = 1.7f;   // 200% of prior 0.85
    private const int HangSegs = 6;
    private const float HalfWidth = 0.33f;      // 300% of prior 0.11

    /// <summary>Place rare drips along the silhouette of a ray-sampled lava pool.</summary>
    public static void TryAttachFromGrid(
        Collider host,
        bool[] hits,
        float[] heights,
        int nx,
        int nz,
        Bounds b,
        float step,
        float stepZ,
        LavaOverlayRoot root,
        Config cfg)
    {
        if (!cfg.LavaDrips.Value || host == null || root == null)
            return;
        if (b.size.x * b.size.z < MinPlatformArea || Mathf.Min(b.size.x, b.size.z) < MinPlatformWidth)
            return;

        var maxY = ResolveMaxY(cfg);
        var maxLen = Mathf.Clamp(cfg.LavaDripMaxLength.Value, 0.35f, MaxHangVisual);
        var stub = Mathf.Clamp(cfg.LavaDripStubLength.Value, 0.35f, 1.1f);

        var candidates = new List<(Vector3 p, Vector3 outward, float score)>(48);
        for (var iz = 0; iz < nz; iz++)
        {
            for (var ix = 0; ix < nx; ix++)
            {
                var idx = iz * nx + ix;
                if (!hits[idx])
                    continue;

                var missL = ix == 0 || !hits[idx - 1];
                var missR = ix == nx - 1 || !hits[idx + 1];
                var missD = iz == 0 || !hits[idx - nx];
                var missU = iz == nz - 1 || !hits[idx + nx];
                if (!(missL || missR || missD || missU))
                    continue;

                var ox = (missR ? 1f : 0f) + (missL ? -1f : 0f);
                var oz = (missU ? 1f : 0f) + (missD ? -1f : 0f);
                if (ox * ox + oz * oz < 0.01f)
                    continue;

                var axes = (missL || missR ? 1 : 0) + (missD || missU ? 1 : 0);
                var wx = b.min.x + ix * step;
                var wz = b.min.z + iz * stepZ;
                var wy = heights[idx];
                if (wy > maxY)
                    continue;

                // Corners common enough to notice; edges rarer.
                var n = Mathf.PerlinNoise(wx * 0.21f + 11.3f, wz * 0.23f + 4.7f);
                var chance = axes >= 2 ? 0.55f : 0.22f;
                if (n > chance)
                    continue;

                candidates.Add((new Vector3(wx, wy, wz), new Vector3(ox, 0f, oz).normalized, (axes >= 2 ? 2f : 1f) + n));
            }
        }

        if (candidates.Count == 0)
            return;

        candidates.Sort((a, b) => b.score.CompareTo(a.score));
        PlaceSparse(host, candidates, root, maxLen, stub, maxY);
    }

    public static void TryAttachFromBounds(Collider host, Bounds b, float topY, LavaOverlayRoot root, Config cfg)
    {
        if (!cfg.LavaDrips.Value || host == null || root == null)
            return;
        if (b.size.x * b.size.z < MinPlatformArea || Mathf.Min(b.size.x, b.size.z) < MinPlatformWidth)
            return;

        var maxY = ResolveMaxY(cfg);
        if (topY > maxY)
            return;

        var maxLen = Mathf.Clamp(cfg.LavaDripMaxLength.Value, 0.35f, MaxHangVisual);
        var stub = Mathf.Clamp(cfg.LavaDripStubLength.Value, 0.35f, 1.1f);

        var pts = new[]
        {
            (new Vector3(b.min.x, topY, b.min.z), new Vector3(-1f, 0f, -1f)),
            (new Vector3(b.max.x, topY, b.min.z), new Vector3(1f, 0f, -1f)),
            (new Vector3(b.max.x, topY, b.max.z), new Vector3(1f, 0f, 1f)),
            (new Vector3(b.min.x, topY, b.max.z), new Vector3(-1f, 0f, 1f)),
            (new Vector3(b.center.x, topY, b.min.z), Vector3.back),
            (new Vector3(b.center.x, topY, b.max.z), Vector3.forward),
            (new Vector3(b.min.x, topY, b.center.z), Vector3.left),
            (new Vector3(b.max.x, topY, b.center.z), Vector3.right),
        };

        var candidates = new List<(Vector3 p, Vector3 outward, float score)>(8);
        for (var i = 0; i < pts.Length; i++)
        {
            var (p, o) = pts[i];
            var n = Mathf.PerlinNoise(p.x * 0.21f + 3.1f, p.z * 0.23f + 9.2f);
            var corner = Mathf.Abs(o.x) > 0.1f && Mathf.Abs(o.z) > 0.1f;
            if (n > (corner ? 0.65f : 0.28f))
                continue;
            candidates.Add((p, o.normalized, (corner ? 2f : 1f) + n));
        }

        candidates.Sort((a, b) => b.score.CompareTo(a.score));
        PlaceSparse(host, candidates, root, maxLen, stub, maxY);
    }

    private static void PlaceSparse(
        Collider host,
        List<(Vector3 p, Vector3 outward, float score)> candidates,
        LavaOverlayRoot root,
        float maxLen,
        float stub,
        float maxY)
    {
        var dripMat = LavaMaterials.GetDrip();
        if (dripMat == null)
            return;

        var placed = new List<Vector3>(MaxPerPool);
        var count = 0;
        for (var i = 0; i < candidates.Count && count < MaxPerPool; i++)
        {
            var (p, outward, _) = candidates[i];
            if (p.y > maxY)
                continue;

            var ok = true;
            for (var j = 0; j < placed.Count; j++)
            {
                if ((placed[j] - p).sqrMagnitude < MinSpacing * MinSpacing)
                {
                    ok = false;
                    break;
                }
            }
            if (!ok)
                continue;

            if (!TryMeasureHang(p, outward, host, stub, maxLen, out var hang))
                continue;

            if (!TryBuildRibbon(p, outward, hang, root.transform, out var mesh) || mesh == null)
                continue;

            Spawn(root, mesh, dripMat, host.name);
            placed.Add(p);
            count++;
        }

        if (count > 0)
            Plugin.LogInfo($"Lava drips: {count} on '{host.name}'.");
    }

    /// <summary>
    /// Accept real lips with a drop, or free-hang stubs when the outward probe finds empty air.
    /// </summary>
    private static bool TryMeasureHang(
        Vector3 anchor, Vector3 outward, Collider host, float stub, float maxLen, out float hang)
    {
        hang = 0f;
        outward.y = 0f;
        if (outward.sqrMagnitude < 0.01f)
            return false;
        outward.Normalize();

        // If floor continues immediately past the lip, skip (coverage fringe).
        var pastFloor = anchor + outward * 0.22f + Vector3.up * 0.12f;
        if (Physics.Raycast(pastFloor, Vector3.down, out var floorHit, 0.55f, ~0, QueryTriggerInteraction.Ignore) &&
            IsSameHost(floorHit, host) &&
            floorHit.point.y > anchor.y - 0.12f)
            return false;

        var bestDrop = 0f;
        var sawVoid = false;
        for (var s = 0; s < 6; s++)
        {
            var probe = anchor + outward * (0.06f + s * 0.07f) + Vector3.up * 0.08f;
            if (!Physics.Raycast(probe, Vector3.down, out var hit, 3.2f, ~0, QueryTriggerInteraction.Ignore))
            {
                sawVoid = true;
                bestDrop = Mathf.Max(bestDrop, stub * 1.4f);
                continue;
            }

            if (IsSameHost(hit, host) && hit.point.y > anchor.y - 0.15f)
                continue;

            sawVoid = true;
            bestDrop = Mathf.Max(bestDrop, Mathf.Max(0.05f, probe.y - hit.point.y));
        }

        if (!sawVoid)
            return false;

        hang = Mathf.Clamp(bestDrop * 0.55f, stub, Mathf.Min(maxLen, MaxHangVisual));
        return hang >= stub * 0.85f;
    }

    private static void Spawn(LavaOverlayRoot root, Mesh mesh, Material material, string name)
    {
        var go = new GameObject($"LavaDrip_{name}");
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
    }

    private static bool TryBuildRibbon(Vector3 anchor, Vector3 outward, float hang, Transform rootSpace, out Mesh? mesh)
    {
        mesh = null;
        outward.y = 0f;
        if (outward.sqrMagnitude < 0.01f)
            return false;
        outward.Normalize();
        var tangent = Vector3.Cross(Vector3.up, outward).normalized;
        if (tangent.sqrMagnitude < 0.01f)
            tangent = Vector3.right;

        var inward = -outward;
        var topC = anchor + inward * 0.04f + Vector3.up * 0.004f;
        var topL = topC - tangent * HalfWidth;
        var topR = topC + tangent * HalfWidth;
        var hangDir = Vector3.Normalize(Vector3.down + outward * 0.12f);
        var tipC = topC + hangDir * hang;
        var tipL = tipC - tangent * (HalfWidth * 0.22f);
        var tipR = tipC + tangent * (HalfWidth * 0.22f);

        var verts = new List<Vector3>(HangSegs * 2);
        var uvs = new List<Vector2>(HangSegs * 2);
        var colors = new List<Color>(HangSegs * 2);
        var tris = new List<int>((HangSegs - 1) * 12);

        for (var r = 0; r < HangSegs; r++)
        {
            var t = r / (float)(HangSegs - 1);
            var ease = Mathf.SmoothStep(0f, 1f, t);
            var w = Mathf.Lerp(1f, 0.16f, ease * ease);
            var left = Vector3.Lerp(topL, tipL, ease);
            var right = Vector3.Lerp(topR, tipR, ease);
            var mid = (left + right) * 0.5f;
            left = mid + (left - mid) * w;
            right = mid + (right - mid) * w;

            var a = Mathf.Lerp(1f, 0.15f, ease * ease);
            var col = new Color(1f, 0.6f, 0.18f, a);
            verts.Add(rootSpace.InverseTransformPoint(left));
            verts.Add(rootSpace.InverseTransformPoint(right));
            colors.Add(col);
            colors.Add(col);
            uvs.Add(new Vector2(0.12f, t));
            uvs.Add(new Vector2(0.88f, t));
        }

        for (var r = 0; r < HangSegs - 1; r++)
        {
            var a = r * 2;
            tris.Add(a); tris.Add(a + 1); tris.Add(a + 3);
            tris.Add(a); tris.Add(a + 3); tris.Add(a + 2);
            tris.Add(a); tris.Add(a + 3); tris.Add(a + 1);
            tris.Add(a); tris.Add(a + 2); tris.Add(a + 3);
        }

        mesh = new Mesh { name = "TheFloorIsLava_Drip" };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.SetUVs(1, uvs);
        mesh.SetColors(colors);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return true;
    }

    private static float ResolveMaxY(Config cfg)
    {
        var y = cfg.LavaDripMaxWorldY.Value;
        return y >= 0f ? y : float.PositiveInfinity;
    }

    private static bool IsSameHost(RaycastHit hit, Collider col)
    {
        if (hit.collider == col)
            return true;
        if (hit.collider == null || col == null)
            return false;
        return hit.collider.transform.IsChildOf(col.transform) ||
               col.transform.IsChildOf(hit.collider.transform);
    }
}
