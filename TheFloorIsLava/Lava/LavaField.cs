// Lava zone placement, merged surface meshes, honey droops, and player contact tests.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TheFloorIsLava.Lava;

/// <summary>
/// Lava zone manager. Scans level geometry around the player and detects contact
/// with pure arithmetic (no physics overlap dependency).
/// </summary>
internal sealed class LavaField
{
    private readonly Config _cfg;
    private readonly List<LavaZone> _zones = new();
    private readonly HashSet<long> _cells = new();
    private readonly HashSet<int> _excludedColliders = new();
    private readonly Dictionary<int, LavaSurface> _surfaces = new();
    private readonly HashSet<int> _dirtySurfaces = new();
    private readonly List<int> _rebuildQueue = new();
    private float _worldScanTimer;
    private float _lodTimer;
    private Material? _lavaBaseMaterial;
    private Material? _lavaGlowMaterial;
    private Material? _lavaDripMaterial;

    private bool _scanRequested;

    private readonly List<Collider> _scanQueue = new();
    private float _scanMinUp;
    private float _scanSpacing;
    private int _scanCap;
    private int _scanQueueIndex;
    private int _zonesBeforeQueuedScan;

    private const float ScanBudgetMs = 2.5f;
    private const float RebuildBudgetMs = 2.0f;
    private const float MaxSurfaceTriVerticalDelta = 0.28f;
    private const float DroopStructureProbe = 25f;
    private const int MaxDroopsPerCollider = 12;
    private const float MinDripPlatformArea = 5f;
    private const float MinDripPlatformWidth = 1.6f;
    /// <summary>Minimal safety inset — mesh snaps to raycast floor, not AABB shrink.</summary>
    private const float ColliderLipInset = 0.02f;
    private const float MaxCurtainHang = 3.4f;
    private const float CurtainSpacing = 2.0f;
    private const float MinTrueLedgeDrop = 0.22f;
    private const float SmallPatchMaxArea = 14f;
    private const float SmallPatchMaxWidth = 2.8f;

    // Placement heuristics — tuned against WK level-kit bounds (1u ≈ 1m).
    // Typical floor pieces: tight ducts ~1.5–2.2m, choke corridors ~2.5–3.2m,
    // room platforms ~4–12m, large halls 12m+.
    private const float LargePlatformMinArea = 18f;
    private const float LargePlatformMinWidth = 3.5f;
    private const float NarrowPassageMaxWidth = 3.25f;
    private const float NarrowPassageMinLength = 3.5f;
    private const float NarrowPassageMinAspect = 1.5f;

    private bool _geomAuditLogged;
    private float _dripReferenceY = float.NaN;
    private bool _gameplayScanOnly;
    private bool _skipDrips;

    public int Count => _zones.Count;

    public LavaField(Config cfg) => _cfg = cfg;

    /// <summary>Menu background lava — skip drip meshes (separate LavaField from gameplay).</summary>
    public void SetSkipDrips(bool skip) => _skipDrips = skip;

    public void Clear()
    {
        foreach (var z in _zones)
        {
            if (z != null)
                Object.Destroy(z.gameObject);
        }
        _zones.Clear();
        _cells.Clear();
        _excludedColliders.Clear();

        foreach (var s in _surfaces.Values)
            s.Dispose();
        _surfaces.Clear();
        _dirtySurfaces.Clear();
        _rebuildQueue.Clear();

        _scanQueue.Clear();
        _scanQueueIndex = 0;
        _geomAuditLogged = false;
        _scanRequested = false;
        _hasPendingScanTarget = false;
        _dripReferenceY = float.NaN;
        _worldScanTimer = 0f;
        _lodTimer = 0f;
    }

    public void ExcludeStartingFloor(ENT_Player player)
    {
        var origin = player.transform.position + Vector3.up * 0.3f;
        if (!Physics.Raycast(origin, Vector3.down, out var hit, 8f, ~0, QueryTriggerInteraction.Ignore))
        {
            Plugin.LogInfo("Starting floor exemption: no floor found beneath player.");
            return;
        }
        var col = hit.collider;
        if (col == null)
            return;
        _excludedColliders.Add(col.GetInstanceID());
        SetDripHeightReference(hit.point.y);
        Plugin.LogInfo(
            $"Starting floor exempted: '{col.name}' (id={col.GetInstanceID()}) at y={hit.point.y:F1}; " +
            $"drip ceiling y={GetDripMaxWorldY():F1}");
    }

    /// <summary>World Y reference for auto drip ceiling (starting floor or menu level center).</summary>
    public void SetDripHeightReference(float worldY)
    {
        _dripReferenceY = worldY;
        var maxY = GetDripMaxWorldY();
        foreach (var kvp in _surfaces)
        {
            kvp.Value.RemoveDroopsAbove(maxY);
            if (!_rebuildQueue.Contains(kvp.Key))
                _rebuildQueue.Add(kvp.Key);
        }
    }

    private float GetDripMaxWorldY()
    {
        var manual = _cfg.LavaDripMaxWorldY.Value;
        if (manual >= 0f)
            return manual;
        // Until the starting floor is known, never emit drips — MaxValue used to
        // spawn ceiling spiderwebs in later rooms.
        if (float.IsNaN(_dripReferenceY))
            return float.NegativeInfinity;
        return _dripReferenceY + _cfg.LavaDripHeightMargin.Value;
    }

    public void TickWorldScan(ENT_Player player, float dt)
    {
        _gameplayScanOnly = true;
        TickScan(player.transform.position, player.gameObject.scene, dt);
    }

    /// <summary>Drive lava placement/LOD from an arbitrary world origin (e.g. main-menu background).</summary>
    public void TickDecorScan(Vector3 origin, Scene primaryScene, float dt)
    {
        _gameplayScanOnly = false;
        TickScan(origin, primaryScene, dt);
    }

    private void TickScan(Vector3 origin, Scene primaryScene, float dt)
    {
        _worldScanTimer += dt;
        _lodTimer += dt;

        if (_lodTimer >= _cfg.LODUpdateInterval.Value)
        {
            _lodTimer = 0f;
            UpdateLOD(origin);
        }

        ProcessRebuildQueue();

        if (_scanQueue.Count > 0)
        {
            ProcessScanQueue(primaryScene);
            return;
        }

        if (!_scanRequested && _worldScanTimer < _cfg.WorldScanInterval.Value)
            return;

        _worldScanTimer = 0f;
        _scanRequested = false;
        PruneFarZones(origin);
        BeginScan(origin, primaryScene);
        ProcessScanQueue(primaryScene);
    }

    public void ForceScan(ENT_Player player)
    {
        _scanRequested = true;
        _worldScanTimer = _cfg.WorldScanInterval.Value;
    }

    /// <summary>Queue a full lava scan around a fixed point (menu background levels).</summary>
    public void ForceScanAt(Vector3 origin, Scene primaryScene)
    {
        _scanRequested = true;
        _worldScanTimer = _cfg.WorldScanInterval.Value;
        _pendingScanOrigin = origin;
        _pendingScanScene = primaryScene;
        _hasPendingScanTarget = true;
    }

    private Vector3 _pendingScanOrigin;
    private Scene _pendingScanScene;
    private bool _hasPendingScanTarget;

    private void BeginScan(Vector3 origin, Scene primaryScene)
    {
        if (_lavaBaseMaterial == null)
            BuildLavaMaterials();

        _scanMinUp = LevelGeom.MinUpDot(_cfg.MaxTiltDegrees.Value);
        _scanSpacing = _cfg.LavaSpacing.Value;
        _scanCap = _cfg.MaxZones.Value;
        _zonesBeforeQueuedScan = _zones.Count;
        _scanQueue.Clear();
        _scanQueueIndex = 0;

        if (_hasPendingScanTarget)
        {
            origin = _pendingScanOrigin;
            primaryScene = _pendingScanScene;
            _hasPendingScanTarget = false;
        }

        var horizMax = _cfg.WorldScanHorizRange.Value;
        var vertMax = _cfg.WorldScanVertRange.Value;
        var horizMaxSq = horizMax * horizMax;

        if (primaryScene.IsValid())
            CollectSceneColliders(primaryScene, origin, horizMaxSq, vertMax);

        if (!_gameplayScanOnly)
        {
            for (var si = 0; si < SceneManager.sceneCount; si++)
            {
                var scene = SceneManager.GetSceneAt(si);
                if (!scene.isLoaded || !scene.IsValid() || scene == primaryScene)
                    continue;
                CollectSceneColliders(scene, origin, horizMaxSq, vertMax);
            }
        }

        LogGeometryAuditIfNeeded();
    }

    private void CollectSceneColliders(Scene scene, Vector3 playerPos, float horizMaxSq, float vertMax)
    {
        if (!scene.IsValid())
            return;

        foreach (var root in scene.GetRootGameObjects())
        {
            var colliders = root.GetComponentsInChildren<Collider>(includeInactive: false);
            foreach (var col in colliders)
            {
                if (!LevelGeom.IsFloorCollider(col))
                    continue;
                if (_excludedColliders.Contains(col.GetInstanceID()))
                    continue;

                var b = col.bounds;
                var dxc = Mathf.Max(0f, Mathf.Abs(b.center.x - playerPos.x) - b.extents.x);
                var dzc = Mathf.Max(0f, Mathf.Abs(b.center.z - playerPos.z) - b.extents.z);
                var dyc = Mathf.Max(0f, Mathf.Abs(b.center.y - playerPos.y) - b.extents.y);
                if (dxc * dxc + dzc * dzc > horizMaxSq)
                    continue;
                if (dyc > vertMax)
                    continue;

                _scanQueue.Add(col);
            }
        }
    }

    private void ProcessScanQueue(Scene fallbackScene)
    {
        var start = Time.realtimeSinceStartup;
        var budget = ScanBudgetMs / 1000f;

        while (_scanQueueIndex < _scanQueue.Count)
        {
            if (_zones.Count >= _scanCap)
            {
                FinishQueuedScan();
                return;
            }

            var col = _scanQueue[_scanQueueIndex++];
            if (col == null)
                continue;

            var scene = col.gameObject.scene;
            if (!scene.IsValid())
                scene = fallbackScene;

            FillCollider(col, _scanMinUp, _scanSpacing, scene, _scanCap);

            if (Time.realtimeSinceStartup - start >= budget)
                return;
        }

        FinishQueuedScan();
    }

