// Floor collider classification for lava overlays and feet-ray damage.

using UnityEngine;

namespace TheFloorIsLava.Lava;

internal readonly struct LavaSurfaceProfile
{
    public readonly float TopArea;
    public readonly float MinWidth;
    public readonly float MaxLength;
    public readonly float Thickness;

    public LavaSurfaceProfile(float topArea, float minWidth, float maxLength, float thickness)
    {
        TopArea = topArea;
        MinWidth = minWidth;
        MaxLength = maxLength;
        Thickness = thickness;
    }
}

internal enum ClassifyReject
{
    Ok,
    NullOrTrigger,
    Disabled,
    Inactive,
    ZeroBounds,
    OverlaySelf,
    Handhold,
    Player,
    DynamicRigidbody,
    Prop,
    Damageable,
    NameExclude,
    BadOrientation,
    AreaTooSmall,
    SmallLedge,
    RailingStrip,
    ThickBoxVolume,
    WallLike,
}

/// <summary>Filters level geometry that should receive lava overlays / damage.</summary>
internal static class LevelGeom
{
    private const float MinWalkableArea = 0.12f;
    private const float SmallLedgeArea = 0.75f;
    private const float SmallLedgeWidth = 0.55f;
    private const float SmallLedgeLength = 1.1f;
    private const float RailingMaxWidth = 0.22f;
    private const float RailingMinLength = 2.5f;

    public static float MinUpDot(float maxTiltDegrees) =>
        Mathf.Cos(maxTiltDegrees * Mathf.Deg2Rad);

    public static bool HasValidBounds(Collider col) =>
        col != null && col.bounds.size.sqrMagnitude > 1e-4f;

