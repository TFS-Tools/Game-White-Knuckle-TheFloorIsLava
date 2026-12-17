// Automated lava test: synthetic check, then boot a gamemode, visit levels, score and photograph them.
// Writes BepInEx/TheFloorIsLava-autotest-done.txt and quits when done (if AutoTestQuit).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TheFloorIsLava.Lava;

internal sealed class AutoRunner
{
    private readonly Config _cfg;
    private readonly LavaField _lava;
    private float _timer;
    private int _phase; // 0 wait, 1 synthetic, 2 boot, 3 visit, 4 done
    private float _phaseStarted;
    private bool _bootRequested;
    private string _modeName = "";
    private string _synthetic = "synthetic=NOT_RUN";
    private int _visited;
    private float _settleUntil;
    private float _nextActionAt;
    private int _lavaFrames;
    private int _groundFrames;
    private readonly List<string> _notes = new();
    private bool _finished;
    private Vector3 _startPos;
    private int _dmgState;          // 0 not run, 1 on lava, 2 off lava (control), 3 done
    private float _dmgUntil;
    private float _dmgNextSample;
    private float _dmgMaxFill;
    private float _dmgHpStart;
    private float _dmgHpEnd;
    private int _dmgSamples;
    private int _dmgLavaSamples;
    private float _ctrlFillStart;
    private float _ctrlFillMax;
    private int _ctrlLavaSamples;
    private string _damage = "damage=NOT_RUN";

    public AutoRunner(Config cfg, LavaField lava)
    {
        _cfg = cfg;
        _lava = lava;
    }

    /// <summary>True while the test drives the game (lava damage is off then).</summary>
    public bool Active => _cfg.AutoTest.Value && !_finished;

    /// <summary>True while the damage test runs: lava hurts the player then.</summary>
    public bool DamageTesting => Active && (_dmgState == 1 || _dmgState == 2);

    private int LevelsPerMode => Mathf.Clamp(_cfg.AutoTestLevels.Value, 1, 30);

    public void Tick(float dt)
    {
        if (_finished || !_cfg.AutoTest.Value)
            return;

        var step = Time.unscaledDeltaTime;
        if (step < 0.0001f)
            step = Mathf.Max(dt, 1f / 60f);
        _timer += step;

        switch (_phase)
        {
            case 0:
                if (_timer < 12f)
                    return;
                LogGamemodes();
                _phase = 1;
                break;
            case 1:
                _synthetic = RunSynthetic();
                Plugin.LogInfo($"AutoTest: {_synthetic}");
                _phase = 2;
                _phaseStarted = _timer;
                break;
            case 2:
                if (TryBoot())
                {
                    _phase = 3;
                    _phaseStarted = _timer;
                    _settleUntil = _timer + 8f;
                    _nextActionAt = _timer + 8f;
                    var p0 = GameRefs.Player();
                    if (p0 != null)
                        _startPos = p0.transform.position;
                    Plugin.LogInfo($"AutoTest: in run, mode='{_modeName}' scene='{SceneManager.GetActiveScene().name}'");
                }
                else if (_timer - _phaseStarted > 150f)
                {
                    Finish("BOOT_FAILED");
                }
                break;
            case 3:
                TickVisit();
                break;
        }
    }

    private void TickVisit()
    {
        var player = GameRefs.Player();
        if (DamageTesting)
        {
            TickDamage(player);
            return;
        }
        // The test checks lava, not survival: keep the player alive through level hazards.
        if (player != null && !player.GetGodmode())
            player.SetGodMode(true);
        if (player != null && GameRefs.IsGroundedNow(player))
        {
            _groundFrames++;
            if (ModState.OnLavaZone)
                _lavaFrames++;
        }

        if (_timer - _phaseStarted > 100f + LevelsPerMode * 30f)
        {
            Finish("TIMEOUT");
            return;
        }
        if (_timer - _phaseStarted > 12f && (GameRefs.IsOnMainMenu() || player == null))
        {
            Finish("LEFT_RUN");
            return;
        }
        if (_timer < _nextActionAt)
            return;

        // Wait until the queued levels are baked (or 12 s passed).
        if (_lava.PendingCount > 0 && _timer < _settleUntil + 12f)
            return;

        _visited++;
        ScoreCurrentLevel();
        Shoot(player, $"{_visited:00}");
        _notes.Add($"level#{_visited} '{CurrentLevelName()}' skins={_lava.Count} " +
                   $"groundFrames={_groundFrames} onLavaFrames={_lavaFrames}");
        _groundFrames = 0;
        _lavaFrames = 0;

        // After the first level: stand on lava without god mode and watch heat, then HP.
        if (_dmgState == 0 && player != null)
        {
            StartDamage(player);
            if (DamageTesting)
                return;
        }

        if (_visited >= LevelsPerMode)
        {
            Finish("OK");
            return;
        }

        try
        {
            WorldLoader.instance?.TeleportPlayerToNextLevel(Array.Empty<string>());
            Plugin.LogInfo("AutoTest: teleport to next level");
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest teleport: {e.Message}");
        }
        _settleUntil = _timer + 5f;
        _nextActionAt = _timer + 5f;
    }