    private void FinishQueuedScan()
    {
        _scanQueue.Clear();
        _scanQueueIndex = 0;
        QueueDirtySurfaces();

        var added = _zones.Count - _zonesBeforeQueuedScan;
        if (added > 0)
            Plugin.LogInfo($"Lava scan: +{added} zones (total {_zones.Count}, surfaces {_surfaces.Count})");
    }

    // ----- collider classification & fill strategies --------------------------------

    private void LogGeometryAuditIfNeeded()
    {
        if (_geomAuditLogged || !_cfg.DebugLog.Value || _scanQueue.Count == 0)
            return;
        _geomAuditLogged = true;

        var thinThr = _cfg.ThinFloorThreshold.Value;
        var large = 0;
        var narrow = 0;
        var medium = 0;
        var tiny = 0;
        var thin = 0;
        var minDimAll = float.MaxValue;
        var maxDimAll = 0f;
        var minArea = float.MaxValue;
        var maxArea = 0f;

        foreach (var col in _scanQueue)
        {
            if (col == null) continue;
            var b = col.bounds;
            if (b.size.x < 0.2f && b.size.z < 0.2f)
            {
                tiny++;
                continue;
            }

            var profile = new ColliderProfile(b, thinThr);
            if (profile.IsThinFloor) thin++;
            if (profile.IsNarrowPassage) narrow++;
            else if (profile.IsLargePlatform) large++;
            else medium++;

            if (profile.MinDim < minDimAll) minDimAll = profile.MinDim;
            if (profile.MaxDim > maxDimAll) maxDimAll = profile.MaxDim;
            if (profile.Area < minArea) minArea = profile.Area;
            if (profile.Area > maxArea) maxArea = profile.Area;
        }

        Plugin.LogInfo(
            $"Geom audit ({_scanQueue.Count} floor colliders): " +
            $"large={large} narrow={narrow} medium={medium} thinY={thin} tiny={tiny} | " +
            $"minDim {minDimAll:F1}–{maxDimAll:F1}m area {minArea:F1}–{maxArea:F1}m² | " +
            $"thresholds large>={LargePlatformMinArea}m² & >={LargePlatformMinWidth}m wide, " +
            $"narrow<={NarrowPassageMaxWidth}m & >={NarrowPassageMinLength}m");
    }

    private readonly struct ColliderProfile
    {
        public readonly float Area;
        public readonly float MinDim;
        public readonly float MaxDim;
        public readonly bool FlowAlongX;
        public readonly bool IsLargePlatform;
        public readonly bool IsNarrowPassage;
        public readonly bool IsThinFloor;

        public ColliderProfile(Bounds b, float thinThreshold)
        {
            var sx = b.size.x;
            var sz = b.size.z;
            MinDim = Mathf.Min(sx, sz);
            MaxDim = Mathf.Max(sx, sz);
            Area = sx * sz;
            FlowAlongX = sx >= sz;
            IsThinFloor = b.size.y < thinThreshold;
            var aspect = MaxDim / Mathf.Max(MinDim, 0.01f);
            IsLargePlatform = Area >= LargePlatformMinArea && MinDim >= LargePlatformMinWidth;
            IsNarrowPassage = MinDim <= NarrowPassageMaxWidth
                              && MaxDim >= NarrowPassageMinLength
                              && aspect >= NarrowPassageMinAspect;
        }
    }

    private void FillCollider(Collider col, float minUp, float spacing, Scene scene, int cap)
    {
        var bounds = col.bounds;
        if (bounds.size.x < 0.12f && bounds.size.z < 0.12f)
            return;

        var profile = new ColliderProfile(bounds, _cfg.ThinFloorThreshold.Value);

        if (profile.IsNarrowPassage)
            FillNarrowStream(col, bounds, profile, minUp, spacing, scene, cap);
        else if (profile.Area <= SmallPatchMaxArea || profile.MinDim <= SmallPatchMaxWidth || profile.IsThinFloor)
            FillSmallPatch(col, bounds, minUp, spacing, scene, cap);
        else
            FillPlatform(col, bounds, profile, minUp, spacing, scene, cap, highCoverage: profile.IsLargePlatform);
    }

    /// <summary>Dense grid fill across the whole floor collider — merged mesh handles organic edges.</summary>
    private void FillPlatform(Collider col, Bounds bounds, ColliderProfile profile,
        float minUp, float spacing, Scene scene, int cap, bool highCoverage)
    {
        var step = highCoverage
            ? Mathf.Max(spacing * 0.32f, 0.32f)
            : Mathf.Max(spacing * 0.38f, 0.34f);
        var probeY = bounds.max.y + 0.3f;
        var supportRadius = Mathf.Clamp(spacing * 0.35f, 0.18f, 0.45f);
        var jitter = step * 0.15f;

        // Slight inset only — geometry border does the real lip clamp.
        var edgeInset = Mathf.Clamp(spacing * 0.06f, 0.04f, 0.1f);
        var innerMinX = bounds.min.x + edgeInset;
        var innerMaxX = bounds.max.x - edgeInset;
        var innerMinZ = bounds.min.z + edgeInset;
        var innerMaxZ = bounds.max.z - edgeInset;
        if (innerMaxX <= innerMinX + 0.05f || innerMaxZ <= innerMinZ + 0.05f)
        {
            innerMinX = bounds.min.x;
            innerMaxX = bounds.max.x;
            innerMinZ = bounds.min.z;
            innerMaxZ = bounds.max.z;
        }

        for (var x = innerMinX; x <= innerMaxX + 0.01f; x += step)
        {
            for (var z = innerMinZ; z <= innerMaxZ + 0.01f; z += step)
            {
                if (_zones.Count >= cap)
                    return;

                var jx = (Mathf.PerlinNoise(x * 1.3f + 11f, z * 1.3f) - 0.5f) * 2f * jitter;
                var jz = (Mathf.PerlinNoise(x * 1.3f, z * 1.3f + 19f) - 0.5f) * 2f * jitter;

                if (!TrySampleSurface(col, new Vector3(x + jx, probeY, z + jz), bounds, minUp, supportRadius,
                        out var hit, minSupport: 1))
                    continue;

                SpawnZone(col, hit.point, spacing, scene, LavaZoneKind.Pool);
            }
        }
    }

    /// <summary>Dense fill for rebar, thin ledges, and other tiny walkables that still damage.</summary>
    private void FillSmallPatch(Collider col, Bounds bounds, float minUp, float spacing, Scene scene, int cap)
    {
        var minDim = Mathf.Min(bounds.size.x, bounds.size.z);
        var maxDim = Mathf.Max(bounds.size.x, bounds.size.z);
        var step = Mathf.Clamp(minDim * 0.22f, 0.08f, 0.22f);
        var probeY = bounds.max.y + 0.35f;
        var supportRadius = Mathf.Clamp(step * 0.45f, 0.06f, 0.18f);
        var patchRadius = Mathf.Clamp(maxDim * 0.48f, 0.28f, 0.72f);

        var centerProbe = new Vector3(bounds.center.x, probeY, bounds.center.z);
        if (_zones.Count < cap &&
            TrySampleSurface(col, centerProbe, bounds, minUp, supportRadius, out var centerHit, minSupport: 0))
        {
            SpawnZone(col, centerHit.point, spacing, scene, LavaZoneKind.Pool,
                radiusOverride: patchRadius, cellSizeOverride: minDim * 0.45f);
        }

        for (var x = bounds.min.x; x <= bounds.max.x + 0.01f; x += step)
        {
            for (var z = bounds.min.z; z <= bounds.max.z + 0.01f; z += step)
            {
                if (_zones.Count >= cap)
                    return;

                if (!TrySampleSurface(col, new Vector3(x, probeY, z), bounds, minUp, supportRadius,
                        out var hit, minSupport: 0))
                    continue;

                SpawnZone(col, hit.point, spacing, scene, LavaZoneKind.Pool,
                    radiusOverride: patchRadius, cellSizeOverride: step * 0.85f);
            }
        }
    }

    /// <summary>Decorative floor stream in tight corridors — no damage.</summary>
    private void FillNarrowStream(Collider col, Bounds bounds, ColliderProfile profile,
        float minUp, float spacing, Scene scene, int cap)
    {
        var step = Mathf.Max(spacing * 0.55f, 0.5f);
        var probeY = bounds.max.y + 0.3f;
        var supportRadius = Mathf.Clamp(spacing * 0.35f, 0.2f, 0.45f);
        var streamRadius = spacing * 0.22f;

        var flowMin = profile.FlowAlongX ? bounds.min.x : bounds.min.z;
        var flowMax = profile.FlowAlongX ? bounds.max.x : bounds.max.z;
        var crossCenter = profile.FlowAlongX
            ? (bounds.min.z + bounds.max.z) * 0.5f
            : (bounds.min.x + bounds.max.x) * 0.5f;

        for (var t = flowMin; t <= flowMax + 0.01f; t += step)
        {
            if (_zones.Count >= cap)
                return;

            var wobble = (Mathf.PerlinNoise(t * 0.19f, crossCenter * 0.13f) - 0.5f) * profile.MinDim * 0.08f;
            var cross = crossCenter + wobble;

            var probe = profile.FlowAlongX
                ? new Vector3(t, probeY, cross)
                : new Vector3(cross, probeY, t);

            if (!TrySampleSurface(col, probe, bounds, minUp, supportRadius, out var hit))
                continue;

            SpawnZone(col, hit.point, streamRadius * 2f, scene, LavaZoneKind.Stream, radiusOverride: streamRadius);
        }
    }

    private static bool ProbeWallBelowLip(Vector3 lip, Vector3 outward, Collider host, float ledgeY, float minUp,
        out RaycastHit structureHit)
    {
        structureHit = default;
        var inward = -outward;
        var dirs = new[]
        {
            Vector3.down,
            (Vector3.down * 2f + inward).normalized,
            (Vector3.down + inward * 0.65f).normalized,
        };

        var bestDist = float.MaxValue;
        var found = false;

        foreach (var dir in dirs)
        {
            var origin = lip + Vector3.up * 0.18f;
            var hits = Physics.RaycastAll(origin, dir, DroopStructureProbe, ~0,
                QueryTriggerInteraction.Ignore);
            if (hits.Length == 0)
                continue;

            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (var hit in hits)
            {
                if (hit.distance < 0.05f)
                    continue;

                if (IsHitOnCollider(hit, host))
                {
                    if (hit.point.y < ledgeY - 0.35f && LevelGeom.IsFloorHit(hit, minUp))
                    {
                        if (hit.distance < bestDist)
                        {
                            bestDist = hit.distance;
                            structureHit = hit;
                            found = true;
                        }
                    }
                    continue;
                }

                if (LevelGeom.IsFloorHit(hit, minUp) && hit.point.y < ledgeY - 0.15f)
                {
                    if (hit.distance < bestDist)
                    {
                        bestDist = hit.distance;
                        structureHit = hit;
                        found = true;
                    }
                    continue;
                }

                if (hit.normal.y < 0.82f)
                {
                    if (hit.distance < bestDist)
                    {
                        bestDist = hit.distance;
                        structureHit = hit;
                        found = true;
                    }
                }
            }
        }

        return found;
    }

