// LavaField: collider-overlay visuals + feet-ray damage. No zone grids / world scans.

using System.Collections.Generic;
using UnityEngine;

namespace TheFloorIsLava.Lava;

/// <summary>
/// Bakes lava overlays when <see cref="M_Level"/> tiles activate and tests contact
/// with a single downward ray from the player's feet.
/// </summary>
internal sealed class LavaField
{
    private readonly Config _cfg;
    private readonly Dictionary<int, LavaOverlayRoot> _overlays = new();
    private readonly Dictionary<int, int> _bakeInactiveAtCommit = new();
    private readonly Dictionary<int, int> _rebakeCounts = new();
    private readonly HashSet<int> _excludedColliders = new();
    private readonly List<PendingBake> _pending = new();
    private float _lodTimer;

    private struct PendingBake
    {
        public Component Host;
        public float RetryAt;
        public int Attempts;
    }

    public int Count => _overlays.Count;

    public LavaField(Config cfg) => _cfg = cfg;

    public void Clear()
    {
        foreach (var kvp in _overlays)
        {
            if (kvp.Value == null)
                continue;
            kvp.Value.DisposeMeshes();
            Object.Destroy(kvp.Value.gameObject);
        }
        _overlays.Clear();
        _bakeInactiveAtCommit.Clear();
        _rebakeCounts.Clear();
        _excludedColliders.Clear();
        _pending.Clear();
        _lodTimer = 0f;
    }

    /// <summary>Destroy overlays but keep the activate queue (used at run start before rebake).</summary>
    public void ClearOverlaysOnly()
    {
        foreach (var kvp in _overlays)
        {
            if (kvp.Value == null)
                continue;
            kvp.Value.DisposeMeshes();
            Object.Destroy(kvp.Value.gameObject);
        }
        _overlays.Clear();
        _bakeInactiveAtCommit.Clear();
        _rebakeCounts.Clear();
        _lodTimer = 0f;
    }

    /// <summary>Push current LavaMaterials onto every live overlay (texture cycle).</summary>
    public void RefreshOverlayMaterials()
    {
        EnsureTiling();
        var crust = LavaMaterials.GetCrust();
        var glow = LavaMaterials.GetGlow();
        foreach (var kvp in _overlays)
        {
            if (kvp.Value != null)
                kvp.Value.ApplyMaterials(crust, glow);
        }
    }

    /// <summary>
    /// Live-rescale mesh UVs when meters-per-tile changes (F7/F8). Meshes store
    /// UVs baked at the previous meters value; multiply by old/new.
    /// </summary>
    public void RescaleUvs(float fromMeters, float toMeters)
    {
        if (fromMeters < 1f || toMeters < 1f || Mathf.Abs(fromMeters - toMeters) < 0.01f)
            return;

        var factor = fromMeters / toMeters;
        var seen = new HashSet<int>();
        foreach (var kvp in _overlays)
        {
            if (kvp.Value == null)
                continue;
            var filters = kvp.Value.GetComponentsInChildren<MeshFilter>(true);
            for (var i = 0; i < filters.Length; i++)
            {
                var mesh = filters[i] != null ? filters[i].sharedMesh : null;
                if (mesh == null || !mesh.name.StartsWith("TheFloorIsLava_"))
                    continue;
                if (!seen.Add(mesh.GetInstanceID()))
                    continue;

                var uvs = mesh.uv;
                if (uvs == null || uvs.Length == 0)
                    continue;
                for (var u = 0; u < uvs.Length; u++)
                    uvs[u] *= factor;
                mesh.uv = uvs;
            }
        }
    }

    public void ExcludeStartingFloor(ENT_Player player)
    {
        var origin = player.transform.position + Vector3.up * 0.3f;
        if (!Physics.Raycast(origin, Vector3.down, out var hit, 8f, ~0, QueryTriggerInteraction.Ignore))
        {
            Plugin.LogInfo("Starting floor exemption: no floor found beneath player.");
            return;
        }
        if (hit.collider == null)
            return;
        _excludedColliders.Add(hit.collider.GetInstanceID());
        Plugin.LogInfo($"Starting floor exempted: '{hit.collider.name}' id={hit.collider.GetInstanceID()}");
    }

