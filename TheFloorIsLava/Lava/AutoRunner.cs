// Fully automated coverage lab: synthetic fixtures + real gamemode boot into a run.
// Writes BepInEx/TheFloorIsLava-autoscore* and quits when done — no manual play.

using System;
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
    private int _phase; // 0 wait, 1 synthetic, 2 boot, 3 climb-probe, 4 done
    private int _bootAttempts;
    private int _teleports;
    private float _nextTeleportAt;
    private float _phaseStarted;
    private float _nextBakeAt;
    private bool _syntheticDone;
    private bool _finished;
    private bool _bootSceneRequested;
    private string _bootModeName = "";
    private string _bootSceneName = "";

    private float _deadSince = -1f;
    private int _reboots;

    public AutoRunner(Config cfg, LavaField lava)
    {
        _cfg = cfg;
        _lava = lava;
    }

    public void Tick(float dt)
    {
        if (_finished || !_cfg.AutoTest.Value)
            return;

        // Death screens / pause often zero scaled deltaTime — keep the lab moving.
        var step = Time.unscaledDeltaTime;
        if (step < 0.0001f)
            step = Mathf.Max(dt, 1f / 60f);
        _timer += step;

        switch (_phase)
        {
            case 0:
                if (_timer < 4f)
                    return;
                _phase = 1;
                _phaseStarted = _timer;
                Plugin.LogInfo("AutoTest: starting synthetic fixture lab…");
                break;
            case 1:
                if (!_syntheticDone)
                {
                    RunSyntheticLab();
                    _syntheticDone = true;
                    _phase = 2;
                    _phaseStarted = _timer;
                    Plugin.LogInfo("AutoTest: booting a real gamemode into a run…");
                }
                break;
            case 2:
                if (TryBootGamemode())
                {
                    _phase = 3;
                    _phaseStarted = _timer;
                    _nextTeleportAt = _timer + 10f;
                    _nextBakeAt = _timer + 4f;
                    Plugin.LogInfo(
                        $"AutoTest: IN RUN — mode='{_bootModeName}' scene='{_bootSceneName}' " +
                        $"active='{SceneManager.GetActiveScene().name}'");
                }
                else if (_timer - _phaseStarted > 60f)
                {
                    Plugin.LogInfo(
                        $"AutoTest: could not enter a run (still menu={GameRefs.IsOnMainMenu()} " +
                        $"inGame={GameRefs.IsInGame()} requested={_bootSceneRequested} mode='{_bootModeName}'). " +
                        "Finishing with synthetic-only results.");
                    Finish("BOOT_FAILED");
                }
                break;
            case 3:
            {
                var levels = CountScoredCampaignLevels();
                var player = GameRefs.Player();
                var dead = player != null && GameRefs.IsPlayerDead(player);
                if (dead)
                {
                    if (_deadSince < 0f)
                        _deadSince = _timer;
                    // Keep trying to advance while dead — don't stall the lab.
                    if (_timer >= _nextTeleportAt && _teleports < 14)
                    {
                        TryAdvanceLevel();
                        _teleports++;
                        _nextTeleportAt = _timer + 4f;
                    }
                }
                else
                {
                    _deadSince = -1f;
                }

                // True session end / menu: reboot once if we barely scored, else finish.
                if (_timer - _phaseStarted >= 12f &&
                    (GameRefs.RunEndedCheck() || GameRefs.IsOnMainMenu()))
                {
                    if (levels < 4 && _reboots < 1)
                    {
                        _reboots++;
                        _bootSceneRequested = false;
                        _bootAttempts = 0;
                        _phase = 2;
                        _phaseStarted = _timer;
                        Plugin.LogInfo($"AutoTest: run ended early (levels={levels}) — rebooting once…");
                        break;
                    }

                    Finish(GameRefs.IsOnMainMenu() ? "BACK_TO_MENU" : "RUN_ENDED");
                    break;
                }

                // Dead too long with no progress — wrap up.
                if (_deadSince >= 0f && _timer - _deadSince > 28f)
                {
                    Finish("PLAYER_DEAD");
                    break;
                }

                if (_timer >= _nextBakeAt)
                {
                    _nextBakeAt = _timer + 5f;
                    try { _lava.BakeLoadedLevels(); }
                    catch (Exception e) { Plugin.LogInfo($"AutoTest bake: {e.Message}"); }
                }

                if (!dead && _timer >= _nextTeleportAt && _teleports < 12)
                {
                    TryAdvanceLevel();
                    _teleports++;
                    _nextTeleportAt = _timer + 6f;
                }

                levels = CountScoredCampaignLevels();
                if (levels >= 6 || _timer - _phaseStarted > 95f)
                    Finish(levels >= 3 ? "OK" : "SPARSE");
                break;
            }
        }
    }

    private void RunSyntheticLab()
    {
        CoverageProbe.EnsureOpen();
        var root = new GameObject("TFIL_AutoTest_Synthetic");
        root.transform.position = new Vector3(5000f, 0f, 5000f);

        // Floors / platforms that MUST be covered.
        AddBox(root.transform, "L_Platform_Test", new Vector3(0, 0, 0), new Vector3(6f, 0.4f, 4f));
        AddBox(root.transform, "L_Floor_Deck", new Vector3(8f, 0, 0), new Vector3(5f, 0.3f, 5f));
        AddBox(root.transform, "L_Catwalk_Test", new Vector3(0, 2f, 8f), new Vector3(8f, 0.25f, 1.2f));
        AddBox(root.transform, "L_Pipe_Opening_Test", new Vector3(-6f, 0, 0), new Vector3(2.2f, 0.5f, 2.2f));
        AddBox(root.transform, "L_Bridge_Test", new Vector3(0, 4f, -6f), new Vector3(10f, 0.35f, 2.5f));
        AddBox(root.transform, "L_Section_Landing", new Vector3(12f, 1f, 4f), new Vector3(4f, 0.4f, 4f));

        // Walls that MUST NOT be covered.
        AddBox(root.transform, "L_BigPanelSegments_Test", new Vector3(20f, 5f, 0), new Vector3(8f, 12f, 0.4f));
        AddBox(root.transform, "L_Wall_Test", new Vector3(24f, 4f, 4f), new Vector3(0.35f, 10f, 6f));
        AddBox(root.transform, "Level_Hull_Test", new Vector3(30f, 10f, 0), new Vector3(20f, 25f, 1.2f));
        AddBox(root.transform, "Silo.Test", new Vector3(40f, 10f, 0), new Vector3(18f, 40f, 1.5f));

        // Tall skinny pipe riser — skip.
        AddBox(root.transform, "L_Pipe_01_Riser", new Vector3(-10f, 20f, 0), new Vector3(2.5f, 50f, 2.5f));

        Physics.SyncTransforms();
        var marker = root.AddComponent<SyntheticHostMarker>();
        try
        {
            var field = _lava;
            var bake = typeof(LavaField).GetMethod("BakeSceneRoot",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            bake?.Invoke(field, new object[] { root });

            var mat = LavaMaterials.Get();
            var result = LavaOverlayBuilder.Build(marker, _cfg, mat, null);
            if (result.Status == OverlayBakeStatus.Built && result.Root != null)
            {
                var minUp = LevelGeom.MinUpDot(35f);
                CoverageProbe.ProbeLevel(marker, result.Root, _cfg, minUp);
                ScoreSyntheticExpectations(root, result.Root);
            }
            else
            {
                Plugin.LogInfo($"AutoTest synthetic bake status={result.Status} built={result.Built}");
                WriteSyntheticVerdict(false, $"bake={result.Status}");
            }
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest synthetic: {e.GetType().Name}: {e.Message}");
            WriteSyntheticVerdict(false, e.Message);
        }
        finally
        {
            UnityEngine.Object.Destroy(root);
        }
    }

    private static void AddBox(Transform parent, string name, Vector3 localPos, Vector3 size)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = size;
    }

    private void ScoreSyntheticExpectations(GameObject root, LavaOverlayRoot overlay)
    {
        var floors = new[]
        {
            "L_Platform_Test", "L_Floor_Deck", "L_Catwalk_Test", "L_Pipe_Opening_Test",
            "L_Bridge_Test", "L_Section_Landing",
        };
        var walls = new[]
        {
            "L_BigPanelSegments_Test", "L_Wall_Test", "Level_Hull_Test", "Silo.Test", "L_Pipe_01_Riser",
        };

        var floorOk = 0;
        var wallLeak = 0;
        foreach (var n in floors)
        {
            var t = root.transform.Find(n);
            if (t == null)
                continue;
            var p = t.position + Vector3.up * (t.localScale.y * 0.5f + 0.05f);
            if (overlay.NearLava(p, 0.8f, 0.8f))
                floorOk++;
        }

        foreach (var n in walls)
        {
            var t = root.transform.Find(n);
            if (t == null)
                continue;
            var p = t.position;
            if (overlay.NearLava(p, 0.6f, 0.6f))
                wallLeak++;
        }

        var pass = floorOk >= 4 && wallLeak == 0;
        WriteSyntheticVerdict(pass, $"floors={floorOk}/{floors.Length} wallLeak={wallLeak}");
        Plugin.LogInfo($"AutoTest synthetic: floors={floorOk}/{floors.Length} wallLeak={wallLeak} → {(pass ? "PASS" : "FAIL")}");
    }

    private static void WriteSyntheticVerdict(bool pass, string detail)
    {
        try
        {
            var path = System.IO.Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-synthetic.txt");
            System.IO.File.WriteAllText(path,
                $"synthetic={(pass ? "PASS" : "FAIL")} detail={detail} ver={Plugin.Version}\n",
                Encoding.UTF8);
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>
    /// True only when a real run has started (player present). Scene load is requested
    /// via UI_GamemodeScreen.LoadGamemode — StartFreshGamemode alone does NOT leave the menu.
    /// </summary>
    private bool TryBootGamemode()
    {
        _bootAttempts++;
        try
        {
            if (GameRefs.IsInGame())
            {
                var mode = CL_GameManager.GetCurrentGamemode() ?? CL_GameManager.GetBaseGamemode();
                if (mode != null)
                {
                    _bootModeName = mode.gamemodeName ?? mode.name;
                    _bootSceneName = mode.gamemodeScene ?? SceneManager.GetActiveScene().name;
                }
                return true;
            }

            if (_bootSceneRequested)
            {
                if (_bootAttempts % 10 == 0)
                {
                    Plugin.LogInfo(
                        $"AutoTest: waiting for run… loading={GameRefs.IsLoading()} " +
                        $"menu={GameRefs.IsOnMainMenu()} scene='{SceneManager.GetActiveScene().name}'");
                }
                return false;
            }

            // Prefer menu buttons (they point at real selectable campaign modes).
            var pick = PickCampaignGamemode();
            if (pick == null)
            {
                if (_bootAttempts % 15 == 0)
                    Plugin.LogInfo("AutoTest: no suitable M_Gamemode found yet…");
                return false;
            }

            _bootModeName = pick.gamemodeName ?? pick.name;
            _bootSceneName = pick.gamemodeScene ?? "";

            var screen = UI_GamemodeScreen.instance;
            if (screen == null)
                screen = FindIncludingInactive<UI_GamemodeScreen>();

            if (screen != null)
            {
                // Initialize wires baseGamemode + currentPanel, then OpenWindow.
                screen.Initialize(pick);
                try { screen.DeleteGamemodeSave(); }
                catch (Exception e) { Plugin.LogInfo($"AutoTest DeleteGamemodeSave: {e.Message}"); }

                // IMPORTANT: Panel.StartNewGame() opens the settings UI when
                // useGamemodeSettings is true and NEVER loads the scene. Always load directly.
                screen.LoadGamemode();
                _bootSceneRequested = true;
                Plugin.LogInfo(
                    $"AutoTest: LoadGamemode — mode='{_bootModeName}' scene='{_bootSceneName}' " +
                    $"(skipped StartNewGame settings gate)");
                return false;
            }

            // No UI — load the gamemode scene directly.
            if (!string.IsNullOrEmpty(pick.gamemodeScene))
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

                _bootSceneRequested = true;
                Plugin.LogInfo($"AutoTest: direct LoadScene '{_bootSceneName}' mode='{_bootModeName}'");
                return false;
            }

            if (_bootAttempts % 15 == 0)
                Plugin.LogInfo($"AutoTest: gamemode '{_bootModeName}' has empty gamemodeScene — cannot leave menu.");
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest boot: {e.GetType().Name}: {e.Message}");
        }

        return false;
    }

    private static M_Gamemode? PickCampaignGamemode()
    {
        var gman = CL_GameManager.gMan;
        if (gman?.defaultGamemode != null && ScoreGamemode(gman.defaultGamemode) > 0)
            return gman.defaultGamemode;

        // Buttons on the main menu list the real campaign choices.
        var buttons = FindAllIncludingInactive<UI_Gamemode_Button>();
        M_Gamemode? bestBtn = null;
        var bestBtnScore = int.MinValue;
        if (buttons != null)
        {
            foreach (var b in buttons)
            {
                if (b == null)
                    continue;
                var m = b.GetGamemode() ?? b.gamemode;
                var s = ScoreGamemode(m);
                if (s > bestBtnScore)
                {
                    bestBtnScore = s;
                    bestBtn = m;
                }
            }
        }
        if (bestBtn != null && bestBtnScore > 0)
            return bestBtn;

        var modes = Resources.FindObjectsOfTypeAll<M_Gamemode>();
        M_Gamemode? best = null;
        var bestScore = int.MinValue;
        foreach (var m in modes)
        {
            var s = ScoreGamemode(m);
            if (s > bestScore)
            {
                bestScore = s;
                best = m;
            }
        }

        return bestScore > 0 ? best : null;
    }

    private static int ScoreGamemode(M_Gamemode? m)
    {
        if (m == null)
            return -1000;
        if (m.devOnly)
            return -1000;

        var n = ((m.gamemodeName ?? "") + " " + (m.name ?? "")).ToLowerInvariant();
        if (n.Contains("test") || n.Contains("hot zone") || n.Contains("debug") || n.Contains("sandbox"))
            return -500;
        if (string.IsNullOrEmpty(m.gamemodeScene))
            return -200;

        var s = 10;
        if (m.baseGamemode)
            s += 40;
        if (n.Contains("campaign") || n.Contains("standard") || n.Contains("normal") ||
            n.Contains("ascent") || n.Contains("climb") || n.Contains("white knuckle") ||
            n.Contains("perimeter") || n.Contains("classic"))
            s += 100;
        if (m.regions != null && m.regions.Count > 0)
            s += 50;
        if (m.playlistLevels != null && m.playlistLevels.Count > 0)
            s += 20;
        if (m.playlistLevelAssets != null && m.playlistLevelAssets.Count > 0)
            s += 20;
        if (m.isEndless)
            s += 5;
        if (m.hiddenUntilUnlocked)
            s -= 15;
        return s;
    }

    private static T? FindIncludingInactive<T>() where T : UnityEngine.Object
    {
        var all = FindAllIncludingInactive<T>();
        return all != null && all.Length > 0 ? all[0] : null;
    }

    private static T[] FindAllIncludingInactive<T>() where T : UnityEngine.Object
    {
        try
        {
            // Unity 2020+: includeInactive overload.
            return UnityEngine.Object.FindObjectsOfType<T>(true);
        }
        catch
        {
            return UnityEngine.Object.FindObjectsOfType<T>();
        }
    }

    private void TryAdvanceLevel()
    {
        try
        {
            var wl = WorldLoader.instance;
            if (wl == null)
                return;
            wl.TeleportPlayerToNextLevel(Array.Empty<string>());
            Plugin.LogInfo("AutoTest: TeleportPlayerToNextLevel");
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest teleport: {e.Message}");
        }
    }

    private static int CountScoredCampaignLevels()
    {
        try
        {
            var path = System.IO.Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-autoscore.jsonl");
            if (!System.IO.File.Exists(path))
                return 0;
            var seen = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var line in System.IO.File.ReadAllLines(path))
            {
                if (line.Contains("MainMenu", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (line.Contains("Synthetic", StringComparison.OrdinalIgnoreCase))
                    continue;
                // "level":"M1_Intro_01(Clone)"
                var key = "\"level\":\"";
                var i = line.IndexOf(key, StringComparison.Ordinal);
                if (i < 0)
                    continue;
                var start = i + key.Length;
                var end = line.IndexOf('"', start);
                if (end <= start)
                    continue;
                seen.Add(line.Substring(start, end - start));
            }
            return seen.Count;
        }
        catch
        {
            return 0;
        }
    }

    private void Finish(string reason)
    {
        if (_finished)
            return;
        _finished = true;
        try
        {
            var summary = System.IO.Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-autoscore-summary.txt");
            var syn = System.IO.Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-synthetic.txt");
            var synText = System.IO.File.Exists(syn) ? System.IO.File.ReadAllText(syn).Trim() : "synthetic=MISSING";
            var sumText = System.IO.File.Exists(summary) ? System.IO.File.ReadAllText(summary) : "";
            var passSyn = synText.Contains("PASS");
            var passReal = sumText.Contains("VERDICT: PASS");
            var levels = CountScoredCampaignLevels();
            var inRun = reason != "BOOT_FAILED";
            var done = System.IO.Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-autotest-done.txt");
            var sb = new StringBuilder();
            sb.AppendLine($"autotest=DONE reason={reason} ver={Plugin.Version} inRun={inRun} mode={_bootModeName}");
            sb.AppendLine(synText);
            sb.AppendLine($"campaignLevelsScored={levels}");
            sb.AppendLine(passSyn && inRun && (passReal || levels >= 3)
                ? "VERDICT: PASS"
                : "VERDICT: NEEDS_WORK");
            sb.AppendLine("--- summary ---");
            sb.AppendLine(sumText);
            System.IO.File.WriteAllText(done, sb.ToString(), Encoding.UTF8);
            Plugin.LogInfo($"AutoTest finished ({reason}). See TheFloorIsLava-autotest-done.txt");
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"AutoTest finish write: {e.Message}");
        }

        if (_cfg.AutoTestQuit.Value)
        {
            Plugin.LogInfo("AutoTest: quitting game…");
            Application.Quit();
        }
    }
}

/// <summary>Marker so synthetic host participates in bake like an M_Level root.</summary>
internal sealed class SyntheticHostMarker : MonoBehaviour
{
}
