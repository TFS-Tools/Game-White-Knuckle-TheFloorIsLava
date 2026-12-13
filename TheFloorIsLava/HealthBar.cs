// Dual HUD: Minecraft-style hearts over a lava-heat bar.

using UnityEngine;
using UnityEngine.UI;

namespace TheFloorIsLava;

/// <summary>Bottom-center HUD with hearts layered on a heat bar.</summary>
internal sealed class HealthBar
{
    private const int HeartSlots = 10;
    private const float HeartSize = 18f;
    private const float HeartSpacing = 1f;
    private const float HeatBarWidth = 280f;
    private const float HeatBarHeight = 28f;
    private const float BottomMargin = 16f;
    private const float BorderThickness = 3f;

    private GameObject? _root;
    private GameObject? _heartsRoot;
    private RectTransform? _heatContainer;
    private CanvasGroup? _heatGroup;
    private Image? _heatFill;
    private Image? _resistFill;
    private HeatBarFillEffect? _heatFillEffect;
    private readonly Image[] _heartFull = new Image[HeartSlots];
    private readonly Image[] _heartHalf = new Image[HeartSlots];
    private readonly Image[] _heartEmpty = new Image[HeartSlots];
    private bool _hidden;
    private bool _heatBarRemoved;

    public RectTransform? Container => _heatContainer;
    public CanvasGroup? Group => _heatGroup;

    /// <summary>Shared heat fill material factory for HUD and easter-egg prop.</summary>
    public static Material HeatFaceMaterial => HeatBarShaders.CreateWorldFaceMaterial();

    /// <summary>Update hearts and optionally the heat bar (fills as heat damage accumulates).</summary>
    public void Show(ENT_Player player, float heatCurrent, float heatMax, bool showHeatBar = true, float heartDisplayMax = 0f)
    {
        Build();
        if (_root == null)
            return;
        if (_hidden)
        {
            _root.SetActive(true);
            _hidden = false;
        }

        if (_heartsRoot != null)
            _heartsRoot.SetActive(true);

        var hp = GameRefs.GetPlayerHealth(player);
        var maxHp = heartDisplayMax > 0f
            ? heartDisplayMax
            : GameRefs.GetPlayerMaxHealth(player);
        maxHp = Mathf.Max(maxHp, hp, 1f);
        UpdateHearts(hp, maxHp);

        if (_heatFill == null || _heatContainer == null || _heatBarRemoved)
            return;

        var heatOn = showHeatBar && !_heatBarRemoved;
        _heatContainer.gameObject.SetActive(heatOn);
        if (!heatOn)
            return;

        // Hearts are player health. The bar behind them is remaining lava resistance.
        var resist = heatMax > 0f ? Mathf.Clamp01(heatCurrent / heatMax) : 0f;
        _heatFillEffect?.SetFill(resist);
    }

    public void Hide()
    {
        if (_root != null && !_hidden)
        {
            _root.SetActive(false);
            _hidden = true;
        }
    }

    /// <summary>Permanently remove the heat bar after the easter egg (hearts stay).</summary>
    public void HideHeatBar()
    {
        _heatBarRemoved = true;
        if (_heatContainer != null)
            _heatContainer.gameObject.SetActive(false);
    }

    public void Destroy()
    {
        if (_root != null)
            Object.Destroy(_root);
        _root = null;
        _heartsRoot = null;
        _heatContainer = null;
        _heatGroup = null;
        _heatFill = null;
        _resistFill = null;
        _heatFillEffect = null;
        _hidden = false;
        _heatBarRemoved = false;
    }

    /// <summary>Restore the heat bar for a new run.</summary>
    public void RestoreHeatBar()
    {
        _heatBarRemoved = false;
        if (_heatContainer == null)
            return;
        _heatContainer.gameObject.SetActive(true);
        ResetTransform();
        _heatFillEffect?.SetFill(0f);
    }

    /// <summary>Restore heat bar transform after the easter-egg rip animation.</summary>
    public void ResetTransform()
    {
        if (_heatContainer != null)
        {
            _heatContainer.anchoredPosition = new Vector2(0f, BottomMargin);
            _heatContainer.localScale = Vector3.one;
            _heatContainer.localRotation = Quaternion.identity;
        }
        if (_heatGroup != null)
            _heatGroup.alpha = 1f;
    }

    private void UpdateHearts(float hp, float maxHp)
    {
        maxHp = Mathf.Max(1f, maxHp);
        hp = Mathf.Clamp(hp, 0f, maxHp);
        var slotSize = maxHp / HeartSlots;

        for (var i = 0; i < HeartSlots; i++)
        {
            var remaining = hp - i * slotSize;
            var full = _heartFull[i];
            var half = _heartHalf[i];
            var empty = _heartEmpty[i];
            if (full == null || half == null || empty == null)
                continue;

            if (remaining >= slotSize)
            {
                full.enabled = true;
                half.enabled = false;
                empty.enabled = false;
            }
            else if (remaining >= slotSize * 0.5f)
            {
                full.enabled = false;
                half.enabled = true;
                empty.enabled = true;
            }
            else
            {
                full.enabled = false;
                half.enabled = false;
                empty.enabled = true;
            }
        }
    }

