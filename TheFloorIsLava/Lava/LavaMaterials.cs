// Magma materials: crust + additive glow + drip strip. UV scroll is applied to meshes (Sprites ignore ST).

using UnityEngine;
using UnityEngine.Rendering;

namespace TheFloorIsLava.Lava;

internal static class LavaMaterials
{
    private static Material? _crust;
    private static Material? _glow;
    private static Material? _drip;
    private static float _time;
    private static string _shaderName = "";
    private static bool _logged;

    /// <summary>Current UV scroll offset — LavaField adds this to mesh UV2 bases.</summary>
    public static Vector2 UvOffset { get; private set; }

    public static Material? Get() => GetCrust();

    public static Material? GetCrust()
    {
        Ensure();
        return _crust;
    }

    public static Material? GetGlow()
    {
        Ensure();
        return _glow;
    }

    public static Material? GetDrip()
    {
        Ensure();
        return _drip;
    }

    public static void SetTiling(float worldScale) { }

    public static void Reload()
    {
        if (_crust != null)
            Object.Destroy(_crust);
        if (_glow != null)
            Object.Destroy(_glow);
        if (_drip != null)
            Object.Destroy(_drip);
        _crust = null;
        _glow = null;
        _drip = null;
        _shaderName = "";
        _logged = false;
        Ensure();
    }

    public static void Tick(float dt)
    {
        if (_crust == null && _glow == null)
            return;

        _time += dt;

        // Magma crawl at 25% of prior speed (mesh UV scroll via LavaField).
        var ox = Mathf.Repeat(_time * 0.0045f, 8f);
        var oy = Mathf.Repeat(_time * 0.00275f + Mathf.Sin(_time * 0.2f) * 0.01f, 8f);
        UvOffset = new Vector2(ox, oy);

        // Shared phase: glow bright ↔ crust dim (inverse).
        var gPulse = 0.45f
                     + 0.40f * (0.5f + 0.5f * Mathf.Sin(_time * 2.0f))
                     + 0.15f * (0.5f + 0.5f * Mathf.Sin(_time * 0.55f));
        // gPulse ~0.45..1.0 → dim ~1.05..0.70 on crust
        var dim = 1.34f - 0.64f * gPulse;
        ApplyColor(_crust, new Color(dim, dim * 0.92f, dim * 0.72f, LavaTexture.BaseAlpha));

        if (_glow != null)
        {
            var ga = 0.55f * gPulse * LavaTexture.BaseAlpha;
            ApplyColor(_glow, new Color(1.2f * gPulse, 0.45f * gPulse, 0.08f * gPulse, ga));
            SetOffset(_glow, new Vector2(ox * 1.15f, oy * 0.9f));
        }

        if (_drip != null)
        {
            var dPulse = 0.75f + 0.25f * gPulse;
            ApplyColor(_drip, new Color(1.15f * dPulse, 0.5f * dPulse, 0.12f * dPulse, LavaTexture.BaseAlpha));
        }
    }

    public static void InvalidateIfSpriteFallback() => Ensure();

    private static void Ensure()
    {
        if (_crust != null)
            return;

        var shader = ResolveAlphaShader(out _shaderName);
        if (shader == null)
        {
            if (!_logged)
            {
                _logged = true;
                Plugin.LogInfo("Lava materials: no alpha-blend shader found.");
            }
            return;
        }

        var tex = LavaTexture.Crust();
        _crust = new Material(shader) { name = "TheFloorIsLava_Crust" };
        ApplyMap(_crust, tex);
        ForceAlphaBlend(_crust, depthWrite: false);
        ApplyColor(_crust, new Color(1f, 1f, 1f, LavaTexture.BaseAlpha));
        _crust.mainTextureScale = Vector2.one;
        if (_crust.HasProperty("_ColorMode"))
            _crust.SetFloat("_ColorMode", 0f); // Multiply — vertex alpha drives edge fade
        if (_crust.HasProperty("_Mode"))
            _crust.SetFloat("_Mode", 2f);

        var glowShader = FindAdditiveShader() ?? shader;
        _glow = new Material(glowShader) { name = "TheFloorIsLava_Glow" };
        ApplyMap(_glow, tex);
        ForceAdditive(_glow, depthWrite: false);
        ApplyColor(_glow, new Color(1.15f, 0.4f, 0.06f, 0.5f));
        _glow.mainTextureScale = Vector2.one;

        _drip = new Material(shader) { name = "TheFloorIsLava_DripMat" };
        ApplyMap(_drip, LavaTexture.DripStrip());
        ForceAlphaBlend(_drip, depthWrite: false);
        ApplyColor(_drip, new Color(1.1f, 0.45f, 0.1f, LavaTexture.BaseAlpha));
        _drip.mainTextureScale = Vector2.one;
        // Prefer vertex*texture alpha for drip ribbons.
        if (_drip.HasProperty("_ColorMode"))
            _drip.SetFloat("_ColorMode", 0f); // Multiply
        if (_drip.HasProperty("_Cull"))
            _drip.SetFloat("_Cull", 0f);

        if (!_logged)
        {
            _logged = true;
            Plugin.LogInfo(
                $"Lava materials: crust='{_shaderName}' glow='{glowShader.name}' drip=on " +
                $"uv={LavaTexture.MetersPerTile:F0}m/tile + mesh scroll.");
        }
    }

