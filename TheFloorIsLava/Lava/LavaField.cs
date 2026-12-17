// LavaField: finds level geometry, skins its upward faces with lava, and tests foot contact.

using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace TheFloorIsLava.Lava;

/// <summary>
/// Owns the lava skins of all loaded levels. Levels are queued when they activate.
/// Scans and builds run in small steps inside a per-frame time budget (<c>BakeBudgetMs</c>);
/// a large renderer is built over several frames, so loading a level does not stall the game.
/// </summary>
internal sealed class LavaField
{
    private sealed class LevelJob
    {
        public Component Host = null!;
        public Transform Root = null!;
        public string Name = "";
        public readonly HashSet<int> Done = new();
        public readonly HashSet<int> FarLods = new();
        public readonly Queue<MeshRenderer> Queue = new();
        public float NextScan;
        public int ScansLeft = 6;
        public int Patches;
        public int Triangles;
        public readonly Dictionary<RendererReject, int> Rejects = new();
        public bool Reported;
        public double BuildMs;
        public int SkinTris;
        public MeshRenderer[]? ScanList; // renderers of the running scan
        public int ScanIndex;
        // Solid renderers of the level (also ones without lava): curtains must stay outside them.
        public readonly List<MeshRenderer> Solids = new();
        public readonly HashSet<int> SolidIds = new();
        public readonly Dictionary<int, int> Waits = new(); // frames a renderer waited for neighbor meshes
    }

    // Scans after activation; colliders and state objects switch on over the first seconds.
    private static readonly float[] ScanDelays = { 0.1f, 0.6f, 1.5f, 3f, 6f, 12f };

    private readonly Config _cfg;
    private readonly Dictionary<int, LevelJob> _jobs = new();
    private readonly Stopwatch _sw = new();
    private readonly LavaPatchBuilder _builder = new();
    private IEnumerator? _build;      // the running build, or null
    private LevelJob? _buildJob;
    private int _buildOwner;
    private readonly List<(MeshRenderer, MeshData)> _neighbors = new();
    private const int MaxNeighbors = 64;
    private const int MaxNeighborWait = 40;
    private Vector3 _safeCenter;
    private float _safeRadius;
    private float _cullTimer;

    public LavaField(Config cfg) => _cfg = cfg;

    /// <summary>Number of live lava skins.</summary>
    public int Count => LavaPatch.LiveCount;

    /// <summary>Renderers still waiting to be baked.</summary>
    public int PendingCount
    {
        get
        {
            var n = 0;
            foreach (var j in _jobs.Values)
                n += j.Queue.Count + (j.ScansLeft > 0 || j.ScanList != null ? 1 : 0) + (_buildJob == j ? 1 : 0);
            return n;
        }
    }

    public void Clear()
    {
        _build = null;
        _buildJob = null;
        foreach (var job in _jobs.Values)
            DestroyPatches(job.Host != null ? job.Host.GetInstanceID() : 0);
        _jobs.Clear();
        _safeRadius = 0f;
        LavaPatch.Prune();
        MeshReader.ClearCache();
    }

    /// <summary>No lava around the spot where the player starts the run.</summary>
    public void ExcludeStartingFloor(ENT_Player player)
    {
        _safeCenter = GameRefs.FeetPosition(player);
        _safeRadius = Mathf.Max(0f, _cfg.StartSafeRadius.Value);
        Plugin.LogInfo($"Starting area kept free of lava: r={_safeRadius:F1}m at {_safeCenter}.");
    }

    public void OnLevelActivated(M_Level level)
    {
        if (level == null)
            return;
        if (level.safeArea)
        {
            RunTrace.Event("BAKE", $"skip safe area '{level.name}'");
            return;
        }
        Queue(level, level.GetParentRoot());
    }

    public void OnLevelRemoved(M_Level level)
    {
        if (level == null)
            return;
        var id = level.GetInstanceID();
        if (_jobs.TryGetValue(id, out var job) && _buildJob == job)
        {
            _build = null;
            _buildJob = null;
        }
        _jobs.Remove(id);
        DestroyPatches(id);
    }

