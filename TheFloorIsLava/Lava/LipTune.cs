// Live numpad lip tuner: nudge BepInEx config values and rebake overlays.

using System;
using System.Text;
using UnityEngine;

namespace TheFloorIsLava.Lava;

internal sealed class LipTune
{
    private readonly Config _cfg;
    private float _rebakeAt = -1f;
    private float _hudUntil;
    private string _lastMsg = "";
    private GUIStyle? _box;
    private GUIStyle? _label;

    public LipTune(Config cfg) => _cfg = cfg;

    public void Tick(LavaField? runLava, MainMenuDecorator? menu)
    {
        if (!_cfg.LipTuneHotkeys.Value)
            return;

        var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        var changed = false;

        // Numpad 1–9 primary. Shift = decrease, Ctrl = bigger step.
        // Alt+numpad = secondary. Numpad0 = rebake. NumpadEnter = reset.
        if (!alt)
        {
            if (Key(KeyCode.Keypad1))
                changed |= NudgeFloat(_cfg.LipSeam, shift, ctrl, 0.005f, 0.02f, 0f, 0.35f, "Seam");
            if (Key(KeyCode.Keypad2))
                changed |= NudgeFloat(_cfg.LipOutRadius, shift, ctrl, 0.01f, 0.04f, 0.005f, 0.65f, "OutRadius");
            if (Key(KeyCode.Keypad3))
                changed |= NudgeFloat(_cfg.LipDownRadius, shift, ctrl, 0.02f, 0.06f, 0.05f, 1.5f, "DownRadius");
            if (Key(KeyCode.Keypad4))
                changed |= NudgeFloat(_cfg.LipDeckInset, shift, ctrl, 0.01f, 0.03f, 0f, 0.55f, "DeckInset");
            if (Key(KeyCode.Keypad5))
                changed |= NudgeFloat(_cfg.LipEdgePush, shift, ctrl, 0.005f, 0.02f, -0.1f, 0.25f, "EdgePush");
            if (Key(KeyCode.Keypad6))
                changed |= NudgeFloat(_cfg.LipYOffset, shift, ctrl, 0.005f, 0.02f, -0.2f, 0.2f, "YOffset");
            if (Key(KeyCode.Keypad7))
                changed |= NudgeInt(_cfg.LipProfileSegs, shift, 4, 16, "ProfileSegs");
            if (Key(KeyCode.Keypad8))
                changed |= NudgeFloat(_cfg.LipEndAlpha, shift, ctrl, 0.02f, 0.05f, 0f, 1f, "EndAlpha");
            if (Key(KeyCode.Keypad9))
                changed |= NudgeInt(_cfg.LipCornerArc, shift, 0, 8, "CornerArc");
        }
        else
        {
            if (Key(KeyCode.Keypad1))
                changed |= NudgeFloat(_cfg.LipOutScale, shift, ctrl, 0.05f, 0.15f, 0.4f, 2f, "OutScale");
            if (Key(KeyCode.Keypad2))
                changed |= NudgeFloat(_cfg.LipDownScale, shift, ctrl, 0.1f, 0.3f, 0.5f, 4f, "DownScale");
            if (Key(KeyCode.Keypad3))
            {
                _cfg.LipBakeIntoFloor.Value = !_cfg.LipBakeIntoFloor.Value;
                changed = true;
                _lastMsg = $"BakeIntoFloor = {_cfg.LipBakeIntoFloor.Value}";
            }

            if (Key(KeyCode.Keypad4))
            {
                _cfg.LipEnabled.Value = !_cfg.LipEnabled.Value;
                changed = true;
                _lastMsg = $"Enabled = {_cfg.LipEnabled.Value}";
            }

            if (Key(KeyCode.Keypad5))
            {
                _cfg.LipMergeNeighbors.Value = !_cfg.LipMergeNeighbors.Value;
                changed = true;
                _lastMsg = $"MergeNeighbors = {_cfg.LipMergeNeighbors.Value}";
            }

            if (Key(KeyCode.Keypad6))
                changed |= NudgeFloat(_cfg.LipMergeBridge, shift, ctrl, 0.05f, 0.15f, 0.05f, 2.5f, "MergeBridge");
        }

        if (Key(KeyCode.Keypad0) || Key(KeyCode.Home))
        {
            _rebakeAt = 0f;
            _lastMsg = "REBAKE";
            _hudUntil = Time.unscaledTime + 8f;
        }

        if (Key(KeyCode.KeypadEnter) || Key(KeyCode.KeypadPeriod))
        {
            ResetDefaults();
            changed = true;
            _lastMsg = "RESET lip defaults";
        }

        if (changed)
        {
            _hudUntil = Time.unscaledTime + 14f;
            _rebakeAt = Time.unscaledTime + 0.35f;
            Plugin.LogInfo($"LipTune: {_lastMsg}");
        }

        if (_rebakeAt >= 0f && Time.unscaledTime >= _rebakeAt)
        {
            _rebakeAt = -1f;
            Rebake(runLava, menu);
        }
    }

