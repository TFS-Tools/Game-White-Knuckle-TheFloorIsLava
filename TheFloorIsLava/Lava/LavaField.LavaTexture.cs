// Single seamless magma albedo — contrast + base alpha baked at load.

using System.IO;
using BepInEx;
using UnityEngine;

namespace TheFloorIsLava.Lava;

internal static class LavaTexture
{
    private const string FileName = "01_seamless_magma.png";
    private const float MidtoneDarken = 0.22f; // visible midtone crush; highlights kept
    private static float _baseAlpha = 0.95f;   // 5% transparent by default

    /// <summary>Material opacity (1 − LavaTranslucency). Texture stays opaque; this is the only see-through.</summary>
    public static float BaseAlpha
    {
        get => _baseAlpha;
        set => _baseAlpha = Mathf.Clamp(value, 0.05f, 1f);
    }

    private static Texture2D? _active;
    private static Texture2D? _drip;
    private static bool _loaded;

    /// <summary>One full texture cycle spans this many world meters (larger = bigger pattern).</summary>
    public static float MetersPerTile { get; set; } = 40f;

    public static float PreferredWorldScale => 1f / Mathf.Max(8f, MetersPerTile);

    /// <summary>World XZ → UV. Scale is baked into UVs because Sprites/Default ignores material ST.</summary>
    public static Vector2 WorldToUv(float worldX, float worldZ)
    {
        var k = 1f / Mathf.Max(8f, MetersPerTile);
        return new Vector2(worldX * k, worldZ * k);
    }

    public static string Label => "seamless istock swirl";

    public static Texture2D Base() => Crust();

    public static Texture2D Crust()
    {
        Ensure();
        return _active!;
    }

    public static Texture2D DripStrip()
    {
        if (_drip != null)
            return _drip;

        const int w = 32, h = 64;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false)
        {
            name = "TheFloorIsLava_DripStrip",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        var glowCore = new Color(1.00f, 0.82f, 0.28f);
        var glowFaint = new Color(0.5f, 0.1f, 0.02f);
        for (var y = 0; y < h; y++)
        {
            var t = y / (float)(h - 1);
            var heat = Color.Lerp(glowCore, glowFaint, t);
            for (var x = 0; x < w; x++)
            {
                var u = x / (float)(w - 1);
                var edge = 1f - Mathf.Abs(u - 0.5f) * 2f;
                edge = Mathf.SmoothStep(0f, 1f, edge);
                var mottle = Mathf.PerlinNoise(x * 0.3f, y * 0.18f) * 0.22f;
                tex.SetPixel(x, y, new Color(
                    Mathf.Clamp01(heat.r - mottle),
                    Mathf.Clamp01(heat.g - mottle * 1.1f),
                    Mathf.Clamp01(heat.b - mottle * 0.9f),
                    edge * Mathf.Lerp(0.95f, 0f, t)));
            }
        }

        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        _drip = tex;
        return _drip;
    }

    public static void ForceReload()
    {
        _loaded = false;
        if (_active != null)
        {
            Object.Destroy(_active);
            _active = null;
        }
        if (_drip != null)
        {
            Object.Destroy(_drip);
            _drip = null;
        }
        Ensure();
    }

    private static void Ensure()
    {
        if (_loaded && _active != null)
            return;

        _loaded = true;
        var tex = LoadFile(FileName);
        if (tex == null)
        {
            Plugin.LogInfo("Lava texture: missing seamless PNG — using solid fallback.");
            tex = MakeFallback();
        }

        _active = tex;
        Plugin.LogInfo($"Lava texture: '{Label}' {tex.width}x{tex.height} (darken midtones, opaque albedo).");
    }

    private static Texture2D? LoadFile(string fileName)
    {
        try
        {
            var path = ResolvePath(fileName);
            if (path == null || !File.Exists(path))
            {
                Plugin.LogInfo($"Lava texture: missing file '{fileName}'.");
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true)
            {
                name = "TheFloorIsLava_Magma",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };
            if (!ImageConversion.LoadImage(tex, bytes, markNonReadable: false))
            {
                Object.Destroy(tex);
                return null;
            }

            ApplyLook(tex);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }
        catch (System.Exception e)
        {
            Plugin.LogInfo($"Lava texture load: {e.Message}");
            return null;
        }
    }

    private static void ApplyLook(Texture2D tex)
    {
        var pix = tex.GetPixels();
        var keep = 1f - MidtoneDarken;
        for (var i = 0; i < pix.Length; i++)
        {
            var c = pix[i];
            var bri = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            // Midtones/crust darken; yellow-hot highlights stay.
            var highlight = Mathf.SmoothStep(0.58f, 0.90f, bri);
            var m = Mathf.Lerp(keep, 1f, highlight);
            c.r *= m;
            c.g *= m;
            c.b *= m;
            c.a = 1f; // opacity comes from material (LavaTranslucency), not the albedo
            pix[i] = c;
        }

        tex.SetPixels(pix);
    }

    private static Texture2D MakeFallback()
    {
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
        {
            name = "TheFloorIsLava_Fallback",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
        };
        var c = new Color(0.85f, 0.25f, 0.04f, 1f);
        var pix = new Color[16];
        for (var i = 0; i < 16; i++)
            pix[i] = c;
        tex.SetPixels(pix);
        tex.Apply(false, true);
        return tex;
    }

    private static string? ResolvePath(string fileName)
    {
        var p = Path.Combine(Paths.PluginPath, "TheFloorIsLava", "Textures", fileName);
        if (File.Exists(p))
            return p;
        p = Path.Combine(Paths.PluginPath, "Textures", "Lava", fileName);
        if (File.Exists(p))
            return p;
        var asm = typeof(LavaTexture).Assembly.Location;
        if (!string.IsNullOrEmpty(asm))
        {
            var dir = Path.GetDirectoryName(asm);
            if (dir != null)
            {
                p = Path.Combine(dir, "Textures", "Lava", fileName);
                if (File.Exists(p))
                    return p;
            }
        }

        return null;
    }
}
