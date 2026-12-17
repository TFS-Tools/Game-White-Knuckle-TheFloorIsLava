// Magma materials: crust (top), additive glow (top) and curtain (edges). Made once at plugin start.

using UnityEngine;
using UnityEngine.Rendering;

namespace TheFloorIsLava.Lava;

internal static class LavaMaterials
{
    private static Material? _crust;
    private static Material? _glow;
    private static Material? _curtain;
    private static Material? _curtainGlow;
    private static float _time;
    private static string _shaderName = "";
    private static bool _logged;

    private static Vector2 _uvOffset;

    private const float SurfaceGlow = 0.69f; // brightness of the lava surface glow layer
    private const float CurtainGlow = 0.62f; // brightness of the curtain glow layer
    private const float CurtainBase = 0.75f; // brightness of the curtain base layer
    private const float CurtainAlpha = 0.8f; // opacity of the curtains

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

    public static Material? GetCurtain()
    {
        Ensure();
        return _curtain;
    }

    /// <summary>Additive glow drawn over the curtains, so they shine like the hot surface.</summary>
    public static Material? GetCurtainGlow()
    {
        Ensure();
        return _curtainGlow;
    }

    public static void Reload()
    {
        if (_crust != null)
            Object.Destroy(_crust);
        if (_glow != null)
            Object.Destroy(_glow);
        if (_curtain != null)
            Object.Destroy(_curtain);
        if (_curtainGlow != null)
            Object.Destroy(_curtainGlow);
        _crust = null;
        _glow = null;
        _curtain = null;
        _curtainGlow = null;
        _shaderName = "";
        _logged = false;
        Ensure();
    }

    public static void Tick(float dt)
    {
        if (_crust == null && _glow == null)
            return;

        _time += dt;

        // Slow magma crawl; the glow layer drifts another way, so the surface churns.
        var ox = Mathf.Repeat(_time * 0.0045f, 8f);
        var oy = Mathf.Repeat(_time * 0.00275f + Mathf.Sin(_time * 0.2f) * 0.01f, 8f);
        _uvOffset = new Vector2(ox, oy);

        // Slow noise pulse: glassy crust, bright additive glow.
        var breathe = Mathf.PerlinNoise(_time * 0.045f, 0.35f);
        var shine = Mathf.PerlinNoise(_time * 0.028f + 4.2f, 1.6f);
        var alpha = Mathf.Lerp(0.30f, 0.52f, breathe);
        // Half the previous bloom: same haze presence, about half the hot core.
        var glow = Mathf.Lerp(1.7f, 2.9f, shine) * SurfaceGlow;
        ApplyColor(_crust, new Color(0.85f, 0.6f, 0.32f, alpha));
        SetOffset(_crust, _uvOffset);

        if (_glow != null)
        {
            ApplyColor(_glow, new Color(1.05f * glow, 0.42f * glow, 0.09f * glow, Mathf.Lerp(0.5f, 0.82f, shine)));
            SetOffset(_glow, new Vector2(-oy * 1.3f + 0.37f, ox * 0.8f + 0.11f));
        }

        if (_curtain != null)
        {
            // Curtain UV v grows downward; a falling offset moves the pattern down (flow).
            ApplyColor(_curtain, new Color(1.7f * CurtainBase, 0.85f * CurtainBase, 0.3f * CurtainBase, CurtainAlpha));
            SetOffset(_curtain, new Vector2(ox * 0.3f, Mathf.Repeat(-_time * 0.1f, 8f)));
        }
        if (_curtainGlow != null)
        {
            // The surface glow factor is taken out again, so curtains use only their own factor.
            var cg = glow / SurfaceGlow * CurtainGlow;
            ApplyColor(_curtainGlow, new Color(1.2f * cg, 0.5f * cg, 0.12f * cg, Mathf.Lerp(0.6f, 0.9f, shine) * CurtainAlpha));
            SetOffset(_curtainGlow, new Vector2(0.21f - ox * 0.5f, Mathf.Repeat(-_time * 0.16f, 8f)));
        }
    }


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

        _curtain = new Material(shader) { name = "TheFloorIsLava_Curtain" };
        ApplyMap(_curtain, tex);
        ForceAlphaBlend(_curtain, depthWrite: false);
        ApplyColor(_curtain, new Color(1.3f, 0.62f, 0.2f, 1f));
        if (_curtain.HasProperty("_ColorMode"))
            _curtain.SetFloat("_ColorMode", 0f);
        _curtain.renderQueue = (int)RenderQueue.Transparent + 20;

        _curtainGlow = new Material(glowShader) { name = "TheFloorIsLava_CurtainGlow" };
        ApplyMap(_curtainGlow, tex);
        ForceAdditive(_curtainGlow, depthWrite: false);
        ApplyColor(_curtainGlow, new Color(1.6f, 0.65f, 0.15f, 0.75f));
        _curtainGlow.renderQueue = (int)RenderQueue.Transparent + 25;

        if (!_logged)
        {
            _logged = true;
            Plugin.LogInfo(
                $"Lava materials: crust='{_shaderName}' glow='{glowShader.name}' curtain=on " +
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
