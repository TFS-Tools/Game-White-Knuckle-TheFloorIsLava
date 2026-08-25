// Heat bar fill: baked yellow/orange noise tile + infinite horizontal UV scroll.

using UnityEngine;
using UnityEngine.UI;

namespace TheFloorIsLava;

/// <summary>Drives a scrolling heat-fill texture and horizontal fill amount.</summary>
internal sealed class HeatBarFillEffect : MonoBehaviour
{
    private Image? _image;
    private Material? _material;
    private float _fill;

    private void Awake()
    {
        _image = GetComponent<Image>();
        if (_image == null)
            return;

        HeatBarPattern.EnsureBaked();

        _image.color = Color.white;
        _image.preserveAspect = false;
        _image.sprite = HeatBarPattern.Sprite;
        _image.type = Image.Type.Filled;
        _image.fillMethod = Image.FillMethod.Horizontal;
        _image.fillOrigin = (int)Image.OriginHorizontal.Left;
        _image.fillAmount = 0f;

        var shader = Shader.Find("UI/Default") ?? Shader.Find("Sprites/Default");
        if (shader != null)
        {
            _material = new Material(shader) { name = "TheFloorIsLava_HeatFillMat" };
            _material.mainTexture = HeatBarPattern.Texture;
            _image.material = _material;
        }
    }

    private void Update()
    {
        if (_image == null)
            return;

        if (_material != null)
            HeatBarPattern.ApplyScroll(_material);
        _image.fillAmount = _fill;
    }

    public void SetFill(float fill)
    {
        _fill = Mathf.Clamp01(fill);
        if (_image != null)
            _image.fillAmount = _fill;
    }

    private void OnDestroy()
    {
        if (_material != null)
            Destroy(_material);
    }
}

/// <summary>Shared baked heat pattern and scroll state for HUD + 3D prop face.</summary>
internal static class HeatBarPattern
{
    public const int TileWidth = 512;
    public const int TileHeight = 32;
    private const float ScrollSpeed = 0.32f;

    private static readonly Color Yellow = new(1f, 0.86f, 0.14f, 1f);
    private static readonly Color Orange = new(1f, 0.38f, 0.02f, 1f);
    private static readonly Color Hot = new(1f, 0.92f, 0.45f, 1f);

    private static Texture2D? _texture;
    private static Sprite? _sprite;
    private static float _scroll;

    public static Texture2D Texture
    {
        get
        {
            EnsureBaked();
            return _texture!;
        }
    }

    public static Sprite Sprite
    {
        get
        {
            EnsureBaked();
            return _sprite!;
        }
    }

    public static void EnsureBaked()
    {
        if (_texture != null)
            return;

        _texture = new Texture2D(TileWidth, TileHeight, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            name = "TheFloorIsLava_HeatTile"
        };
        BakeTile(_texture);

        _sprite = Sprite.Create(
            _texture,
            new Rect(0f, 0f, TileWidth, TileHeight),
            new Vector2(0.5f, 0.5f),
            100f);
        _sprite.name = "TheFloorIsLava_HeatTileSprite";
    }

    public static void Advance(float dt) => _scroll = Mathf.Repeat(_scroll + dt * ScrollSpeed, 1f);

    public static void ApplyScroll(Material mat)
    {
        if (mat == null)
            return;
        var offset = new Vector2(_scroll, 0f);
        mat.mainTextureOffset = offset;
        if (mat.HasProperty("_BaseMap"))
            mat.SetTextureOffset("_BaseMap", offset);
    }

    public static Material CreateWorldFaceMaterial()
    {
        EnsureBaked();

        Shader? shader = null;
        foreach (var name in new[]
                 {
                     "Universal Render Pipeline/Unlit",
                     "Unlit/Texture",
                     "Sprites/Default",
                 })
        {
            shader = Shader.Find(name);
            if (shader != null)
                break;
        }

        shader ??= Shader.Find("Hidden/InternalErrorShader")!;

        var mat = new Material(shader) { name = "TheFloorIsLava_HeatFace3D" };
        mat.mainTexture = _texture;
        if (mat.HasProperty("_BaseMap"))
            mat.SetTexture("_BaseMap", _texture);
        mat.color = Color.white;
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", Color.white);
        if (mat.HasProperty("_Surface"))
            mat.SetFloat("_Surface", 0f);
        if (mat.HasProperty("_AlphaClip"))
            mat.SetFloat("_AlphaClip", 0f);
        mat.DisableKeyword("_ALPHATEST_ON");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
        ApplyScroll(mat);
        return mat;
    }

    private static void BakeTile(Texture2D tex)
    {
        var w = tex.width;
        var h = tex.height;
        var pixels = new Color[w * h];

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var uvx = (x + 0.5f) / w;
                var uvy = (y + 0.5f) / h;

                var cloudP = new Vector2(uvx * 5.5f, uvy * 3.2f);
                var warp = Fbm(cloudP * 0.65f + new Vector2(2.7f, 0f));
                var cloud = Fbm(cloudP + new Vector2(warp * 1.8f, warp * 1.4f));
                cloud = SmoothStep(0.32f, 0.72f, cloud);

                var boltP = new Vector2(uvx * 22f, uvy * 7f);
                var n1 = Noise(boltP.x, boltP.y);
                var n2 = Noise(boltP.x * 1.9f + 4.2f, boltP.y * 1.9f + 1.1f);
                var ridge = 1f - Mathf.Abs(n1 * 2f - 1f);
                ridge = Mathf.Pow(Mathf.Max(ridge, 0f), 10f);
                ridge *= SmoothStep(0.45f, 0.85f, n2);

                var flicker = 0.7f + 0.3f * Mathf.Sin(uvx * Mathf.PI * 12f + cloud * 8f);
                var cloudAmt = cloud * 0.9f * flicker;
                var boltAmt = ridge * (0.85f + 0.15f * Mathf.Sin(uvx * Mathf.PI * 40f));

                var c = Color.Lerp(Yellow, Orange, Mathf.Clamp01(cloudAmt));
                c = Color.Lerp(c, Hot, Mathf.Clamp01(boltAmt));
                pixels[y * w + x] = c;
            }
        }

        tex.SetPixels(pixels);
        tex.Apply(false, true);
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private static float Hash21(float x, float y)
    {
        return Mathf.Repeat(Mathf.Sin(x * 12.9898f + y * 78.233f) * 43758.5453f, 1f);
    }

    private static float Noise(float x, float y)
    {
        var ix = Mathf.Floor(x);
        var iy = Mathf.Floor(y);
        var fx = x - ix;
        var fy = y - iy;
        var ux = fx * fx * (3f - 2f * fx);
        var uy = fy * fy * (3f - 2f * fy);

        var a = Hash21(ix, iy);
        var b = Hash21(ix + 1f, iy);
        var c = Hash21(ix, iy + 1f);
        var d = Hash21(ix + 1f, iy + 1f);
        return Mathf.Lerp(Mathf.Lerp(a, b, ux), Mathf.Lerp(c, d, ux), uy);
    }

    private static float Fbm(Vector2 p)
    {
        var v = 0f;
        var amp = 0.5f;
        var pos = p;
        for (var i = 0; i < 4; i++)
        {
            v += Noise(pos.x, pos.y) * amp;
            pos *= 2.07f;
            amp *= 0.5f;
        }

        return v;
    }
}

/// <summary>Legacy alias for easter-egg 3D face material.</summary>
internal static class HeatBarShaders
{
    public static Material CreateWorldFaceMaterial() => HeatBarPattern.CreateWorldFaceMaterial();
}
