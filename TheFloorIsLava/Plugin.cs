// BepInEx plugin entry point and per-frame run orchestration.

using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using TheFloorIsLava.Lava;
using UnityEngine;

namespace TheFloorIsLava;

/// <summary>BepInEx entry point; owns run lifecycle and subsystem ticks.</summary>
[BepInPlugin(Id, Name, Version)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string Id = "com.thefloorislava.whiteknuckle";
    public const string Name = "The Floor Is Lava";
    public const string Version = "1.15.50";

    public static Plugin? Instance { get; private set; }
    private static ManualLogSource Log => Instance!.Logger;

    private Config? _cfg;
    private HeatResistance? _heat;
    private HealthBar? _ui;
    private LavaField? _lava;
    private Grip? _grip;
    private EasterEgg? _egg;
    private FanningSystem? _fan;
    private MainMenuDecorator? _menu;
    private Harmony? _harmony;

    private float _offLavaTimer;
    private float _statusTimer;
    private float _damageTickTimer;
    private float _healthDamageTickTimer;
    private float _heartDisplayMax;
    private bool _onLava;

    private void Awake()
    {
        Instance = this;
        _cfg = new Config(Config);
        _heat = new HeatResistance();
        _ui = new HealthBar();
        _lava = new LavaField(_cfg);
        _grip = new Grip();
        _egg = new EasterEgg(_cfg);
        _fan = new FanningSystem(_cfg);
        _menu = new MainMenuDecorator(_cfg);
        _harmony = new Harmony(Id);
        HarmonySetup.Apply(_harmony);
        GameRefs.LogReflectionStatus();
        LogInfo($"{Name} v{Version}");
    }

    private void OnDestroy()
    {
        _harmony?.UnpatchSelf();
        _ui?.Destroy();
        _menu?.Destroy();
        Instance = null;
    }

    public void OnRoomGeometryLoaded(GameObject levelRoot)
    {
        if (!GameRefs.IsOnMainMenu())
            return;
        try { _menu?.OnGeometryLoaded(levelRoot); }
        catch (Exception e) { LogInfo($"OnRoomGeometryLoaded: {e.GetType().Name}: {e.Message}"); }
    }

    public void TryStartRun(ENT_Player? player = null)
    {
        try
        {
            if (GameRefs.IsLoading())
                return;
            player ??= GameRefs.Player();
            if (player == null || !GameRefs.InRun(player))
                return;
            StartRun(player);
        }
        catch (Exception e)
        {
            LogInfo($"TryStartRun error: {e.GetType().Name}: {e.Message}");
        }
    }

    public void NotifyRoomLoaded()
    {
        if (!ModState.RunActive)
            return;
        var p = GameRefs.Player();
        if (p == null)
            return;
        LogInfo("Room loaded — forcing lava scan.");
        _lava!.ForceScan(p);
        MassBanisher.OnRoomLoaded(this);
    }

    private void Update()
    {
        try { Tick(); }
        catch (Exception e)
        {
            LogInfo($"Update error: {e.GetType().Name}: {e.Message}");
        }
    }

    private void Tick()
    {
        if (ModState.RunActive && ShouldStopRun())
            StopRun();

        if (!ModState.RunActive)
        {
            _ui?.Hide();
            ModState.OnLavaZone = false;
            _menu?.Tick(Time.deltaTime);
            if (!GameRefs.IsLoading())
            {
                var idlePlayer = GameRefs.Player();
                if (idlePlayer != null && GameRefs.InRun(idlePlayer))
                    TryStartRun(idlePlayer);
            }
            return;
        }

        var player = GameRefs.Player();
        if (player == null)
        {
            _ui?.Hide();
            return;
        }

        MassBanisher.Tick(Time.deltaTime);
        HeatBarPattern.Advance(Time.deltaTime);

        if (GameRefs.IsPlayerDead(player))
        {
            RefreshHeartDisplayMax(player);
            _ui!.Show(player, _heat!.Current, _heat.Max, ShowHeatBar(), _heartDisplayMax);
            return;
        }

        if (_cfg!.EasterEggEnabled.Value && _egg != null && !_egg.Done)
            _egg.Tick(player, Time.deltaTime, _ui!);

        var eggBlocksLavaDamage = _cfg.EasterEggEnabled.Value && _egg != null && _egg.BlocksLavaDamage;

        _lava!.TickWorldScan(player, Time.deltaTime);

        if (_egg != null && _egg.Animating)
        {
            ModState.OnLavaZone = false;
            if (_onLava)
            {
                _grip!.Exit(player);
                _onLava = false;
            }
            _ui!.Show(player, _heat!.Current, _heat.Max, showHeatBar: true);
            return;
        }

        RefreshHeartDisplayMax(player);
        _ui!.Show(player, _heat!.Current, _heat.Max, ShowHeatBar(), _heartDisplayMax);

        var onLava = _lava.PlayerOnLava(player, out var nearestHoriz, out var candidates);
        ModState.OnLavaZone = onLava;

        var lavaHeat = 1f;
        if (onLava && _cfg.FanningEnabled.Value)
            lavaHeat = _fan!.Tick(player, Time.deltaTime, true);
        else
            _fan?.Tick(player, Time.deltaTime, false);

        GustEffect.Tick(Time.deltaTime);

        if (onLava && !_onLava)
            _grip!.Enter(player);
        else if (!onLava && _onLava)
            _grip!.Exit(player);

        _onLava = onLava;

        if (onLava)
        {
            if (!eggBlocksLavaDamage)
            {
            var anchored = GameRefs.IsPlayerAnchored(player);
            var fanCooled = lavaHeat < 0.99f;
            var heatBuilds = !anchored && !fanCooled;

            if (heatBuilds)
            {
                var incoming = _cfg.LavaDps.Value * Time.deltaTime;
                if (!_heat!.IsBarFull && incoming > 0.0001f)
                    _heat.Absorb(incoming);

                if (_heat.IsBarFull)
                {
                    _healthDamageTickTimer += Time.deltaTime;
                    if (_healthDamageTickTimer >= 1f)
                    {
                        _healthDamageTickTimer = 0f;
                        var playerMax = Mathf.Max(_heartDisplayMax, GameRefs.GetPlayerMaxHealth(player), 1f);
                        var tickDmg = _cfg.LavaDps.Value * (playerMax / Mathf.Max(1f, _cfg.MaxHealth.Value));
                        var hpBefore = GameRefs.GetPlayerHealth(player);
                        if (tickDmg > 0.0001f && GameRefs.DamagePlayerHealth(player, tickDmg))
                        {
                            _heat.SetFill(HeatResistance.ReliefFillAfterHpTick);
                            var hpAfter = GameRefs.GetPlayerHealth(player);
                            LogInfo(
                                $"LAVA HP TICK: -{tickDmg:F1} hp {hpBefore:F0}->{hpAfter:F0} " +
                                $"heatFill={_heat.Fill:P0}");
                            if (GameRefs.IsPlayerDead(player))
                                LogInfo("LAVA HP TICK: player killed by lava heat.");
                        }
                    }
                }
                else
                {
                    _healthDamageTickTimer = 0f;
                }

                _offLavaTimer = 0f;
            }
            else if (fanCooled)
            {
                var coolStrength = 1f - lavaHeat;
                var dissipation = _cfg.HealthRegen.Value * coolStrength * 3f * Time.deltaTime;
                if (dissipation > 0.0001f)
                    _heat!.Dissipate(dissipation);
                _healthDamageTickTimer = 0f;
                _offLavaTimer = 0f;
            }
            else
            {
                _healthDamageTickTimer = 0f;
                _offLavaTimer = 0f;
            }

            _damageTickTimer += Time.deltaTime;
            if (_damageTickTimer >= 1f)
            {
                _damageTickTimer = 0f;
                LogInfo(
                    $"LAVA DAMAGE: fill={_heat!.Fill:P0} buffer={_heat.Current:F1}/{_heat.Max:F0} hp={GameRefs.GetPlayerHealth(player):F1} " +
                    $"(builds={heatBuilds} anchored={anchored} dps={_cfg.LavaDps.Value * (heatBuilds ? 1f : 0f):F1}, mult={lavaHeat:F2}, spots={_fan?.SpotCount ?? 0})");
            }
            }
            else
            {
                _healthDamageTickTimer = 0f;
                _offLavaTimer = 0f;
            }
        }
        else
        {
            _damageTickTimer = 0f;
            _healthDamageTickTimer = 0f;
            _offLavaTimer += Time.deltaTime;
            if (_offLavaTimer >= _cfg.HealthRegenDelay.Value)
                _heat!.Dissipate(_cfg.HealthRegen.Value * Time.deltaTime);
        }

        if (_cfg.DebugLog.Value)
        {
            _statusTimer += Time.deltaTime;
            if (_statusTimer >= 1f)
            {
                _statusTimer = 0f;
                var statusFeet = GameRefs.FeetPosition(player);
                LogInfo(
                    $"status: onLava={onLava} heat={_heat!.Current:F0}/{_heat.Max:F0} " +
                    $"hp={GameRefs.GetPlayerHealth(player):F0} mult={lavaHeat:F2} " +
                    $"fanWarmup={_fan?.WarmupCycles ?? 0} coolSpots={_fan?.SpotCount ?? 0} " +
                    $"zones={_lava.Count} candidates={candidates} " +
                    $"nearestH={(nearestHoriz < 0 ? "n/a" : nearestHoriz.ToString("F2") + "m")} " +
                    $"feet=({statusFeet.x:F1},{statusFeet.y:F1},{statusFeet.z:F1})");
            }
        }
    }

    private void FixedUpdate()
    {
        if (!ModState.RunActive || !ModState.OnLavaZone)
            return;
        var p = GameRefs.Player();
        if (p != null)
            _grip!.Regen(p, Time.fixedDeltaTime, _cfg!.GripRegen.Value);
    }

    private void StartRun(ENT_Player player)
    {
        if (ModState.RunActive && _onLava)
            _grip!.Exit(player);

        _menu?.Stop();

        ModState.RunActive = true;
        ModState.OnLavaZone = false;
        _onLava = false;
        _offLavaTimer = 0f;
        _statusTimer = 0f;
        _damageTickTimer = 0f;
        _healthDamageTickTimer = 0f;
        _heartDisplayMax = 0f;
        _heat!.Reset(_cfg!.MaxHealth.Value);
        _lava!.Clear();
        try { _lava.ExcludeStartingFloor(player); }
        catch (Exception e) { LogInfo($"ExcludeStartingFloor: {e.Message}"); }
        _lava.ForceScan(player);
        _egg?.Reset();
        _fan?.Reset();
        RefreshHeartDisplayMax(player);
        _ui?.RestoreHeatBar();
        try { _ui!.Show(player, _heat.Current, _heat.Max, showHeatBar: true, _heartDisplayMax); }
        catch (Exception e) { LogInfo($"UI Show: {e.Message}"); }
        MassBanisher.OnRunStarted(this);
        LogInfo($"Run started ({player.gameObject.scene.name}) heat={_heat.Current:F0} hp={GameRefs.GetPlayerHealth(player):F0}/{_heartDisplayMax:F0}");
    }

    public void StopRun()
    {
        if (!ModState.RunActive)
            return;

        var p = GameRefs.Player();
        if (p != null && _onLava)
            _grip!.Exit(p);

        ModState.RunActive = false;
        ModState.OnLavaZone = false;
        _onLava = false;
        _offLavaTimer = 0f;
        _statusTimer = 0f;
        _damageTickTimer = 0f;
        _healthDamageTickTimer = 0f;
        _heartDisplayMax = 0f;
        _heat?.Reset(_cfg!.MaxHealth.Value);
        _lava?.Clear();
        _egg?.Reset();
        _fan?.Reset();
        _ui?.Hide();
        MassBanisher.OnRunStopped();
        LogInfo("Run stopped — UI hidden, lava cleared.");
    }

    private static bool ShouldStopRun()
    {
        if (GameRefs.RunEndedCheck())
            return true;

        if (GameRefs.IsOnMainMenu())
            return true;

        var player = GameRefs.Player();
        if (player == null)
            return false;

        if (GameRefs.IsInGame())
            return false;

        return GameRefs.IsMenu(player.gameObject.scene.name);
    }

    private bool ShowHeatBar() => _egg == null || !_egg.Done;

    private void RefreshHeartDisplayMax(ENT_Player player)
    {
        var hp = GameRefs.GetPlayerHealth(player);
        var max = GameRefs.GetPlayerMaxHealth(player);
        _heartDisplayMax = Mathf.Max(_heartDisplayMax, max, hp);
    }

    public static void LogInfo(string msg) => Log?.LogInfo(msg);
}
