// Per-level lava overlay root — visual copies of walkable colliders.

using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace TheFloorIsLava.Lava;

/// <summary>Marker on overlay hierarchy so classification ignores our own meshes.</summary>
internal sealed class LavaOverlayRoot : MonoBehaviour
{
    public int LevelId;
    private readonly List<Mesh> _ownedMeshes = new();
    private readonly List<MeshRenderer> _renderers = new();
    private readonly List<GameObject> _foreignPieces = new();
    private Bounds _bounds;
    private bool _hasBounds;

    public Vector3 BoundsCenter => _hasBounds ? _bounds.center : transform.position;
    public bool HasBounds => _hasBounds;
    public Bounds WorldBounds => _bounds;
    public int RendererCount => _renderers.Count;

    public bool NearLava(Vector3 worldPoint, float horizPad, float vertPad)
    {
        for (var i = 0; i < _renderers.Count; i++)
        {
            var mr = _renderers[i];
            if (mr == null || !mr.enabled)
                continue;
            var b = mr.bounds;
            b.Expand(new Vector3(horizPad * 2f, vertPad * 2f, horizPad * 2f));
            if (b.Contains(worldPoint))
                return true;
        }
        return false;
    }

    public void AddOwnedMesh(Mesh mesh)
    {
        if (mesh != null && mesh.name.StartsWith("TheFloorIsLava_"))
            _ownedMeshes.Add(mesh);
    }

    public void TrackRenderer(MeshRenderer mr)
    {
        if (mr == null)
            return;
        _renderers.Add(mr);
        if (mr.bounds.size.sqrMagnitude > 0.0001f)
        {
            if (!_hasBounds)
            {
                _bounds = mr.bounds;
                _hasBounds = true;
            }
            else
            {
                _bounds.Encapsulate(mr.bounds);
            }
        }
    }

    public void TrackForeignPiece(GameObject go)
    {
        if (go != null)
            _foreignPieces.Add(go);
    }

    public void SetVisible(bool visible)
    {
        for (var i = 0; i < _renderers.Count; i++)
        {
            if (_renderers[i] != null)
                _renderers[i].enabled = visible;
        }
    }

    /// <summary>Swap magma materials after reload.</summary>
    public void ApplyMaterials(Material? crust, Material? glow)
    {
        var drip = LavaMaterials.GetDrip();
        for (var i = 0; i < _renderers.Count; i++)
        {
            var mr = _renderers[i];
            if (mr == null)
                continue;
            var name = mr.gameObject.name;
            if (name.StartsWith("LavaHaze_"))
            {
                var haze = LavaMaterials.GetHaze();
                if (haze != null)
                    mr.sharedMaterial = haze;
                mr.enabled = haze != null;
                continue;
            }
            if (name.StartsWith("LavaDrip_") || name.StartsWith("LavaLip_"))
            {
                var hang = LavaMaterials.GetHang() ?? drip;
                if (hang != null)
                    mr.sharedMaterial = hang;
                mr.enabled = hang != null;
                continue;
            }
            var isGlow = name.StartsWith("LavaGlow_");
            if (isGlow)
            {
                if (glow == null)
                {
                    mr.enabled = false;
                    continue;
                }
                mr.sharedMaterial = glow;
                mr.enabled = true;
            }
            else if (crust != null)
            {
                mr.sharedMaterial = crust;
                mr.enabled = true;
            }
        }
    }

    public void RememberCoverage(int colliderId, bool solidDeck)
    {
        LavaCoverage.Set(colliderId, solidDeck);
        _coveredIds.Add(colliderId);
    }

    private readonly List<int> _coveredIds = new();