    private static Shader? ResolveAlphaShader(out string name)
    {
        // Prefer shaders that honor _ZWrite so overlapping translucent decks can occlude.
        string[] preferred =
        {
            "Particles/Standard Unlit",
            "Legacy Shaders/Particles/Alpha Blended",
            "Particles/Alpha Blended",
            "Mobile/Particles/Alpha Blended",
            "Unlit/Transparent",
            "Legacy Shaders/Unlit/Transparent",
            "Sprites/Default",
            "Universal Render Pipeline/Unlit",
        };
        foreach (var n in preferred)
        {
            var s = Shader.Find(n);
            if (s != null)
            {
                name = n;
                return s;
            }
        }

        name = "";
        return null;
    }

    private static Shader? FindAdditiveShader()
    {
        string[] candidates =
        {
            "Legacy Shaders/Particles/Additive",
            "Mobile/Particles/Additive",
            "Particles/Additive",
            "Particles/Standard Unlit",
            "Sprites/Default",
        };
        foreach (var n in candidates)
        {
            var s = Shader.Find(n);
            if (s != null)
                return s;
        }
        return null;
    }

    private static void ApplyMap(Material mat, Texture2D tex)
    {
        mat.mainTexture = tex;
        if (mat.HasProperty("_BaseMap"))
            mat.SetTexture("_BaseMap", tex);
        if (mat.HasProperty("_MainTex"))
            mat.SetTexture("_MainTex", tex);
    }

    private static void ApplyColor(Material? mat, Color c)
    {
        if (mat == null)
            return;
        mat.color = c;
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", c);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", c);
        if (mat.HasProperty("_TintColor"))
            mat.SetColor("_TintColor", c);
    }

    private static void ForceAlphaBlend(Material mat, bool depthWrite = false)
    {
        mat.SetOverrideTag("RenderType", "Transparent");
        if (mat.HasProperty("_SrcBlend"))
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend"))
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        // Depth write off: ZWrite+CullOff (and double-sided drip tris) z-fought.
        // Stacking is reduced by keeping additive glow on the flat deck only.
        SetDepthWrite(mat, depthWrite);
        if (mat.HasProperty("_Cull"))
            mat.SetFloat("_Cull", 0f);
        mat.EnableKeyword("_ALPHABLEND_ON");
        mat.renderQueue = (int)RenderQueue.Transparent;
    }

    private static void ForceAdditive(Material mat, bool depthWrite = false)
    {
        mat.SetOverrideTag("RenderType", "Transparent");
        if (mat.HasProperty("_SrcBlend"))
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend"))
            mat.SetFloat("_DstBlend", (float)BlendMode.One);
        SetDepthWrite(mat, depthWrite);
        if (mat.HasProperty("_Cull"))
            mat.SetFloat("_Cull", 0f);
        mat.renderQueue = (int)RenderQueue.Transparent + 10;
    }

    private static void SetDepthWrite(Material mat, bool on)
    {
        var v = on ? 1f : 0f;
        if (mat.HasProperty("_ZWrite"))
            mat.SetFloat("_ZWrite", v);
        // Some particle/URP shaders use int props / different names.
        if (mat.HasProperty("_ZWriteMode"))
            mat.SetFloat("_ZWriteMode", v);
        try
        {
            mat.SetInt("_ZWrite", on ? 1 : 0);
        }
        catch
        {
            // ignored — property may be float-only
        }
    }

    private static void SetOffset(Material? mat, Vector2 offset)
    {
        if (mat == null)
            return;
        mat.mainTextureOffset = offset;
        if (mat.HasProperty("_MainTex"))
            mat.SetTextureOffset("_MainTex", offset);
    }
}