    private void Build()
    {
        if (_root != null)
            return;

        _root = new GameObject("TheFloorIsLava_HealthUI");
        Object.DontDestroyOnLoad(_root);

        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 9500;
        var scaler = _root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;

        var heartFull = HudArt.HeartFullSprite();
        var heartHalf = HudArt.HeartHalfSprite();
        var heartEmpty = HudArt.HeartEmptySprite();
        var white = HudArt.WhiteSprite();

        var container = new GameObject("HeatBar");
        container.transform.SetParent(_root.transform, false);
        _heatContainer = container.AddComponent<RectTransform>();
        _heatContainer.anchorMin = new Vector2(0.5f, 0f);
        _heatContainer.anchorMax = new Vector2(0.5f, 0f);
        _heatContainer.pivot = new Vector2(0.5f, 0f);
        _heatContainer.sizeDelta = new Vector2(HeatBarWidth, HeatBarHeight);
        _heatContainer.anchoredPosition = new Vector2(0f, BottomMargin);
        _heatGroup = container.AddComponent<CanvasGroup>();
        _heatGroup.alpha = 1f;

        var border = new GameObject("Border");
        border.transform.SetParent(container.transform, false);
        var borderR = border.AddComponent<RectTransform>();
        borderR.anchorMin = Vector2.zero;
        borderR.anchorMax = Vector2.one;
        borderR.offsetMin = Vector2.zero;
        borderR.offsetMax = Vector2.zero;
        var borderImg = border.AddComponent<Image>();
        borderImg.sprite = white;
        borderImg.color = new Color(0.78f, 0.80f, 0.84f, 1f);

        var inner = new GameObject("Inner");
        inner.transform.SetParent(border.transform, false);
        var innerR = inner.AddComponent<RectTransform>();
        innerR.anchorMin = Vector2.zero;
        innerR.anchorMax = Vector2.one;
        innerR.offsetMin = new Vector2(BorderThickness, BorderThickness);
        innerR.offsetMax = new Vector2(-BorderThickness, -BorderThickness);
        var innerImg = inner.AddComponent<Image>();
        innerImg.sprite = white;
        innerImg.color = new Color(0.12f, 0.09f, 0.06f, 0.95f);

        var fillGo = new GameObject("Fill");
        fillGo.transform.SetParent(inner.transform, false);
        var fillR = fillGo.AddComponent<RectTransform>();
        fillR.anchorMin = Vector2.zero;
        fillR.anchorMax = Vector2.one;
        fillR.offsetMin = Vector2.zero;
        fillR.offsetMax = Vector2.zero;
        _heatFill = fillGo.AddComponent<Image>();
        _heatFillEffect = fillGo.AddComponent<HeatBarFillEffect>();
        _heatFillEffect.SetFill(1f);

        var resistGo = new GameObject("HeatResistance");
        resistGo.transform.SetParent(inner.transform, false);
        var resistR = resistGo.AddComponent<RectTransform>();
        resistR.anchorMin = new Vector2(0f, 1f);
        resistR.anchorMax = new Vector2(1f, 1f);
        resistR.pivot = new Vector2(0.5f, 1f);
        resistR.sizeDelta = new Vector2(0f, 5f);
        resistR.anchoredPosition = Vector2.zero;
        _resistFill = resistGo.AddComponent<Image>();
        _resistFill.sprite = white;
        _resistFill.color = new Color(1f, 0.72f, 0.2f, 0.95f);
        _resistFill.type = Image.Type.Filled;
        _resistFill.fillMethod = Image.FillMethod.Horizontal;
        _resistFill.fillOrigin = (int)Image.OriginHorizontal.Left;
        _resistFill.fillAmount = 1f;
        _resistFill.raycastTarget = false;
        _resistFill.gameObject.SetActive(false);

        var heartsWidth = HeartSlots * HeartSize + (HeartSlots - 1) * HeartSpacing;
        _heartsRoot = new GameObject("Hearts");
        _heartsRoot.transform.SetParent(_root.transform, false);
        var heartsRect = _heartsRoot.AddComponent<RectTransform>();
        heartsRect.anchorMin = new Vector2(0.5f, 0f);
        heartsRect.anchorMax = new Vector2(0.5f, 0f);
        heartsRect.pivot = new Vector2(0.5f, 0.5f);
        heartsRect.sizeDelta = new Vector2(heartsWidth, HeartSize);
        heartsRect.anchoredPosition = new Vector2(0f, BottomMargin + HeatBarHeight * 0.5f);

        for (var i = 0; i < HeartSlots; i++)
        {
            var x = -heartsWidth * 0.5f + i * (HeartSize + HeartSpacing) + HeartSize * 0.5f;
            _heartEmpty[i] = CreateHeartIcon(_heartsRoot.transform, heartEmpty, x);
            _heartHalf[i] = CreateHeartIcon(_heartsRoot.transform, heartHalf, x);
            _heartFull[i] = CreateHeartIcon(_heartsRoot.transform, heartFull, x);
            _heartHalf[i].enabled = false;
            _heartFull[i].enabled = false;
        }
    }

