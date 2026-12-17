// Keeps the Mass (death goo) suppressed during lava runs and shows a lore subtitle.

using System;
using System.Collections;
using HarmonyLib;
using UnityEngine;

namespace TheFloorIsLava;

/// <summary>Banishes the Mass for the run and explains it with a subtitle.</summary>
internal static class MassBanisher
{
    public const string LoreLine =
        "The mass tried to swim in lava ... and burned to a crisp";

    private const float SubtitleDelay = 1.75f;
    private const float ResuppressInterval = 0.75f;

    private static bool _subtitleQueued;
    private static bool _subtitleShown;
    private static float _resuppressTimer;

    public static void OnRunStarted(MonoBehaviour host)
    {
        _subtitleShown = false;
        _subtitleQueued = false;
        _resuppressTimer = 0f;
        SuppressMass();
        QueueLoreSubtitle(host);
    }

    public static void OnRoomLoaded(MonoBehaviour host)
    {
        if (!ModState.RunActive)
            return;
        SuppressMass();
        QueueLoreSubtitle(host);
    }

    public static void OnRunStopped()
    {
        _subtitleQueued = false;
        _subtitleShown = false;
        _resuppressTimer = 0f;
    }

    public static void Tick(float dt)
    {
        if (!ModState.RunActive)
            return;

        _resuppressTimer += dt;
        if (_resuppressTimer < ResuppressInterval)
            return;
        _resuppressTimer = 0f;
        SuppressMass();
    }

    public static void SuppressMass()
    {
        // Each step on its own: in the Unity 6 build some parts can be missing early in a run.
        var floor = DEN_DeathFloor.instance;
        if (floor != null)
        {
            Try("DeathGooGoAway", () =>
            {
                if (floor.IsActive())
                    floor.DeathGooGoAway(Array.Empty<string>());
                else
                    floor.SetActive(false);
            });
            Try("SetCanKill", () => floor.SetCanKill(new[] { "false" }));
            Try("SetVisualActive", () => floor.SetVisualActive(false));
        }
        Try("DEN_Face", () => DEN_Face.SetActive(false));
    }

    private static readonly System.Collections.Generic.HashSet<string> Reported = new();

    private static void Try(string step, Action a)
    {
        try { a(); }
        catch (Exception e)
        {
            // Log a failing step once per session, not every 0.75 s.
            if (Reported.Add(step))
                Plugin.LogInfo($"MassBanisher.{step}: {e.GetType().Name}: {e.Message}");
        }
    }

    private static void QueueLoreSubtitle(MonoBehaviour host)
    {
        if (_subtitleShown || _subtitleQueued || host == null)
            return;
        _subtitleQueued = true;
        host.StartCoroutine(ShowLoreSubtitleAfterDelay());
    }

    private static IEnumerator ShowLoreSubtitleAfterDelay()
    {
        yield return new WaitForSecondsRealtime(SubtitleDelay);
        _subtitleQueued = false;
        if (!ModState.RunActive || _subtitleShown)
            yield break;

        ShowLoreSubtitle();
        _subtitleShown = true;
    }

    private static void ShowLoreSubtitle()
    {
        try
        {
            // Native game subtitles; style arg is appended after ProcessText (color tags go in the line).
            var line =
                "<color=#c9b896><i>" + LoreLine + "</i></color>";

            var settings = SettingsManager.settings;
            var prevSubs = settings != null && settings.showSubtitles;
            if (settings != null)
                settings.showSubtitles = true;

            CL_UIManager.ShowSubtitle(line, "");

            if (settings != null)
                settings.showSubtitles = prevSubs;

            Plugin.LogInfo("MassBanisher: lore subtitle shown.");
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"MassBanisher.ShowLoreSubtitle: {e.GetType().Name}: {e.Message}");
        }
    }
}

[HarmonyPatch(typeof(DEN_DeathFloor), nameof(DEN_DeathFloor.SetActive), typeof(bool))]
internal static class DeathFloorSetActivePatch
{
    static void Postfix(DEN_DeathFloor __instance, bool b)
    {
        if (!ModState.RunActive || __instance == null || !b)
            return;
        try { __instance.SetActive(false); }
        catch (Exception e) { Plugin.LogInfo($"DeathFloorSetActivePatch: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(DEN_DeathFloor), nameof(DEN_DeathFloor.DeathGooToggle))]
internal static class DeathGooTogglePatch
{
    static void Postfix(DEN_DeathFloor __instance)
    {
        if (!ModState.RunActive || __instance == null)
            return;
        try
        {
            if (__instance.IsActive())
                MassBanisher.SuppressMass();
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"DeathGooTogglePatch: {e.Message}");
        }
    }
}

[HarmonyPatch(typeof(DEN_Face), nameof(DEN_Face.SetActive), typeof(bool))]
internal static class FaceSetActivePatch
{
    static void Postfix(bool b)
    {
        if (!ModState.RunActive || !b)
            return;
        try { DEN_Face.SetActive(false); }
        catch (Exception e) { Plugin.LogInfo($"FaceSetActivePatch: {e.Message}"); }
    }
}
