// Main-menu background lava (same HybridDeck bake as in-run) + splash text.

using TheFloorIsLava.Lava;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace TheFloorIsLava;

/// <summary>Decorates the procedural main-menu background with lava visuals and splash text.</summary>
internal sealed class MainMenuDecorator
{
    private readonly LavaField _lava;
    private readonly Config _cfg;
    private readonly MenuSplashText _splash = new();

    private bool _active;
    private Vector3 _center;
    private Scene _scene;
    private float _backgroundSearchTimer;
    private float _retryBakeAt;
    private int _retryCount;
    private GameObject? _decoratedRoot;

    public MainMenuDecorator(Config cfg)
    {
        _cfg = cfg;
        _lava = new LavaField(cfg);
    }

    public void RescaleUvs(float fromMeters, float toMeters) =>
        _lava.RescaleUvs(fromMeters, toMeters);

    public void OnGeometryLoaded(GameObject levelRoot)
    {
        if (!GameRefs.IsMenuShellActive() && !GameRefs.IsOnMainMenu())
            return;
        if (levelRoot == null)
            return;

        _scene = levelRoot.scene;
        if (!_scene.IsValid())
            return;

        LavaMaterials.InvalidateIfSpriteFallback();

        _center = ComputeLevelCenter(levelRoot);
        _active = true;
        _decoratedRoot = levelRoot;
        _retryCount = 0;
        _retryBakeAt = Time.unscaledTime + 0.25f;
        _lava.Clear();
        BakeMenuRoot(levelRoot);
        _splash.Show();
        Plugin.LogInfo(
            $"Menu lava: decorating '{levelRoot.name}' scene='{_scene.name}' " +
            $"pieces={_lava.Count} at ({_center.x:F0},{_center.y:F0},{_center.z:F0})");
    }

    public void Tick(float dt)
    {
        if (!GameRefs.IsMenuShellActive() && !GameRefs.IsOnMainMenu())
        {
            Stop();
            return;
        }

        _splash.Show();
        _splash.Tick(dt);

        if (!_active)
        {
            _backgroundSearchTimer += dt;
            if (_backgroundSearchTimer >= 0.4f)
            {
                _backgroundSearchTimer = 0f;
                TryDecorateExistingBackground();
            }
            return;
        }

        LavaMaterials.InvalidateIfSpriteFallback();
        var origin = Camera.main != null ? Camera.main.transform.position : _center;
        _lava.TickDecor(origin, dt);

        if (_decoratedRoot != null && _retryCount < 6 && Time.unscaledTime >= _retryBakeAt)
        {
            var before = _lava.Count;
            BakeMenuRoot(_decoratedRoot);
            _retryCount++;
            _retryBakeAt = Time.unscaledTime + 0.6f;
            if (_lava.Count != before)
                Plugin.LogInfo($"Menu lava: retry #{_retryCount} pieces={_lava.Count}");
        }
    }

    public void Rebake()
    {
        if (_decoratedRoot == null || !_active)
            return;
        _lava.Clear();
        BakeMenuRoot(_decoratedRoot);
        Plugin.LogInfo($"LipTune: rebaked menu lava ({_lava.Count} pieces).");
    }

    public void Stop()
    {
        if (!_active && _splash.IsHidden)
            return;

        _active = false;
        _backgroundSearchTimer = 0f;
        _decoratedRoot = null;
        _retryCount = 0;
        _lava.Clear();
        _splash.Hide();
    }

    public void Destroy()
    {
        Stop();
        _splash.Destroy();
    }

    private void BakeMenuRoot(GameObject root)
    {
        if (!_cfg.ShowVisuals.Value)
            return;

        LavaMaterials.InvalidateIfSpriteFallback();
        _lava.BakeSceneRoot(root);
        foreach (var level in root.GetComponentsInChildren<M_Level>(true))
        {
            if (level != null)
                _lava.OnLevelActivated(level);
        }
    }