    /// <summary>Names that look like walkable level geo — always worth logging when missed.</summary>
    public static bool IsInterestingWalkableName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;
        var n = name.ToLowerInvariant();
        return n.StartsWith("l_")
               || n.StartsWith("lu_")
               || n.Contains("platform")
               || n.Contains("pipe")
               || n.Contains("beam")
               || n.Contains("silo")
               || n.Contains("hull")
               || n.Contains("floor")
               || n.Contains("ledge")
               || n.Contains("runway")
               || n.Contains("tunnel")
               || n.Contains("vent")
               || n.Contains("structure")
               || n.Contains("collision")
               || n.Contains("strut")
               || n.Contains("pad")
               || n.Contains("ground")
               || n.Contains("walk")
               || n.Contains("catwalk")
               || n.Contains("grate");
    }

    public static bool IsFloorCollider(Collider col, bool requireEnabled = true)
    {
        if (col == null || col.isTrigger)
            return false;
        if (requireEnabled && !col.enabled)
            return false;
        if (col.GetComponentInParent<LavaOverlayRoot>() != null)
            return false;
        if (col.GetComponentInParent<CL_Handhold>() != null)
            return false;
        if (col.GetComponentInParent<ENT_Player>() != null)
            return false;

        var rb = col.attachedRigidbody;
        return rb == null || rb.isKinematic;
    }

    public static bool TryClassifyForLava(Collider col, float minUpDot, out LavaSurfaceProfile profile) =>
        Diagnose(col, minUpDot, requireEnabled: true, requireActive: true, out profile) == ClassifyReject.Ok;

    public static bool TryClassifyForLava(
        Collider col,
        float minUpDot,
        bool requireEnabled,
        bool requireActive,
        out LavaSurfaceProfile profile) =>
        Diagnose(col, minUpDot, requireEnabled, requireActive, out profile) == ClassifyReject.Ok;

    public static ClassifyReject Diagnose(
        Collider col,
        float minUpDot,
        bool requireEnabled,
        bool requireActive,
        out LavaSurfaceProfile profile)
    {
        profile = default;
        if (col == null || col.isTrigger)
            return ClassifyReject.NullOrTrigger;
        if (requireEnabled && !col.enabled)
            return ClassifyReject.Disabled;
        if (requireActive && !col.gameObject.activeInHierarchy)
            return ClassifyReject.Inactive;
        if (!HasValidBounds(col))
            return ClassifyReject.ZeroBounds;
        if (col.GetComponentInParent<LavaOverlayRoot>() != null)
            return ClassifyReject.OverlaySelf;
        if (col.GetComponentInParent<CL_Handhold>() != null)
            return ClassifyReject.Handhold;
        if (col.GetComponentInParent<ENT_Player>() != null)
            return ClassifyReject.Player;

        var rb = col.attachedRigidbody;
        if (rb != null && !rb.isKinematic)
            return ClassifyReject.DynamicRigidbody;
        if (col.GetComponentInParent<CL_Prop>() != null)
            return ClassifyReject.Prop;
        if (col.GetComponent<Damageable>() != null || col.GetComponentInParent<Damageable>() != null)
            return ClassifyReject.Damageable;
        if (IsExcludedByName(col.name) && !IsHorizontalSlab(col))
            return ClassifyReject.NameExclude;
        if (!TryMeasure(col, minUpDot, out profile))
            return ClassifyReject.BadOrientation;
        if (profile.TopArea < MinWalkableArea)
            return ClassifyReject.AreaTooSmall;

        if (profile.TopArea < SmallLedgeArea &&
            profile.MinWidth < SmallLedgeWidth &&
            profile.MaxLength < SmallLedgeLength)
        {
            var gn = col.name.ToLowerInvariant();
            if (!gn.Contains("grate") && !gn.Contains("grating") &&
                !gn.Contains("vent") && !gn.Contains("hang") &&
                !gn.Contains("walkway") && !gn.Contains("catwalk"))
                return ClassifyReject.SmallLedge;
        }

        if (col is not BoxCollider &&
            profile.MinWidth < RailingMaxWidth &&
            profile.MaxLength > RailingMinLength)
            return ClassifyReject.RailingStrip;

        if (col is BoxCollider && profile.Thickness > 2.5f && profile.TopArea > 6f &&
            !IsFloorDeckName(col))
            return ClassifyReject.ThickBoxVolume;

        if (IsWallLike(col))
            return ClassifyReject.WallLike;

        return ClassifyReject.Ok;
    }

    /// <summary>
    /// Room shells (Level_Hull, Silo) hold the real floors, vent grates, and hangways.
    /// Thin wall slabs stay excluded. Upward faces are selected later by ray normal.
    /// </summary>
    public static bool IsStructureVolume(Collider col)
    {
        if (col == null)
            return false;
        var n = col.name.ToLowerInvariant();
        var shell = n.Contains("level_hull") || n == "silo" || n.StartsWith("silo.") || n.Contains("l_panels");
        if (!shell)
            return false;
        var b = col.bounds;
        var minH = Mathf.Min(b.size.x, b.size.z);
        if (minH < 2.2f && b.size.y > minH * 4f)
            return false;
        return b.size.x * b.size.z > 8f;
    }

    private static bool IsHorizontalSlab(Collider col)
    {
        var b = col.bounds;
        var area = b.size.x * b.size.z;
        return b.size.y <= 1.6f && area >= 6f && b.size.y < Mathf.Min(b.size.x, b.size.z);
    }

    /// <summary>True walkable decks — denser rays + hole fill.</summary>
    public static bool IsFloorDeckName(Collider col)
    {
        if (col == null)
            return false;
        var n = col.name.ToLowerInvariant();
        return n.Contains("grate")
               || n.Contains("platform")
               || n.Contains("pipe_opening")
               || n.Contains("pipeopening")
               || n.Contains("catwalk")
               || n.Contains("walkway")
               || n.Contains("runway")
               || n.Contains("tallplatform")
               || n.Contains("extending_platform")
               || n.Contains("landing")
               || n.Contains("floor")
               || n.Contains("bridge")
               || n.Contains("gantry")
               || n.Contains("section")
               || n.Contains("strut")
               || n.Contains("ring_")
               || n.Contains("collision")
               || n.Contains("structure")
               || n.Contains("vent")
               || n.Contains("transition")
               || n.Contains("entrance")
               || n.Contains("geo_root")
               || n.Contains("level_geo")
               || n.Contains("deck")
               || n.Contains("slab")
               || n.Contains("hang")
               || n.Contains("hangway")
               || n.Contains("catwalk")
               || (n.Contains("beam") && !n.Contains("light"));
    }

    /// <summary>
    /// Walls / husks that must not get lava (policy C_hybrid from tools/score_coverage.py).
    /// Name-based walls + extreme thin slabs only — not every tall walkable connector.
    /// </summary>
    public static bool IsWallLike(Collider col)
    {
        if (col == null)
            return false;
        if (IsFloorDeckName(col))
            return false;
        if (IsStructureVolume(col))
            return false;

        var n = col.name.ToLowerInvariant();
        if (n.Contains("panel") || n.Contains("wall") || n.Contains("fence") ||
            n.Contains("invisible") || n.Contains("exterior") || n.Contains("lod") ||
            n.Contains("lowdetail") || n.Contains("low_detail") || n.Contains("skybox") ||
            n.Contains("edgefence") || n.Contains("crater") || n.Contains("bigol") ||
            n.Contains("column_base") || n.EndsWith("hull") || n.Contains("level_hull"))
            return true;

        // Bare silo shells (not Silo_Platform etc.).
        if (n == "silo" || n.StartsWith("silo."))
            return true;

        var b = col.bounds;
        var maxH = Mathf.Max(b.size.x, b.size.z);
        var minH = Mathf.Min(b.size.x, b.size.z);

        // Extreme thin vertical slab only.
        if (b.size.y > 5f && minH < 0.95f && b.size.y > maxH * 1.5f)
            return true;

        // Skinny vertical pipe risers (no walkable top footprint).
        if (n.Contains("pipe") && !n.Contains("opening") && b.size.y > 20f && maxH < 4f)
            return true;

        return false;
    }

    /// <summary>Huge non-deck husks only (policy C_hybrid).</summary>
    public static bool IsTallShell(Collider col)
    {
        if (col == null)
            return false;
        if (IsFloorDeckName(col))
            return false;
        if (IsWallLike(col))
            return true;

        var b = col.bounds;
        var footprint = b.size.x * b.size.z;
        return b.size.y > 16f && footprint > 200f;
    }

    public static bool LooksLikeLongPipe(Collider col)
    {
        if (col == null)
            return false;
        var n = col.name.ToLowerInvariant();
        if (!n.Contains("pipe") || n.Contains("opening"))
            return false;
        var b = col.bounds;
        var horiz = Mathf.Max(b.size.x, b.size.z);
        return b.size.y > Mathf.Max(8f, horiz * 3f);
    }

    /// <summary>Legacy alias — floor deck names only (not sections/gantries/walls).</summary>
    public static bool PreferSharedMeshOverlay(Collider col) => IsFloorDeckName(col);

    private static bool IsExcludedByName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;
        var n = name.ToLowerInvariant();
        return n.Contains("handhold")
               || n.Contains("trigger")
               || n.Contains("decal")
               || n.Contains("graffiti")
               || n.Contains("door")
               || n.Contains("alarm")
               || n.Contains("cloud")
               || n.StartsWith("fx_")
               || n.Contains("inserter")
               || n.Contains("vending")
               || n.StartsWith("prop_")
               || n.Contains("light_")
               || n.Contains("_light_")
               || n.StartsWith("l_light");
    }

    private static bool TryMeasure(Collider col, float minUpDot, out LavaSurfaceProfile profile)
    {
        profile = default;
        if (col is BoxCollider box)
        {
            var scale = box.transform.lossyScale;
            var size = Vector3.Scale(box.size, Abs(scale));
            var ax = box.transform.TransformDirection(Vector3.right);
            var ay = box.transform.TransformDirection(Vector3.up);
            var az = box.transform.TransformDirection(Vector3.forward);
            float thickness;
            float w;
            float d;
            if (Mathf.Abs(ay.y) >= Mathf.Abs(ax.y) && Mathf.Abs(ay.y) >= Mathf.Abs(az.y))
            {
                if (ay.y < minUpDot && -ay.y < minUpDot)
                    return false;
                thickness = size.y;
                w = size.x;
                d = size.z;
            }
            else if (Mathf.Abs(ax.y) >= Mathf.Abs(az.y))
            {
                if (ax.y < minUpDot && -ax.y < minUpDot)
                    return false;
                thickness = size.x;
                w = size.y;
                d = size.z;
            }
            else
            {
                if (az.y < minUpDot && -az.y < minUpDot)
                    return false;
                thickness = size.z;
                w = size.x;
                d = size.y;
            }

            profile = new LavaSurfaceProfile(w * d, Mathf.Min(w, d), Mathf.Max(w, d), thickness);
            return profile.TopArea > 0.01f;
        }

        var b = col.bounds;
        profile = new LavaSurfaceProfile(
            b.size.x * b.size.z,
            Mathf.Min(b.size.x, b.size.z),
            Mathf.Max(b.size.x, b.size.z),
            b.size.y);
        return profile.TopArea > 0.01f;
    }

    private static Vector3 Abs(Vector3 v) =>
        new(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
}
