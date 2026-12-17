// Decides which level renderers and colliders count as lava-able level geometry.
// Rules use components, materials and physics only, never asset names of one region,
// so new regions and new assets work without changes.

using System.Collections.Generic;
using UnityEngine;

namespace TheFloorIsLava.Lava;

internal enum RendererReject
{
    Ok,
    Missing,
    Disabled,
    OwnLava,
    Gameplay,
    DynamicBody,
    LodLevel,
    Material,
    Name,
    NoPhysics,
}

internal static class SurfaceFilter
{
    // Shader name parts for effects, glass, liquids, enemies and other non-floor materials.
    private static readonly string[] SkipShaderParts =
    {
        "effect", "beam", "water", "sprite", "particle", "skybox", "cubemap",
        "corruption", "mass", "fog", "outline", "ui/", "shdr_lod", "fixedtransparency",
        "unlittransparent", "transparent", "overlay", "metaball", "goo", "barnacle",
        "shuttersun", "bakery", "text", "inventory",
    };

    // Object name parts for decals and far-away stand-in geometry.
    private static readonly string[] SkipNameParts =
    {
        "decal", "_lod", "lod_", "skybox", "fx_", "volumetric", "lightshaft", "light_shaft",
    };

    /// <summary>True for objects the player interacts with, which must never become lava.</summary>
    public static bool IsGameplayObject(Component c)
    {
        if (c == null)
            return true;
        return c.GetComponentInParent<LavaPatch>() != null
               || c.GetComponentInParent<CL_Handhold>() != null
               || c.GetComponentInParent<CL_Prop>() != null
               || c.GetComponentInParent<ENT_Player>() != null;
    }

    /// <summary>True when the object sits on a physics body that the simulation moves.</summary>
    public static bool IsOnDynamicBody(Component c)
    {
        var rb = c.GetComponentInParent<Rigidbody>();
        return rb != null && !rb.isKinematic;
    }

    /// <summary>A collider the player can stand on and that may carry lava.</summary>
    public static bool IsSupportCollider(Collider col)
    {
        if (col == null || col.isTrigger || !col.enabled)
            return false;
        var rb = col.attachedRigidbody;
        if (rb != null && !rb.isKinematic)
            return false;
        return !IsGameplayObject(col);
    }

    /// <summary>Collects renderers that a LODGroup shows only at a distance (LOD1 and up).</summary>
    public static void CollectFarLods(Transform root, HashSet<int> into)
    {
        foreach (var g in root.GetComponentsInChildren<LODGroup>(true))
        {
            if (g == null)
                continue;
            var lods = g.GetLODs();
            for (var i = 1; i < lods.Length; i++)
            {
                var rs = lods[i].renderers;
                if (rs == null)
                    continue;
                foreach (var r in rs)
                {
                    if (r != null)
                        into.Add(r.GetInstanceID());
                }
            }
        }
    }

    public static RendererReject Check(MeshRenderer mr, MeshFilter? mf, HashSet<int> farLods)
    {
        if (mr == null || mf == null || mf.sharedMesh == null)
            return RendererReject.Missing;
        if (!mr.enabled || !mr.gameObject.activeInHierarchy)
            return RendererReject.Disabled;
        if (mr.GetComponentInParent<LavaPatch>() != null)
            return RendererReject.OwnLava;
        if (IsGameplayObject(mr))
            return RendererReject.Gameplay;
        if (IsOnDynamicBody(mr))
            return RendererReject.DynamicBody;
        if (farLods.Contains(mr.GetInstanceID()))
            return RendererReject.LodLevel;
        if (HasSkipName(mr.gameObject.name) || HasSkipName(mf.sharedMesh.name))
            return RendererReject.Name;
        if (!HasSolidMaterial(mr))
            return RendererReject.Material;
        if (!HasPhysicsSupport(mr.bounds))
            return RendererReject.NoPhysics;
        return RendererReject.Ok;
    }

    private static bool HasSkipName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;
        var n = name.ToLowerInvariant();
        foreach (var p in SkipNameParts)
        {
            if (n.Contains(p))
                return true;
        }
        return false;
    }

    /// <summary>At least one opaque or cut-out material that is not an effect shader.</summary>
    private static bool HasSolidMaterial(MeshRenderer mr)
    {
        var mats = mr.sharedMaterials;
        if (mats == null || mats.Length == 0)
            return false;
        foreach (var m in mats)
        {
            if (m == null || m.shader == null)
                continue;
            var s = m.shader.name.ToLowerInvariant();
            // Glass floors are transparent but you stand on them.
            if (s.Contains("glass"))
                return true;
            if (m.renderQueue > 2500)
                continue;
            var skip = false;
            foreach (var p in SkipShaderParts)
            {
                if (s.Contains(p))
                {
                    skip = true;
                    break;
                }
            }
            if (!skip)
                return true;
        }
        return false;
    }

    private static readonly Collider[] OverlapBuf = new Collider[256];

    /// <summary>Lava only goes on visuals that have a solid collider in the same place.</summary>
    private static bool HasPhysicsSupport(Bounds b)
    {
        var ext = b.extents + new Vector3(0.05f, 0.05f, 0.05f);
        var n = Physics.OverlapBoxNonAlloc(b.center, ext, OverlapBuf, Quaternion.identity, ~0,
            QueryTriggerInteraction.Ignore);
        for (var i = 0; i < n; i++)
        {
            if (IsSupportCollider(OverlapBuf[i]))
                return true;
        }
        return false;
    }
}
