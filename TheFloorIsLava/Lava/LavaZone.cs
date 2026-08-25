// Marker component for a single lava zone; contact uses arithmetic checks.

using UnityEngine;

namespace TheFloorIsLava.Lava;

/// <summary>How this lava patch behaves for damage and visuals.</summary>
public enum LavaZoneKind
{
    /// <summary>Floor pool or river segment — damages the player.</summary>
    Pool,
    /// <summary>Hanging honey-like droop from a ledge — visual only.</summary>
    Droop,
    /// <summary>Thin decorative stream in a narrow passage — visual only.</summary>
    Stream,
}

/// <summary>World-space lava patch with a horizontal contact radius.</summary>
public sealed class LavaZone : MonoBehaviour
{
    public float Radius { get; private set; }
    public LavaZoneKind Kind { get; private set; }

    /// <summary>Only floor pools apply heat damage.</summary>
    public bool IsDamaging => Kind == LavaZoneKind.Pool;

    /// <summary>Configure radius and zone kind.</summary>
    public void Setup(float radius, LavaZoneKind kind = LavaZoneKind.Pool)
    {
        Radius = radius;
        Kind = kind;
    }
}
