// Builds lava overlay meshes by reusing collider geometry (no world raygrids).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheFloorIsLava.Lava;

internal static class LavaOverlayMesh
{
    private const float Lift = 0.04f;
    private const int MaxMeshTris = 40000;
    private const float SampleStep = 0.22f;
    private const int MaxSampleAxis = 96;

    public enum BuildPath
    {
        None,
        BoxTop,
        FilteredFaces,
        SharedLocal,
        RaySampled,
        FlatBounds,
        PipeSharedLocal,
        PlatformSharedLocal,
    }

    public enum BuildFail
    {
        None,
        NullMesh,
        BoxTopTilt,
        ExtractEmpty,
        TallShellNoFaces,
        RaySampleEmpty,
        NotFlatForShared,
        FlatBoundsTooSmall,
    }

    public static bool TryBuild(Collider col, float minUp, out Mesh mesh, out bool worldSpace,
        out bool useSharedAsLocal, out BuildPath path) =>
        TryBuild(col, minUp, out mesh, out worldSpace, out useSharedAsLocal, out path, out _);

    public static bool TryBuild(Collider col, float minUp, out Mesh mesh, out bool worldSpace,
        out bool useSharedAsLocal, out BuildPath path, out BuildFail fail)
    {
        mesh = null!;
        worldSpace = true;
        useSharedAsLocal = false;
        path = BuildPath.None;
        fail = BuildFail.None;

        switch (col)
        {
            case BoxCollider box:
                if (IsThickVolume(box))
                {
                    if (TryBuildRaySampled(box, minUp, out mesh))
                    {
                        path = BuildPath.RaySampled;
                        return true;
                    }
                    fail = BuildFail.RaySampleEmpty;
                    return false;
                }

                mesh = BuildBoxTop(box, minUp)!;
                if (mesh == null)
                {
                    fail = BuildFail.BoxTopTilt;
                    return false;
                }
                path = BuildPath.BoxTop;
                return true;

            case MeshCollider mc:
                return TryBuildMesh(mc, minUp, out mesh, out worldSpace, out useSharedAsLocal, out path, out fail);

            default:
            {
                var b = col.bounds;
                if (b.size.y > 0.85f)
                {
                    if (TryBuildRaySampled(col, minUp, out mesh))
                    {
                        path = BuildPath.RaySampled;
                        return true;
                    }
                    fail = BuildFail.RaySampleEmpty;
                    return false;
                }

                mesh = BuildFlatBounds(b)!;
                if (mesh == null)
                {
                    fail = BuildFail.FlatBoundsTooSmall;
                    return false;
                }
                path = BuildPath.FlatBounds;
                return true;
            }
        }
    }

    private static bool IsThickVolume(BoxCollider box)
    {
        var h = box.bounds.size.y;
        var footprint = box.bounds.size.x * box.bounds.size.z;
        return h > 2.2f && footprint > 4f;
    }

    private static bool TryBuildMesh(MeshCollider mc, float minUp, out Mesh mesh, out bool worldSpace,
        out bool useSharedAsLocal, out BuildPath path, out BuildFail fail)
    {
        mesh = null!;
        // All generated meshes are world-space verts; builder converts to collider-local.
        worldSpace = true;
        useSharedAsLocal = false;
        path = BuildPath.None;
        fail = BuildFail.None;
        var shared = mc.sharedMesh;
        if (shared == null)
        {
            fail = BuildFail.NullMesh;
            return false;
        }

        if (TryExtractUpwardFaces(mc, shared, minUp, out var filtered) && filtered != null)
        {
            mesh = filtered;
            path = BuildPath.FilteredFaces;
            return true;
        }

        if (LevelGeom.IsTallShell(mc) && !LevelGeom.PreferSharedMeshOverlay(mc))
        {
            fail = BuildFail.TallShellNoFaces;
            return false;
        }

        // Top-only heightfield (with grate hole-fill). Never paint full shared mesh —
        // that covers walls/undersides and tracks odd animated materials.
        var fillHoles = LevelGeom.PreferSharedMeshOverlay(mc);
        if (TryBuildRaySampled(mc, minUp, out mesh, out _, fillHoles))
        {
            path = BuildPath.RaySampled;
            return true;
        }

        fail = BuildFail.RaySampleEmpty;
        return false;
    }

    /// <summary>
    /// Grid of downward rays onto this collider only — builds a heightfield of walkable tops.
    /// </summary>
    private static bool TryBuildRaySampled(Collider col, float minUp, out Mesh mesh) =>
        TryBuildRaySampled(col, minUp, out mesh, out _, fillHoles: false);