    private static float ProbeLedgeDrop(Vector3 anchor, Vector3 outward, Collider col, float maxDown)
    {
        outward.y = 0f;
        if (outward.sqrMagnitude < 0.01f)
            return 0f;
        outward.Normalize();

        var sideOrigin = anchor + Vector3.up * 0.14f;
        if (!Physics.Raycast(sideOrigin, outward, out var sideHit, 0.75f, ~0, QueryTriggerInteraction.Ignore))
        {
            var past = anchor + outward * 0.18f + Vector3.up * 0.12f;
            if (!Physics.Raycast(past, Vector3.down, out var downHit, maxDown, ~0, QueryTriggerInteraction.Ignore))
                return Mathf.Min(maxDown, 5f);
            if (!IsHitOnCollider(downHit, col))
                return past.y - downHit.point.y;
            return 0f;
        }

        if (!IsHitOnCollider(sideHit, col))
        {
            var past = sideHit.point + outward * 0.06f + Vector3.up * 0.12f;
            if (!Physics.Raycast(past, Vector3.down, out var downHit, maxDown, ~0, QueryTriggerInteraction.Ignore))
                return Mathf.Min(maxDown, 5f);
            if (!IsHitOnCollider(downHit, col))
            {
                var drop = past.y - downHit.point.y;
                return drop >= 0.3f ? drop : 0f;
            }
        }

        var best = 0f;
        for (var step = 0; step < 10; step++)
        {
            var off = outward * (0.02f + step * 0.09f);
            var probe = anchor + off + Vector3.up * 0.22f;
            if (!Physics.Raycast(probe, Vector3.down, out var hit, maxDown, ~0, QueryTriggerInteraction.Ignore))
                return maxDown;

            if (!IsHitOnCollider(hit, col))
            {
                var drop = probe.y - hit.point.y;
                if (drop > best)
                    best = drop;
            }
            else if (hit.point.y < anchor.y - 0.1f)
                best = Mathf.Max(best, anchor.y - hit.point.y);
        }

        return best;
    }

    private static Vector3 NearestBoundsOutward(Bounds b, float x, float z)
    {
        var dLeft = x - b.min.x;
        var dRight = b.max.x - x;
        var dNear = z - b.min.z;
        var dFar = b.max.z - z;
        var best = dLeft;
        var outward = Vector3.left;
        if (dRight < best)
        {
            best = dRight;
            outward = Vector3.right;
        }
        if (dNear < best)
        {
            best = dNear;
            outward = Vector3.back;
        }
        if (dFar < best)
            outward = Vector3.forward;
        return outward;
    }

    private static bool TryAppendLedgeDrip(List<DroopSegment> droops, HashSet<long> usedCells, Vector3 anchor,
        Vector3 outward, Collider col, float maxLen, float stubLen, float wallHangMaxY, float minUp,
        float pick, out bool wallHang)
    {
        wallHang = false;
        outward.y = 0f;
        if (outward.sqrMagnitude < 0.01f)
            return false;
        outward.Normalize();

        var voidDepth = ProbeLedgeDrop(anchor, outward, col, 16f);
        // Mild false-ledge filter: reject only when host floor clearly continues past the lip.
        if (IsCoverageFringeNotLedge(anchor, outward, col))
            return false;
        if (voidDepth < MinTrueLedgeDrop)
            return false;

        var start = anchor + Vector3.up * 0.004f;
        var cell = CellKey(start, CurtainSpacing);
        if (usedCells.Contains(cell))
            return false;
        usedCells.Add(cell);

        var lip = anchor + outward * 0.08f;
        var hasStructure = ProbeWallBelowLip(lip, outward, col, anchor.y, minUp, out var structureHit);
        var lenNoise = Mathf.PerlinNoise(anchor.x * 0.23f + 17f, anchor.z * 0.19f + 31f);
        var pickNoise = Mathf.PerlinNoise(anchor.x * 0.11f + pick * 40f, anchor.z * 0.13f + 7f);

        Vector3 end;
        DroopKind kind;
        if (voidDepth >= 0.35f || hasStructure)
        {
            var maxHang = Mathf.Lerp(MaxCurtainHang * 0.4f, MaxCurtainHang, lenNoise * 0.65f + pickNoise * 0.35f);
            maxHang = Mathf.Min(maxHang, voidDepth * 0.85f, MaxCurtainHang);
            if (start.y > wallHangMaxY)
                maxHang = Mathf.Min(maxHang, MaxCurtainHang * 0.45f);

            if (hasStructure)
            {
                end = structureHit.point + structureHit.normal * 0.04f;
                var hang = end - start;
                if (hang.sqrMagnitude > maxHang * maxHang)
                    end = start + hang.normalized * maxHang;
                if (end.y > start.y - 0.06f)
                    end = start + Vector3.down * maxHang;
            }
            else
                end = start + Vector3.down * maxHang;

            kind = DroopKind.WallHang;
            wallHang = true;
        }
        else
        {
            end = start + Vector3.down * Mathf.Lerp(stubLen, stubLen * 1.6f, pickNoise);
            kind = DroopKind.LedgeOverlap;
        }

        var seed = unchecked((int)(start.x * 17.3f) ^ (int)(start.z * 31.7f) ^ (int)cell);
        droops.Add(new DroopSegment(start, end, outward, seed, kind));
        return true;
    }

    /// <summary>True when stepping outward still lands on the same host floor — a mesh coverage hole, not a ledge.</summary>
    private static bool IsCoverageFringeNotLedge(Vector3 anchor, Vector3 outward, Collider col)
    {
        outward.y = 0f;
        if (outward.sqrMagnitude < 0.01f)
            return true;
        outward.Normalize();

        var past = anchor + outward * 0.32f + Vector3.up * 0.2f;
        if (!Physics.Raycast(past, Vector3.down, out var hit, 2.5f, ~0, QueryTriggerInteraction.Ignore))
            return false;
        return IsHitOnCollider(hit, col) && hit.point.y > anchor.y - 0.28f;
    }

    private static Vector3 OutwardFromBoundsCenter(Bounds b, Vector3 point)
    {
        var c = b.center;
        var dir = new Vector3(point.x - c.x, 0f, point.z - c.z);
        if (dir.sqrMagnitude < 0.0001f)
            dir = Vector3.forward;
        return dir.normalized;
    }

    private bool TrySampleSurface(Collider col, Vector3 probe, Bounds bounds, float minUp,
        float supportRadius, out RaycastHit hit, int minSupport = 3)
    {
        hit = default;
        if (!Physics.Raycast(probe, Vector3.down, out hit, bounds.size.y + 1.5f, ~0,
                QueryTriggerInteraction.Ignore))
            return false;
        if (!IsHitOnCollider(hit, col))
            return false;
        if (!LevelGeom.IsFloorHit(hit, minUp))
            return false;
        return HasGroundSupport(hit.point, supportRadius, col, minSupport);
    }

    private static readonly Vector3[] SupportOffsets =
    {
        new Vector3(1f, 0f, 0f),
        new Vector3(-1f, 0f, 0f),
        new Vector3(0f, 0f, 1f),
        new Vector3(0f, 0f, -1f),
    };

    private static bool HasGroundSupport(Vector3 surface, float radius, Collider target, int minSupport = 3)
    {
        if (minSupport <= 0)
            return true;

        var supported = 0;
        for (var i = 0; i < SupportOffsets.Length; i++)
        {
            var origin = surface + SupportOffsets[i] * radius + Vector3.up * 0.35f;
            if (!Physics.Raycast(origin, Vector3.down, out var hit, 0.9f, ~0,
                    QueryTriggerInteraction.Ignore))
                continue;
            if (Mathf.Abs(hit.point.y - surface.y) > 0.35f)
                continue;
            if (!IsHitOnCollider(hit, target))
                continue;
            supported++;
        }
        return supported >= minSupport;
    }

    private static bool IsHitOnCollider(RaycastHit hit, Collider target)
    {
        if (hit.collider == target)
            return true;
        return hit.collider.transform.IsChildOf(target.transform) ||
               target.transform.IsChildOf(hit.collider.transform);
    }

    private void SpawnZone(Collider host, Vector3 surface, float spacing, Scene scene,
        LavaZoneKind kind, float? radiusOverride = null, float? cellSizeOverride = null)
    {
        var zoneRadius = radiusOverride ?? Mathf.Clamp(spacing * 0.5f * _cfg.VisualScale.Value, 0.45f, 0.85f);
        if (kind == LavaZoneKind.Pool)
        {
            var jitter = 1f + (Mathf.PerlinNoise(surface.x * 1.3f, surface.z * 1.3f) - 0.5f) * 2f * _cfg.LavaScaleJitter.Value;
            zoneRadius *= jitter;
        }

        var pos = surface + Vector3.up * 0.01f;
        var cellSize = cellSizeOverride ?? Mathf.Max(spacing * 0.35f, 0.35f);
        var cell = CellKey(pos, cellSize);
        if (!_cells.Add(cell))
            return;

        var go = new GameObject($"LavaZone_{kind}");
        if (scene.IsValid())
            SceneManager.MoveGameObjectToScene(go, scene);

        go.transform.position = pos;
        go.transform.rotation = Quaternion.identity;

        var zone = go.AddComponent<LavaZone>();
        zone.Setup(zoneRadius, kind);
        _zones.Add(zone);

        if (!_cfg.ShowVisuals.Value)
            return;

        var id = host.GetInstanceID();
        if (!_surfaces.TryGetValue(id, out var surfaceObj))
        {
            surfaceObj = new LavaSurface(host, scene);
            _surfaces[id] = surfaceObj;
        }
        surfaceObj.AddZone(pos, kind, zoneRadius);
        _dirtySurfaces.Add(id);
    }

    // ----- materials, LOD, contact ----------------------------------------------------