    /// <summary>
    /// Queue a level for overlay bake. Baking is deferred because
    /// <see cref="M_Level.OnLevelActivate"/> enables colliders via a coroutine.
    /// </summary>
    public void OnLevelActivated(M_Level level)
    {
        if (level == null)
            return;
        QueueHost(level, delay: 0.05f);
    }

    public void OnLevelRemoved(M_Level level)
    {
        if (level == null)
            return;
        RemovePending(level);
        RemoveOverlay(level.GetInstanceID());
    }

    /// <summary>Queue a scene root (main-menu background) with retries until colliders cook.</summary>
    public void BakeSceneRoot(GameObject root)
    {
        if (root == null)
            return;

        EnsureTiling();
        Component host = root.GetComponent<M_Level>();
        if (host == null)
            host = root.transform;

        // Prefer an M_Level deeper in the nest if present.
        if (host is not M_Level)
        {
            var nested = root.GetComponentInChildren<M_Level>(true);
            if (nested != null)
                host = nested;
        }

        QueueHost(host, delay: 0.15f);
        FlushPending(force: true);
    }

    /// <summary>Queue nearby/current levels only — distant unloaded tiles have uncooked zero bounds.</summary>
    public void BakeLoadedLevels()
    {
        EnsureTiling();
        var mat = LavaMaterials.Get();
        Plugin.LogInfo($"Lava overlay: BakeLoadedLevels begin (material={(mat != null ? "ok" : "NULL")}).");
        RunTrace.Event("BAKE", "BakeLoadedLevels begin");

        var player = GameRefs.Player();
        var origin = player != null ? player.transform.position : Vector3.zero;
        var range = Mathf.Max(_cfg.RenderDistance.Value, 120f);
        var rangeSq = range * range;

        try
        {
            var wl = WorldLoader.instance;
            if (wl != null)
            {
                var cur = wl.GetCurrentLevel()?.GetLevel();
                if (cur != null)
                    OnLevelActivated(cur);

                if (wl.levels != null)
                {
                    foreach (var level in wl.levels)
                    {
                        if (level == null)
                            continue;
                        if ((level.transform.position - origin).sqrMagnitude > rangeSq)
                            continue;
                        OnLevelActivated(level);
                    }
                }

                var branch = wl.GetCurrentBranch();
                if (branch?.levelTracker != null)
                {
                    var n = 0;
                    foreach (var info in branch.levelTracker)
                    {
                        if (info == null || !info.loaded)
                            continue;
                        var level = info.GetLevel();
                        if (level == null)
                            continue;
                        if ((level.transform.position - origin).sqrMagnitude > rangeSq * 4f)
                            continue;
                        OnLevelActivated(level);
                        n++;
                    }
                    Plugin.LogInfo($"Lava overlay: queued {n} nearby loaded branch levels.");
                }
            }
            else
            {
                Plugin.LogInfo("Lava overlay: WorldLoader.instance is null.");
            }
        }
        catch (System.Exception e)
        {
            Plugin.LogInfo($"BakeLoadedLevels branch: {e.GetType().Name}: {e.Message}");
        }

        FlushPending(force: true);
    }

    public void Tick(ENT_Player? player, float dt)
    {
        EnsureTiling();
        LavaMaterials.Tick(dt);
        ApplyUvScroll(LavaMaterials.UvOffset);
        FlushPending(force: false);

        if (player == null)
            return;

        _lodTimer += dt;
        if (_lodTimer < _cfg.LODUpdateInterval.Value)
            return;
        _lodTimer = 0f;

        var origin = player.transform.position;
        var dist = Mathf.Max(_cfg.RenderDistance.Value, 80f);
        var distSq = dist * dist;
        foreach (var kvp in _overlays)
        {
            var root = kvp.Value;
            if (root == null)
                continue;

            var center = root.BoundsCenter;
            root.SetVisible((center - origin).sqrMagnitude <= distSq);
        }
    }

    public void TickDecor(Vector3 origin, float dt)
    {
        EnsureTiling();
        LavaMaterials.Tick(dt);
        ApplyUvScroll(LavaMaterials.UvOffset);
        // Menu is not a RunActive session — force-flush pending menu bakes.
        FlushPending(force: true);

        foreach (var kvp in _overlays)
        {
            if (kvp.Value != null)
                kvp.Value.SetVisible(true);
        }
        _ = origin;
    }