    /// <summary>Main-menu backdrop (or a test fixture): bake everything under a scene root.</summary>
    public void BakeSceneRoot(GameObject root)
    {
        if (root == null)
            return;
        Queue(root.transform, root.transform);
    }

    /// <summary>Queue levels that are already loaded near the player (run start).</summary>
    public void BakeLoadedLevels()
    {
        var wl = WorldLoader.instance;
        if (wl == null)
        {
            Plugin.LogInfo("Lava: WorldLoader.instance is null.");
            return;
        }

        var n = 0;
        try
        {
            if (wl.levels != null)
            {
                foreach (var level in wl.levels)
                {
                    if (level == null || !level.gameObject.activeInHierarchy)
                        continue;
                    OnLevelActivated(level);
                    n++;
                }
            }
            var branch = wl.GetCurrentBranch();
            if (branch?.levelTracker != null)
            {
                foreach (var info in branch.levelTracker)
                {
                    if (info == null || !info.loaded)
                        continue;
                    var level = info.GetLevel();
                    if (level == null)
                        continue;
                    OnLevelActivated(level);
                    n++;
                }
            }
        }
        catch (System.Exception e)
        {
            Plugin.LogInfo($"Lava: BakeLoadedLevels: {e.GetType().Name}: {e.Message}");
        }
        Plugin.LogInfo($"Lava: queued {n} loaded levels.");
    }

    /// <summary>In-run tick: bake within the frame budget and cull far skins.</summary>
    public void Tick(ENT_Player? player, float dt)
    {
        LavaMaterials.Tick(dt);
        Process(_cfg.BakeBudgetMs.Value);

        if (player == null)
            return;
        _cullTimer += dt;
        if (_cullTimer < 0.5f)
            return;
        _cullTimer = 0f;
        var origin = player.transform.position;
        var dist = Mathf.Max(_cfg.RenderDistance.Value, 20f);
        var distSq = dist * dist;
        foreach (var p in LavaPatch.Live)
        {
            if (p == null || p.Renderer == null)
                continue;
            p.Renderer.enabled = _cfg.ShowVisuals.Value &&
                                 p.Renderer.bounds.SqrDistance(origin) <= distSq;
        }
    }

    /// <summary>Menu tick: bake faster, nothing is culled.</summary>
    public void TickDecor(Vector3 origin, float dt)
    {
        LavaMaterials.Tick(dt);
        Process(Mathf.Max(_cfg.BakeBudgetMs.Value, 8f));
        _ = origin;
    }

    /// <summary>Bakes everything that is queued now, without a time limit (tests).</summary>
    public void FlushAll(float maxSeconds = 20f)
    {
        var t0 = Time.realtimeSinceStartup;
        while (PendingCount > 0 && Time.realtimeSinceStartup - t0 < maxSeconds)
        {
            foreach (var j in _jobs.Values)
                j.NextScan = 0f;
            MeshReader.WaitAll();
            Process(1000f);
            if (Time.realtimeSinceStartup - t0 > maxSeconds)
                break;
        }
    }

    /// <summary>
    /// True when the player stands on lava: grounded, the foot ray hits a walkable surface,
    /// and a lava skin lies on that exact spot.
    /// </summary>
    public bool PlayerOnLava(ENT_Player player, out float nearestHoriz, out int candidates)
    {
        nearestHoriz = -1f;
        candidates = 0;
        if (!GameRefs.IsGroundedNow(player))
            return false;

        var body = player.transform.position;
        var tol = Mathf.Clamp(_cfg.ContactTolerance.Value, 0.05f, 0.8f);
        var minUp = LevelGeom_MinUp() * 0.9f;

        // Center ray plus a small ring, so standing on the edge of a beam still counts.
        for (var i = -1; i < 8; i++)
        {
            var o = body + Vector3.up * 0.3f;
            if (i >= 0)
            {
                var ang = i * 45f * Mathf.Deg2Rad;
                o += new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 0.18f;
            }
            if (!FootRay(o, out var hit))
                continue;
            candidates++;
            if (hit.normal.y < minUp)
                continue;
            if (_safeRadius > 0f && (hit.point - _safeCenter).sqrMagnitude < _safeRadius * _safeRadius)
                continue;
            if (!LavaPatch.IsLavaAt(hit.point, tol))
                continue;
            nearestHoriz = i < 0 ? 0f : 0.18f;
            return true;
        }
        return false;
    }

