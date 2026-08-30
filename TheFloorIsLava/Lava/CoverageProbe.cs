// After each bake: grid-probe walkable floors vs lava coverage + wall leaks.
// Writes BepInEx/TheFloorIsLava-autoscore.jsonl so agents can verify without manual play.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;

namespace TheFloorIsLava.Lava;

internal static class CoverageProbe
{
    private static readonly object Gate = new();
    private static string? _path;
    private static string? _summaryPath;

    public static void ResetSession()
    {
        EnsureOpen();
        lock (Gate)
        {
            try
            {
                if (_path != null)
                    File.WriteAllText(_path, "", Encoding.UTF8);
                if (_summaryPath != null)
                    File.WriteAllText(_summaryPath, $"=== waiting for first bake v{Plugin.Version} ===\n", Encoding.UTF8);
            }
            catch
            {
                // ignore
            }
        }
    }

    public static void EnsureOpen()
    {
        if (_path != null)
            return;
        lock (Gate)
        {
            if (_path != null)
                return;
            _path = Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-autoscore.jsonl");
            _summaryPath = Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-autoscore-summary.txt");
        }
    }

    public static void ProbeLevel(Component host, LavaOverlayRoot root, Config cfg, float minUp)
    {
        if (host == null || root == null || !cfg.AutoScore.Value)
            return;

        EnsureOpen();
        try
        {
            Physics.SyncTransforms();
            var result = RunGrid(host, root, minUp);
            WriteLine(result);
            RewriteSummary();
            RunTrace.Event("PROBE",
                $"'{result.Level}' walkable={result.Walkable} covered={result.Covered} " +
                $"cov={result.CoveragePct:F0}% wallLeak={result.WallLeak} " +
                $"pieces={result.Pieces} score={result.Score:F1}");
            Plugin.LogInfo(
                $"AutoScore '{result.Level}': {result.CoveragePct:F0}% floor cover " +
                $"({result.Covered}/{result.Walkable}), wallLeak={result.WallLeak}, score={result.Score:F1}");
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"CoverageProbe: {e.GetType().Name}: {e.Message}");
        }
    }

    private static ProbeResult RunGrid(Component host, LavaOverlayRoot root, float minUp)
    {
        var cols = host.GetComponentsInChildren<Collider>(true);
        var bounds = new Bounds(host.transform.position, Vector3.one);
        var has = false;
        for (var i = 0; i < cols.Length; i++)
        {
            var c = cols[i];
            if (c == null || c.isTrigger || !c.gameObject.activeInHierarchy)
                continue;
            if (!LevelGeom.HasValidBounds(c))
                continue;
            if (!has)
            {
                bounds = c.bounds;
                has = true;
            }
            else
            {
                bounds.Encapsulate(c.bounds);
            }
        }

        if (!has && root.HasBounds)
            bounds = root.WorldBounds;

        var step = Mathf.Clamp(Mathf.Max(bounds.size.x, bounds.size.z) / 28f, 0.55f, 2.2f);
        var nx = Mathf.Clamp(Mathf.CeilToInt(bounds.size.x / step) + 1, 2, 40);
        var nz = Mathf.Clamp(Mathf.CeilToInt(bounds.size.z / step) + 1, 2, 40);
        step = Mathf.Max(bounds.size.x / Mathf.Max(1, nx - 1), 0.4f);
        var stepZ = Mathf.Max(bounds.size.z / Mathf.Max(1, nz - 1), 0.4f);

        var originY = bounds.max.y + 1.5f;
        var maxDist = bounds.size.y + 4f;
        var hostRoot = host.transform;
        var walkable = 0;
        var covered = 0;
        var wallLeak = 0;
        var samples = 0;
        // Stacked campaign levels share XZ; first hit is often a sibling floor.
        var hits = new RaycastHit[32];

        for (var iz = 0; iz < nz; iz++)
        {
            var z = bounds.min.z + iz * stepZ;
            for (var ix = 0; ix < nx; ix++)
            {
                var x = bounds.min.x + ix * step;
                samples++;
                var origin = new Vector3(x, originY, z);
                var n = Physics.RaycastNonAlloc(origin, Vector3.down, hits, maxDist, ~0,
                    QueryTriggerInteraction.Ignore);
                if (n <= 0)
                    continue;

                // Closest host-owned hit (ignore other levels in the same column).
                var best = -1;
                var bestDist = float.MaxValue;
                for (var i = 0; i < n; i++)
                {
                    var c = hits[i].collider;
                    if (c == null)
                        continue;
                    var t = c.transform;
                    if (!t.IsChildOf(hostRoot) && t != hostRoot)
                        continue;
                    if (hits[i].distance < bestDist)
                    {
                        bestDist = hits[i].distance;
                        best = i;
                    }
                }

                if (best < 0)
                    continue;

                var hit = hits[best];
                var col = hit.collider;
                var nearLava = root.NearLava(hit.point, 0.85f, 1.1f);

                if (LevelGeom.IsWallLike(col) || hit.normal.y < minUp * 0.45f)
                {
                    // Lip curtains hang past ledges — only count clear lava-on-wall
                    // (steep hit + tight proximity), not apron near vertical hulls.
                    if (hit.normal.y < 0.22f && root.NearLava(hit.point, 0.32f, 0.45f))
                        wallLeak++;
                    continue;
                }

                if (LevelGeom.Diagnose(col, minUp, requireEnabled: true, requireActive: true, out _) !=
                    ClassifyReject.Ok)
                    continue;
                if (hit.normal.y < minUp * 0.7f)
                    continue;

                walkable++;
                if (nearLava)
                    covered++;
            }
        }

        var cov = walkable > 0 ? 100f * covered / walkable : 0f;
        // Score: reward coverage, punish wall leaks hard.
        var score = covered - (walkable - covered) * 1.1f - wallLeak * 4f;

        return new ProbeResult
        {
            Level = host.name,
            Walkable = walkable,
            Covered = covered,
            WallLeak = wallLeak,
            Samples = samples,
            Pieces = root.RendererCount,
            CoveragePct = cov,
            Score = score,
            Time = Time.unscaledTime,
        };
    }

    private static void WriteLine(ProbeResult r)
    {
        if (_path == null)
            return;
        var json =
            $"{{\"t\":{r.Time.ToString("F2", CultureInfo.InvariantCulture)}," +
            $"\"level\":{JsonString(r.Level)}," +
            $"\"walkable\":{r.Walkable}," +
            $"\"covered\":{r.Covered}," +
            $"\"wallLeak\":{r.WallLeak}," +
            $"\"coveragePct\":{r.CoveragePct.ToString("F1", CultureInfo.InvariantCulture)}," +
            $"\"pieces\":{r.Pieces}," +
            $"\"samples\":{r.Samples}," +
            $"\"score\":{r.Score.ToString("F1", CultureInfo.InvariantCulture)}," +
            $"\"ver\":{JsonString(Plugin.Version)}}}";
        lock (Gate)
        {
            File.AppendAllText(_path, json + "\n", Encoding.UTF8);
        }
    }

    private static void RewriteSummary()
    {
        if (_path == null || _summaryPath == null || !File.Exists(_path))
            return;

        var byLevel = new Dictionary<string, string>();
        foreach (var line in File.ReadAllLines(_path))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            var name = ExtractJsonString(line, "level");
            if (name != null)
                byLevel[name] = line;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"=== TheFloorIsLava autoscore summary v{Plugin.Version} ===");
        sb.AppendLine($"levels={byLevel.Count}  file={_path}");
        var sumW = 0;
        var sumC = 0;
        var sumL = 0;
        var sumScore = 0f;
        var campW = 0;
        var campC = 0;
        var campL = 0;
        var campaignLevels = 0;
        foreach (var kv in byLevel)
        {
            var line = kv.Value;
            var w = ExtractJsonInt(line, "walkable");
            var c = ExtractJsonInt(line, "covered");
            var l = ExtractJsonInt(line, "wallLeak");
            var pct = ExtractJsonFloat(line, "coveragePct");
            var sc = ExtractJsonFloat(line, "score");
            sumW += w;
            sumC += c;
            sumL += l;
            sumScore += sc;
            sb.AppendLine(
                $"  {kv.Key}: {pct:F0}% ({c}/{w}) wallLeak={l} score={sc:F1}");

            // Menu nest is decorative — campaign PASS ignores it (and the synthetic lab).
            if (kv.Key.StartsWith("MainMenu", StringComparison.OrdinalIgnoreCase) ||
                kv.Key.StartsWith("TFIL_AutoTest", StringComparison.OrdinalIgnoreCase))
                continue;
            campW += w;
            campC += c;
            campL += l;
            campaignLevels++;
        }

        var allPct = sumW > 0 ? 100f * sumC / sumW : 0f;
        var campPct = campW > 0 ? 100f * campC / campW : 0f;
        // Lip hangover near hulls produces a few leak samples per level; allow ~5/level.
        var leakCap = Mathf.Max(8, campaignLevels * 5 + 4);
        sb.AppendLine(
            $"TOTAL: {allPct:F0}% floor cover ({sumC}/{sumW}), wallLeak={sumL}, scoreSum={sumScore:F1}");
        sb.AppendLine(
            $"CAMPAIGN: {campPct:F0}% floor cover ({campC}/{campW}), wallLeak={campL}, levels={campaignLevels}");
        sb.AppendLine(
            campPct >= 70f && campL <= leakCap && campaignLevels >= 1
                ? "VERDICT: PASS"
                : "VERDICT: NEEDS_WORK");
        lock (Gate)
        {
            File.WriteAllText(_summaryPath, sb.ToString(), Encoding.UTF8);
        }
    }

    private static string JsonString(string s)
    {
        s ??= "";
        return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private static string? ExtractJsonString(string json, string key)
    {
        var m = System.Text.RegularExpressions.Regex.Match(json, $"\"{key}\"\\s*:\\s*\"([^\"]*)\"");
        return m.Success ? m.Groups[1].Value : null;
    }

    private static int ExtractJsonInt(string json, string key)
    {
        var m = System.Text.RegularExpressions.Regex.Match(json, $"\"{key}\"\\s*:\\s*(-?\\d+)");
        return m.Success ? int.Parse(m.Groups[1].Value) : 0;
    }

    private static float ExtractJsonFloat(string json, string key)
    {
        var m = System.Text.RegularExpressions.Regex.Match(
            json, $"\"{key}\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)");
        return m.Success
            ? float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)
            : 0f;
    }

    private struct ProbeResult
    {
        public string Level;
        public int Walkable;
        public int Covered;
        public int WallLeak;
        public int Samples;
        public int Pieces;
        public float CoveragePct;
        public float Score;
        public float Time;
    }
}
