// Harmony patches for run lifecycle, room loads, and grip isolation on lava.

using System;
using HarmonyLib;
using UnityEngine;

namespace TheFloorIsLava;

[HarmonyPatch(typeof(ENT_Player), "Start")]
internal static class PlayerStartPatch
{
    static void Postfix(ENT_Player __instance)
    {
        try
        {
            var plugin = Plugin.Instance;
            if (plugin == null)
                return;

            // Never touch run state while the game is still loading — exceptions /
            // heavy work here leave the loading screen stuck forever.
            if (GameRefs.IsLoading())
            {
                Plugin.LogInfo("PlayerStart: still loading — deferring mod run start.");
                return;
            }

            if (GameRefs.IsOnMainMenu())
                return;

            if (ModState.RunActive)
            {
                Plugin.LogInfo("New player spawned while old run was still active — force-stopping previous run.");
                plugin.StopRun();
            }

            plugin.TryStartRun(__instance);
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"PlayerStartPatch error: {e.GetType().Name}: {e.Message}");
        }
    }
}

[HarmonyPatch(typeof(M_Gamemode), nameof(M_Gamemode.Initialize))]
internal static class GamemodeInitPatch
{
    static void Postfix()
    {
        try { ModdedRunGuard.DisableOfficialScoring(); }
        catch (Exception e) { Plugin.LogInfo($"GamemodeInitPatch: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(CL_GameManager), nameof(CL_GameManager.SetGamemode))]
internal static class GamemodeSetPatch
{
    static void Postfix()
    {
        try { ModdedRunGuard.DisableOfficialScoring(); }
        catch (Exception e) { Plugin.LogInfo($"GamemodeSetPatch: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(CL_GameManager), nameof(CL_GameManager.RestartScene))]
internal static class GamemodeRestartPatch
{
    static void Postfix()
    {
        try { ModdedRunGuard.DisableOfficialScoring(); }
        catch (Exception e) { Plugin.LogInfo($"GamemodeRestartPatch: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(CL_GameManager), nameof(CL_GameManager.ChangeState))]
internal static class GameStateChangePatch
{
    static void Postfix(string s)
    {
        try
        {
            if (s == "die" || s == "win")
                Plugin.Instance?.StopRun();
        }
        catch (Exception e) { Plugin.LogInfo($"GameStateChangePatch: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(M_Level), nameof(M_Level.OnLevelActivate))]
internal static class LevelActivatePatch
{
    static void Postfix(M_Level __instance)
    {
        try
        {
            var parent = __instance != null ? __instance.GetParentRoot() : null;
            RunTrace.Event("HOOK",
                $"M_Level.OnLevelActivate '{__instance?.name}' runActive={ModState.RunActive} " +
                $"parentRoot='{parent?.name}' parentPos={Fmt(parent)}");
            Plugin.Instance?.OnLevelActivated(__instance!);
        }
        catch (Exception e) { Plugin.LogInfo($"LevelActivatePatch: {e.Message}"); }
    }

    static string Fmt(Transform? t) =>
        t == null ? "null" : $"({t.position.x:F1},{t.position.y:F1},{t.position.z:F1})";
}

[HarmonyPatch(typeof(WorldLoader.LevelInfo), nameof(WorldLoader.LevelInfo.DestroyLevelObject))]
internal static class LevelDestroyPatch
{
    static void Prefix(WorldLoader.LevelInfo __instance)
    {
        try
        {
            var level = __instance?.GetLevel();
            RunTrace.Event("HOOK", $"LevelInfo.DestroyLevelObject level='{level?.name}' loaded={__instance?.loaded}");
            if (level != null)
                Plugin.Instance?.OnLevelRemoved(level);
        }
        catch (Exception e) { Plugin.LogInfo($"LevelDestroyPatch: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(WorldLoader), "SetCurrentLevel")]
internal static class WorldSetCurrentLevelPatch
{
    static void Postfix(M_Level level)
    {
        try
        {
            RunTrace.Event("HOOK", $"WorldLoader.SetCurrentLevel '{level?.name}'");
        }
        catch (Exception e) { Plugin.LogInfo($"WorldSetCurrentLevelPatch: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(WorldLoader), "LoadUnload")]
internal static class WorldLoadUnloadPatch
{
    static void Postfix(float playerHeight, bool force)
    {
        try
        {
            if (!ModState.RunActive)
                return;
            var wl = WorldLoader.instance;
            var cur = wl != null ? wl.GetCurrentLevel() : null;
            var level = cur?.GetLevel();
            RunTrace.Detail("HOOK",
                $"WorldLoader.LoadUnload h={playerHeight:F1} force={force} current='{level?.name}'");
        }
        catch (Exception e) { Plugin.LogInfo($"WorldLoadUnloadPatch: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(M_Level), nameof(M_Level.CycleColliders))]
internal static class LevelCycleCollidersPatch
{
    static void Postfix(M_Level __instance)
    {
        try
        {
            if (!ModState.RunActive)
                return;
            RunTrace.Detail("HOOK", $"M_Level.CycleColliders '{__instance?.name}'");
            // Colliders may have just been enabled — re-queue bake.
            if (__instance != null)
                Plugin.Instance?.OnLevelActivated(__instance);
        }
        catch (Exception e) { Plugin.LogInfo($"LevelCycleCollidersPatch: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(WorldLoader), nameof(WorldLoader.UnloadPreviousLevels))]
internal static class WorldUnloadPreviousPatch
{
    static void Prefix(int offset)
    {
        try { RunTrace.Event("HOOK", $"WorldLoader.UnloadPreviousLevels offset={offset}"); }
        catch (Exception e) { Plugin.LogInfo($"WorldUnloadPreviousPatch: {e.Message}"); }
    }
}

/// <summary>Backup hook: queue M_Level when handholds stamp a spawned tile; also kick run start.</summary>
[HarmonyPatch(typeof(HandholdManager), nameof(HandholdManager.LoadHandholds))]
internal static class RoomLoadedPatch
{
    static void Postfix(GameObject __0)
    {
        try
        {
            Plugin.Instance?.OnRoomGeometryLoaded(__0);

            if (__0 != null)
            {
                var level = __0.GetComponent<M_Level>() ?? __0.GetComponentInParent<M_Level>();
                if (level != null)
                {
                    RunTrace.Detail("HOOK", $"LoadHandholds root='{__0.name}' → M_Level '{level.name}'");
                    Plugin.Instance?.OnLevelActivated(level);
                }
                else
                {
                    RunTrace.Detail("HOOK", $"LoadHandholds root='{__0.name}' (no M_Level on root/parent)");
                }
            }

            if (ModState.RunActive)
            {
                Plugin.Instance?.NotifyRoomLoaded();
                return;
            }

            if (GameRefs.IsLoading())
                return;

            if (!GameRefs.IsOnMainMenu())
                Plugin.Instance?.TryStartRun();
        }
        catch (Exception e) { Plugin.LogInfo($"RoomLoadedPatch: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(MenuManager), nameof(MenuManager.LoadBackgroundPrefab))]
internal static class MenuBackgroundLoadedPatch
{
    static void Postfix(MenuManager __instance)
    {
        try
        {
            if (GameRefs.IsLoading())
                return;

            var t = __instance.transform;
            if (t.childCount == 0)
                return;

            var background = t.GetChild(t.childCount - 1).gameObject;
            Plugin.Instance?.OnRoomGeometryLoaded(background);
            Plugin.LogInfo($"Menu background prefab spawned: '{background.name}'");
        }
        catch (Exception e) { Plugin.LogInfo($"MenuBackgroundLoadedPatch: {e.Message}"); }
    }
}

/// <summary>Block vanilla grip drain while the player stands on lava.</summary>
[HarmonyPatch(typeof(ENT_Player), "DamageGripStrength")]
internal static class PlayerGripDamagePatch
{
    static bool Prefix() => !ModState.OnLavaZone;
}

[HarmonyPatch(typeof(ENT_Player), "HandStamina")]
internal static class HandStaminaPatch
{
    static bool Prefix() => !ModState.OnLavaZone;
}

[HarmonyPatch(typeof(ENT_Player.Hand), "DamageGripStrength")]
internal static class HandGripDamagePatch
{
    static bool Prefix() => !ModState.OnLavaZone;
}

[HarmonyPatch(typeof(ENT_Player.Hand), "MinGripStrength")]
internal static class HandMinGripPatch
{
    static bool Prefix() => !ModState.OnLavaZone;
}

internal static class HarmonySetup
{
    public static void Apply(Harmony h) => h.PatchAll(typeof(Plugin).Assembly);
}

internal static class ModdedRunGuard
{
    internal static void DisableOfficialScoring()
    {
        try
        {
            var mode = CL_GameManager.gamemode;
            if (mode != null && mode.allowLeaderboardScoring)
                mode.allowLeaderboardScoring = false;

            var gm = CL_GameManager.gMan;
            if (gm != null && gm.allowScores)
                gm.allowScores = false;
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"DisableOfficialScoring: {e.GetType().Name}: {e.Message}");
        }
    }
}