    // ---- damage test -----------------------------------------------------------------

    private void StartDamage(ENT_Player player)
    {
        _dmgState = 3;
        if (!FindLavaSpot(player.transform.position, out var spot))
        {
            _damage = "damage=NO_SPOT (no lava floor near the player)";
            Plugin.LogInfo($"AutoTest: {_damage}");
            return;
        }
        player.SetGodMode(false);
        player.Teleport(spot + Vector3.up * 0.05f);
        _dmgHpStart = GameRefs.GetPlayerHealth(player);
        _dmgMaxFill = 0f;
        _dmgSamples = 0;
        _dmgLavaSamples = 0;
        _dmgState = 1;
        _dmgUntil = _timer + 24f;
        _dmgNextSample = _timer + 1f;
        Plugin.LogInfo($"AutoTest: damage test on lava at {spot} hp={_dmgHpStart:F2}");
    }

    private void TickDamage(ENT_Player? player)
    {
        if (player == null || GameRefs.IsPlayerDead(player))
        {
            _damage = $"damage=PLAYER_DIED maxHeat={_dmgMaxFill:P0}";
            EndDamage(player);
            return;
        }
        if (_timer < _dmgNextSample)
            return;
        _dmgNextSample = _timer + 1f;
        var fill = ModState.HeatFill;
        var hp = GameRefs.GetPlayerHealth(player);
        Plugin.LogInfo($"AutoTest damage: phase={(_dmgState == 1 ? "lava" : "control")} onLava={ModState.OnLavaZone} " +
                       $"grounded={GameRefs.IsGroundedNow(player)} heat={fill:P0} hp={hp:F2}");
        if (_dmgState == 1)
        {
            _dmgSamples++;
            if (ModState.OnLavaZone)
                _dmgLavaSamples++;
            _dmgMaxFill = Mathf.Max(_dmgMaxFill, fill);
            _dmgHpEnd = hp;
            if (_dmgSamples >= 4 && _dmgLavaSamples == 0)
            {
                _damage = $"damage=NO_CONTACT (spot gave no lava contact, grounded={GameRefs.IsGroundedNow(player)})";
                EndDamage(player);
                return;
            }
            // Stop after the first HP damage: heat full, then health went down.
            var hpHit = _dmgMaxFill >= 0.99f && hp < _dmgHpStart - 0.01f;
            if (hpHit)
                ShootScreen("damage_hud");
            if (hpHit || _timer >= _dmgUntil)
            {
                // Control: back on the lava-free start spot, heat must not rise.
                player.Teleport(_startPos + Vector3.up * 0.05f);
                _ctrlFillStart = fill;
                _ctrlFillMax = 0f;
                _ctrlLavaSamples = 0;
                _dmgState = 2;
                _dmgUntil = _timer + 8f;
            }
            return;
        }

        if (ModState.OnLavaZone)
            _ctrlLavaSamples++;
        _ctrlFillMax = Mathf.Max(_ctrlFillMax, fill);
        if (_timer < _dmgUntil)
            return;
        var heatOk = _dmgMaxFill >= 0.99f;
        var hpOk = _dmgHpEnd < _dmgHpStart - 0.01f;
        var ctrlOk = _ctrlLavaSamples == 0 && _ctrlFillMax <= _ctrlFillStart + 0.01f;
        var pass = heatOk && hpOk && ctrlOk && _dmgLavaSamples >= _dmgSamples - 2;
        _damage = $"damage={(pass ? "PASS" : "FAIL")} onLava={_dmgLavaSamples}/{_dmgSamples} maxHeat={_dmgMaxFill:P0} " +
                  $"hp={_dmgHpStart:F2}->{_dmgHpEnd:F2} control(offLava)={(ctrlOk ? "OK" : "FAIL")} " +
                  $"ctrlOnLava={_ctrlLavaSamples} ctrlHeat={_ctrlFillStart:P0}->{fill:P0}";
        EndDamage(player);
    }