    private static bool TryBuildRaySampled(Collider col, float minUp, out Mesh mesh, out float hitRatio) =>
        TryBuildRaySampled(col, minUp, out mesh, out hitRatio, fillHoles: false);

    private static bool TryBuildRaySampled(Collider col, float minUp, out Mesh mesh, out float hitRatio,
        bool fillHoles)
    {
        mesh = null!;
        hitRatio = 0f;
        var b = col.bounds;
        if (b.size.x < 0.08f || b.size.z < 0.08f)
            return false;

        // Denser grid on platforms/grates so bars aren't missed before hole-fill.
        var step = fillHoles ? 0.16f : SampleStep;
        var maxAxis = fillHoles ? 128 : MaxSampleAxis;
        var nx = Mathf.Clamp(Mathf.CeilToInt(b.size.x / step) + 1, 2, maxAxis);
        var nz = Mathf.Clamp(Mathf.CeilToInt(b.size.z / step) + 1, 2, maxAxis);
        step = Mathf.Max(b.size.x / (nx - 1), 0.05f);
        var stepZ = Mathf.Max(b.size.z / (nz - 1), 0.05f);

        var heights = new float[nx * nz];
        var hits = new bool[nx * nz];
        var hitCount = 0;
        var originY = b.max.y + 0.35f;
        var maxDist = b.size.y + 1.2f;

        for (var iz = 0; iz < nz; iz++)
        {
            var z = b.min.z + iz * stepZ;
            for (var ix = 0; ix < nx; ix++)
            {
                var x = b.min.x + ix * step;
                var origin = new Vector3(x, originY, z);
                if (!Physics.Raycast(origin, Vector3.down, out var hit, maxDist, ~0, QueryTriggerInteraction.Ignore))
                    continue;
                if (hit.collider != col)
                    continue;
                if (hit.normal.y < minUp * 0.7f)
                    continue;

                var idx = iz * nx + ix;
                heights[idx] = hit.point.y + Lift;
                hits[idx] = true;
                hitCount++;
            }
        }

        if (fillHoles)
            hitCount = FillGrateHoles(hits, heights, nx, nz, passes: 2);

        var cells = nx * nz;
        hitRatio = cells > 0 ? (float)hitCount / cells : 0f;

        if (hitCount < 3)
            return false;

        var verts = new List<Vector3>(hitCount);
        var uvs = new List<Vector2>(hitCount);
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
                var x = b.min.x + ix * step;
                var z = b.min.z + iz * stepZ;
                verts.Add(new Vector3(x, heights[idx], z));
                uvs.Add(new Vector2(x, z));
            }
        }

        var tris = new List<int>(hitCount * 3);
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

        mesh = new Mesh { name = "TheFloorIsLava_OverlaySampled" };
        if (verts.Count > 65000)
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return true;
    }

    /// <summary>Fill isolated empty cells surrounded by hits (grate holes) by averaging neighbor heights.</summary>
    private static int FillGrateHoles(bool[] hits, float[] heights, int nx, int nz, int passes)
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

                    // Need several neighbors so we fill grate gaps, not expand past edges.
                    if (n < 3)
                        continue;

                    nextHits[idx] = true;
                    nextH[idx] = sum / n;
                    count++;
                }
            }

            Array.Copy(nextHits, hits, hits.Length);
            Array.Copy(nextH, heights, heights.Length);
        }

        count = 0;
        for (var i = 0; i < hits.Length; i++)
        {
            if (hits[i])
                count++;
        }
        return count;
    }

    private static Mesh? BuildBoxTop(BoxCollider box, float minUp)
    {
        var t = box.transform;
        var ax = t.TransformDirection(Vector3.right);
        var ay = t.TransformDirection(Vector3.up);
        var az = t.TransformDirection(Vector3.forward);
        var c = box.center;
        var e = box.size * 0.5f;

        Vector3[] localCorners;
        Vector3 liftLocal;
        if (Mathf.Abs(ay.y) >= Mathf.Abs(ax.y) && Mathf.Abs(ay.y) >= Mathf.Abs(az.y))
        {
            if (Mathf.Abs(ay.y) < minUp)
                return null;
            var y = ay.y >= 0f ? c.y + e.y : c.y - e.y;
            localCorners = new[]
            {
                new Vector3(c.x - e.x, y, c.z - e.z),
                new Vector3(c.x + e.x, y, c.z - e.z),
                new Vector3(c.x + e.x, y, c.z + e.z),
                new Vector3(c.x - e.x, y, c.z + e.z),
            };
            liftLocal = (ay.y >= 0f ? Vector3.up : Vector3.down) * (Lift / Mathf.Max(Mathf.Abs(t.lossyScale.y), 0.01f));
        }
        else if (Mathf.Abs(ax.y) >= Mathf.Abs(az.y))
        {
            if (Mathf.Abs(ax.y) < minUp)
                return null;
            var x = ax.y >= 0f ? c.x + e.x : c.x - e.x;
            localCorners = new[]
            {
                new Vector3(x, c.y - e.y, c.z - e.z),
                new Vector3(x, c.y + e.y, c.z - e.z),
                new Vector3(x, c.y + e.y, c.z + e.z),
                new Vector3(x, c.y - e.y, c.z + e.z),
            };
            liftLocal = (ax.y >= 0f ? Vector3.right : Vector3.left) * (Lift / Mathf.Max(Mathf.Abs(t.lossyScale.x), 0.01f));
        }
        else
        {
            if (Mathf.Abs(az.y) < minUp)
                return null;
            var z = az.y >= 0f ? c.z + e.z : c.z - e.z;
            localCorners = new[]
            {
                new Vector3(c.x - e.x, c.y - e.y, z),
                new Vector3(c.x + e.x, c.y - e.y, z),
                new Vector3(c.x + e.x, c.y + e.y, z),
                new Vector3(c.x - e.x, c.y + e.y, z),
            };
            liftLocal = (az.y >= 0f ? Vector3.forward : Vector3.back) * (Lift / Mathf.Max(Mathf.Abs(t.lossyScale.z), 0.01f));
        }

        var world = new Vector3[4];
        for (var i = 0; i < 4; i++)
            world[i] = t.TransformPoint(localCorners[i] + liftLocal);

        var n = Vector3.Cross(world[1] - world[0], world[2] - world[0]);
        if (n.y < 0f)
            (world[1], world[3]) = (world[3], world[1]);

        return MakeQuad(world);
    }

    private static bool TryExtractUpwardFaces(MeshCollider mc, Mesh shared, float minUp, out Mesh? mesh)
    {
        mesh = null;
        if (!shared.isReadable)
            return false;

        Vector3[]? srcVerts;
        int[]? srcTris;
        try
        {
            srcVerts = shared.vertices;
            srcTris = shared.triangles;
        }
        catch
        {
            return false;
        }

        if (srcVerts == null || srcTris == null || srcTris.Length < 3)
            return false;
        if (srcTris.Length / 3 > MaxMeshTris)
            return false;

        var xf = mc.transform;
        var verts = new List<Vector3>(256);
        var tris = new List<int>(256);
        var uvs = new List<Vector2>(256);

        for (var i = 0; i < srcTris.Length; i += 3)
        {
            var w0 = xf.TransformPoint(srcVerts[srcTris[i]]);
            var w1 = xf.TransformPoint(srcVerts[srcTris[i + 1]]);
            var w2 = xf.TransformPoint(srcVerts[srcTris[i + 2]]);
            var n = Vector3.Cross(w1 - w0, w2 - w0);
            if (n.sqrMagnitude < 1e-10f)
                continue;
            n.Normalize();
            if (n.y < minUp)
                continue;

            var lift = n * Lift;
            var i0 = verts.Count;
            verts.Add(w0 + lift);
            verts.Add(w1 + lift);
            verts.Add(w2 + lift);
            uvs.Add(new Vector2(w0.x, w0.z));
            uvs.Add(new Vector2(w1.x, w1.z));
            uvs.Add(new Vector2(w2.x, w2.z));
            tris.Add(i0);
            tris.Add(i0 + 1);
            tris.Add(i0 + 2);
        }

        if (tris.Count < 3)
            return false;

        mesh = new Mesh { name = "TheFloorIsLava_OverlayFiltered" };
        if (verts.Count > 65000)
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return true;
    }

    private static Mesh? BuildFlatBounds(Bounds b)
    {
        if (b.size.x < 0.05f || b.size.z < 0.05f)
            return null;
        var y = b.max.y + Lift;
        return MakeQuad(new[]
        {
            new Vector3(b.min.x, y, b.min.z),
            new Vector3(b.max.x, y, b.min.z),
            new Vector3(b.max.x, y, b.max.z),
            new Vector3(b.min.x, y, b.max.z),
        });
    }

    private static Mesh MakeQuad(Vector3[] worldVerts)
    {
        var mesh = new Mesh { name = "TheFloorIsLava_OverlayQuad" };
        mesh.vertices = worldVerts;
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.uv = new[]
        {
            new Vector2(worldVerts[0].x, worldVerts[0].z),
            new Vector2(worldVerts[1].x, worldVerts[1].z),
            new Vector2(worldVerts[2].x, worldVerts[2].z),
            new Vector2(worldVerts[3].x, worldVerts[3].z),
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