    private float LevelGeom_MinUp() => Mathf.Cos(Mathf.Clamp(_cfg.MaxTiltDegrees.Value, 5f, 75f) * Mathf.Deg2Rad);

    private static readonly RaycastHit[] RayBuf = new RaycastHit[16];

    /// <summary>Nearest non-player, non-trigger hit below <paramref name="origin"/> within reach of the feet.</summary>
    private static bool FootRay(Vector3 origin, out RaycastHit best)
    {
        best = default;
        var n = Physics.RaycastNonAlloc(origin, Vector3.down, RayBuf, 2.6f, ~0, QueryTriggerInteraction.Ignore);
        var bestDist = float.MaxValue;
        for (var i = 0; i < n; i++)
        {
            var h = RayBuf[i];
            if (h.collider == null || h.collider.GetComponentInParent<ENT_Player>() != null)
                continue;
            if (h.distance < bestDist)
            {
                bestDist = h.distance;
                best = h;
            }
        }
        if (bestDist == float.MaxValue)
            return false;
        // Things you hold or that lie around (props, handholds) shield you from the floor.
        return SurfaceFilter.IsSupportCollider(best.collider);
    }

    private void Queue(Component host, Transform root)
    {
        if (host == null || root == null)
            return;
        var id = host.GetInstanceID();
        var now = Time.realtimeSinceStartup;
        if (_jobs.TryGetValue(id, out var job))
        {
            // Re-activation: scan again for renderers that were switched on.
            job.ScansLeft = Mathf.Max(job.ScansLeft, 3);
            job.NextScan = Mathf.Min(job.NextScan, now + 0.1f);
            return;
        }

        job = new LevelJob
        {
            Host = host,
            Root = root,
            Name = host.name,
            NextScan = now + ScanDelays[0],
        };
        SurfaceFilter.CollectFarLods(root, job.FarLods);
        _jobs[id] = job;
        RunTrace.Event("BAKE", $"queue '{host.name}' root='{root.name}'");
    }

