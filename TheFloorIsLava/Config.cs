// BepInEx configuration bindings for balance, lava, fanning, and debug options.

using BepInEx.Configuration;

namespace TheFloorIsLava;

/// <summary>Typed accessors for all mod settings in the BepInEx config file.</summary>
internal sealed class Config
{
    public ConfigEntry<float> MaxHealth { get; }
    public ConfigEntry<float> LavaDps { get; }
    public ConfigEntry<float> HealthRegen { get; }
    public ConfigEntry<float> HealthRegenDelay { get; }
    public ConfigEntry<float> GripRegen { get; }

    public ConfigEntry<float> MaxTiltDegrees { get; }
    public ConfigEntry<float> LavaSpacing { get; }
    public ConfigEntry<int> MaxZones { get; }
    public ConfigEntry<float> WorldScanInterval { get; }
    public ConfigEntry<float> WorldScanHorizRange { get; }
    public ConfigEntry<float> WorldScanVertRange { get; }
    public ConfigEntry<float> TouchDistance { get; }
    public ConfigEntry<float> VerticalAbove { get; }
    public ConfigEntry<float> VerticalBelow { get; }
    public ConfigEntry<bool> ShowVisuals { get; }
    public ConfigEntry<float> VisualScale { get; }
    public ConfigEntry<float> DensityMin { get; }
    public ConfigEntry<float> NoiseScale { get; }
    public ConfigEntry<float> LavaHeightVariance { get; }
    public ConfigEntry<float> LavaShapeJitter { get; }
    public ConfigEntry<float> LavaScaleJitter { get; }
    public ConfigEntry<float> LavaEmissionStrength { get; }
    public ConfigEntry<float> LavaTranslucency { get; }
    public ConfigEntry<bool> LavaDrips { get; }
    public ConfigEntry<float> LavaDripMaxLength { get; }
    public ConfigEntry<float> LavaDripStubLength { get; }
    public ConfigEntry<float> LavaDripMaxWorldY { get; }
    public ConfigEntry<float> LavaDripHeightMargin { get; }
    public ConfigEntry<float> ThinFloorThreshold { get; }
    public ConfigEntry<float> RenderDistance { get; }
    public ConfigEntry<float> SurfaceGridStep { get; }
    public ConfigEntry<float> SurfaceInfluenceRadius { get; }
    public ConfigEntry<float> TextureWorldScale { get; }
    public ConfigEntry<float> LODUpdateInterval { get; }

    public ConfigEntry<bool> EasterEggEnabled { get; }
    public ConfigEntry<float> EasterEggHoldDuration { get; }
    public ConfigEntry<float> EasterEggLookDownThreshold { get; }
    public ConfigEntry<float> EasterEggAnimDuration { get; }

    public ConfigEntry<bool> FanningEnabled { get; }
    public ConfigEntry<int> FanningActivationCycles { get; }
    public ConfigEntry<float> FanningCoolPerCycleSingle { get; }
    public ConfigEntry<float> FanningCoolPerCycleBoth { get; }
    public ConfigEntry<float> FanningFullCoolStaminaFraction { get; }
    public ConfigEntry<float> FanningSpotRadius { get; }
    public ConfigEntry<float> FanningSpotMergeRadius { get; }
    public ConfigEntry<int> FanningSpotMaxCount { get; }
    public ConfigEntry<float> FanningHeatRecoveryDelay { get; }
    public ConfigEntry<float> FanningHeatRecoveryTime { get; }
    public ConfigEntry<float> FanningBothHandsSyncWindow { get; }
    public ConfigEntry<float> FanningSpotLookupPadding { get; }
    public ConfigEntry<float> FanningSpotLookupMergeFactor { get; }
    public ConfigEntry<float> FanningFullyCooledThreshold { get; }
    public ConfigEntry<float> FanningRecentCoolWindow { get; }

    public ConfigEntry<bool> DebugLog { get; }
    public ConfigEntry<bool> RunTraceEnabled { get; }
    public ConfigEntry<bool> BakeVerbose { get; }
    public ConfigEntry<bool> ColorizeSurfaces { get; }
    public ConfigEntry<bool> AutoScore { get; }
    public ConfigEntry<bool> AutoTest { get; }
    public ConfigEntry<bool> AutoTestQuit { get; }