    private void TryDecorateExistingBackground()
    {
        var menu = Object.FindObjectOfType<MenuManager>();
        if (menu == null)
            return;

        Transform? pick = null;
        var t = menu.transform;
        for (var i = 0; i < t.childCount; i++)
        {
            var child = t.GetChild(i);
            var n = child.name;
            if (n.IndexOf("Background", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Nest", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("MainMenu", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                pick = child;
                break;
            }
        }

        if (pick == null)
        {
            for (var i = t.childCount - 1; i >= 0; i--)
            {
                var child = t.GetChild(i).gameObject;
                if (child.GetComponentInChildren<Collider>(includeInactive: true) == null)
                    continue;
                pick = child.transform;
                break;
            }
        }

        if (pick != null)
            OnGeometryLoaded(pick.gameObject);
    }

    private static Vector3 ComputeLevelCenter(GameObject root)
    {
        var bounds = new Bounds(root.transform.position, Vector3.zero);
        var hasBounds = false;

        foreach (var renderer in root.GetComponentsInChildren<Renderer>(includeInactive: false))
        {
            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        if (!hasBounds)
        {
            foreach (var col in root.GetComponentsInChildren<Collider>(includeInactive: false))
            {
                if (!hasBounds)
                {
                    bounds = col.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(col.bounds);
                }
            }
        }

        return hasBounds ? bounds.center : root.transform.position;
    }
}

/// <summary>Minecraft-style bouncing splash line for the main menu.</summary>
internal sealed class MenuSplashText
{
    private const string SplashLine = "Now with Lava!";
    private const float BaseRotation = -45f;
    private const float FontSize = 46f;

    private GameObject? _root;
    private RectTransform? _textRt;
    private Vector2 _basePos;
    private float _time;
    private bool _hidden = true;

    public bool IsHidden => _hidden;

    public void Show()
    {
        Build();
        if (_root == null)
            return;
        _root.SetActive(true);
        _hidden = false;
    }

    public void Hide()
    {
        if (_root != null && !_hidden)
        {
            _root.SetActive(false);
            _hidden = true;
        }
    }

    public void Destroy()
    {
        if (_root != null)
            Object.Destroy(_root);
        _root = null;
        _textRt = null;
        _hidden = true;
    }

    public void Tick(float dt)
    {
        if (_textRt == null || _hidden)
            return;

        _time += dt;
        var bounce = Mathf.Sin(_time * 2.8f);
        var wobble = Mathf.Sin(_time * 1.65f + 0.4f);
        var scale = 1f + bounce * 0.09f;

        _textRt.localScale = Vector3.one * scale;
        _textRt.localRotation = Quaternion.Euler(0f, 0f, BaseRotation + wobble * 3.5f);
        _textRt.anchoredPosition = _basePos + new Vector2(wobble * 5f, bounce * 6f);
    }

    private void Build()
    {
        if (_root != null)
            return;

        _root = new GameObject("TheFloorIsLava_MenuSplash");
        Object.DontDestroyOnLoad(_root);

        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50000;

        var scaler = _root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        var textGo = new GameObject("Splash");
        textGo.transform.SetParent(_root.transform, false);
        _textRt = textGo.AddComponent<RectTransform>();
        ConfigureSplashRect(_textRt);

        var shadowGo = new GameObject("Shadow");
        shadowGo.transform.SetParent(_textRt, false);
        var shadowRt = shadowGo.AddComponent<RectTransform>();
        shadowRt.anchorMin = Vector2.zero;
        shadowRt.anchorMax = Vector2.one;
        shadowRt.offsetMin = Vector2.zero;
        shadowRt.offsetMax = Vector2.zero;
        shadowRt.anchoredPosition = new Vector2(3f, -3f);
        var shadow = shadowGo.AddComponent<Text>();
        shadow.font = font;
        shadow.text = SplashLine;
        shadow.fontSize = Mathf.RoundToInt(FontSize);
        shadow.fontStyle = FontStyle.Bold;
        shadow.alignment = TextAnchor.MiddleCenter;
        shadow.color = new Color(0.12f, 0.04f, 0f, 0.85f);
        shadow.horizontalOverflow = HorizontalWrapMode.Overflow;
        shadow.verticalOverflow = VerticalWrapMode.Overflow;
        shadow.raycastTarget = false;

        var labelGo = new GameObject("Label");
        labelGo.transform.SetParent(_textRt, false);
        var labelRt = labelGo.AddComponent<RectTransform>();
        labelRt.anchorMin = Vector2.zero;
        labelRt.anchorMax = Vector2.one;
        labelRt.offsetMin = Vector2.zero;
        labelRt.offsetMax = Vector2.zero;
        var text = labelGo.AddComponent<Text>();
        text.font = font;
        text.text = SplashLine;
        text.fontSize = Mathf.RoundToInt(FontSize);
        text.fontStyle = FontStyle.Bold;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = new Color(1f, 0.97f, 0.33f, 1f);
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;

        _root.SetActive(false);
        _hidden = true;
    }

    private void ConfigureSplashRect(RectTransform rt)
    {
        rt.anchorMin = new Vector2(0.75f, 0.5f);
        rt.anchorMax = new Vector2(0.75f, 0.75f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(520f, 120f);
        _basePos = new Vector2(0f, 30f);
        rt.anchoredPosition = _basePos;
        rt.localRotation = Quaternion.Euler(0f, 0f, BaseRotation);
    }
}