    private void Process(float budgetMs)
    {
        if (_jobs.Count == 0)
            return;

        _sw.Restart();
        _builder.Deadline = Stopwatch.GetTimestamp() + (long)(budgetMs * Stopwatch.Frequency / 1000.0);
        var now = Time.realtimeSinceStartup;

        // 1. Go on with a build that paused in an earlier frame.
        if (_build != null && !StepBuild())
            return;

        var settings = new SkinSettings
        {
            MinUpDot = LevelGeom_MinUp(),
            Lift = Mathf.Clamp(_cfg.SurfaceLift.Value, 0.002f, 0.2f),
            HeightNoise = Mathf.Clamp(_cfg.HeightNoise.Value, 0f, 0.3f),
            CurtainLength = Mathf.Clamp(_cfg.CurtainLength.Value, 0f, 6f),
            MinPieceArea = Mathf.Clamp(_cfg.MinPieceArea.Value, 0f, 20f),
            MinPieceWidth = Mathf.Clamp(_cfg.MinPieceWidth.Value, 0f, 2f),
            SafeCenter = _safeCenter,
            SafeRadius = _safeRadius,
        };

        List<int>? dead = null;
        foreach (var kv in _jobs)
        {
            var job = kv.Value;
            if (job.Host == null || job.Root == null)
            {
                (dead ??= new List<int>()).Add(kv.Key);
                continue;
            }

            // 2. Scans: a few renderers at a time.
            if (job.ScanList == null && job.ScansLeft > 0 && now >= job.NextScan)
                StartScan(job, now);
            if (job.ScanList != null && !StepScan(job, budgetMs))
                return;

            // 3. Builds: one renderer at a time, each may pause and go on next frame.
            var guard = job.Queue.Count;
            while (job.Queue.Count > 0 && guard-- > 0)
            {
                if (_sw.Elapsed.TotalMilliseconds > budgetMs)
                    return;
                var mr = job.Queue.Dequeue();
                if (mr == null || LavaPatch.HasSkin(mr))
                    continue;
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null)
                    continue;
                if (!MeshReader.TryGet(mf.sharedMesh, out var data))
                {
                    job.Queue.Enqueue(mr); // GPU copy still running
                    continue;
                }
                if (data != null && settings.CurtainLength > 0.001f && !CollectNeighbors(job, mr, settings.CurtainLength))
                {
                    job.Queue.Enqueue(mr); // neighbor meshes still copying from the GPU
                    continue;
                }
                job.Done.Add(mr.GetInstanceID());
                if (data == null)
                    continue;
                _build = _builder.Build(mr, data, kv.Key, settings, _neighbors);
                _buildJob = job;
                _buildOwner = kv.Key;
                if (!StepBuild())
                    return;
            }

            if (job.Queue.Count == 0 && job.ScansLeft == 0 && job.ScanList == null && _buildJob != job && !job.Reported)
            {
                job.Reported = true;
                Report(job);
            }
        }