    public bool PlayerOnLava(ENT_Player player, out float nearestHoriz, out int candidates)
    {
        nearestHoriz = -1f;
        candidates = 0;

        var body = player.transform.position;
        var probe = body + Vector3.up * 0.35f;

        if (Physics.Raycast(probe, Vector3.down, out var hit, 2.4f, ~0, QueryTriggerInteraction.Ignore) &&
            IsDamagingHit(player, body, hit, 0.5f))
        {
            candidates = 1;
            nearestHoriz = 0f;
            return true;
        }

        // 10% larger than the surface, with a small floor so narrow beams still count.
        for (var i = 0; i < 8; i++)
        {
            var ang = i * 45f * Mathf.Deg2Rad;
            var o = probe + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 0.14f;
            if (!Physics.Raycast(o, Vector3.down, out hit, 2.4f, ~0, QueryTriggerInteraction.Ignore) ||
                hit.collider == null)
                continue;
            var w = Mathf.Min(hit.collider.bounds.size.x, hit.collider.bounds.size.z);
            var pad = Mathf.Clamp(w * 0.10f, 0.14f, 0.45f);
            if (!IsDamagingHit(player, body, hit, pad))
                continue;
            candidates = 1;
            nearestHoriz = 0.14f;
            return true;
        }

        return false;
    }

    /// <summary>True when this downward hit is a lava surface the feet are close enough to.</summary>
    private bool IsDamagingHit(ENT_Player player, Vector3 body, RaycastHit hit, float extraRadius)
    {
        var minUp = LevelGeom.MinUpDot(Mathf.Max(_cfg.MaxTiltDegrees.Value, 35f));
        var col = hit.collider;
        if (col == null)
            return false;
        if (_excludedColliders.Contains(col.GetInstanceID()))
            return false;
        if (!LavaCoverage.TryGet(col.GetInstanceID(), out var solidDeck))
            return false;
        if (!solidDeck && !LavaCoverage.PuddleCovers(hit.point))
            return false;
        if (!LevelGeom.TryClassifyForLava(col, minUp, out _))
            return false;
        if (hit.normal.y < minUp * 0.75f)
            return false;

        var dx = hit.point.x - body.x;
        var dz = hit.point.z - body.z;
        if (dx * dx + dz * dz > extraRadius * extraRadius)
            return false;

        var feetY = GameRefs.LavaVerticalCheckY(player);
        if (Mathf.Abs(hit.point.y - feetY) > Mathf.Max(_cfg.VerticalAbove.Value, _cfg.VerticalBelow.Value) + 0.5f)
            return false;
        return true;
    }

    private void QueueHost(Component host, float delay)
    {
        if (host == null)
            return;

        var id = host.GetInstanceID();
        if (_overlays.ContainsKey(id))
        {
            if (_bakeInactiveAtCommit.TryGetValue(id, out var inactiveAtBake) && inactiveAtBake >= 8)
            {
                var n = _rebakeCounts.TryGetValue(id, out var c) ? c : 0;
                if (n < 3)
                {
                    _rebakeCounts[id] = n + 1;
                    Plugin.LogInfo($"Lava overlay: rebake '{host.name}' (inactive={inactiveAtBake}, pass={n + 1}).");
                    RemoveOverlay(id);
                }
                else
                {
                    return;
                }
            }
            else
            {
                return;
            }
        }

        for (var i = 0; i < _pending.Count; i++)
        {
            if (_pending[i].Host == host)
                return;
        }

        _pending.Add(new PendingBake
        {
            Host = host,
            RetryAt = Time.unscaledTime + delay,
            Attempts = 0,
        });
        Plugin.LogInfo($"Lava overlay: queued '{host.name}' (runActive={ModState.RunActive}).");
        RunTrace.Detail("QUEUE", $"'{host.name}' runActive={ModState.RunActive}");
    }