    private void QueueDirtySurfaces()
    {
        if (_dirtySurfaces.Count == 0)
            return;

        foreach (var id in _dirtySurfaces)
        {
            if (!_rebuildQueue.Contains(id))
                _rebuildQueue.Add(id);
        }
        _dirtySurfaces.Clear();
    }

    private void ProcessRebuildQueue()
    {
        if (_rebuildQueue.Count == 0 || _lavaBaseMaterial == null)
            return;

        var gridStep = _cfg.SurfaceGridStep.Value;
        var influence = _cfg.SurfaceInfluenceRadius.Value;
        var texScale = _cfg.TextureWorldScale.Value;
        var shapeJitter = _cfg.LavaShapeJitter.Value;
        var heightVariance = _cfg.LavaHeightVariance.Value;
        var translucency = _cfg.LavaTranslucency.Value;
        var enableDrips = !_skipDrips && _cfg.LavaDrips.Value;
        var dripMaxLen = Mathf.Clamp(_cfg.LavaDripMaxLength.Value, 0.15f, 0.7f);
        var dripStubLen = Mathf.Clamp(_cfg.LavaDripStubLength.Value, 0.15f, 0.8f);
        var dripMaxY = GetDripMaxWorldY();

        var start = Time.realtimeSinceStartup;
        var budget = RebuildBudgetMs / 1000f;
        var rebuilt = 0;
        var totalDroops = 0;
        var totalHangs = 0;
        var minY = float.MaxValue;
        var maxY = float.MinValue;

        while (_rebuildQueue.Count > 0)
        {
            var id = _rebuildQueue[0];
            _rebuildQueue.RemoveAt(0);
            if (_surfaces.TryGetValue(id, out var s))
            {
                var hangs = s.RebuildMesh(_lavaBaseMaterial, _lavaGlowMaterial,
                    gridStep, influence, texScale, shapeJitter, heightVariance, translucency,
                    enableDrips, dripMaxLen, dripStubLen, dripMaxY, _scanMinUp);
                rebuilt++;
                if (enableDrips)
                {
                    totalDroops += s.DroopCount;
                    totalHangs += hangs;
                    if (s.TryGetDroopYRange(out var lo, out var hi))
                    {
                        if (lo < minY) minY = lo;
                        if (hi > maxY) maxY = hi;
                    }
                }
            }

            if (Time.realtimeSinceStartup - start >= budget)
                break;
        }

        if (_rebuildQueue.Count == 0 && enableDrips && rebuilt > 0)
        {
            if (totalDroops > 0)
            {
                var yRange = minY <= maxY ? $"y={minY:F1}–{maxY:F1}" : "y=n/a";
                Plugin.LogInfo(
                    $"Lava mesh+drips: {rebuilt} surfaces, {totalDroops} drips baked ({totalHangs} long), " +
                    $"ceiling y={dripMaxY:F1}, {yRange}");
            }
            else
                Plugin.LogInfo($"Lava mesh+drips: {rebuilt} surfaces rebuilt, 0 drips placed (no ledge void found)");
        }
    }

    private void UpdateLOD(Vector3 playerPos)
    {
        var dist = _cfg.RenderDistance.Value;
        var distSq = dist * dist;
        foreach (var kvp in _surfaces)
        {
            var s = kvp.Value;
            if (s == null) continue;
            s.SetVisible((s.Center - playerPos).sqrMagnitude <= distSq);
        }
    }

    /// <summary>Only damaging pool zones count for heat contact.</summary>
    public bool PlayerOnLava(ENT_Player player, out float nearestHoriz, out int candidates)
    {
        nearestHoriz = float.MaxValue;
        candidates = 0;
        if (_zones.Count == 0)
            return false;

        var touch = _cfg.TouchDistance.Value;
        var vertAbove = _cfg.VerticalAbove.Value;
        var vertBelow = _cfg.VerticalBelow.Value;
        var maxHoriz = touch + 0.95f;
        var maxHorizSq = maxHoriz * maxHoriz;
        var feet = GameRefs.FeetPosition(player);
        var checkY = GameRefs.LavaVerticalCheckY(player);

        var touched = false;

        foreach (var zone in _zones)
        {
            if (zone == null || !zone.IsDamaging)
                continue;

            var zp = zone.transform.position;
            var dy = checkY - zp.y;
            if (dy > vertAbove || dy < -vertBelow)
                continue;

            var dxF = feet.x - zp.x;
            var dzF = feet.z - zp.z;
            var horizSq = dxF * dxF + dzF * dzF;
            var touchRadius = zone.Radius + touch;
            if (horizSq > maxHorizSq && horizSq > touchRadius * touchRadius)
                continue;

            candidates++;

            var horiz = Mathf.Sqrt(horizSq);
            if (horiz < nearestHoriz)
                nearestHoriz = horiz;

            if (horiz <= touchRadius)
                touched = true;
        }

        if (nearestHoriz == float.MaxValue)
            nearestHoriz = -1f;
        return touched;
    }

    private void PruneFarZones(Vector3 playerPos)
    {
        if (_zones.Count < 500)
            return;

        var horizMax = _cfg.WorldScanHorizRange.Value + 20f;
        var horizMaxSq = horizMax * horizMax;
        var belowCutoff = playerPos.y - _cfg.WorldScanVertRange.Value - 40f;

        for (var i = _zones.Count - 1; i >= 0; i--)
        {
            var zone = _zones[i];
            if (zone == null)
            {
                _zones.RemoveAt(i);
                continue;
            }

            var zp = zone.transform.position;
            if (zp.y < belowCutoff)
            {
                RemoveZoneAt(i);
                continue;
            }

            var dx = playerPos.x - zp.x;
            var dz = playerPos.z - zp.z;
            if (dx * dx + dz * dz > horizMaxSq)
                RemoveZoneAt(i);
        }
    }

    private void RemoveZoneAt(int index)
    {
        var zone = _zones[index];
        if (zone != null)
            Object.Destroy(zone.gameObject);
        _zones.RemoveAt(index);
    }

    private static long CellKey(Vector3 p, float spacing)
    {
        unchecked
        {
            var ix = (long)Mathf.FloorToInt(p.x / spacing);
            var iy = (long)Mathf.FloorToInt(p.y / spacing);
            var iz = (long)Mathf.FloorToInt(p.z / spacing);
            return (ix * 73856093L) ^ (iy * 19349663L) ^ (iz * 83492791L);
        }
    }

    // ----- material & texture builders (unchanged shader strategy) --------------------

    private void BuildLavaMaterials()
    {
        if (_lavaBaseMaterial != null) return;

        var shader = FindLavaShader(out var shaderName);
        if (shader == null)
        {
            Plugin.LogInfo("No usable shader found for lava patches!");
            return;
        }

        var baseTex = LavaTexture.Base();
        var glowTex = LavaTexture.Glow();
        var dripTex = LavaTexture.DripStrip();

        _lavaBaseMaterial = BuildBaseMaterial(shader, baseTex, "TheFloorIsLava_Base");
        _lavaGlowMaterial = BuildGlowMaterial(shader, glowTex, "TheFloorIsLava_Glow");
        _lavaDripMaterial = BuildDripMaterial(shader, dripTex, "TheFloorIsLava_Drip");

        Plugin.LogInfo(
            $"Lava materials built: shader='{shaderName}' " +
            $"baseTex={baseTex.width}x{baseTex.height} glowTex={glowTex.width}x{glowTex.height} " +
            $"dripTex={dripTex.width}x{dripTex.height}.");
    }

    private Material BuildBaseMaterial(Shader shader, Texture2D tex, string name)
    {
        var mat = new Material(shader) { name = name };
        mat.mainTexture = tex;
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);