    public void DisposeMeshes()
    {
        for (var i = 0; i < _coveredIds.Count; i++)
            LavaCoverage.Remove(_coveredIds[i]);
        _coveredIds.Clear();

        for (var i = 0; i < _foreignPieces.Count; i++)
        {
            if (_foreignPieces[i] != null)
                Object.Destroy(_foreignPieces[i]);
        }
        _foreignPieces.Clear();

        for (var i = 0; i < _ownedMeshes.Count; i++)
        {
            if (_ownedMeshes[i] != null)
                Object.Destroy(_ownedMeshes[i]);
        }
        _ownedMeshes.Clear();
        _renderers.Clear();
        _hasBounds = false;
    }
}

internal enum OverlayBakeStatus
{
    Built,
    NotReady,
    Empty,
    Skipped,
}

internal readonly struct OverlayBakeResult
{
    public readonly OverlayBakeStatus Status;
    public readonly LavaOverlayRoot? Root;
    public readonly int Considered;
    public readonly int Classified;
    public readonly int Built;
    public readonly int ZeroBounds;
    public readonly int Inactive;

    public OverlayBakeResult(OverlayBakeStatus status, LavaOverlayRoot? root, int considered, int classified,
        int built, int zeroBounds, int inactive)
    {
        Status = status;
        Root = root;
        Considered = considered;
        Classified = classified;
        Built = built;
        ZeroBounds = zeroBounds;
        Inactive = inactive;
    }
}