    public void OnGUI()
    {
        if (!_cfg.LipTuneHotkeys.Value)
            return;
        var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        if (!alt && Time.unscaledTime > _hudUntil)
            return;

        EnsureStyles();
        var sb = new StringBuilder(720);
        sb.AppendLine($"TFIL lips v{Plugin.Version}  Numpad  Shift=−  Ctrl=big  hold Alt=HUD + Alt+KP");
        sb.AppendLine($"KP1 Seam       {_cfg.LipSeam.Value:F3} m   | Alt+1 OutScale {_cfg.LipOutScale.Value:F2}");
        sb.AppendLine($"KP2 OutRadius  {_cfg.LipOutRadius.Value:F3} m | Alt+2 DownScale {_cfg.LipDownScale.Value:F2}");
        sb.AppendLine($"KP3 DownRadius {_cfg.LipDownRadius.Value:F3} m | Alt+3 BakeIntoFloor={_cfg.LipBakeIntoFloor.Value}");
        sb.AppendLine($"KP4 DeckInset  {_cfg.LipDeckInset.Value:F3} m | Alt+4 Enabled={_cfg.LipEnabled.Value}");
        sb.AppendLine($"KP5 EdgePush   {_cfg.LipEdgePush.Value:F3} m | Alt+5 MergeNeighbors={_cfg.LipMergeNeighbors.Value}");
        sb.AppendLine($"KP6 YOffset    {_cfg.LipYOffset.Value:F3} m");
        sb.AppendLine($"KP7 ProfileSegs {_cfg.LipProfileSegs.Value}   KP8 EndAlpha {_cfg.LipEndAlpha.Value:F2}  KP9 CornerArc {_cfg.LipCornerArc.Value}");
        sb.AppendLine("KP0=rebake  KPEnter/KP.=RESET. Droplets hang under rim — keep OutRadius small.");
        if (!string.IsNullOrEmpty(_lastMsg))
            sb.AppendLine($"> {_lastMsg}");

        var text = sb.ToString();
        GUI.Box(new Rect(12, 12, 680, 230), GUIContent.none, _box);
        GUI.Label(new Rect(24, 20, 660, 210), text, _label);
    }

    public void ShowHelp()
    {
        _hudUntil = Time.unscaledTime + 12f;
        _lastMsg = "lip hotkeys on numpad — hold Alt to keep panel open";
    }

    private void ResetDefaults()
    {
        _cfg.LipEnabled.Value = true;
        _cfg.LipBakeIntoFloor.Value = true;
        _cfg.LipSeam.Value = 0.02f;
        _cfg.LipOutRadius.Value = 0.03f;
        _cfg.LipDownRadius.Value = 0.48f;
        _cfg.LipDeckInset.Value = 0.04f;
        _cfg.LipEdgePush.Value = 0.06f;
        _cfg.LipYOffset.Value = 0f;
        _cfg.LipProfileSegs.Value = 8;
        _cfg.LipCornerArc.Value = 3;
        _cfg.LipEndAlpha.Value = 1f;
        _cfg.LipOutScale.Value = 0.8f;
        _cfg.LipDownScale.Value = 2.2f;
        _cfg.LipMergeNeighbors.Value = false;
        _cfg.LipMergeBandHeight.Value = 0.75f;
        _cfg.LipMergeStep.Value = 0.18f;
        _cfg.LipMergeBridge.Value = 0.7f;
        _cfg.LavaDrips.Value = false;
    }

    private static void Rebake(LavaField? runLava, MainMenuDecorator? menu)
    {
        try
        {
            if (ModState.RunActive && runLava != null)
            {
                runLava.ClearOverlaysOnly();
                runLava.BakeLoadedLevels();
                Plugin.LogInfo($"LipTune: rebaked run overlays ({runLava.Count} hosts).");
            }

            menu?.Rebake();
        }
        catch (Exception e)
        {
            Plugin.LogInfo($"LipTune rebake: {e.GetType().Name}: {e.Message}");
        }
    }

    private bool NudgeFloat(BepInEx.Configuration.ConfigEntry<float> e, bool down, bool big,
        float step, float bigStep, float min, float max, string name)
    {
        var d = big ? bigStep : step;
        if (down) d = -d;
        var v = Mathf.Clamp(e.Value + d, min, max);
        if (Mathf.Abs(v - e.Value) < 1e-6f)
            return false;
        e.Value = v;
        _lastMsg = $"{name} = {v:F3}";
        return true;
    }

    private bool NudgeInt(BepInEx.Configuration.ConfigEntry<int> e, bool down, int min, int max, string name)
    {
        var v = Mathf.Clamp(e.Value + (down ? -1 : 1), min, max);
        if (v == e.Value)
            return false;
        e.Value = v;
        _lastMsg = $"{name} = {v}";
        return true;
    }

    private static bool Key(KeyCode k) => Input.GetKeyDown(k);

    private void EnsureStyles()
    {
        if (_box != null)
            return;
        _box = new GUIStyle(GUI.skin.box);
        _label = new GUIStyle(GUI.skin.label)
        {
            fontSize = 13,
            richText = false,
            alignment = TextAnchor.UpperLeft,
        };
        _label.normal.textColor = Color.white;
    }
}
