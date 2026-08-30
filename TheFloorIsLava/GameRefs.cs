// Reflection helpers for player, grip, run state, and kill flow.

using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TheFloorIsLava;

/// <summary>Thin wrapper over White Knuckle private fields and methods.</summary>
internal static class GameRefs
{
    private static FieldInfo? IsGrounded;
    private static FieldInfo? InfiniteStamina;
    private static FieldInfo? Hands;
    private static Type? HandType;
    private static FieldInfo? Grip;
    private static MethodInfo? AddGrip;
    private static MethodInfo? IsHoldingM;
    private static MethodInfo? IsHangingM;
    private static FieldInfo? FireButtonF;
    private static FieldInfo? HandModelF;
    private static MethodInfo? GetGripMaxM;
    private static FieldInfo? HealthField;
    private static FieldInfo? MaxHealthField;
    private static FieldInfo? DeadField;
    private static Type? DamageInfoType;
    private static MethodInfo? CreateDamageInfoM;
    private static MethodInfo? EntityDamageM;
    private static MethodInfo? PlayerDamageM;
    private static MethodInfo? UtDamagePlayerM;

    private static bool _loggedInit;

    static GameRefs()
    {
        IsGrounded = SafeField(typeof(ENT_Player), "isGrounded");
        InfiniteStamina = SafeField(typeof(ENT_Player), "infiniteStamina");
        Hands = SafeField(typeof(ENT_Player), "hands");
        HandType = SafeInner(typeof(ENT_Player), "Hand");
        if (HandType != null)
        {
            Grip = SafeField(HandType, "gripStrength");
            AddGrip = SafeMethod(HandType, "AddGripStrength", typeof(float));
            IsHoldingM = SafeMethod(HandType, "IsHolding");
            IsHangingM = SafeMethod(HandType, "IsHanging");
            FireButtonF = SafeField(HandType, "fireButton");
            HandModelF = SafeField(HandType, "handModel");
            GetGripMaxM = SafeMethod(HandType, "GetGripStrengthMax");
        }

        HealthField = SafeField(typeof(GameEntity), "health");
        MaxHealthField = SafeField(typeof(GameEntity), "maxHealth");
        DeadField = SafeField(typeof(GameEntity), "dead");

        DamageInfoType = SafeInner(typeof(Damageable), "DamageInfo");
        if (DamageInfoType != null)
        {
            CreateDamageInfoM = SafeMethod(DamageInfoType, "CreateDamageInfo", typeof(float), typeof(string));
            EntityDamageM = SafeMethod(typeof(GameEntity), "Damage", DamageInfoType);
            PlayerDamageM = SafeMethod(typeof(ENT_Player), "Damage", DamageInfoType);
        }

        UtDamagePlayerM = SafeMethod(typeof(UT_DamagePlayer), "DamagePlayer", typeof(float));
    }

    private static FieldInfo? SafeField(Type type, string name)
    {
        try { return AccessTools.Field(type, name); }
        catch (Exception e)
        {
            Plugin.LogInfo($"GameRefs field {type.Name}.{name}: {e.Message}");
            return null;
        }
    }

    private static Type? SafeInner(Type type, string name)
    {
        try { return AccessTools.Inner(type, name); }
        catch (Exception e)
        {
            Plugin.LogInfo($"GameRefs nested {type.Name}.{name}: {e.Message}");
            return null;
        }
    }