internal static class LavaOverlayBuilder
{
    public static OverlayBakeResult Build(Component levelOrRoot, Config cfg, Material? material,
        HashSet<int>? excludedIds = null)
    {
        if (levelOrRoot == null)
        {
            RunTrace.Event("BAKE", "host is null");
            return new OverlayBakeResult(OverlayBakeStatus.Empty, null, 0, 0, 0, 0, 0);
        }

        var colorize = cfg.ColorizeSurfaces.Value;
        if (!colorize && material == null)
        {
            RunTrace.Event("BAKE", $"no material — skip '{levelOrRoot.name}'");
            return new OverlayBakeResult(OverlayBakeStatus.Empty, null, 0, 0, 0, 0, 0);
        }
        if (!cfg.ShowVisuals.Value && !colorize)
        {
            RunTrace.Event("BAKE", "ShowVisuals=false");
            return new OverlayBakeResult(OverlayBakeStatus.Skipped, null, 0, 0, 0, 0, 0);
        }

        Physics.SyncTransforms();

        if (levelOrRoot is M_Level biomeLevel && biomeLevel.safeArea)
        {
            var region = biomeLevel.region != null ? biomeLevel.region.regionName : "?";
            var sub = biomeLevel.subRegion != null ? biomeLevel.subRegion.subregionName : "?";
            Plugin.LogInfo($"Lava skip safe area '{biomeLevel.name}' region='{region}' sub='{sub}'.");
            RunTrace.Event("BAKE", $"skip safeArea '{biomeLevel.name}' region='{region}' sub='{sub}'");
            return new OverlayBakeResult(OverlayBakeStatus.Empty, null, 0, 0, 0, 0, 0);
        }

        if (levelOrRoot is M_Level named)
        {
            var region = named.region != null ? named.region.regionName : "?";
            var sub = named.subRegion != null ? named.subRegion.subregionName : "?";
            RunTrace.Event("BIOME", $"'{named.name}' region='{region}' sub='{sub}' safe={named.safeArea}");
        }

        var minUp = LevelGeom.MinUpDot(Mathf.Max(cfg.MaxTiltDegrees.Value, 35f));
        var hostGo = levelOrRoot.gameObject;
        var id = levelOrRoot.GetInstanceID();
        var searchRoot = ResolveSearchRoot(levelOrRoot);

        var rootGo = new GameObject("TheFloorIsLava_Overlays");
        rootGo.transform.SetParent(searchRoot, false);
        var root = rootGo.AddComponent<LavaOverlayRoot>();
        root.LevelId = id;

        var seen = new HashSet<int>();
        var considered = 0;
        var classified = 0;
        var built = 0;
        var zeroBounds = 0;
        var inactive = 0;
        var pathCounts = new Dictionary<LavaSurfaceProject.Path, int>();
        var rejectCounts = new Dictionary<ClassifyReject, int>();
        var failCounts = new Dictionary<LavaSurfaceProject.Fail, int>();
        var buildPaths = new Dictionary<int, string>();
        var buildFails = new Dictionary<int, string>();
        var misses = new List<string>(32);
        var hits = new List<string>(32);
        var accepted = new List<Collider>(128);
        var yMin = float.PositiveInfinity;
        var yMax = float.NegativeInfinity;
        var verbose = cfg.BakeVerbose.Value;

        RunTrace.Event("BAKE",
            $"begin '{hostGo.name}' id={id} search='{searchRoot.name}' colorize={colorize} mode=HybridDeck " +
            $"searchPos={Fmt(searchRoot.position)} hostPos={Fmt(hostGo.transform.position)}");

        foreach (var col in CollectColliders(levelOrRoot, searchRoot))
        {
            if (col == null)
                continue;
            var cid = col.GetInstanceID();
            if (!seen.Add(cid))
                continue;

            considered++;
            var b = col.bounds;
            var type = col.GetType().Name;
            var interesting = LevelGeom.IsInterestingWalkableName(col.name);

            if (!col.gameObject.activeInHierarchy)
            {
                inactive++;
                continue;
            }

            if (!LevelGeom.HasValidBounds(col))
            {
                zeroBounds++;
                if (interesting)
                    misses.Add($"ZERO-BOUNDS {type} '{col.name}' en={col.enabled}");
                continue;
            }

            var reject = LevelGeom.Diagnose(col, minUp, requireEnabled: false, requireActive: true, out var profile);
            if (reject != ClassifyReject.Ok)
            {
                if (!rejectCounts.ContainsKey(reject))
                    rejectCounts[reject] = 0;
                rejectCounts[reject]++;

                if (interesting)
                {
                    misses.Add(
                        $"REJECT:{reject} {type} '{col.name}' " +
                        $"y=[{b.min.y:F1}..{b.max.y:F1}] size=({b.size.x:F1},{b.size.y:F1},{b.size.z:F1}) " +
                        $"area={profile.TopArea:F2} thick={profile.Thickness:F2}");
                }
                else if (verbose && considered <= 40)
                {
                    RunTrace.Detail("BAKE",
                        $"  skip:{reject} {type} '{col.name}' size=({b.size.x:F1},{b.size.y:F1},{b.size.z:F1})");
                }
                continue;
            }

            classified++;

            // Colorize: don't attach lava clones — paint classification on source meshes.
            if (colorize)
            {
                buildPaths[cid] = "Ok";
                if (interesting || verbose)
                {
                    hits.Add(
                        $"OK:colorize {type} '{col.name}' area={profile.TopArea:F2} thick={profile.Thickness:F2} " +
                        $"colY=[{b.min.y:F1}..{b.max.y:F1}]");
                }
                built++;
                continue;
            }

            if (excludedIds != null && excludedIds.Contains(cid))
                continue;

            accepted.Add(col);
            buildPaths[cid] = "Deck";

            yMin = Mathf.Min(yMin, b.min.y);
            yMax = Mathf.Max(yMax, b.max.y);

            if (interesting || verbose)
            {
                hits.Add(
                    $"OK:Deck {type} '{col.name}' area={profile.TopArea:F2} thick={profile.Thickness:F2} " +
                    $"colY=[{b.min.y:F1}..{b.max.y:F1}]");
            }

            built++;
        }

        if (!colorize && accepted.Count > 0)
        {
            var tint = BiomeTint(levelOrRoot as M_Level);
            var decks = LavaDeckBake.Bake(accepted, minUp, material!, root, cfg, tint);
            built = decks;
            pathCounts[LavaSurfaceProject.Path.RayTop] = decks;
            RunTrace.Event("DECK", $"'{hostGo.name}' colliders={accepted.Count} decks={decks}");
        }

        var paths = new StringBuilder();
        foreach (var kvp in pathCounts)
            paths.Append($"{kvp.Key}={kvp.Value} ");

        void WriteCoverage(string statusTag)
        {
            var rejects = new StringBuilder();
            foreach (var kvp in rejectCounts)
                rejects.Append($"{kvp.Key}={kvp.Value} ");
            var fails = new StringBuilder();
            foreach (var kvp in failCounts)
                fails.Append($"{kvp.Key}={kvp.Value} ");

            RunTrace.Event("COVER",
                $"{statusTag} '{hostGo.name}' built={built} classified={classified}/{considered} " +
                $"zeroBounds={zeroBounds} inactive={inactive} " +
                $"meshY=[{(built > 0 ? yMin : 0):F1}..{(built > 0 ? yMax : 0):F1}] " +
                $"paths:[{paths}] rejects:[{rejects}] fails:[{fails}] " +
                $"interestingMiss={misses.Count} interestingHit={hits.Count}");

            // Cap lists so the file stays readable.
            var missCap = Mathf.Min(misses.Count, 40);
            for (var i = 0; i < missCap; i++)
                RunTrace.Detail("MISS", misses[i]);
            if (misses.Count > missCap)
                RunTrace.Detail("MISS", $"… +{misses.Count - missCap} more interesting misses");

            var hitCap = Mathf.Min(hits.Count, 40);
            for (var i = 0; i < hitCap; i++)
                RunTrace.Detail("HIT", hits[i]);
            if (hits.Count > hitCap)
                RunTrace.Detail("HIT", $"… +{hits.Count - hitCap} more interesting hits");

            // Offline-comparable bake score (tools/score_coverage.py).
            var floorHit = 0;
            var floorMiss = 0;
            var wallHit = 0;
            for (var i = 0; i < hits.Count; i++)
            {
                var lab = ScoreLabel(hits[i]);
                if (lab == "floor") floorHit++;
                else if (lab == "wall") wallHit++;
            }
            for (var i = 0; i < misses.Count; i++)
            {
                if (ScoreLabel(misses[i]) == "floor")
                    floorMiss++;
            }
            var score = floorHit - floorMiss * 1.2f - wallHit * 3f;
            RunTrace.Event("SCORE",
                $"'{hostGo.name}' floorHit={floorHit} floorMiss={floorMiss} wallHit={wallHit} " +
                $"score={score:F1} built={built} (policy=C_hybrid)");
        }

        // Only wait when geometry is still mostly off / uncooked with nothing built yet.
        // (Previously built=6 + zeroBounds=8 stayed NOT_READY forever → deferred with no lava.)
        var mostlyInactive = considered > 0 && inactive >= considered * 0.85f && built == 0;
        var uncookedEmpty = zeroBounds >= 8 && built == 0 && classified == 0;
        var notReady = mostlyInactive || uncookedEmpty;
        if (notReady)
        {
            root.DisposeMeshes();
            Object.Destroy(rootGo);
            RunTrace.Detail("BAKE",
                $"'{hostGo.name}' NOT READY (zeroBounds={zeroBounds}, inactive={inactive}, " +
                $"built={built}, classified={classified}/{considered}) — will retry");
            if (misses.Count > 0 || hits.Count > 0)
                WriteCoverage("NOT_READY");
            return new OverlayBakeResult(OverlayBakeStatus.NotReady, null, considered, classified, built,
                zeroBounds, inactive);
        }

        if (colorize)
        {
            var painted = LavaSurfaceColorize.PaintAll(searchRoot, levelOrRoot, root, cfg, excludedIds,
                buildPaths, buildFails);
            WriteCoverage(painted > 0 ? "COLORIZE" : "COLORIZE_EMPTY");
            if (painted == 0 && built == 0)
            {
                Object.Destroy(rootGo);
                return new OverlayBakeResult(OverlayBakeStatus.Empty, null, considered, classified, 0,
                    zeroBounds, inactive);
            }

            Plugin.LogInfo(
                $"Colorize overlay: '{hostGo.name}' → painted colliders, lava-ok={built} " +
                $"(classified {classified}/{considered}).");
            return new OverlayBakeResult(OverlayBakeStatus.Built, root, considered, classified,
                Mathf.Max(built, painted), zeroBounds, inactive);
        }

        if (built == 0)
        {
            Object.Destroy(rootGo);
            WriteCoverage("EMPTY");
            return new OverlayBakeResult(OverlayBakeStatus.Empty, null, considered, classified, 0, zeroBounds,
                inactive);
        }

        WriteCoverage("OK");

        Plugin.LogInfo($"Lava overlay: '{hostGo.name}' → {built} decks from {accepted.Count} colliders (classified {classified}/{considered}).");
        return new OverlayBakeResult(OverlayBakeStatus.Built, root, considered, classified, built, zeroBounds,
            inactive);
    }