        if (dead != null)
        {
            foreach (var id in dead)
                _jobs.Remove(id);
        }
    }

    /// <summary>
    /// Fills <see cref="_neighbors"/> with the solid renderers around and below <paramref name="mr"/>,
    /// where its curtains can hang. False while some of their meshes are still being read.
    /// </summary>
    private bool CollectNeighbors(LevelJob job, MeshRenderer mr, float curtainLength)
    {
        _neighbors.Clear();
        var b = mr.bounds;
        var reach = curtainLength * 4f + 0.5f;
        var region = new Bounds(b.center + Vector3.down * (reach * 0.5f), b.size + new Vector3(1.4f, reach + 0.6f, 1.4f));
        var pending = false;
        foreach (var other in job.Solids)
        {
            if (_neighbors.Count >= MaxNeighbors)
                break;
            if (other == null || other == mr || !other.enabled || !other.bounds.Intersects(region))
                continue;
            var mf = other.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null)
                continue;
            if (!MeshReader.TryGet(mf.sharedMesh, out var data))
            {
                pending = true;
                continue;
            }
            if (data != null)
                _neighbors.Add((other, data));
        }
        if (!pending)
            return true;
        var id = mr.GetInstanceID();
        job.Waits.TryGetValue(id, out var waits);
        job.Waits[id] = waits + 1;
        return waits >= MaxNeighborWait; // do not wait for ever: build with what is there
    }

    /// <summary>Runs the current build until it ends (true) or pauses for the frame budget (false).</summary>
    private bool StepBuild()
    {
        var job = _buildJob;
        var t0 = Stopwatch.GetTimestamp();
        bool paused;
        try
        {
            paused = _build!.MoveNext();
        }
        catch (System.Exception e)
        {
            Plugin.LogInfo($"Lava: build in '{job?.Name}': {e.GetType().Name}: {e.Message}");
            paused = false;
        }
        if (job != null)
            job.BuildMs += (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        if (paused)
            return false;

        _build = null;
        _buildJob = null;
        var patch = _builder.Result;
        if (patch != null && job != null && _jobs.ContainsKey(_buildOwner))
        {
            job.Patches++;
            job.Triangles += patch.TriangleCount;
            job.SkinTris += patch.SkinTriangles;
            if (!_cfg.ShowVisuals.Value && patch.Renderer != null)
                patch.Renderer.enabled = false;
        }
        return true;
    }

    private void StartScan(LevelJob job, float now)
    {
        var index = ScanDelays.Length - job.ScansLeft;
        job.ScansLeft--;
        job.NextScan = now + (job.ScansLeft > 0 ? ScanDelays[Mathf.Clamp(index + 1, 0, ScanDelays.Length - 1)] : 0f);
        job.Reported = false;
        job.ScanList = job.Root.GetComponentsInChildren<MeshRenderer>(false);
        job.ScanIndex = 0;
        Physics.SyncTransforms();
    }

    /// <summary>Checks renderers of the running scan; false when the frame budget ran out first.</summary>
    private bool StepScan(LevelJob job, float budgetMs)
    {
        var list = job.ScanList!;
        var added = 0;
        while (job.ScanIndex < list.Length)
        {
            if ((job.ScanIndex & 15) == 0 && _sw.Elapsed.TotalMilliseconds > budgetMs)
                return false;
            var mr = list[job.ScanIndex++];
            if (mr == null)
                continue;
            var id = mr.GetInstanceID();
            var reject = job.Done.Contains(id) && job.SolidIds.Contains(id)
                ? RendererReject.Ok
                : SurfaceFilter.Check(mr, mr.GetComponent<MeshFilter>(), job.FarLods);
            if (reject is RendererReject.Ok or RendererReject.Name or RendererReject.NoPhysics or RendererReject.LodLevel &&
                job.SolidIds.Add(id))
                job.Solids.Add(mr);
            if (job.Done.Contains(id))
                continue;
            if (reject != RendererReject.Ok)
            {
                // NoPhysics and Disabled may change once the level switches objects on.
                var final = reject != RendererReject.NoPhysics && reject != RendererReject.Disabled;
                if (final)
                    job.Done.Add(id);
                if (final || job.ScansLeft == 0)
                    job.Rejects[reject] = (job.Rejects.TryGetValue(reject, out var c) ? c : 0) + 1;
                continue;
            }
            job.Done.Add(id);
            job.Queue.Enqueue(mr);
            added++;
        }
        job.ScanList = null;
        if (added > 0)
            RunTrace.Detail("BAKE", $"scan '{job.Name}' +{added} renderers (scans left {job.ScansLeft})");
        return true;
    }

    private void Report(LevelJob job)
    {
        var rejects = new System.Text.StringBuilder();
        foreach (var kv in job.Rejects)
            rejects.Append($"{kv.Key}={kv.Value} ");
        var region = "";
        if (job.Host is M_Level lv)
        {
            region = $" region='{(lv.region != null ? lv.region.regionName : "?")}'" +
                     $" sub='{(lv.subRegion != null ? lv.subRegion.subregionName : "?")}'";
        }
        Plugin.LogInfo(
            $"Lava: '{job.Name}'{region} skins={job.Patches} tris={job.Triangles} skinTris={job.SkinTris} " +
            $"buildMs={job.BuildMs:F0} t={Time.realtimeSinceStartup:F0}s " +
            $"smallPieces={_builder.PiecesSkipped} " +
            $"gpuReads={MeshReader.GpuReads} gpuFails={MeshReader.GpuFails} skipped[{rejects}]" +
            (MeshReader.GpuFails > 0 ? $" lastError='{MeshReader.LastError}'" : ""));
        _builder.ResetCounters();
        if (_cfg.AutoScore.Value)
            CoverageProbe.ProbeLevel(job.Host, job.Root, LevelGeom_MinUp(), _cfg.ContactTolerance.Value);
    }

    private static void DestroyPatches(int ownerId)
    {
        var live = LavaPatch.Live;
        for (var i = live.Count - 1; i >= 0; i--)
        {
            var p = live[i];
            if (p != null && p.OwnerId == ownerId)
                p.Kill();
        }
    }
}
