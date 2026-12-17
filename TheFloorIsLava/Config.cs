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
    public ConfigEntry<bool> ShowVisuals { get; }
    public ConfigEntry<float> LavaTranslucency { get; }
    public ConfigEntry<float> TextureWorldScale { get; }
    public ConfigEntry<float> SurfaceLift { get; }
    public ConfigEntry<float> HeightNoise { get; }
    public ConfigEntry<float> CurtainLength { get; }
    public ConfigEntry<float> MinPieceArea { get; }
    public ConfigEntry<float> MinPieceWidth { get; }
    public ConfigEntry<float> ContactTolerance { get; }
    public ConfigEntry<float> StartSafeRadius { get; }
    public ConfigEntry<float> RenderDistance { get; }
    public ConfigEntry<float> BakeBudgetMs { get; }

    public ConfigEntry<bool> EasterEggEnabled { get; }
    public ConfigEntry<float> EasterEggHoldDuration { get; }
    public ConfigEntry<float> EasterEggLookDownThreshold { get; }
    public ConfigEntry<float> EasterEggAnimDuration { get; }

    public ConfigEntry<bool> FanningEnabled { get; }
    public ConfigEntry<float> FanningSpotRadius { get; }
    public ConfigEntry<float> FanningSpotMergeRadius { get; }
    public ConfigEntry<int> FanningSpotMaxCount { get; }
    public ConfigEntry<float> FanningSpotLookupPadding { get; }
    public ConfigEntry<float> FanningSpotLookupMergeFactor { get; }

    public ConfigEntry<bool> DebugLog { get; }
    public ConfigEntry<bool> RunTraceEnabled { get; }
    public ConfigEntry<bool> AutoScore { get; }
    public ConfigEntry<bool> AutoTest { get; }
    public ConfigEntry<bool> AutoTestQuit { get; }
    public ConfigEntry<string> AutoTestModes { get; }
    public ConfigEntry<bool> AutoTestScreenshots { get; }
    public ConfigEntry<int> AutoTestLevels { get; }

    public Config(ConfigFile file)
    {
        MaxHealth = file.Bind("Balance", "MaxHealth", 100f, "Maximum heat resistance (absorbs lava before player HP).");
        LavaDps = file.Bind("Balance", "LavaDamagePerSecond", 7.5f, "Heat/player damage per second on hot lava.");
        HealthRegen = file.Bind("Balance", "HealthRegenPerSecond", 10f, "Heat resistance regen per second after delay.");
        HealthRegenDelay = file.Bind("Balance", "HealthRegenDelay", 2f, "Seconds without lava damage before heat regen.");
        GripRegen = file.Bind("Balance", "GripRegenPerSecond", 0.4f, "Hand stamina regen per second while on lava.");

        MaxTiltDegrees = file.Bind("Lava", "MaxTiltDegrees", 35f,
            "Surfaces tilted less than this from flat get lava (floors, beam tops, ramps).");
        ShowVisuals = file.Bind("Lava", "ShowVisuals", true, "Draw the lava. Off = invisible lava (damage stays).");
        LavaTranslucency = file.Bind("Lava", "LavaTranslucency", 0.05f,
            "See-through amount [0..1]. 0.05 = 5% transparent.");
        TextureWorldScale = file.Bind("Lava", "TextureWorldScale", 40f,
            "Meters of floor per one lava texture tile (16..256). Higher = larger pattern.");
        SurfaceLift = file.Bind("Lava", "SurfaceLift", 0.02f,
            "Height of the lava skin above the real floor, in meters (stops flicker).");
        HeightNoise = file.Bind("Lava", "HeightNoise", 0.05f,
            "Height of the bumps on the lava surface, in meters. 0 = flat.");
        CurtainLength = file.Bind("Lava", "CurtainLength", 2.0f,
            "Typical length of the lava curtains that overflow edges, in meters. Weak spills are 0.3x this; strong spills and tongues reach up to 4x. 0 = no curtains.");
        MinPieceArea = file.Bind("Lava", "MinPieceArea", 1.0f,
            "Lava surfaces smaller than this (square meters) get no lava, unless they are long like a beam.");
        MinPieceWidth = file.Bind("Lava", "MinPieceWidth", 0.15f,
            "Lava surfaces narrower than this (meters) get no lava, for example rails and sills.");
        ContactTolerance = file.Bind("Lava", "ContactTolerance", 0.35f,
            "How far (meters, up or down) the floor under your feet may be from the lava skin and still burn.");
        StartSafeRadius = file.Bind("Lava", "StartSafeRadius", 2.5f,
            "No lava within this radius (meters) of where a run starts.");
        RenderDistance = file.Bind("Performance", "LavaDrawDistance", 120f, "Hide lava farther away than this (meters).");
        BakeBudgetMs = file.Bind("Performance", "BakeBudgetMs", 3f,
            "Milliseconds per frame spent building lava for newly loaded levels.");

        EasterEggEnabled = file.Bind("EasterEgg", "Enabled", true, "Enable optional hidden content.");
        EasterEggHoldDuration = file.Bind("EasterEgg", "HoldDuration", 1.0f, "Seconds to hold the gesture.");
        EasterEggLookDownThreshold = file.Bind("EasterEgg", "LookDownThreshold", -0.90f, "Camera forward.y must be below this.");
        EasterEggAnimDuration = file.Bind("EasterEgg", "AnimDuration", 1.0f, "Rip animation length in seconds.");

        FanningEnabled = file.Bind("Fanning", "Enabled", true, "Enable lava fanning.");
        FanningSpotRadius = file.Bind("Fanning", "SpotRadius", 0.5f, "Cooled spot radius in meters.");
        FanningSpotMergeRadius = file.Bind("Fanning", "SpotMergeRadius", 1.2f, "Distance to merge cooled spots.");
        FanningSpotMaxCount = file.Bind("Fanning", "SpotMaxCount", 40, "Max cooled spots tracked.");
        FanningSpotLookupPadding = file.Bind("Fanning", "SpotLookupPadding", 0.55f, "Extra radius when testing spot overlap.");
        FanningSpotLookupMergeFactor = file.Bind("Fanning", "SpotLookupMergeFactor", 0.85f, "Merge-radius factor for spot lookup.");

        DebugLog = file.Bind("Debug", "LogStatus", false, "Write status lines to BepInEx log every second.");
        RunTraceEnabled = file.Bind("Debug", "RunTrace", false,
            "Write a climb trace to BepInEx/TheFloorIsLava-runtrace.txt (level hooks + bakes).");
        AutoScore = file.Bind("Debug", "AutoScore", false,
            "After each level bake, measure lava coverage and write BepInEx/TheFloorIsLava-autoscore*.");
        AutoTest = file.Bind("Debug", "AutoTest", false,
            "Automated test: start the modes in AutoTestModes, visit levels, score coverage.");
        AutoTestQuit = file.Bind("Debug", "AutoTestQuit", false,
            "Quit the game when AutoTest finishes.");
        AutoTestModes = file.Bind("Debug", "AutoTestModes", "",
            "Comma-separated parts of gamemode names to test, in order. Empty = default campaign.");
        AutoTestScreenshots = file.Bind("Debug", "AutoTestScreenshots", true,
            "AutoTest saves screenshots to BepInEx/TheFloorIsLava-shots/.");
        AutoTestLevels = file.Bind("Debug", "AutoTestLevels", 6,
            "AutoTest: number of levels to visit in each test mode.");
    }
}
