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

[HarmonyPatch(typeof(HandholdManager), nameof(HandholdManager.LoadHandholds))]
internal static class RoomLoadedPatch
{
    static void Postfix(GameObject __0)
    {
        try
        {
            if (GameRefs.IsLoading())
                return;

            Plugin.Instance?.OnRoomGeometryLoaded(__0);

            if (ModState.RunActive)
            {
                Plugin.Instance?.NotifyRoomLoaded();
                return;
            }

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