        var white = new Color(1f, 1f, 1f, 0.9f);
        mat.color = white;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", white);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", white);

        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 0f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 1f);
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
        if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 1f);
        if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.38f);
        mat.EnableKeyword("_ALPHATEST_ON");
        mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_ALPHABLEND_ON");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        return mat;
    }

    private Material BuildGlowMaterial(Shader shader, Texture2D tex, string name)
    {
        var mat = new Material(shader) { name = name };
        mat.mainTexture = tex;
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
        if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", tex);

        var intensity = Mathf.Max(0.1f, _cfg.LavaEmissionStrength.Value);
        var tint = new Color(intensity, intensity, intensity, 1f);
        mat.color = tint;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);

        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
        if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 1f);
        if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.32f);

        mat.EnableKeyword("_EMISSION");
        var em = new Color(1.15f, 0.38f, 0.06f) * intensity * 0.8f;
        if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", em);
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        return mat;
    }

    private Material BuildDripMaterial(Shader shader, Texture2D tex, string name)
    {
        var mat = BuildBaseMaterial(shader, tex, name);
        if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.18f);
        mat.EnableKeyword("_EMISSION");
        var intensity = Mathf.Max(0.1f, _cfg.LavaEmissionStrength.Value);
        var em = new Color(1.2f, 0.42f, 0.08f) * intensity;
        if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", em);
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest + 4;
        return mat;
    }

    private static Shader? FindLavaShader(out string name)
    {
        string[] candidates =
        {
            "Universal Render Pipeline/Unlit",
            "Unlit/Transparent",
            "Sprites/Default",
            "Legacy Shaders/Particles/Alpha Blended",
            "Standard",
            "Universal Render Pipeline/Lit",
        };
        foreach (var n in candidates)
        {
            var s = Shader.Find(n);
            if (s != null) { name = n; return s; }
        }
        name = "";
        return null;
    }

    // ----- inner types --------------------------------------------------------------

    private readonly struct ZonePoint
    {
        public readonly Vector3 Pos;
        public readonly LavaZoneKind Kind;
        public readonly float Radius;
        public ZonePoint(Vector3 pos, LavaZoneKind kind, float radius)
        {
            Pos = pos;
            Kind = kind;
            Radius = radius;
        }
    }

    private enum DroopKind
    {
        /// <summary>Short hang that fades into the attachment surface and tapers out at the bottom.</summary>
        WallHang,
        /// <summary>Tiny overlap blob on a free-hanging ledge — no long drop.</summary>
        LedgeOverlap,
    }

    private readonly struct DroopSegment
    {
        public readonly Vector3 Start;
        public readonly Vector3 End;
        public readonly Vector3 Outward;
        public readonly int Seed;
        public readonly DroopKind Kind;
        public DroopSegment(Vector3 start, Vector3 end, Vector3 outward, int seed, DroopKind kind)
        {
            Start = start;
            End = end;
            Outward = outward;
            Seed = seed;
            Kind = kind;
        }
    }

    private readonly struct LedgeAnchor
    {
        public readonly Vector3 World;
        public readonly Vector3 Outward;
        public LedgeAnchor(Vector3 world, Vector3 outward)
        {
            World = world;
            Outward = outward;
        }
    }

    private sealed class LavaSurface
    {
        public Collider? Collider;
        public readonly List<Vector3> ZonePositions = new();
        private readonly List<ZonePoint> _zonePoints = new();
        private readonly List<DroopSegment> _droops = new();
        private ColliderTopBorder.BorderSet? _border;
        private float _skirtLipMinY;
        private float _skirtLipMaxY;
        public GameObject? Root;
        public Mesh? Mesh;
        public MeshRenderer? Renderer;
        public Vector3 Center { get; private set; }
        public int DroopCount => _droops.Count;
        private bool _visible = true;

        public bool TryGetDroopYRange(out float minY, out float maxY)
        {
            minY = 0f;
            maxY = 0f;
            if (_skirtLipMaxY < _skirtLipMinY)
                return false;
            minY = _skirtLipMinY;
            maxY = _skirtLipMaxY;
            return true;
        }

        public LavaSurface(Collider col, Scene scene)
        {
            Collider = col;
            Root = new GameObject("LavaSurface");
            if (scene.IsValid())
                SceneManager.MoveGameObjectToScene(Root, scene);
            Center = col.bounds.center;
            Root.transform.position = Center;
            Root.transform.rotation = Quaternion.identity;
        }

        public void AddZone(Vector3 pos, LavaZoneKind kind, float radius)
        {
            ZonePositions.Add(pos);
            _zonePoints.Add(new ZonePoint(pos, kind, radius));
        }

        public void RemoveDroopsAbove(float maxWorldY)
        {
            for (var i = _droops.Count - 1; i >= 0; i--)
            {
                if (_droops[i].Start.y > maxWorldY)
                    _droops.RemoveAt(i);
            }
        }

        public int RebuildMesh(Material? baseMat, Material? glowMat,
            float gridStep, float influence, float texScale, float shapeJitter, float heightVariance,
            float translucency, bool enableDrips, float dripMaxLen, float dripStubLen, float wallHangMaxY,
            float minUp)
        {
            if (Collider == null || Root == null || baseMat == null) return 0;
            if (_zonePoints.Count == 0) return 0;

            var b = Collider.bounds;
            Center = b.center;
            Root.transform.position = Center;

            var wallHangCount = 0;
            _droops.Clear();
            _skirtLipMinY = float.MaxValue;
            _skirtLipMaxY = float.MinValue;

            // Geometry top-border spline (real collider rim) — clamps lava + drip anchors.
            _border ??= ColliderTopBorder.Extract(Collider, minUp);

            var newMesh = LavaSurfaceMesh.Build(Collider, b, _zonePoints, gridStep, influence,
                texScale, Center, shapeJitter, heightVariance, translucency, minUp, _border,
                out var gridNx, out var gridNz);
            if (newMesh == null)
                return wallHangCount;

            if (enableDrips && _border.HasLoops)
            {
                // Whole collider above the drip ceiling → no curtains from upper rooms.
                var lowestZoneY = float.MaxValue;
                for (var i = 0; i < _zonePoints.Count; i++)
                {
                    if (_zonePoints[i].Pos.y < lowestZoneY)
                        lowestZoneY = _zonePoints[i].Pos.y;
                }
                if (lowestZoneY > wallHangMaxY + 0.25f)
                    enableDrips = false;
            }

            if (enableDrips && _border.HasLoops)
            {
                wallHangCount = GeomSplineDrips.AppendToMesh(
                    newMesh, Center, Collider, _border,
                    dripMaxLen, dripStubLen, wallHangMaxY, texScale,
                    out _skirtLipMinY, out _skirtLipMaxY);
                if (wallHangCount > 0)
                {
                    _droops.Add(new DroopSegment(
                        new Vector3(Center.x, _skirtLipMinY, Center.z),
                        new Vector3(Center.x, _skirtLipMinY - 0.5f, Center.z),
                        Vector3.forward, 0, DroopKind.WallHang));
                }
            }

            if (Mesh != null) Object.Destroy(Mesh);
            Mesh = newMesh;

            var mf = Root.GetComponent<MeshFilter>();
            if (mf == null) mf = Root.AddComponent<MeshFilter>();
            mf.sharedMesh = Mesh;

            Renderer = Root.GetComponent<MeshRenderer>();
            if (Renderer == null) Renderer = Root.AddComponent<MeshRenderer>();
            if (glowMat != null)
                Renderer.sharedMaterials = new[] { baseMat, glowMat };
            else
                Renderer.sharedMaterial = baseMat;
            Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Renderer.receiveShadows = false;
            Renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            Renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            Renderer.allowOcclusionWhenDynamic = false;
            Renderer.motionVectorGenerationMode = UnityEngine.Rendering.MotionVectorGenerationMode.ForceNoMotion;

            return wallHangCount;
        }

        public void SetVisible(bool visible)
        {
            if (_visible == visible) return;
            _visible = visible;
            if (Renderer != null) Renderer.enabled = visible;
        }

        public void Dispose()
        {
            if (Mesh != null) Object.Destroy(Mesh);
            if (Root != null) Object.Destroy(Root);
            Mesh = null;
            Root = null;
            Renderer = null;
        }
    }

    /// <summary>
    /// Sparse curtains anchored on the geometry top-border spline.
    /// Top edge warps along the spline; ribbon faces outward (back toward interior).
    /// </summary>
    private static class GeomSplineDrips
    {
        private const int MaxDripsPerCollider = 3;
        private const float MinDripSpacing = 3.4f;
        private const int HangSegs = 6;
        private const float CurtainHalfWidth = 0.14f;
        private const float MaxHangVisual = 0.28f;

        public static int AppendToMesh(
            Mesh mesh, Vector3 origin, Collider host, ColliderTopBorder.BorderSet border,
            float dripMaxLen, float dripStubLen, float wallHangMaxY, float texScale,
            out float lipMinY, out float lipMaxY)
        {
            lipMinY = float.MaxValue;
            lipMaxY = float.MinValue;
            if (host == null || border == null || !border.HasLoops)
                return 0;

            var b = host.bounds;
            // No drips on narrow beams / small pads — they read as overextension.
            if (b.size.x * b.size.z < MinDripPlatformArea ||
                Mathf.Min(b.size.x, b.size.z) < MinDripPlatformWidth)
                return 0;

            var positions = new List<Vector3>();
            var outwards = new List<Vector3>();
            var tangents = new List<Vector3>();
            ColliderTopBorder.SampleDripAnchors(border, MaxDripsPerCollider, MinDripSpacing,
                positions, outwards, tangents);
            if (positions.Count == 0)
                return 0;

            var verts = new List<Vector3>(mesh.vertices);
            var colors = new List<Color>(mesh.colors);
            var uvs = new List<Vector2>(mesh.uv);
            var tris0 = new List<int>(mesh.GetTriangles(0));
            var tris1 = new List<int>(mesh.GetTriangles(1));
            var surfaceVertCount = verts.Count;

            var placed = 0;
            for (var i = 0; i < positions.Count; i++)
            {
                var p = positions[i];
                var outward = outwards[i];
                var tangent = tangents[i];
                outward.y = 0f;
                tangent.y = 0f;
                if (outward.sqrMagnitude < 0.01f || tangent.sqrMagnitude < 0.01f)
                    continue;
                outward.Normalize();
                tangent.Normalize();

                // Hard ceiling — no spiderweb curtains from high rooms / shaft ceilings.
                if (p.y > wallHangMaxY + 0.05f)
                    continue;

                // Skip if no real void past the geometry lip.
                if (IsCoverageFringeNotLedge(p, outward, host))
                    continue;
                var depth = ProbeLedgeDrop(p, outward, host, 4f);
                // Deep free-fall (= high ceiling / shaft void) → never hang a curtain.
                if (depth < 0.45f || depth > 1.05f)
                    continue;

                var hang = Mathf.Clamp(depth * 0.18f, 0.12f,
                    Mathf.Min(dripMaxLen, MaxHangVisual));

                lipMinY = Mathf.Min(lipMinY, p.y);
                lipMaxY = Mathf.Max(lipMaxY, p.y);

                AppendCurtainOnSpline(verts, colors, uvs, tris0, tris1,
                    p, outward, tangent, hang, origin, texScale, surfaceVertCount, border);
                placed++;
            }

            if (placed == 0)
                return 0;

            mesh.vertices = verts.ToArray();
            mesh.colors = colors.ToArray();
            mesh.uv = uvs.ToArray();
            mesh.SetTriangles(tris0, 0);
            mesh.SetTriangles(tris1, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return placed;
        }

        /// <summary>
        /// Curtain whose top edge follows the border spline; sheet hangs with back facing inward.
        /// </summary>
        private static void AppendCurtainOnSpline(
            List<Vector3> verts, List<Color> colors, List<Vector2> uvs,
            List<int> tris0, List<int> tris1,
            Vector3 anchor, Vector3 outward, Vector3 tangent, float hang,
            Vector3 origin, float texScale, int surfaceVertCount,
            ColliderTopBorder.BorderSet border)
        {
            // Warp top edge along spline (± half-width along tangent).
            var halfW = CurtainHalfWidth;
            var topL = anchor - tangent * halfW;
            var topR = anchor + tangent * halfW;
            SnapToBorder(border, ref topL);
            SnapToBorder(border, ref topR);
            SnapToBorder(border, ref anchor);

            // Pull root inward onto the platform — never spill past the rim.
            var inward = -outward;
            topL += inward * 0.08f;
            topR += inward * 0.08f;
            var topC = (topL + topR) * 0.5f + Vector3.up * 0.001f;

            // Hang mostly straight down with a tiny outward lean (not a floating shelf).
            var hangDir = Vector3.Normalize(Vector3.down + outward * 0.08f);
            var tipC = topC + hangDir * hang;
            var tipL = tipC - tangent * (halfW * 0.12f);
            var tipR = tipC + tangent * (halfW * 0.12f);

            var topCol = SampleSurfaceColor(verts, colors, topC - origin, surfaceVertCount);
            var tipCol = Color.Lerp(topCol, new Color(1f, 0.55f, 0.18f, 0.5f), 0.35f);

            var segs = HangSegs;
            var stripStart = verts.Count;
            for (var r = 0; r < segs; r++)
            {
                var t = r / (float)(segs - 1);
                var ease = Mathf.SmoothStep(0f, 1f, t);
                // Width shrinks to a soft tip; top stays full spline width.
                var w = Mathf.Lerp(1f, 0.12f, ease * ease);
                var left = Vector3.Lerp(topL, tipL, ease);
                var right = Vector3.Lerp(topR, tipR, ease);
                var mid = Vector3.Lerp(left, right, 0.5f);
                left = mid + (left - mid) * w;
                right = mid + (right - mid) * w;
                // Early rows sit on the lip (blend into surface).
                if (t < 0.2f)
                {
                    var s = 1f - t / 0.2f;
                    left.y = Mathf.Lerp(left.y, topL.y + 0.001f, s);
                    right.y = Mathf.Lerp(right.y, topR.y + 0.001f, s);
                }

                var col = Color.Lerp(topCol, tipCol, ease * ease);
                col.a = Mathf.Lerp(1f, 0.42f, ease * ease);

                verts.Add(left - origin);
                verts.Add(right - origin);
                colors.Add(col);
                colors.Add(col);
                uvs.Add(new Vector2((anchor.x - halfW * w) * texScale, (anchor.z - hang * t) * texScale));
                uvs.Add(new Vector2((anchor.x + halfW * w) * texScale, (anchor.z - hang * t) * texScale));
            }

            for (var r = 0; r < segs - 1; r++)
            {
                var a = stripStart + r * 2;
                // Winding: outward-facing front (back toward interior).
                // left-top, right-top, right-bot, left-bot — flip if Cross points inward.
                var v0 = verts[a];
                var v1 = verts[a + 1];
                var v2 = verts[a + 3];
                var n = Vector3.Cross(v1 - v0, v2 - v0);
                if (Vector3.Dot(n, outward) < 0f)
                {
                    StitchQuad(tris0, a + 0, a + 1, a + 3, a + 2);
                    StitchQuad(tris1, a + 0, a + 1, a + 3, a + 2);
                }
                else
                {
                    StitchQuad(tris0, a + 0, a + 2, a + 3, a + 1);
                    StitchQuad(tris1, a + 0, a + 2, a + 3, a + 1);
                }
            }
        }

        private static void SnapToBorder(ColliderTopBorder.BorderSet border, ref Vector3 p)
        {
            var d = ColliderTopBorder.SignedDistToBorderXZ(border, p.x, p.z, out var near, out _);
            // Pull onto the rim (whether slightly in or out).
            if (Mathf.Abs(d) < 0.85f)
            {
                p.x = near.x;
                p.z = near.z;
                p.y = near.y;
            }
        }

        private static Color SampleSurfaceColor(
            List<Vector3> verts, List<Color> colors, Vector3 localTarget, int surfaceVertCount)
        {
            var best = -1;
            var bestDist = 0.75f * 0.75f;
            for (var i = 0; i < surfaceVertCount; i++)
            {
                if (colors[i].a < 0.3f)
                    continue;
                var dx = verts[i].x - localTarget.x;
                var dz = verts[i].z - localTarget.z;
                var dSq = dx * dx + dz * dz;
                if (dSq >= bestDist)
                    continue;
                bestDist = dSq;
                best = i;
            }
            if (best < 0)
                return new Color(0.9f, 0.4f, 0.12f, 1f);
            var c = colors[best];
            c.a = 1f;
            return c;
        }

        private static void StitchQuad(List<int> tris, int a, int b, int c, int d)
        {
            tris.Add(a); tris.Add(b); tris.Add(d);
            tris.Add(d); tris.Add(b); tris.Add(c);
        }
    }

    private static class LavaSurfaceMesh
    {
        public static Mesh? Build(Collider host, Bounds b, List<ZonePoint> zones, float gridStep,
            float influence, float texScale, Vector3 localOrigin, float shapeJitter, float heightVariance,
            float translucency, float minUp, ColliderTopBorder.BorderSet? border,
            out int gridNx, out int gridNz)
        {
            gridNx = 0;
            gridNz = 0;
            if (zones.Count == 0)
                return null;

            // One continuous grid over the whole collider top — zone spots only seed damage,
            // visuals fill the walkable surface so beams aren't polka-dots.
            var lip = 0.03f;
            var min = new Vector3(b.min.x + lip, 0f, b.min.z + lip);
            var max = new Vector3(b.max.x - lip, 0f, b.max.z - lip);
            if (max.x <= min.x + 0.05f || max.z <= min.z + 0.05f)
            {
                min.x = b.min.x;
                max.x = b.max.x;
                min.z = b.min.z;
                max.z = b.max.z;
            }

            var sizeX = max.x - min.x;
            var sizeZ = max.z - min.z;
            if (sizeX < 0.05f || sizeZ < 0.05f)
                return null;

            var footprint = Mathf.Max(sizeX, sizeZ);
            var isSmallFootprint = footprint < 2.6f || Mathf.Min(sizeX, sizeZ) < 1.4f;
            var effectiveStep = isSmallFootprint
                ? Mathf.Min(gridStep, 0.1f)
                : Mathf.Min(gridStep, 0.24f);
            // Cap resolution on huge floors so rebuild stays cheap.
            var maxAxis = 96;
            gridNx = Mathf.Clamp(Mathf.CeilToInt(sizeX / effectiveStep) + 1, 2, maxAxis);
            gridNz = Mathf.Clamp(Mathf.CeilToInt(sizeZ / effectiveStep) + 1, 2, maxAxis);
            var nx = gridNx;
            var nz = gridNz;
            var vertCount = nx * nz;
            if (vertCount > 16000)
            {
                var scale = Mathf.Sqrt(16000f / vertCount);
                gridNx = Mathf.Max(2, Mathf.FloorToInt(nx * scale));
                gridNz = Mathf.Max(2, Mathf.FloorToInt(nz * scale));
                nx = gridNx;
                nz = gridNz;
                vertCount = nx * nz;
            }

            var verts = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var colors = new Color[vertCount];

            var maxBlend = influence * 1.8f;
            for (var zi = 0; zi < zones.Count; zi++)
                maxBlend = Mathf.Max(maxBlend, zones[zi].Radius * 1.45f);
            var maxBlendSq = maxBlend * maxBlend;
            var probeY = b.max.y + 0.65f;
            var rayLen = b.size.y + 2.5f;

            for (var j = 0; j < nz; j++)
            {
                var wz = (nz <= 1) ? min.z : Mathf.Lerp(min.z, max.z, j / (float)(nz - 1));
                for (var i = 0; i < nx; i++)
                {
                    var idx = j * nx + i;
                    var wx = (nx <= 1) ? min.x : Mathf.Lerp(min.x, max.x, i / (float)(nx - 1));

                    var coverage = 0f;
                    var vy = b.max.y;
                    var bestInf = -1f;
                    var streamBlend = 0f;
                    var onFloor = false;

                    var probe = new Vector3(wx, probeY, wz);
                    if (TrySnapToHostFloor(probe, rayLen, host, minUp, out var floorHit) &&
                        MatchesZoneLevel(zones, floorHit.point.y, 0.5f))
                    {
                        onFloor = true;
                        vy = floorHit.point.y;
                    }

                    // Zone influence even if the exact grid sample missed the floor —
                    // prevents swiss-cheese cutouts along lips from flaky edge raycasts.
                    for (var k = 0; k < zones.Count; k++)
                    {
                        var zp = zones[k];
                        var dx = wx - zp.Pos.x;
                        var dz = wz - zp.Pos.z;
                        var dSq = dx * dx + dz * dz;
                        if (dSq > maxBlendSq) continue;

                        var kindScale = zp.Kind switch
                        {
                            LavaZoneKind.Stream => 0.55f,
                            LavaZoneKind.Pool => 1f,
                            _ => 0f,
                        };
                        if (kindScale <= 0f) continue;

                        var d = Mathf.Sqrt(dSq);
                        var localInfluence = Mathf.Max(influence * kindScale, zp.Radius * 1.15f);
                        if (dSq > localInfluence * localInfluence) continue;

                        var inf = 1f - Mathf.SmoothStep(0f, 1f, d / localInfluence);
                        if (!onFloor)
                        {
                            var toward = new Vector3(zp.Pos.x - wx, 0f, zp.Pos.z - wz);
                            if (toward.sqrMagnitude > 0.0001f)
                            {
                                toward.Normalize();
                                var retry = new Vector3(wx + toward.x * 0.12f, probeY, wz + toward.z * 0.12f);
                                if (TrySnapToHostFloor(retry, rayLen, host, minUp, out floorHit) &&
                                    MatchesZoneLevel(zones, floorHit.point.y, 0.5f))
                                {
                                    onFloor = true;
                                    vy = floorHit.point.y;
                                }
                            }
                        }

                        if (inf > coverage) coverage = inf;
                        if (inf > bestInf)
                        {
                            bestInf = inf;
                            if (onFloor)
                                vy = floorHit.point.y;
                        }
                        if (zp.Kind == LavaZoneKind.Stream)
                            streamBlend = Mathf.Max(streamBlend, inf);
                    }

                    var distToColliderEdge = Mathf.Min(
                        wx - b.min.x, b.max.x - wx,
                        wz - b.min.z, b.max.z - wz);

                    // Physics hit on this collider = walkable top. Border only fades the lip.
                    var borderDist = 999f;
                    var borderNear = new Vector3(wx, vy, wz);
                    if (border != null && border.HasLoops)
                    {
                        borderDist = ColliderTopBorder.SignedDistToBorderXZ(border, wx, wz,
                            out borderNear, out _);
                    }

                    if (onFloor)
                    {
                        // Continuous puddle over the whole top — not zone circles.
                        var fadeBand = isSmallFootprint ? 0.12f : 0.16f;
                        var edgeFade = 1f;
                        if (border != null && border.HasLoops && borderDist < 900f)
                        {
                            // Soft fade near / just past rim; hard cut only well outside.
                            if (borderDist < -0.1f)
                                edgeFade = 0f;
                            else if (borderDist < fadeBand)
                                edgeFade = Mathf.SmoothStep(0f, 1f,
                                    Mathf.Clamp(borderDist, 0f, fadeBand) / fadeBand);
                        }
                        else if (distToColliderEdge < fadeBand)
                            edgeFade = Mathf.SmoothStep(0f, 1f, distToColliderEdge / fadeBand);

                        coverage = Mathf.Max(coverage, 0.95f * edgeFade);

                        if (borderDist < 900f && borderDist >= 0f && borderDist < fadeBand + 0.1f)
                            vy = Mathf.Lerp(vy, borderNear.y, 1f - Mathf.Clamp01(borderDist / (fadeBand + 0.1f)));
                    }
                    else
                        coverage = 0f;

                    coverage = Mathf.SmoothStep(0f, 1f, coverage);
                    if (coverage < 0.02f) coverage = 0f;

                    var crustNoise = Mathf.PerlinNoise(wx * 0.11f + 30f, wz * 0.11f + 20f);
                    var crustFine = Mathf.PerlinNoise(wx * 0.28f + 90f, wz * 0.28f + 55f);
                    var freshMagma = Mathf.PerlinNoise(wx * 0.19f + 140f, wz * 0.07f + 75f);
                    var crackVein = Mathf.PerlinNoise(wx * 0.42f + 210f, wz * 0.42f + 160f);
                    var flowStreak = Mathf.PerlinNoise(wx * 0.22f + 5f, wz * 0.06f + 2f);

                    var cooled = Mathf.Clamp01((crustNoise - 0.42f) * 2.2f);
                    cooled = Mathf.Max(cooled, Mathf.Clamp01((crustFine - 0.68f) * 3.5f));
                    var hot = Mathf.Clamp01((freshMagma - 0.52f) * 2.4f);
                    hot = Mathf.Max(hot, Mathf.Clamp01((crackVein - 0.72f) * 4f));
                    hot = Mathf.Max(hot, Mathf.Clamp01((flowStreak - 0.58f) * 2.2f));
                    if (streamBlend > 0.1f) hot = Mathf.Max(hot, streamBlend * 0.65f);

                    var baseTone = Mathf.Lerp(0.55f, 0.22f, cooled);
                    var r = Mathf.Lerp(baseTone * 0.95f, 1.15f, hot);
                    var g = Mathf.Lerp(baseTone * 0.35f, 0.92f, hot);
                    var blue = Mathf.Lerp(baseTone * 0.12f, 0.28f, hot * 0.55f);
                    if (streamBlend > 0.1f)
                    {
                        r = Mathf.Lerp(r, 0.78f, streamBlend * 0.35f);
                        g = Mathf.Lerp(g, 0.28f, streamBlend * 0.35f);
                    }

                    // Moderate irregularity — strong enough to read as molten, mild enough not to tear edges.
                    var ridge = (Mathf.PerlinNoise(wx * 0.7f + 3f, wz * 0.7f + 9f) - 0.5f) * 2f;
                    var bubble = Mathf.Pow(Mathf.PerlinNoise(wx * 1.35f + 40f, wz * 1.35f + 12f), 2.4f);
                    var poolDepth = 0.02f
                        + coverage * heightVariance * 3.4f
                        + hot * heightVariance * 1.4f;
                    var heightNoise = ridge * heightVariance * 1.15f
                        + (bubble - 0.35f) * heightVariance * 0.9f;

                    // Sit above the floor enough to avoid z-fighting; keep some lip thickness.
                    var lipSit = 1f;
                    if (border != null && border.HasLoops && borderDist < 900f && borderDist < 0.22f)
                        lipSit = Mathf.SmoothStep(0.4f, 1f, borderDist / 0.16f);
                    else if (borderDist >= 900f)
                        lipSit = Mathf.SmoothStep(0.4f, 1f, distToColliderEdge / 0.28f);
                    var sit = lipSit;
                    if (!onFloor)
                        sit *= 0.25f;
                    const float minLift = 0.03f;
                    var lift = Mathf.Lerp(minLift, Mathf.Max(minLift, poolDepth + heightNoise), sit);
                    verts[idx] = new Vector3(wx - localOrigin.x, vy - localOrigin.y + lift, wz - localOrigin.z);
                    uvs[idx] = new Vector2(wx * texScale, wz * texScale);

                    var shapeAlpha = coverage > 0.08f
                        ? 1f
                        : Mathf.SmoothStep(0f, 1f, coverage / 0.08f);
                    if (translucency > 0.001f && coverage > 0.55f)
                    {
                        var core = Mathf.Clamp01((coverage - 0.55f) / 0.35f);
                        var dim = 1f - translucency * 0.16f * core;
                        r *= dim;
                        g *= dim;
                        blue *= dim;
                    }
                    colors[idx] = new Color(
                        Mathf.Clamp01(r),
                        Mathf.Clamp01(g),
                        Mathf.Clamp01(blue),
                        Mathf.Clamp01(shapeAlpha));
                }
            }

            var tris = new List<int>(nx * nz * 6);
            for (var j = 0; j < nz - 1; j++)
            {
                for (var i = 0; i < nx - 1; i++)
                {
                    var a = j * nx + i;
                    var b2 = a + 1;
                    var c2 = a + nx;
                    var d2 = c2 + 1;
                    if (colors[a].a + colors[b2].a + colors[c2].a + colors[d2].a < 0.18f)
                        continue;

                    // Always drop steep quads — mixed-alpha cells used to skip this and
                    // became hanging curtains between stacked floors.
                    var ya = verts[a].y;
                    var yb = verts[b2].y;
                    var yc = verts[c2].y;
                    var yd = verts[d2].y;
                    var maxDy = Mathf.Max(
                        Mathf.Abs(ya - yb), Mathf.Abs(ya - yc),
                        Mathf.Abs(yb - yd), Mathf.Abs(yc - yd));
                    if (maxDy > MaxSurfaceTriVerticalDelta)
                        continue;

                    tris.Add(a); tris.Add(c2); tris.Add(b2);
                    tris.Add(b2); tris.Add(c2); tris.Add(d2);
                }
            }
            if (tris.Count == 0) return null;

            var mesh = new Mesh { name = "TheFloorIsLava_Surface" };
            if (vertCount > 65000)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.colors = colors;
            var triArr = tris.ToArray();
            mesh.subMeshCount = 2;
            mesh.SetTriangles(triArr, 0);
            mesh.SetTriangles(triArr, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static bool HitOnHost(RaycastHit hit, Collider host)
        {
            if (hit.collider == host)
                return true;
            return hit.collider.transform.IsChildOf(host.transform) ||
                   host.transform.IsChildOf(hit.collider.transform);
        }

        private static bool TrySnapToHostFloor(Vector3 probe, float rayLen, Collider host, float minUp,
            out RaycastHit floorHit)
        {
            // Collider-only ray — world Physics.Raycast was blocked by pipes/walls
            // and produced spotty beams plus false snaps onto lower floors.
            var minNy = minUp * 0.72f;
            var ray = new Ray(probe, Vector3.down);
            if (host.Raycast(ray, out floorHit, rayLen) && floorHit.normal.y >= minNy)
                return true;

            var offsets = new[]
            {
                new Vector3(0.06f, 0f, 0f),
                new Vector3(-0.06f, 0f, 0f),
                new Vector3(0f, 0f, 0.06f),
                new Vector3(0f, 0f, -0.06f),
            };
            for (var i = 0; i < offsets.Length; i++)
            {
                var jitterRay = new Ray(probe + offsets[i], Vector3.down);
                if (host.Raycast(jitterRay, out floorHit, rayLen) && floorHit.normal.y >= minNy)
                    return true;
            }

            // Thin beams: closest point then a short collider ray from just above it.
            var closest = host.ClosestPoint(probe);
            var dx = closest.x - probe.x;
            var dz = closest.z - probe.z;
            if (dx * dx + dz * dz < 0.18f * 0.18f)
            {
                var above = new Vector3(closest.x, closest.y + 0.25f, closest.z);
                if (host.Raycast(new Ray(above, Vector3.down), out floorHit, 0.6f) &&
                    floorHit.normal.y >= minNy * 0.85f)
                    return true;
            }

            floorHit = default;
            return false;
        }

        private static bool MatchesZoneLevel(List<ZonePoint> zones, float hitY, float band)
        {
            for (var i = 0; i < zones.Count; i++)
            {
                if (Mathf.Abs(zones[i].Pos.y - hitY) <= band)
                    return true;
            }
            return false;
        }

        /// <summary>Sample boundary edges at curtain spacing — one drip per ledge segment, not per grid cell.</summary>
        public static void CollectLedgeSegments(
            Vector3[] verts, Color[] colors, int nx, int nz, Vector3 center, Bounds b,
            List<LedgeAnchor> outAnchors)
        {
            const float alphaThreshold = 0.35f;
            var candidates = new List<LedgeAnchor>(64);

            void TryEdge(int i0, int j0, int i1, int j1, Vector3 voidDir)
            {
                if (i0 < 0 || i0 >= nx || j0 < 0 || j0 >= nz ||
                    i1 < 0 || i1 >= nx || j1 < 0 || j1 >= nz)
                    return;
                var a = j0 * nx + i0;
                var c = j1 * nx + i1;
                if (colors[a].a < alphaThreshold || colors[c].a >= alphaThreshold)
                    return;

                var p0 = verts[a];
                var p1 = verts[c];
                var mid = (p0 + p1) * 0.5f;
                candidates.Add(new LedgeAnchor(
                    new Vector3(mid.x + center.x, mid.y + center.y, mid.z + center.z),
                    voidDir.normalized));
            }

            for (var j = 0; j < nz; j++)
            {
                for (var i = 0; i < nx; i++)
                {
                    var idx = j * nx + i;
                    if (colors[idx].a < alphaThreshold)
                        continue;

                    TryEdge(i, j, i + 1, j, Vector3.right);
                    TryEdge(i, j, i - 1, j, Vector3.left);
                    TryEdge(i, j, i, j + 1, Vector3.forward);
                    TryEdge(i, j, i, j - 1, Vector3.back);
                }
            }

            // Greedy spacing — prevents 4–5 overlapping curtains on long straight ledges.
            var spacingSq = CurtainSpacing * CurtainSpacing;
            foreach (var c in candidates)
            {
                var tooClose = false;
                for (var k = 0; k < outAnchors.Count; k++)
                {
                    var dx = c.World.x - outAnchors[k].World.x;
                    var dz = c.World.z - outAnchors[k].World.z;
                    if (dx * dx + dz * dz < spacingSq)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (!tooClose)
                    outAnchors.Add(c);
            }
        }

        /// <summary>Direction from lava into empty grid cells — correct for holes and outer lips.</summary>
        private static bool TryVoidDirection(Color[] colors, int nx, int nz, int i, int j, float threshold,
            out Vector3 voidDir)
        {
            voidDir = Vector3.zero;
            if (colors[j * nx + i].a < threshold)
                return false;

            var sum = Vector3.zero;
            var found = false;

            if (i <= 0 || colors[j * nx + (i - 1)].a < threshold) { sum += Vector3.left; found = true; }
            if (i >= nx - 1 || colors[j * nx + (i + 1)].a < threshold) { sum += Vector3.right; found = true; }
            if (j <= 0 || colors[(j - 1) * nx + i].a < threshold) { sum += Vector3.back; found = true; }
            if (j >= nz - 1 || colors[(j + 1) * nx + i].a < threshold) { sum += Vector3.forward; found = true; }

            if (!found || sum.sqrMagnitude < 0.01f)
                return false;
            voidDir = sum.normalized;
            return true;
        }
    }

    private static class LavaTexture
    {
        private static Texture2D? _base;
        private static Texture2D? _glow;
        private static Texture2D? _drip;

        public static Texture2D Base() { BakeSurface(); return _base!; }
        public static Texture2D Glow() { BakeSurface(); return _glow!; }

        private static void BakeSurface()
        {
            if (_base != null && _glow != null) return;
            const int size = 512;

            _base = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "TheFloorIsLava_BaseTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            _glow = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "TheFloorIsLava_GlowTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };

            var crustVeryDark = new Color(0.045f, 0.012f, 0.010f);
            var crustDark = new Color(0.120f, 0.028f, 0.018f);
            var crustMid = new Color(0.240f, 0.075f, 0.040f);
            var crustHigh = new Color(0.380f, 0.145f, 0.065f);
            var glowDeep = new Color(0.85f, 0.12f, 0.02f);
            var glowMid = new Color(1.00f, 0.42f, 0.06f);
            var glowHot = new Color(1.00f, 0.88f, 0.35f);
            var glowFresh = new Color(1.05f, 0.98f, 0.55f);

            var basePixels = new Color[size * size];
            var glowPixels = new Color[size * size];

            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var bigCell = VoronoiEdge(x, y, 0.022f, 0);
                    var smallCell = VoronoiEdge(x, y, 0.060f, 71);
                    var plateInterior = bigCell * 0.7f + smallCell * 0.3f;

                    var p = Mathf.PerlinNoise(x * 0.034f + 137f, y * 0.034f + 51f);
                    var ridge = 1f - Mathf.Abs(p * 2f - 1f);
                    ridge = Mathf.Pow(ridge, 9f);

                    var crackSignal = Mathf.Max(1f - plateInterior, ridge);
                    var crackMask = Mathf.SmoothStep(0.42f, 0.58f, crackSignal);
                    var thinCrackMask = Mathf.SmoothStep(0.55f, 0.78f, crackSignal);

                    // Flowing river streaks — elongated light/dark bands.
                    var flowA = Mathf.PerlinNoise(x * 0.018f + y * 0.042f + 200f, y * 0.008f + 50f);
                    var flowB = Mathf.PerlinNoise(x * 0.035f + 400f, y * 0.015f + x * 0.025f + 80f);
                    var flowStreak = Mathf.SmoothStep(0.35f, 0.65f, flowA * 0.65f + flowB * 0.35f);

                    var dA = Mathf.PerlinNoise(x * 0.07f + 300f, y * 0.07f + 150f);
                    var dB = Mathf.PerlinNoise(x * 0.21f + 500f, y * 0.21f + 700f);
                    var dC = Mathf.PerlinNoise(x * 0.50f + 870f, y * 0.50f + 230f);
                    var crustDetail = dA * 0.55f + dB * 0.30f + dC * 0.15f;

                    var bandPhase = y * 0.05f + Mathf.Sin(x * 0.018f + 1.3f) * 2.6f;
                    var band = Mathf.Sin(bandPhase) * 0.5f + 0.5f;
                    var bandShade = band * 0.45f + 0.55f;

                    var plateId = Mathf.PerlinNoise(x * 0.006f + 1000f, y * 0.006f + 2000f);

                    var crustTone = Color.Lerp(crustDark, crustMid, crustDetail);
                    crustTone = Color.Lerp(crustTone, crustHigh, dB * 0.35f);
                    crustTone.r *= bandShade;
                    crustTone.g *= bandShade;
                    crustTone.b *= bandShade;
                    crustTone.r += (plateId - 0.5f) * 0.04f;
                    crustTone.g += (plateId - 0.5f) * 0.025f;

                    // Dark cooled islands and bright molten streaks.
                    var darkIsland = Mathf.PerlinNoise(x * 0.045f + 650f, y * 0.045f + 720f);
                    var lightStreak = flowStreak;
                    var freshBreak = Mathf.PerlinNoise(x * 0.12f + 880f, y * 0.08f + 940f);
                    if (darkIsland > 0.72f)
                    {
                        var dk = (darkIsland - 0.72f) / 0.28f;
                        crustTone.r *= 1f - dk * 0.22f;
                        crustTone.g *= 1f - dk * 0.55f;
                        crustTone.b *= 1f - dk * 0.62f;
                    }
                    if (lightStreak > 0.58f)
                    {
                        var lt = (lightStreak - 0.58f) / 0.42f;
                        crustTone.r += lt * 0.18f;
                        crustTone.g += lt * 0.08f;
                        crustTone.b += lt * 0.02f;
                    }
                    if (freshBreak > 0.76f)
                    {
                        var fb = (freshBreak - 0.76f) / 0.24f;
                        crustTone.r += fb * 0.28f;
                        crustTone.g += fb * 0.12f;
                        crustTone.b += fb * 0.03f;
                    }

                    var baseColor = Color.Lerp(crustTone, crustVeryDark, crackMask * 0.85f);

                    if (band > 0.78f)
                    {
                        var topShade = (band - 0.78f) / 0.22f * 0.25f;
                        baseColor.r *= 1f - topShade;
                        baseColor.g *= 1f - topShade;
                        baseColor.b *= 1f - topShade;
                    }

                    var ember = Mathf.PerlinNoise(x * 0.09f + 800f, y * 0.09f + 900f);
                    if (ember > 0.74f && crackMask < 0.2f)
                    {
                        var hot = (ember - 0.74f) / 0.26f;
                        baseColor.r += hot * 0.30f;
                        baseColor.g += hot * 0.10f;
                        baseColor.b += hot * 0.02f;
                    }
                    baseColor.a = 1f;

                    var glowVar = Mathf.PerlinNoise(x * 0.04f + 1100f, y * 0.04f + 1300f);
                    Color rawGlow;
                    if (glowVar < 0.45f)
                        rawGlow = Color.Lerp(glowDeep, glowMid, glowVar / 0.45f);
                    else
                        rawGlow = Color.Lerp(glowMid, glowHot, (glowVar - 0.45f) / 0.55f);

                    // Brighter glow along flow streaks and fresh magma breaks.
                    rawGlow = Color.Lerp(rawGlow, glowHot, flowStreak * 0.42f);
                    if (freshBreak > 0.68f)
                    {
                        var fb = (freshBreak - 0.68f) / 0.32f;
                        rawGlow = Color.Lerp(rawGlow, glowFresh, fb * 0.75f);
                    }

                    var heatCore = Mathf.SmoothStep(0.42f, 0.72f, crackSignal);
                    heatCore = Mathf.Max(heatCore, Mathf.SmoothStep(0.55f, 0.82f, freshBreak) * 0.85f);
                    var glowColor = rawGlow * heatCore;
                    glowColor.r += thinCrackMask * 0.35f;
                    glowColor.g += thinCrackMask * 0.16f;
                    glowColor.b += thinCrackMask * 0.03f;
                    glowColor.r = Mathf.Clamp01(glowColor.r);
                    glowColor.g = Mathf.Clamp01(glowColor.g);
                    glowColor.b = Mathf.Clamp01(glowColor.b);
                    glowColor.a = 1f;

                    var idx = y * size + x;
                    basePixels[idx] = baseColor;
                    glowPixels[idx] = glowColor;
                }
            }

            _base.SetPixels(basePixels);
            _base.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            _glow.SetPixels(glowPixels);
            _glow.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        }

        private static float VoronoiEdge(int px, int py, float scale, int seedOffset)
        {
            var fx = px * scale;
            var fy = py * scale;
            var gx = Mathf.FloorToInt(fx);
            var gy = Mathf.FloorToInt(fy);
            var bestD = float.MaxValue;
            var secondD = float.MaxValue;
            for (var oy = -1; oy <= 1; oy++)
            {
                for (var ox = -1; ox <= 1; ox++)
                {
                    var cx = gx + ox;
                    var cy = gy + oy;
                    var nx = Mathf.PerlinNoise(cx * 0.27f + seedOffset, cy * 0.27f + seedOffset * 2);
                    var ny = Mathf.PerlinNoise(cx * 0.31f + seedOffset * 3f, cy * 0.31f + seedOffset * 5f);
                    var dx = (cx + nx) - fx;
                    var dy = (cy + ny) - fy;
                    var d = dx * dx + dy * dy;
                    if (d < bestD) { secondD = bestD; bestD = d; }
                    else if (d < secondD) secondD = d;
                }
            }
            var edge = Mathf.Sqrt(secondD) - Mathf.Sqrt(bestD);
            return Mathf.Clamp01(edge * 3.2f);
        }

        public static Texture2D DripStrip()
        {
            if (_drip != null) return _drip;
            const int w = 32, h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false)
            {
                name = "TheFloorIsLava_DripStrip",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var glowCore = new Color(1.00f, 0.85f, 0.30f);
            var glowFaint = new Color(0.55f, 0.12f, 0.03f);
            for (var y = 0; y < h; y++)
            {
                var t = y / (float)(h - 1);
                var heat = Color.Lerp(glowCore, glowFaint, t);
                for (var x = 0; x < w; x++)
                {
                    var u = x / (float)(w - 1);
                    var edge = 1f - Mathf.Abs(u - 0.5f) * 2f;
                    edge = Mathf.SmoothStep(0f, 1f, edge);
                    var mottle = Mathf.PerlinNoise(x * 0.3f, y * 0.18f) * 0.25f;
                    var c = new Color(
                        Mathf.Clamp01(heat.r - mottle),
                        Mathf.Clamp01(heat.g - mottle * 1.1f),
                        Mathf.Clamp01(heat.b - mottle * 0.9f),
                        edge * Mathf.Lerp(0.95f, 0f, t)
                    );
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            _drip = tex;
            return tex;
        }
    }
}
