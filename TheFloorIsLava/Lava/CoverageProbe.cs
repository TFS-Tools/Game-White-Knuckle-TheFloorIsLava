// After each level bake: measure how much walkable surface has lava, using physics only.
// Writes BepInEx/TheFloorIsLava-autoscore.jsonl and a summary, so tests need no manual play.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using UnityEngine;

namespace TheFloorIsLava.Lava;

internal static class CoverageProbe
{
    private const int MaxColumns = 4000;

    private static string? _path;
    private static string? _summaryPath;
    private static readonly List<(string Level, string Region, int Walk, int Cov, string Miss)> Results = new();

    public static void ResetSession()
    {
        EnsureOpen();
        Results.Clear();
        try
        {
            File.WriteAllText(_path!, "", Encoding.UTF8);
            File.WriteAllText(_summaryPath!, $"=== waiting for first bake v{Plugin.Version} ===\n", Encoding.UTF8);
        }
        catch
        {
            // ignore
        }
    }

    public static void EnsureOpen()
    {
        _path ??= Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-autoscore.jsonl");
        _summaryPath ??= Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-autoscore-summary.txt");
    }

    /// <summary>
    /// Casts a grid of downward rays through the level. Every hit on a walkable surface
    /// (solid, faces up, not a handhold or prop) is one sample; it is covered when a lava
    /// skin lies on that point.
    /// </summary>
    public static void ProbeLevel(Component host, Transform root, float minUp, float tolerance)
    {
        if (host == null || root == null)
            return;
        EnsureOpen();
        try
        {
            Physics.SyncTransforms();
            if (!TryLevelBounds(root, out var b))
                return;

            var area = Mathf.Max(1f, b.size.x * b.size.z);
            var step = Mathf.Max(0.6f, Mathf.Sqrt(area / MaxColumns));
            var top = b.max.y + 1f;
            var depth = b.size.y + 2f;
            var walk = 0;
            var cov = 0;
            var misses = new Dictionary<string, int>();
            var missCols = new Dictionary<string, Collider>();
            var hits = new RaycastHit[32];
            var visible = VisibleSolids(root);

            for (var x = b.min.x + step * 0.5f; x < b.max.x; x += step)
            {
                for (var z = b.min.z + step * 0.5f; z < b.max.z; z += step)
                {
                    var n = Physics.RaycastNonAlloc(new Vector3(x, top, z), Vector3.down, hits, depth, ~0,
                        QueryTriggerInteraction.Ignore);
                    for (var i = 0; i < n; i++)
                    {
                        var h = hits[i];
                        if (h.collider == null || h.normal.y < minUp)
                            continue;
                        if (!h.collider.transform.IsChildOf(root))
                            continue;
                        if (!SurfaceFilter.IsSupportCollider(h.collider))
                            continue;
                        // Invisible blockers and hidden door states are not floors you can see.
                        if (!InsideAny(visible, h.point))
                            continue;
                        walk++;
                        if (LavaPatch.IsLavaAt(h.point, tolerance))
                        {
                            cov++;
                        }
                        else
                        {
                            var key = h.collider.name;
                            misses[key] = (misses.TryGetValue(key, out var c) ? c : 0) + 1;
                            if (!missCols.ContainsKey(key))
                                missCols[key] = h.collider;
                        }
                    }
                }
            }

            var region = "";
            if (host is M_Level lv)
                region = (lv.region != null ? lv.region.regionName : "?") + "/" +
                         (lv.subRegion != null ? lv.subRegion.subregionName : "?");
            var missText = string.Join(", ", misses.OrderByDescending(kv => kv.Value).Take(6)
                .Select(kv => $"{kv.Key}x{kv.Value}"));
            var pct = walk > 0 ? cov * 100f / walk : 100f;

            var line = "{" +
                       $"\"level\":\"{Esc(host.name)}\",\"region\":\"{Esc(region)}\"," +
                       $"\"walkable\":{walk},\"covered\":{cov}," +
                       $"\"cov\":{pct.ToString("F1", CultureInfo.InvariantCulture)}," +
                       $"\"step\":{step.ToString("F2", CultureInfo.InvariantCulture)}," +
                       $"\"misses\":\"{Esc(missText)}\"" + "}";
            File.AppendAllText(_path!, line + "\n", Encoding.UTF8);
            Results.RemoveAll(r => r.Level == host.name);
            Results.Add((host.name, region, walk, cov, missText));
            WriteSummary();
            Plugin.LogInfo($"AutoScore '{host.name}' [{region}]: {pct:F0}% walkable covered ({cov}/{walk}) misses: {missText}");
            foreach (var kv in misses.OrderByDescending(kv => kv.Value).Take(4))
                Explain(root, missCols[kv.Key]);
        }
        catch (System.Exception e)
        {
            Plugin.LogInfo($"AutoScore '{host.name}': {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>Logs why renderers near a missed collider got no lava.</summary>
    private static void Explain(Transform root, Collider col)
    {
        if (col == null)
            return;
        var cb = col.bounds;
        var path = col.transform.parent != null ? col.transform.parent.name + "/" + col.name : col.name;
        var sb = new StringBuilder($"  MISS '{path}' {col.GetType().Name} size={cb.size} gameplay={SurfaceFilter.IsGameplayObject(col)}:");
        var empty = new HashSet<int>();
        var n = 0;
        foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (mr == null || mr.GetComponent<LavaPatch>() != null || !mr.bounds.Intersects(cb))
                continue;
            var mf = mr.GetComponent<MeshFilter>();
            var mesh = mf != null ? mf.sharedMesh : null;
            var mat = mr.sharedMaterial;
            var check = SurfaceFilter.Check(mr, mf, empty);
            sb.Append($"\n     r='{mr.name}' mesh='{(mesh != null ? mesh.name : "-")}' " +
                      $"check={check} skin={LavaPatch.HasSkin(mr)} " +
                      $"shader='{(mat != null && mat.shader != null ? mat.shader.name : "-")}' q={(mat != null ? mat.renderQueue : 0)}");
            if (check == RendererReject.Ok && !LavaPatch.HasSkin(mr) && mesh != null)
                sb.Append(" " + MeshStats(mr, mesh));
            if (++n >= 6)
                break;
        }
        if (n == 0)
            sb.Append(" no renderer overlaps (collision only)");
        Plugin.LogInfo(sb.ToString());
    }

    /// <summary>Bounds of visible, solid level renderers (any skip reason except physics/enabled ones).</summary>
    private static List<Bounds> VisibleSolids(Transform root)
    {
        var list = new List<Bounds>();
        foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (mr == null || !mr.enabled || mr.GetComponent<LavaPatch>() != null)
                continue;
            var b = mr.bounds;
            b.Expand(0.6f);
            list.Add(b);
        }
        return list;
    }

    private static bool InsideAny(List<Bounds> list, Vector3 p)
    {
        foreach (var b in list)
        {
            if (b.Contains(p))
                return true;
        }
        return false;
    }

    /// <summary>Triangle facts for a renderer that passed the filter but got no skin.</summary>
    private static string MeshStats(MeshRenderer mr, Mesh mesh)
    {
        if (!MeshReader.TryGet(mesh, out var d))
            return "[read pending]";
        if (d == null)
            return $"[read failed: {MeshReader.LastError}]";
        var m = mr.isPartOfStaticBatch ? Matrix4x4.identity : mr.transform.localToWorldMatrix;
        int up = 0, down = 0, side = 0;
        for (var i = 0; i + 2 < d.Triangles.Length; i += 3)
        {
            var a = m.MultiplyPoint3x4(d.Positions[d.Triangles[i]]);
            var b = m.MultiplyPoint3x4(d.Positions[d.Triangles[i + 1]]);
            var c = m.MultiplyPoint3x4(d.Positions[d.Triangles[i + 2]]);
            var n = Vector3.Cross(b - a, c - a).normalized;
            if (m.determinant < 0f) n = -n;
            if (n.y > 0.8f) up++; else if (n.y < -0.8f) down++; else side++;
        }
        return $"[verts={d.Positions.Length} tris={d.Triangles.Length / 3} up={up} down={down} side={side} " +
               $"readable={mesh.isReadable} batch={mr.isPartOfStaticBatch} subs={mesh.subMeshCount} " +
               $"fmt={mesh.GetVertexAttributeFormat(UnityEngine.Rendering.VertexAttribute.Position)} scale={mr.transform.lossyScale}]";
    }

    private static bool TryLevelBounds(Transform root, out Bounds b)
    {
        b = default;
        var any = false;
        foreach (var col in root.GetComponentsInChildren<Collider>(false))
        {
            if (!SurfaceFilter.IsSupportCollider(col))
                continue;
            var cb = col.bounds;
            if (cb.size.sqrMagnitude < 1e-4f)
                continue;
            if (!any)
            {
                b = cb;
                any = true;
            }
            else
            {
                b.Encapsulate(cb);
            }
        }
        return any;
    }

    private static void WriteSummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== TheFloorIsLava autoscore summary v{Plugin.Version} ===");
        int tw = 0, tc = 0;
        foreach (var r in Results)
        {
            var pct = r.Walk > 0 ? r.Cov * 100f / r.Walk : 100f;
            sb.AppendLine($"  {r.Level} [{r.Region}]: {pct:F0}% ({r.Cov}/{r.Walk})  misses: {r.Miss}");
            tw += r.Walk;
            tc += r.Cov;
        }
        var total = tw > 0 ? tc * 100f / tw : 0f;
        sb.AppendLine($"TOTAL: {total:F1}% walkable covered ({tc}/{tw}) levels={Results.Count}");
        sb.AppendLine(total >= 90f ? "VERDICT: PASS" : "VERDICT: NEEDS_WORK");
        try { File.WriteAllText(_summaryPath!, sb.ToString(), Encoding.UTF8); }
        catch
        {
            // ignore
        }
    }

    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
