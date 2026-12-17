// Shared run/lava flags for the plugin and Harmony patches.

namespace TheFloorIsLava;

/// <summary>Global state visible to Harmony prefixes during a modded run.</summary>
internal static class ModState
{
    /// <summary>True while the mod owns an active campaign run.</summary>
    public static bool RunActive;

    /// <summary>True while the player is standing on a lava zone this frame.</summary>
    public static bool OnLavaZone;

    /// <summary>Heat bar fill this frame (0 = cool, 1 = full; then lava hurts HP).</summary>
    public static float HeatFill;
}