    private static string Fmt(Vector3 v) => $"({v.x:F1},{v.y:F1},{v.z:F1})";

    private static string ScoreLabel(string hitOrMissLine)
    {
        // Lines look like: OK:RayTop MeshCollider 'L_Platform' ...  or REJECT:... 'L_Panel'
        var a = hitOrMissLine.IndexOf('\'');
        var b = a >= 0 ? hitOrMissLine.IndexOf('\'', a + 1) : -1;
        if (a < 0 || b < 0)
            return "other";
        var name = hitOrMissLine.Substring(a + 1, b - a - 1).ToLowerInvariant();
        if (name.Contains("panel") || name.Contains("wall") || name.Contains("fence") ||
            name.Contains("hull") || name.Contains("invisible") || name.Contains("exterior") ||
            name.Contains("lod") || name.Contains("cylinder") || name.Contains("crater") ||
            name.Contains("bigol") || name == "silo" || name.StartsWith("silo."))
            return "wall";
        if (name.Contains("platform") || name.Contains("grate") || name.Contains("catwalk") ||
            name.Contains("floor") || name.Contains("landing") || name.Contains("runway") ||
            name.Contains("opening") || name.Contains("bridge") || name.Contains("gantry") ||
            name.Contains("section") || name.Contains("strut") || name.Contains("ring_") ||
            name.Contains("beam") || name.Contains("vent") || name.Contains("collision") ||
            name.Contains("structure") || name.Contains("pipe") || name.StartsWith("l_") ||
            name.StartsWith("lu_"))
            return "floor";
        return "other";
    }