    private void EndDamage(ENT_Player? player)
    {
        _dmgState = 3;
        Plugin.LogInfo($"AutoTest: {_damage}");
        if (player != null)
        {
            player.SetGodMode(true);
            try { player.Heal(100f); }
            catch { /* ignore */ }
        }
        _nextActionAt = _timer + 1f;
    }

    /// <summary>A lava floor spot 3–15 m away with room to stand.</summary>
    private bool FindLavaSpot(Vector3 near, out Vector3 spot)
    {
        var tol = _cfg.ContactTolerance.Value;
        for (var ring = 3f; ring <= 15f; ring += 1.5f)
        {
            for (var k = 0; k < 32; k++)
            {
                var ang = k * 11.25f * Mathf.Deg2Rad;
                var o = near + new Vector3(Mathf.Cos(ang) * ring, 1.5f, Mathf.Sin(ang) * ring);
                if (!Physics.Raycast(o, Vector3.down, out var hit, 3f, ~0, QueryTriggerInteraction.Ignore))
                    continue;
                // About the player's height, with a clear line from the player (same room, no drop).
                if (Mathf.Abs(hit.point.y - near.y) > 1.5f ||
                    Physics.Linecast(near + Vector3.up * 1.4f, hit.point + Vector3.up * 1.4f, ~0, QueryTriggerInteraction.Ignore))
                    continue;
                if (hit.normal.y < 0.9f || !SurfaceFilter.IsSupportCollider(hit.collider))
                    continue;
                if (!LavaPatch.IsLavaAt(hit.point, tol))
                    continue;
                // Out of the lava-free start circle.
                var safe = _cfg.StartSafeRadius.Value + 1.5f;
                if ((hit.point - _startPos).sqrMagnitude < safe * safe)
                    continue;
                // Room for the player's body.
                if (Physics.CheckCapsule(hit.point + Vector3.up * 0.5f, hit.point + Vector3.up * 1.7f, 0.35f, ~0,
                        QueryTriggerInteraction.Ignore))
                    continue;
                // Lava all around, so a small slide does not leave it.
                var all = true;
                for (var q = 0; q < 4 && all; q++)
                {
                    var d = Quaternion.Euler(0f, q * 90f, 0f) * Vector3.forward * 0.6f;
                    all = LavaPatch.IsLavaAt(hit.point + d, tol);
                }
                if (!all)
                    continue;
                spot = hit.point;
                return true;
            }
        }
        spot = default;
        return false;
    }