    private void RemovePending(Component host)
    {
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            if (_pending[i].Host == host)
                _pending.RemoveAt(i);
        }
    }

    private void FlushPending(bool force)
    {
        if (!ModState.RunActive && !force)
            return;

        var now = Time.unscaledTime;
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            var p = _pending[i];
            if (p.Host == null)
            {
                _pending.RemoveAt(i);
                continue;
            }

            // First force flush may run before RetryAt — still allow immediate first attempt after nest load.
            if (!force && now < p.RetryAt)
                continue;

            var id = p.Host.GetInstanceID();
            if (_overlays.ContainsKey(id))
            {
                _pending.RemoveAt(i);
                continue;
            }

            var status = AttachOverlay(p.Host);
            if (status == OverlayBakeStatus.Built || status == OverlayBakeStatus.Empty ||
                status == OverlayBakeStatus.Skipped)
            {
                _pending.RemoveAt(i);
                continue;
            }

            p.Attempts++;
            if (p.Attempts >= 120)
            {
                Plugin.LogInfo($"Lava overlay: defer '{p.Host.name}' after {p.Attempts} attempts.");
                RunTrace.Event("BAKE", $"defer '{p.Host.name}' after {p.Attempts} attempts");
                _pending.RemoveAt(i);
                continue;
            }

            p.RetryAt = now + (p.Attempts < 20 ? 0.2f : 0.5f);
            _pending[i] = p;
        }
    }

    /// <summary>
    /// Scroll mesh UVs using UV2 as the unscrolling base (Sprites ignore material offset).
    /// </summary>
    private void ApplyUvScroll(Vector2 offset)
    {
        if (_overlays.Count == 0)
            return;

        var seen = new HashSet<int>();
        foreach (var kvp in _overlays)
        {
            if (kvp.Value == null)
                continue;
            var filters = kvp.Value.GetComponentsInChildren<MeshFilter>(true);
            for (var i = 0; i < filters.Length; i++)
            {
                var mesh = filters[i] != null ? filters[i].sharedMesh : null;
                if (mesh == null || !mesh.name.StartsWith("TheFloorIsLava_"))
                    continue;
                if (mesh.name.StartsWith("TheFloorIsLava_Drip"))
                    continue;
                if (!seen.Add(mesh.GetInstanceID()))
                    continue;

                var bas = mesh.uv2;
                if (bas == null || bas.Length == 0)
                    bas = mesh.uv;
                if (bas == null || bas.Length == 0)
                    continue;

                var scrolled = new Vector2[bas.Length];
                for (var u = 0; u < bas.Length; u++)
                    scrolled[u] = bas[u] + offset;
                mesh.uv = scrolled;
            }
        }
    }

    private void EnsureTiling()
    {
        // TextureWorldScale is now meters-per-tile (higher = larger pattern).
        var meters = Mathf.Clamp(_cfg.TextureWorldScale.Value, 16f, 256f);
        LavaTexture.MetersPerTile = meters;
        LavaMaterials.SetTiling(1f); // identity ST; real scale is mesh UV
    }

    private OverlayBakeStatus AttachOverlay(Component host)
    {
        if (host == null)
            return OverlayBakeStatus.Empty;
        var id = host.GetInstanceID();
        if (_overlays.TryGetValue(id, out var existing) && existing != null)
            return OverlayBakeStatus.Skipped;

        EnsureTiling();
        LavaMaterials.InvalidateIfSpriteFallback();
        var mat = LavaMaterials.GetCrust();
        var result = LavaOverlayBuilder.Build(host, _cfg, mat, _excludedColliders);
        if (result.Status == OverlayBakeStatus.Built && result.Root != null)
        {
            _overlays[id] = result.Root;
            _bakeInactiveAtCommit[id] = result.Inactive;
            var minUp = LevelGeom.MinUpDot(Mathf.Max(_cfg.MaxTiltDegrees.Value, 35f));
            CoverageProbe.ProbeLevel(host, result.Root, _cfg, minUp);
        }
        return result.Status;
    }

    private void RemoveOverlay(int id)
    {
        _bakeInactiveAtCommit.Remove(id);
        if (!_overlays.TryGetValue(id, out var root))
            return;
        _overlays.Remove(id);
        if (root == null)
            return;
        root.DisposeMeshes();
        Object.Destroy(root.gameObject);
    }
}