    private static Image CreateHeartIcon(Transform parent, Sprite sprite, float x)
    {
        var go = new GameObject("Heart");
        go.transform.SetParent(parent, false);
        var rect = go.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(HeartSize, HeartSize);
        rect.anchoredPosition = new Vector2(x, 0f);
        var img = go.AddComponent<Image>();
        img.sprite = sprite;
        img.color = Color.white;
        img.raycastTarget = false;
        return img;
    }
}

/// <summary>Procedural HUD sprites: Minecraft hearts.</summary>
internal static class HudArt
{
    private static Sprite? _white;
    private static Sprite? _heartFull;
    private static Sprite? _heartHalf;
    private static Sprite? _heartEmpty;

    public static Sprite WhiteSprite()
    {
        if (_white != null)
            return _white;
        var t = new Texture2D(1, 1) { name = "TheFloorIsLava_WhitePixel" };
        t.SetPixel(0, 0, Color.white);
        t.Apply();
        _white = Sprite.Create(t, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f));
        return _white;
    }

    public static Sprite HeartFullSprite()
    {
        if (_heartFull != null)
            return _heartFull;
        _heartFull = BuildHeartSprite(HudArtKind.Full);
        return _heartFull;
    }

    public static Sprite HeartHalfSprite()
    {
        if (_heartHalf != null)
            return _heartHalf;
        _heartHalf = BuildHeartSprite(HudArtKind.Half);
        return _heartHalf;
    }

    public static Sprite HeartEmptySprite()
    {
        if (_heartEmpty != null)
            return _heartEmpty;
        _heartEmpty = BuildHeartSprite(HudArtKind.Empty);
        return _heartEmpty;
    }

    private enum HudArtKind { Full, Half, Empty }

    private static Sprite BuildHeartSprite(HudArtKind kind)
    {
        const int w = 9;
        const int h = 9;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            name = $"TheFloorIsLava_Heart_{kind}"
        };

        var clear = new Color(0f, 0f, 0f, 0f);
        var red = new Color(1f, 0f, 0f, 1f);
        var redDark = new Color(0.45f, 0f, 0f, 1f);
        var redHi = new Color(1f, 0.45f, 0.45f, 1f);
        var outline = new Color(0.22f, 0.22f, 0.22f, 1f);
        var emptyInner = new Color(0.10f, 0.10f, 0.10f, 1f);

        // Minecraft-style 9x9 heart masks (row 0 = top).
        var fullMask = new bool[,]
        {
            { false,false,true,true,false,true,true,false,false },
            { false,true,true,true,true,true,true,true,false },
            { false,true,true,true,true,true,true,true,false },
            { false,true,true,true,true,true,true,true,false },
            { false,false,true,true,true,true,true,false,false },
            { false,false,false,true,true,true,false,false,false },
            { false,false,false,false,true,true,false,false,false },
            { false,false,false,false,false,true,false,false,false },
            { false,false,false,false,false,false,false,false,false },
        };

        var outlineMask = new bool[,]
        {
            { false,false,true,false,true,false,true,false,false },
            { false,true,false,false,false,false,false,true,false },
            { false,true,false,false,false,false,false,true,false },
            { false,true,false,false,false,false,false,true,false },
            { false,false,true,false,false,false,true,false,false },
            { false,false,false,true,false,true,false,false,false },
            { false,false,false,false,true,true,false,false,false },
            { false,false,false,false,false,true,false,false,false },
            { false,false,false,false,false,false,false,false,false },
        };

        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
            t.SetPixel(x, h - 1 - y, clear);

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var py = h - 1 - y;
                var isFull = fullMask[y, x];
                var isOutline = outlineMask[y, x];
                switch (kind)
                {
                    case HudArtKind.Full when isFull:
                        t.SetPixel(x, py, x <= 3 ? redHi : red);
                        break;
                    case HudArtKind.Full when isOutline:
                        t.SetPixel(x, py, redDark);
                        break;
                    case HudArtKind.Half when isFull && x <= 4:
                        t.SetPixel(x, py, x <= 2 ? redHi : red);
                        break;
                    case HudArtKind.Half when isOutline || (isFull && x > 4):
                        t.SetPixel(x, py, isFull && x > 4 ? emptyInner : outline);
                        break;
                    case HudArtKind.Empty when isOutline:
                        t.SetPixel(x, py, outline);
                        break;
                    case HudArtKind.Empty when isFull:
                        t.SetPixel(x, py, emptyInner);
                        break;
                }
            }
        }

        t.Apply();
        return Sprite.Create(t, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 9f);
    }
}