    private void ShootScreen(string tag)
    {
        if (!_cfg.AutoTestScreenshots.Value)
            return;
        try
        {
            var dir = Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-shots");
            Directory.CreateDirectory(dir);
            var safeMode = string.Concat((_modeName ?? "mode").Select(c => char.IsLetterOrDigit(c) ? c : '_'));
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"{safeMode}_{tag}.png"));
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest screen: {e.Message}");
        }
    }

    private void ScoreCurrentLevel()
    {
        try
        {
            var level = WorldLoader.instance?.GetCurrentLevel()?.GetLevel();
            if (level == null || level.safeArea)
                return;
            var minUp = Mathf.Cos(Mathf.Clamp(_cfg.MaxTiltDegrees.Value, 5f, 75f) * Mathf.Deg2Rad);
            CoverageProbe.ProbeLevel(level, level.GetParentRoot(), minUp, _cfg.ContactTolerance.Value);
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest score: {e.Message}");
        }
    }

    private static string CurrentLevelName()
    {
        try { return WorldLoader.instance?.GetCurrentLevel()?.GetLevel()?.name ?? "?"; }
        catch { return "?"; }
    }

    // ---- synthetic check -------------------------------------------------------------

    /// <summary>Builds floors, a beam, a ramp and walls from primitives; checks lava lands on the right ones.</summary>
    private string RunSynthetic()
    {
        var field = new LavaField(_cfg);
        var root = new GameObject("TFIL_AutoTest_Synthetic");
        root.transform.position = new Vector3(5000f, 0f, 5000f);
        try
        {
            var floors = new List<Transform>
            {
                Box(root, "Floor", new Vector3(0, 0, 0), new Vector3(6f, 0.4f, 4f), Quaternion.identity),
                Box(root, "Beam", new Vector3(0, 3f, 8f), new Vector3(8f, 0.3f, 0.3f), Quaternion.identity),
                Box(root, "Ramp", new Vector3(10f, 1f, 0), new Vector3(4f, 0.3f, 4f), Quaternion.Euler(20f, 0f, 0f)),
                Box(root, "Rotated", new Vector3(-10f, 0, 0), new Vector3(3f, 0.3f, 3f), Quaternion.Euler(0f, 37f, 180f)),
            };
            var walls = new List<Transform>
            {
                Box(root, "Wall", new Vector3(20f, 5f, 0), new Vector3(8f, 10f, 0.4f), Quaternion.identity),
                Box(root, "Steep", new Vector3(26f, 3f, 0), new Vector3(4f, 0.3f, 4f), Quaternion.Euler(60f, 0f, 0f)),
            };
            Physics.SyncTransforms();
            field.BakeSceneRoot(root);
            field.FlushAll(10f);

            var ok = 0;
            foreach (var f in floors)
            {
                if (LavaPatch.IsLavaAt(TopCenter(f), 0.1f))
                    ok++;
                else
                    Plugin.LogInfo($"AutoTest synthetic: no lava on '{f.name}'");
            }
            var leak = 0;
            foreach (var w in walls)
            {
                if (LavaPatch.IsLavaAt(w.position, 0.3f) || LavaPatch.IsLavaAt(TopCenter(w) - Vector3.up * 0.5f, 0.3f))
                {
                    leak++;
                    Plugin.LogInfo($"AutoTest synthetic: lava leaked onto '{w.name}'");
                }
            }
            var pass = ok == floors.Count && leak == 0;
            return $"synthetic={(pass ? "PASS" : "FAIL")} floors={ok}/{floors.Count} wallLeak={leak} skins={field.Count}";
        }
        catch (Exception e)
        {
            return $"synthetic=FAIL {e.GetType().Name}: {e.Message}";
        }
        finally
        {
            field.Clear();
            UnityEngine.Object.Destroy(root);
        }
    }

    private static Transform Box(GameObject root, string name, Vector3 pos, Vector3 size, Quaternion rot)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(root.transform, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = rot;
        go.transform.localScale = size;
        return go.transform;
    }

    /// <summary>Center of the face that points most upward.</summary>
    private static Vector3 TopCenter(Transform t)
    {
        var up = t.up;
        var half = t.lossyScale.y * 0.5f;
        if (up.y < 0f)
            up = -up;
        return t.position + up * half;
    }

    // ---- boot ------------------------------------------------------------------------

    private static void LogGamemodes()
    {
        try
        {
            var names = Resources.FindObjectsOfTypeAll<M_Gamemode>()
                .Where(m => m != null)
                .Select(m => $"'{m.gamemodeName}'/{m.name} scene={m.gamemodeScene} dev={m.devOnly}")
                .Distinct()
                .OrderBy(s => s);
            Plugin.LogInfo("AutoTest gamemodes: " + string.Join(" | ", names));
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest gamemodes: {e.Message}");
        }
    }

    private bool TryBoot()
    {
        try
        {
            if (GameRefs.IsInGame() && !GameRefs.IsOnMainMenu() && GameRefs.Player() != null && !GameRefs.IsLoading())
            {
                var mode = CL_GameManager.GetCurrentGamemode();
                if (mode != null)
                    _modeName = mode.gamemodeName ?? mode.name;
                return true;
            }
            if (_bootRequested)
                return false;

            var pick = PickGamemode(_cfg.AutoTestModes.Value);
            if (pick == null)
                return false;
            _modeName = pick.gamemodeName ?? pick.name;

            var screen = UI_GamemodeScreen.instance ?? FindIncludingInactive<UI_GamemodeScreen>();
            if (screen != null)
            {
                screen.Initialize(pick);
                try { screen.DeleteGamemodeSave(); }
                catch (Exception e) { Plugin.LogInfo($"AutoTest DeleteGamemodeSave: {e.Message}"); }
                // StartNewGame may open a settings window; load the scene directly instead.
                screen.LoadGamemode();
            }
            else if (!string.IsNullOrEmpty(pick.gamemodeScene))
            {
                CL_GameManager.gamemode = pick;
                var gman = CL_GameManager.gMan;
                if (gman != null)
                {
                    gman.SetGamemode(pick);
                    gman.LoadScene(pick.gamemodeScene, false);
                }
                else
                {
                    SceneManager.LoadScene(pick.gamemodeScene);
                }
            }
            else
            {
                return false;
            }
            _bootRequested = true;
            Plugin.LogInfo($"AutoTest: loading mode '{_modeName}' scene='{pick.gamemodeScene}'");
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest boot: {e.GetType().Name}: {e.Message}");
        }
        return false;
    }

    private static M_Gamemode? PickGamemode(string wanted)
    {
        var all = Resources.FindObjectsOfTypeAll<M_Gamemode>().Where(m => m != null).ToList();
        foreach (var b in UnityEngine.Object.FindObjectsByType<UI_Gamemode_Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var m = b != null ? (b.GetGamemode() ?? b.gamemode) : null;
            if (m != null && !all.Contains(m))
                all.Add(m);
        }
        wanted = (wanted ?? "").Split(',')[0].Trim();
        if (wanted.Length > 0)
        {
            var w = wanted.ToLowerInvariant();
            var hit = all.FirstOrDefault(m => !string.IsNullOrEmpty(m.gamemodeScene) &&
                                              ((m.gamemodeName ?? "").ToLowerInvariant() == w ||
                                               (m.name ?? "").ToLowerInvariant() == w))
                      ?? all.FirstOrDefault(m => !string.IsNullOrEmpty(m.gamemodeScene) &&
                                                 ((m.gamemodeName ?? "").ToLowerInvariant().Contains(w) ||
                                                  (m.name ?? "").ToLowerInvariant().Contains(w)));
            if (hit != null)
                return hit;
            // Menu assets load late; keep waiting before falling back.
            if (Time.realtimeSinceStartup < 45f)
                return null;
            Plugin.LogInfo($"AutoTest: no gamemode matches '{wanted}', using the default. Known: " +
                           string.Join(", ", all.Select(m => m.name)));
        }
        var gman = CL_GameManager.gMan;
        if (gman?.defaultGamemode != null && !string.IsNullOrEmpty(gman.defaultGamemode.gamemodeScene))
            return gman.defaultGamemode;
        return all.FirstOrDefault(m => !m.devOnly && m.baseGamemode && !string.IsNullOrEmpty(m.gamemodeScene));
    }

    private static T? FindIncludingInactive<T>() where T : UnityEngine.Object
    {
        var all = UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        return all.Length > 0 ? all[0] : null;
    }

    // ---- screenshots -----------------------------------------------------------------

    /// <summary>Two views per level from a helper camera above the player: ahead-down and behind-down.</summary>
    private void Shoot(ENT_Player? player, string tag)
    {
        if (!_cfg.AutoTestScreenshots.Value || player == null)
            return;
        var main = Camera.main;
        if (main == null)
            return;
        var dir = Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-shots");
        Directory.CreateDirectory(dir);
        var safeMode = string.Concat((_modeName ?? "mode").Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        var level = string.Concat(CurrentLevelName().Select(c => char.IsLetterOrDigit(c) ? c : '_'));

        var go = new GameObject("TFIL_ShotCam");
        var cam = go.AddComponent<Camera>();
        var rt = new RenderTexture(1280, 720, 24);
        try
        {
            cam.CopyFrom(main);
            cam.fieldOfView = 80f;
            cam.targetTexture = rt;
            var yaw = main.transform.eulerAngles.y;
            var eye = player.transform.position + Vector3.up * 1.6f;
            for (var v = 0; v < 2; v++)
            {
                var rot = Quaternion.Euler(30f, yaw + v * 180f, 0f);
                go.transform.SetPositionAndRotation(eye - rot * Vector3.forward * 2.5f, rot);
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(dir, $"{safeMode}_{tag}_{level}_{v}.png"), tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex);
            }
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest shot: {e.GetType().Name}: {e.Message}");
        }
        finally
        {
            RenderTexture.active = null;
            cam.targetTexture = null;
            UnityEngine.Object.Destroy(go);
            rt.Release();
            UnityEngine.Object.Destroy(rt);
        }
    }

    // ---- finish ----------------------------------------------------------------------

    private void Finish(string reason)
    {
        if (_finished)
            return;
        _finished = true;
        try
        {
            var summaryPath = Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-autoscore-summary.txt");
            var summary = File.Exists(summaryPath) ? File.ReadAllText(summaryPath) : "";
            var sb = new StringBuilder();
            sb.AppendLine($"autotest=DONE reason={reason} ver={Plugin.Version} mode='{_modeName}' levelsVisited={_visited}");
            sb.AppendLine(_synthetic);
            sb.AppendLine(_damage);
            foreach (var n in _notes)
                sb.AppendLine(n);
            sb.AppendLine("--- coverage ---");
            sb.AppendLine(summary);
            File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-autotest-done.txt"), sb.ToString(),
                Encoding.UTF8);
            Plugin.LogInfo($"AutoTest finished ({reason}).");
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest finish: {e.Message}");
        }

        if (_cfg.AutoTestQuit.Value)
            Application.Quit();
    }
}
