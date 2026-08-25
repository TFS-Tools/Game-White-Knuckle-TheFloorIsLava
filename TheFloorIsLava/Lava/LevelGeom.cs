// Floor collider classification helpers for lava placement.

using UnityEngine;

namespace TheFloorIsLava.Lava;

/// <summary>Filters level geometry that should receive lava zones.</summary>
internal static class LevelGeom
{
    /// <summary>Minimum surface normal Y for a given max tilt in degrees.</summary>
    public static float MinUpDot(float maxTiltDegrees) =>
        Mathf.Cos(maxTiltDegrees * Mathf.Deg2Rad);

    /// <summary>True when a raycast hit is an upward-facing floor collider.</summary>
    public static bool IsFloorHit(RaycastHit hit, float minUpDot)
    {
        if (hit.normal.y < minUpDot)
            return false;
        return IsFloorCollider(hit.collider);
    }

    /// <summary>
    /// True for static or kinematic upward surfaces that are not handholds,
    /// player colliders, triggers, or existing lava zones.
    /// </summary>
    public static bool IsFloorCollider(Collider col)
    {
        if (col == null || col.isTrigger)
            return false;
        if (col.GetComponentInParent<LavaZone>() != null)
            return false;
        if (col.GetComponentInParent<CL_Handhold>() != null)
            return false;
        if (col.GetComponentInParent<ENT_Player>() != null)
            return false;

        var rb = col.attachedRigidbody;
        return rb == null || rb.isKinematic;
    }
}