    private static Color BiomeTint(M_Level? level)
    {
        if (level == null)
            return Color.white;
        var name = (level.region != null ? level.region.regionName : "") + "|" +
                   (level.subRegion != null ? level.subRegion.subregionName : "");
        if (name.Length < 2)
            return Color.white;
        var hue = ((name.GetHashCode() & 255) / 255f);
        var tint = Color.HSVToRGB(Mathf.Lerp(0.01f, 0.11f, hue), 0.45f, 1f);
        tint.a = 1f;
        return tint;
    }

    private static Transform ResolveSearchRoot(Component levelOrRoot)
    {
        if (levelOrRoot is M_Level level)
        {
            var parent = level.GetParentRoot();
            if (parent != null)
                return parent;
        }
        return levelOrRoot.transform;
    }

    private static IEnumerable<Collider> CollectColliders(Component levelOrRoot, Transform searchRoot)
    {
        foreach (var col in searchRoot.GetComponentsInChildren<Collider>(includeInactive: true))
        {
            if (col != null)
                yield return col;
        }

        if (searchRoot != levelOrRoot.transform)
        {
            foreach (var col in levelOrRoot.GetComponentsInChildren<Collider>(includeInactive: true))
            {
                if (col != null)
                    yield return col;
            }
        }
    }
}