    private static MethodInfo? SafeMethod(Type type, string name, params Type[] parameters)
    {
        try
        {
            return parameters.Length == 0
                ? AccessTools.Method(type, name)
                : AccessTools.Method(type, name, parameters);
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"GameRefs method {type.Name}.{name}: {e.Message}");
            return null;
        }
    }

    public static CL_GameManager? GameManager => CL_GameManager.gMan;

    /// <summary>True when the vanilla game considers a run/session active.</summary>
    public static bool IsInGame()
    {
        try { return CL_GameManager.IsInGame(); }
        catch { return false; }
    }

    /// <summary>True when vanilla is in-game and not on the title menu shell.</summary>
    public static bool IsActiveRunSession()
    {
        return IsInGame() && !IsOnMainMenu();
    }

    /// <summary>Log once whether required reflection targets resolved.</summary>
    public static void LogReflectionStatus()
    {
        if (_loggedInit)
            return;
        _loggedInit = true;
        Plugin.LogInfo(
            $"GameRefs: hand={(HandType != null)} grip={(Grip != null)} health={(HealthField != null)} " +
            $"dmgInfo={(DamageInfoType != null)} createDmg={(CreateDamageInfoM != null)} " +
            $"entityDmg={(EntityDamageM != null)} playerDmg={(PlayerDamageM != null)} " +
            $"utDmg={(UtDamagePlayerM != null)}");
    }

    /// <summary>Return the active local player, with a scene-wide fallback.</summary>
    public static ENT_Player? Player()
    {
        try
        {
            var gm = GameManager;
            var local = gm?.localPlayer;
            if (local != null && local.gameObject.activeInHierarchy)
                return local;

            foreach (var candidate in UnityEngine.Object.FindObjectsOfType<ENT_Player>())
            {
                if (candidate != null && candidate.gameObject.activeInHierarchy && InRun(candidate))
                    return candidate;
            }
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"Player(): {e.GetType().Name}: {e.Message}");
        }

        return null;
    }

    /// <summary>True for menu, title, or bootstrap scenes (not gameplay levels).</summary>
    public static bool IsMenu(string scene)
    {
        if (string.IsNullOrEmpty(scene))
            return true;
        var n = scene.ToLowerInvariant();
        return n.Contains("menu") || n.Contains("title") || n.Contains("bootstrap");
    }

    private static MenuManager? _menuManager;

    /// <summary>
    /// True while the title <see cref="MenuManager"/> shell is up and no mod run is active.
    /// Does NOT use <see cref="IsInGame"/> — the menu nest often has a local player, which
    /// would make IsInGame true and incorrectly skip menu decoration.
    /// </summary>
    public static bool IsMenuShellActive()
    {
        try
        {
            if (ModState.RunActive)
                return false;
            if (_menuManager == null)
                _menuManager = UnityEngine.Object.FindObjectOfType<MenuManager>();
            if (_menuManager == null)
                return false;
            if (!_menuManager.gameObject.activeInHierarchy)
            {
                _menuManager = null;
                return false;
            }
            return true;
        }
        catch
        {
            _menuManager = null;
            return false;
        }
    }

    /// <summary>True while the title screen <see cref="MenuManager"/> is active and no run is in progress.</summary>
    public static bool IsOnMainMenu()
    {
        try
        {
            // Prefer menu-shell check — player may exist in the menu nest.
            if (IsMenuShellActive())
                return true;

            // Fallback: classic split when menu manager is gone but we're not in a run.
            if (IsInGame())
            {
                _menuManager = null;
                return false;
            }

            if (_menuManager == null)
                _menuManager = UnityEngine.Object.FindObjectOfType<MenuManager>();
            if (_menuManager == null)
                return false;
            if (!_menuManager.gameObject.activeInHierarchy)
            {
                _menuManager = null;
                return false;
            }
            return true;
        }
        catch
        {
            _menuManager = null;
            return false;
        }
    }

    /// <summary>True when the vanilla run-ended flag is set.</summary>
    public static bool RunEndedCheck()
    {
        try { return CL_GameManager.runHasEnded; }
        catch { return false; }
    }

    /// <summary>True when loading UI/flow is still active.</summary>
    public static bool IsLoading()
    {
        try { return CL_GameManager.IsLoading(); }
        catch { return false; }
    }

    /// <summary>True when the player is in an active campaign scene.</summary>
    public static bool InRun(ENT_Player player)
    {
        if (player == null)
            return false;
        if (IsOnMainMenu())
            return false;
        if (IsLoading())
            return false;
        if (RunEndedCheck())
            return false;

        var gm = GameManager;
        if (gm?.localPlayer != null && gm.localPlayer != player)
            return false;

        // Trust vanilla once a run session is active (game-main and other hub scenes).
        if (IsInGame())
            return true;

        if (IsMenu(player.gameObject.scene.name))
            return false;

        return true;
    }

    /// <summary>Approximate foot position via downward raycast.</summary>
    public static Vector3 FeetPosition(ENT_Player player)
    {
        var body = player.transform.position;
        var up = Vector3.up * 0.3f;
        if (Physics.Raycast(body + up, Vector3.down, out var hit, 3f, ~0, QueryTriggerInteraction.Ignore))
            return hit.point + Vector3.up * 0.05f;
        var grounded = IsGrounded != null && (bool)IsGrounded.GetValue(player)!;
        return body + Vector3.down * (grounded ? 1.5f : 0.8f);
    }

    /// <summary>
    /// Y coordinate for lava vertical checks. Does not snap to floor below when airborne.
    /// </summary>
    public static float LavaVerticalCheckY(ENT_Player player)
    {
        var body = player.transform.position;
        var grounded = IsGrounded != null && (bool)IsGrounded.GetValue(player)!;
        if (grounded)
        {
            if (Physics.Raycast(body + Vector3.up * 0.3f, Vector3.down, out var hit, 2f, ~0, QueryTriggerInteraction.Ignore))
                return hit.point.y + 0.05f;
        }

        return body.y - 0.9f;
    }

    public static void SetInfiniteStamina(ENT_Player player, bool on)
    {
        InfiniteStamina?.SetValue(player, on);
    }

    public static bool GetInfiniteStamina(ENT_Player player)
    {
        if (InfiniteStamina == null)
            return false;
        return (bool)InfiniteStamina.GetValue(player)!;
    }

    /// <summary>Add grip to every hand on the player.</summary>
    public static void AddGripToAllHands(ENT_Player player, float amount)
    {
        if (amount <= 0f || Hands == null || AddGrip == null)
            return;
        if (Hands.GetValue(player) is not Array arr)
            return;
        foreach (var hand in arr)
        {
            if (hand != null)
                AddGrip.Invoke(hand, new object[] { amount });
        }
    }

    /// <summary>Current vanilla player health from GameEntity.</summary>
    public static float GetPlayerHealth(ENT_Player player)
    {
        if (HealthField == null)
            return 100f;
        try { return (float)HealthField.GetValue(player)!; }
        catch { return 100f; }
    }

    /// <summary>Maximum vanilla player health from GameEntity.</summary>
    public static float GetPlayerMaxHealth(ENT_Player player)
    {
        if (MaxHealthField == null)
            return 100f;
        try { return Mathf.Max(1f, (float)MaxHealthField.GetValue(player)!); }
        catch { return 100f; }
    }

    public static bool IsPlayerDead(ENT_Player player)
    {
        try
        {
            if (DeadField != null)
                return (bool)DeadField.GetValue(player)!;
            return GetPlayerHealth(player) <= 0f;
        }
        catch { return false; }
    }

    /// <summary>True when either hand grips a handhold / ledge (heat buildup pauses).</summary>
    public static bool IsPlayerAnchored(ENT_Player player)
    {
        if (Hands == null || Hands.GetValue(player) is not Array arr)
            return false;
        foreach (var hand in arr)
        {
            if (hand == null)
                continue;
            try
            {
                if (IsHangingM != null && (bool)IsHangingM.Invoke(hand, null)!)
                    return true;
                if (IsHoldingM != null && (bool)IsHoldingM.Invoke(hand, null)!)
                    return true;
            }
            catch { /* ignore */ }
        }
        return false;
    }

    /// <summary>Write vanilla health directly (avoids lethal DamageInfo side-effects).</summary>
    public static bool SetPlayerHealth(ENT_Player player, float value)
    {
        if (HealthField == null)
            return false;
        try
        {
            HealthField.SetValue(player, Mathf.Max(0f, value));
            return true;
        }
        catch { return false; }
    }

    /// <summary>Apply lava damage through the player damage pipeline so death and VFX work.</summary>
    public static bool DamagePlayerHealth(ENT_Player player, float amount, string damageType = "heat")
    {
        if (amount <= 0f || player == null)
            return false;
        try
        {
            if (CreateDamageInfoM != null && PlayerDamageM != null)
            {
                var info = CreateDamageInfoM.Invoke(null, new object[] { amount, damageType });
                PlayerDamageM.Invoke(player, new object[] { info! });
                return true;
            }

            var hp = GetPlayerHealth(player);
            var newHp = hp - amount;
            if (!SetPlayerHealth(player, newHp))
                return false;
            if (newHp <= 0f)
                KillPlayer(damageType);
            return true;
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"DamagePlayerHealth: {e.GetType().Name}: {e.Message}");
        }
        return false;
    }

    /// <summary>Run the game's kill pipeline with a reason string.</summary>
    public static bool KillPlayer(string reason = "Lava")
    {
        var p = Player();
        if (p == null)
        {
            Plugin.LogInfo("KillPlayer: no player found.");
            return false;
        }

        try
        {
            p.Kill(reason);
            return true;
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"KillPlayer: failed — {e.GetType().Name}: {e.Message}");
            return false;
        }
    }

    public static bool IsCrouching(ENT_Player player)
    {
        try { return player.IsCrouching(); }
        catch { return false; }
    }

    /// <summary>Camera forward, falling back to the player's view rotation.</summary>
    public static Vector3 LookForward(ENT_Player player)
    {
        var cam = Camera.main;
        if (cam != null)
            return cam.transform.forward;

        try { return player.GetCameraTargetRotation() * Vector3.forward; }
        catch { return player.transform.forward; }
    }

    /// <summary>True when both grab inputs are held.</summary>
    public static bool BothHandsGrabbing(ENT_Player player)
    {
        try
        {
            if (Input.GetMouseButton(0) && Input.GetMouseButton(1))
                return true;
        }
        catch { /* ignore */ }

        if (Hands == null || Hands.GetValue(player) is not Array arr || arr.Length < 2)
            return false;
        var h0 = arr.GetValue(0);
        var h1 = arr.GetValue(1);
        if (h0 == null || h1 == null)
            return false;

        if (IsHandFireButtonPressed(h0) && IsHandFireButtonPressed(h1))
            return true;

        if (IsHoldingM != null)
        {
            try
            {
                if ((bool)IsHoldingM.Invoke(h0, null)! && (bool)IsHoldingM.Invoke(h1, null)!)
                    return true;
            }
            catch { /* ignore */ }
        }

        return false;
    }

    private static bool IsHandFireButtonPressed(object hand)
    {
        if (FireButtonF == null)
            return false;
        try
        {
            if (FireButtonF.GetValue(hand) is not string btn || string.IsNullOrEmpty(btn))
                return false;
            try { return Input.GetButton(btn); }
            catch { return false; }
        }
        catch { return false; }
    }

    public static bool TryGetHand(ENT_Player player, int index, out object? hand)
    {
        hand = null;
        if (Hands == null || Hands.GetValue(player) is not Array arr || index < 0 || index >= arr.Length)
            return false;
        hand = arr.GetValue(index);
        return hand != null;
    }

    public static Transform? GetHandModel(ENT_Player player, int index)
    {
        if (!TryGetHand(player, index, out var hand) || hand == null || HandModelF == null)
            return null;
        try { return HandModelF.GetValue(hand) as Transform; }
        catch { return null; }
    }

    public static float GetGripStrength(object hand)
    {
        if (Grip == null)
            return 0f;
        try { return (float)Grip.GetValue(hand)!; }
        catch { return 0f; }
    }

    public static float GetGripStrengthMax(object hand)
    {
        if (GetGripMaxM == null)
            return 100f;
        try { return (float)GetGripMaxM.Invoke(hand, null)!; }
        catch { return 100f; }
    }

    /// <summary>Subtract grip directly from the hand field when fanning costs stamina.</summary>
    public static bool DamageGripOnHand(object hand, float amount)
    {
        if (amount <= 0f || Grip == null)
            return true;
        try
        {
            var cur = (float)Grip.GetValue(hand)!;
            if (cur < amount)
                return false;
            Grip.SetValue(hand, cur - amount);
            return true;
        }
        catch { return false; }
    }

    public static void AddGripToHand(object hand, float amount)
    {
        if (amount <= 0f || Grip == null)
            return;
        try
        {
            var cur = (float)Grip.GetValue(hand)!;
            var max = GetGripStrengthMax(hand);
            Grip.SetValue(hand, Mathf.Min(max, cur + amount));
        }
        catch { /* ignore */ }
    }

    /// <summary>Grab held this frame, with mouse-button fallback per hand index.</summary>
    public static bool IsHandGrabHeld(object hand, int index)
    {
        if (IsHandFireButtonPressed(hand))
            return true;
        try
        {
            if (index == 0 && Input.GetMouseButton(0))
                return true;
            if (index == 1 && Input.GetMouseButton(1))
                return true;
        }
        catch { /* ignore */ }
        return false;
    }

    /// <summary>Set the vanilla run-ended flag so scoring and UI stop.</summary>
    public static bool ForceEndRun()
    {
        try
        {
            CL_GameManager.runHasEnded = true;
            return true;
        }
        catch { return false; }
    }
}