    // Live lip curtain tuning (F5+ hotkeys when LipTuneHotkeys is on).
    public ConfigEntry<bool> LipTuneHotkeys { get; }
    public ConfigEntry<bool> LipEnabled { get; }
    public ConfigEntry<float> LipSeam { get; }
    public ConfigEntry<float> LipOutRadius { get; }
    public ConfigEntry<float> LipDownRadius { get; }
    public ConfigEntry<float> LipDeckInset { get; }
    public ConfigEntry<float> LipEdgePush { get; }
    public ConfigEntry<float> LipYOffset { get; }
    public ConfigEntry<int> LipProfileSegs { get; }
    public ConfigEntry<int> LipCornerArc { get; }
    public ConfigEntry<float> LipEndAlpha { get; }
    public ConfigEntry<float> LipOutScale { get; }
    public ConfigEntry<float> LipDownScale { get; }
    public ConfigEntry<bool> LipBakeIntoFloor { get; }
    public ConfigEntry<bool> LipMergeNeighbors { get; }
    public ConfigEntry<float> LipMergeBandHeight { get; }
    public ConfigEntry<float> LipMergeStep { get; }
    public ConfigEntry<float> LipMergeBridge { get; }

    public Config(ConfigFile file)
    {
        MaxHealth = file.Bind("Balance", "MaxHealth", 100f, "Maximum heat resistance (absorbs lava before player HP).");
        LavaDps = file.Bind("Balance", "LavaDamagePerSecond", 7.5f, "Heat/player damage per second on hot lava.");
        HealthRegen = file.Bind("Balance", "HealthRegenPerSecond", 10f, "Heat resistance regen per second after delay.");
        HealthRegenDelay = file.Bind("Balance", "HealthRegenDelay", 2f, "Seconds without lava damage before heat regen.");
        GripRegen = file.Bind("Balance", "GripRegenPerSecond", 0.4f, "Hand stamina regen per second while on lava.");

        MaxTiltDegrees = file.Bind("Lava", "MaxTiltDegrees", 35f, "Max upward floor tilt in degrees (pipes/ramps need ~35).");
        LavaSpacing = file.Bind("Lava", "Spacing", 1.6f, "Distance between lava zone centers.");
        MaxZones = file.Bind("Lava", "MaxZones", 12000, "Maximum lava zones at once.");
        WorldScanInterval = file.Bind("Lava", "WorldScanInterval", 1.0f, "Seconds between world scans.");
        WorldScanHorizRange = file.Bind("Lava", "WorldScanHorizRange", 80f, "Horizontal scan range around player.");
        WorldScanVertRange = file.Bind("Lava", "WorldScanVertRange", 60f, "Vertical scan range around player.");
        TouchDistance = file.Bind("Lava", "TouchDistance", 1.4f, "Horizontal leniency for standing on lava.");
        VerticalAbove = file.Bind("Lava", "VerticalAbove", 0.45f, "Max feet height above a zone.");
        VerticalBelow = file.Bind("Lava", "VerticalBelow", 0.25f, "Max feet height below a zone.");
        ShowVisuals = file.Bind("Lava", "ShowVisuals", true, "Show lava meshes.");
        VisualScale = file.Bind("Lava", "VisualScale", 1.0f, "Lava zone radius multiplier.");
        DensityMin = file.Bind("Lava", "DensityMin", 0.32f, "Noise floor for patch coverage [0..1].");
        NoiseScale = file.Bind("Lava", "NoiseScale", 0.18f, "Density noise frequency.");
        LavaHeightVariance = file.Bind("Lava", "LavaHeightVariance", 0.07f, "Max mesh dome height in meters.");
        LavaShapeJitter = file.Bind("Lava", "LavaShapeJitter", 0.4f, "Patch edge irregularity [0..1].");
        LavaScaleJitter = file.Bind("Lava", "LavaScaleJitter", 0.25f, "Per-zone radius variation fraction.");
        LavaEmissionStrength = file.Bind("Lava", "LavaEmissionStrength", 0.48f, "Glow brightness multiplier.");
        LavaTranslucency = file.Bind("Lava", "LavaTranslucency", 0.05f,
            "See-through amount [0..1]. 0.05 = 5% transparent (95% opaque). Sole opacity for floors and ledges.");
        LavaDrips = file.Bind("Lava", "LavaDrips", false,
            "Legacy separate drip ribbons. Off — ledge hangs are baked smear blobs on the floor mesh.");
        LavaDripMaxLength = file.Bind("Lava", "DripMaxLength", 0.7f,
            "Max hang length in meters for ledge drips (visual). Unused when LavaDrips is off.");
        LavaDripStubLength = file.Bind("Lava", "DripStubLength", 0.28f,
            "Minimum drip length on free-hanging ledges (meters). Unused when LavaDrips is off.");
        LavaDripMaxWorldY = file.Bind("Lava", "DripMaxWorldY", -1f,
            "Max world Y for drip visuals (inclusive). -1 = auto from starting floor plus DripHeightMargin.");
        LavaDripHeightMargin = file.Bind("Lava", "DripHeightMargin", 0.5f,
            "When DripMaxWorldY is auto: drips only spawn at or below starting floor Y + this margin.");
        ThinFloorThreshold = file.Bind("Lava", "ThinFloorThreshold", 0.6f, "Collider height below which drips apply.");
        RenderDistance = file.Bind("Performance", "RenderDistance", 35f, "Hide lava meshes beyond this range.");
        SurfaceGridStep = file.Bind("Performance", "SurfaceGridStep", 0.26f, "Merged surface mesh grid step.");
        SurfaceInfluenceRadius = file.Bind("Lava", "SurfaceInfluenceRadius", 1.1f, "Zone merge radius on surface mesh.");
        TextureWorldScale = file.Bind("Lava", "TextureWorldScale", 40f,
            "Meters of world XZ per one full lava texture tile. Mesh-baked UVs.");
        LODUpdateInterval = file.Bind("Performance", "LODUpdateInterval", 0.5f, "Seconds between render culling passes.");

        EasterEggEnabled = file.Bind("EasterEgg", "Enabled", true, "Enable optional hidden content.");
        EasterEggHoldDuration = file.Bind("EasterEgg", "HoldDuration", 1.0f, "Seconds to hold the gesture.");
        EasterEggLookDownThreshold = file.Bind("EasterEgg", "LookDownThreshold", -0.90f, "Camera forward.y must be below this.");
        EasterEggAnimDuration = file.Bind("EasterEgg", "AnimDuration", 1.0f, "Rip animation length in seconds.");

        FanningEnabled = file.Bind("Fanning", "Enabled", true, "Enable lava fanning.");
        FanningActivationCycles = file.Bind("Fanning", "ActivationCycles", 2, "Warmup grab cycles before cooling.");
        FanningCoolPerCycleSingle = file.Bind("Fanning", "CoolPerCycleSingleHand", 0.18f, "Heat removed per single-hand cycle.");
        FanningCoolPerCycleBoth = file.Bind("Fanning", "CoolPerCycleBothHands", 0.30f, "Heat removed per both-hands cycle.");
        FanningFullCoolStaminaFraction = file.Bind("Fanning", "FullCoolStaminaFraction", 0.8f, "Grip budget fraction to fully cool a spot.");
        FanningSpotRadius = file.Bind("Fanning", "SpotRadius", 0.5f, "Cooled spot radius in meters.");
        FanningSpotMergeRadius = file.Bind("Fanning", "SpotMergeRadius", 1.2f, "Distance to merge cooled spots.");
        FanningSpotMaxCount = file.Bind("Fanning", "SpotMaxCount", 40, "Max cooled spots tracked.");
        FanningHeatRecoveryDelay = file.Bind("Fanning", "HeatRecoveryDelay", 3f, "Delay before a fully cooled spot reheats.");
        FanningHeatRecoveryTime = file.Bind("Fanning", "HeatRecoveryTime", 4f, "Seconds to reheat from cold to hot.");
        FanningBothHandsSyncWindow = file.Bind("Fanning", "BothHandsSyncWindow", 0.35f, "Dual-hand sync window in seconds.");
        FanningSpotLookupPadding = file.Bind("Fanning", "SpotLookupPadding", 0.55f, "Extra radius when testing spot overlap.");
        FanningSpotLookupMergeFactor = file.Bind("Fanning", "SpotLookupMergeFactor", 0.85f, "Merge-radius factor for spot lookup.");
        FanningFullyCooledThreshold = file.Bind("Fanning", "FullyCooledThreshold", 0.01f, "Heat at or below this counts as fully cooled.");
        FanningRecentCoolWindow = file.Bind("Fanning", "RecentCoolWindow", 0.35f, "Seconds after cooling before reheat starts.");

        DebugLog = file.Bind("Debug", "LogStatus", false, "Write status lines to BepInEx log every second.");
        RunTraceEnabled = file.Bind("Debug", "RunTrace", true,
            "Write a full climb trace to BepInEx/TheFloorIsLava-runtrace.txt (hooks + per-collider bake).");
        BakeVerbose = file.Bind("Debug", "BakeVerbose", true,
            "When RunTrace is on, log every classified/failed collider during overlay bake.");
        ColorizeSurfaces = file.Bind("Debug", "ColorizeClassify", false,
            "Paint every collider a solid color by classify path (replaces lava visuals). Off = normal lava clones.");
        AutoScore = file.Bind("Debug", "AutoScore", true,
            "After each lava bake, grid-probe floor coverage and write BepInEx/TheFloorIsLava-autoscore*.txt/jsonl.");
        AutoTest = file.Bind("Debug", "AutoTest", false,
            "Fully automated test: synthetic fixtures + boot a gamemode + probe levels (no manual play).");
        AutoTestQuit = file.Bind("Debug", "AutoTestQuit", false,
            "Quit the game when AutoTest finishes so agents can read the verdict file.");

        LipTuneHotkeys = file.Bind("LavaLips", "TuneHotkeys", true,
            "Numpad adjusts ledge hangs live (Shift = decrease). Hold Alt for HUD / Alt+numpad secondary.");
        LipEnabled = file.Bind("LavaLips", "Enabled", true,
            "Bake inverse-droplet hangs along lava pool ledges.");
        LipBakeIntoFloor = file.Bind("LavaLips", "BakeIntoFloor", true,
            "Bake hang droplets into the lava floor mesh (no separate lip objects). Recommended.");
        LipSeam = file.Bind("LavaLips", "Seam", 0.02f,
            "Underlap at the ledge before the droplet shelf (meters). Hard-capped in mesh bake.");
        LipOutRadius = file.Bind("LavaLips", "OutRadius", 0.03f,
            "Tiny outward shelf before the vertical hang (meters). Keep small — overhang is clamped.");
        LipDownRadius = file.Bind("LavaLips", "DownRadius", 0.48f,
            "Max inverse-droplet hang length (meters). Individual drips vary below this.");
        LipDeckInset = file.Bind("LavaLips", "DeckInset", 0.04f,
            "Pull the lava pool rim inward from the collider edge (meters).");
        LipEdgePush = file.Bind("LavaLips", "EdgePush", 0.06f,
            "Push the pool rim outward past the collider edge (meters). Net = DeckInset - EdgePush.");
        LipYOffset = file.Bind("LavaLips", "YOffset", 0f,
            "Vertical offset of the hang root relative to the pool surface (meters). Negative = below.");
        LipProfileSegs = file.Bind("LavaLips", "ProfileSegs", 8,
            "Vertical subdivisions per droplet (4–16). Higher = smoother taper.");
        LipCornerArc = file.Bind("LavaLips", "CornerArc", 3,
            "Extra samples inserted at sharp silhouette corners (0–8). Legacy merge path.");
        LipEndAlpha = file.Bind("LavaLips", "EndAlpha", 1f,
            "Legacy tip fade [0..1]. Opacity is LavaTranslucency only — leave at 1.");
        LipOutScale = file.Bind("LavaLips", "OutScale", 0.8f,
            "Ray-deck lips: outRadius scale factor (clamped by OutRadius).");
        LipDownScale = file.Bind("LavaLips", "DownScale", 2.2f,
            "Ray-deck lips: downRadius scale factor.");
        LipMergeNeighbors = file.Bind("LavaLips", "MergeNeighbors", false,
            "Legacy: separate welded lip meshes. Ignored when BakeIntoFloor is on.");
        LipMergeBandHeight = file.Bind("LavaLips", "MergeBandHeight", 0.75f,
            "Height band size (meters) for grouping rim edges that may weld together.");
        LipMergeStep = file.Bind("LavaLips", "MergeStep", 0.18f,
            "Resample spacing along welded rim polylines (meters).");
        LipMergeBridge = file.Bind("LavaLips", "MergeBridge", 0.7f,
            "Max gap (meters) to weld neighboring deck rims / open ends into one continuous curtain.");
    }
}
