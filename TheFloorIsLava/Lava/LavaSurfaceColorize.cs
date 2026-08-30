using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace TheFloorIsLava.Lava;

/// <summary>
/// Debug: paints every scanned collider a solid color by classification / build path
/// so you can see how the level is assembled in-game.
/// </summary>
internal static class LavaSurfaceColorize
{
    private static readonly Dictionary<string, Material> Mats = new();
    private static bool _legendLogged;

    // Distinct unlit colors — legend is written to runtrace once.
    private static readonly Color C_Filtered = new(1.00f, 0.55f, 0.00f, 1f);   // amber
    private static readonly Color C_Ray = new(1.00f, 0.15f, 0.00f, 1f);        // red-orange
    private static readonly Color C_Shared = new(0.00f, 1.00f, 0.45f, 1f);     // green (full mesh)
    private static readonly Color C_BoxTop = new(1.00f, 0.35f, 0.05f, 1f);     // orange
    private static readonly Color C_Flat = new(1.00f, 0.70f, 0.20f, 1f);       // gold
    private static readonly Color C_BuildFail = new(1.00f, 1.00f, 0.00f, 1f);  // yellow
    private static readonly Color C_Prop = new(0.55f, 0.15f, 0.85f, 1f);       // purple
    private static readonly Color C_Handhold = new(1.00f, 0.40f, 0.80f, 1f);   // pink
    private static readonly Color C_NameEx = new(0.45f, 0.45f, 0.45f, 1f);     // gray
    private static readonly Color C_Ledge = new(0.55f, 0.30f, 0.10f, 1f);      // brown
    private static readonly Color C_Thick = new(0.70f, 0.00f, 0.00f, 1f);      // dark red
    private static readonly Color C_Rail = new(0.80f, 0.50f, 0.50f, 1f);       // dusty rose
    private static readonly Color C_Orient = new(0.00f, 0.90f, 0.90f, 1f);     // cyan
    private static readonly Color C_Dyn = new(0.40f, 1.00f, 0.40f, 1f);        // lime
    private static readonly Color C_Inactive = new(0.20f, 0.40f, 1.00f, 1f);   // blue
    private static readonly Color C_Zero = new(0.05f, 0.05f, 0.05f, 1f);       // near black
    private static readonly Color C_Other = new(1.00f, 1.00f, 1.00f, 1f);      // white
    private static readonly Color C_Damage = new(0.60f, 0.00f, 0.30f, 1f);     // wine
    private static readonly Color C_TallFail = new(1.00f, 0.00f, 1.00f, 1f);   // magenta

    public static void LogLegendOnce()
    {
        if (_legendLogged)
            return;
        _legendLogged = true;
        var sb = new StringBuilder();
        sb.AppendLine("[COLORIZE] legend (solid tint on collider mesh / bounds box):");
        sb.AppendLine("  AMBER       = FilteredFaces (upward tris kept)");
        sb.AppendLine("  RED-ORANGE  = RaySampled top heightfield");
        sb.AppendLine("  GREEN       = SharedLocal full mesh (walls+floor)");
        sb.AppendLine("  ORANGE      = BoxTop");
        sb.AppendLine("  GOLD        = FlatBounds");
        sb.AppendLine("  YELLOW      = classify OK but mesh build failed");
        sb.AppendLine("  MAGENTA     = TallShellNoFaces build fail");
        sb.AppendLine("  PURPLE      = Prop");
        sb.AppendLine("  PINK        = Handhold");
        sb.AppendLine("  GRAY        = NameExclude");
        sb.AppendLine("  BROWN       = SmallLedge / AreaTooSmall");
        sb.AppendLine("  DARK RED    = ThickBoxVolume");
        sb.AppendLine("  DUSTY ROSE  = RailingStrip");
        sb.AppendLine("  CYAN        = BadOrientation");
        sb.AppendLine("  LIME        = DynamicRigidbody");
        sb.AppendLine("  BLUE        = Inactive / Disabled");
        sb.AppendLine("  BLACK       = ZeroBounds");
        sb.AppendLine("  WINE        = Damageable");
        sb.AppendLine("  WHITE       = other / trigger / player");
        RunTrace.Detail("COLORIZE", sb.ToString().TrimEnd());
    }

    public static int PaintAll(
        Transform searchRoot,
        Component host,
        LavaOverlayRoot overlayRoot,
        Config cfg,
        HashSet<int>? excludedIds,
        Dictionary<int, string> buildPaths,
        Dictionary<int, string> buildFails)
    {
        LogLegendOnce();

        var minUp = LevelGeom.MinUpDot(Mathf.Max(cfg.MaxTiltDegrees.Value, 35f));
        var parent = overlayRoot.transform;
        var painted = 0;
        var byTag = new Dictionary<string, int>();
        var seen = new HashSet<int>();

        void Consider(Collider col)
        {
            if (col == null || col.isTrigger)
                return;
            var cid = col.GetInstanceID();
            if (!seen.Add(cid))
                return;
            if (col.GetComponentInParent<LavaOverlayRoot>() != null)
                return;
            if (col.name.StartsWith("dbg_") || col.name.StartsWith("LavaOverlay_"))
                return;

            string tag;
            Color color;

            if (excludedIds != null && excludedIds.Contains(cid))
            {
                tag = "ExcludedStart";
                color = C_Handhold;
            }
            else if (buildPaths != null && buildPaths.TryGetValue(cid, out var path) &&
                     !string.IsNullOrEmpty(path))
            {
                tag = path;
                color = PathColor(path);
            }
            else if (buildFails != null && buildFails.TryGetValue(cid, out var fail) &&
                     !string.IsNullOrEmpty(fail))
            {
                tag = "Fail:" + fail;
                color = fail.Contains("Tall") ? C_TallFail : C_BuildFail;
            }
            else
            {
                var reject = LevelGeom.Diagnose(col, minUp, requireEnabled: false, requireActive: false,
                    out _);
                MapReject(reject, out tag, out color);
            }

            if (!PaintCollider(col, parent, color, tag))
                return;

            painted++;
            byTag.TryGetValue(tag, out var n);
            byTag[tag] = n + 1;
        }

        foreach (var col in searchRoot.GetComponentsInChildren<Collider>(true))
            Consider(col);
        if (host != null && host.transform != searchRoot)
        {
            foreach (var col in host.GetComponentsInChildren<Collider>(true))
                Consider(col);
        }

        var sum = new StringBuilder();
        sum.Append($"[COLORIZE] host='{host?.name}' painted={painted} tags=");
        foreach (var kv in byTag)
            sum.Append($" {kv.Key}={kv.Value}");
        RunTrace.Detail("COLORIZE", sum.ToString());
        Plugin.LogInfo($"Colorize: '{host?.name}' → {painted} colliders tinted (see runtrace legend).");
        return painted;
    }

    private static Color PathColor(string path)
    {
        if (path.Contains("Visual"))
            return C_Filtered;
        if (path.Contains("Collision") || path.Contains("Shared"))
            return C_Shared;
        if (path.Contains("Box"))
            return C_BoxTop;
        if (path.Contains("Ray"))
            return C_Ray;
        return C_BoxTop;
    }

    private static void MapReject(ClassifyReject reject, out string tag, out Color color)
    {
        tag = reject.ToString();
        color = reject switch
        {
            ClassifyReject.Ok => C_BuildFail, // ok but no build entry
            ClassifyReject.Prop => C_Prop,
            ClassifyReject.Handhold => C_Handhold,
            ClassifyReject.NameExclude => C_NameEx,
            ClassifyReject.SmallLedge => C_Ledge,
            ClassifyReject.AreaTooSmall => C_Ledge,
            ClassifyReject.ThickBoxVolume => C_Thick,
            ClassifyReject.WallLike => C_TallFail,
            ClassifyReject.RailingStrip => C_Rail,
            ClassifyReject.BadOrientation => C_Orient,
            ClassifyReject.DynamicRigidbody => C_Dyn,
            ClassifyReject.Inactive => C_Inactive,
            ClassifyReject.Disabled => C_Inactive,
            ClassifyReject.ZeroBounds => C_Zero,
            ClassifyReject.Damageable => C_Damage,
            ClassifyReject.Player => C_Other,
            ClassifyReject.NullOrTrigger => C_Other,
            ClassifyReject.OverlaySelf => C_Other,
            _ => C_Other,
        };
        if (reject == ClassifyReject.Ok)
            tag = "OkNoBuild";
    }

    private static bool PaintCollider(Collider col, Transform parent, Color color, string tag)
    {
        // Always under overlay root in world space — never parent to colliders (they animate).
        var go = new GameObject($"dbg_{tag}_{col.name}");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        Mesh? owned = null;
        MeshFilter mf;
        MeshRenderer mr;

        if (col is MeshCollider mc && mc.sharedMesh != null && mc.sharedMesh.vertexCount >= 3 &&
            TryBakeWorldMesh(mc, out owned) && owned != null)
        {
            mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = owned;
            mr = go.AddComponent<MeshRenderer>();
        }
        else
        {
            // Bounds box snapshot in world space (fixed at bake time).
            var b = col.bounds;
            if (b.size.sqrMagnitude < 1e-8f)
            {
                Object.Destroy(go);
                return false;
            }

            Object.Destroy(go);
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(go.GetComponent<Collider>());
            go.name = $"dbg_{tag}_{col.name}";
            go.transform.SetParent(parent, true);
            go.transform.position = b.center;
            go.transform.rotation = Quaternion.identity;
            go.transform.localScale = Vector3.Max(b.size, Vector3.one * 0.02f);
            mf = go.GetComponent<MeshFilter>();
            mr = go.GetComponent<MeshRenderer>();
        }

        mr.sharedMaterial = GetMat(color);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        var root = parent.GetComponent<LavaOverlayRoot>();
        if (root != null)
        {
            if (owned != null)
                root.AddOwnedMesh(owned);
            root.TrackRenderer(mr);
        }

        return true;
    }

    private static bool TryBakeWorldMesh(MeshCollider mc, out Mesh worldMesh)
    {
        worldMesh = null!;
        var shared = mc.sharedMesh;
        if (shared == null)
            return false;

        Vector3[] srcVerts;
        int[] tris;
        try
        {
            srcVerts = shared.vertices;
            tris = shared.triangles;
        }
        catch
        {
            return false; // non-readable
        }

        if (srcVerts == null || srcVerts.Length < 3 || tris == null || tris.Length < 3)
            return false;

        var tr = mc.transform;
        var worldVerts = new Vector3[srcVerts.Length];
        for (var i = 0; i < srcVerts.Length; i++)
            worldVerts[i] = tr.TransformPoint(srcVerts[i]);

        worldMesh = new Mesh
        {
            name = "TheFloorIsLava_Colorize",
            indexFormat = shared.indexFormat,
        };
        worldMesh.vertices = worldVerts;
        worldMesh.triangles = tris;
        if (shared.uv != null && shared.uv.Length == srcVerts.Length)
            worldMesh.uv = shared.uv;
        worldMesh.RecalculateNormals();
        worldMesh.RecalculateBounds();
        return true;
    }

    private static Material GetMat(Color c)
    {
        var key = $"{(int)(c.r * 40)}_{((int)(c.g * 40))}_{((int)(c.b * 40))}";
        if (Mats.TryGetValue(key, out var existing) && existing != null)
            return existing;

        var sh = Shader.Find("Unlit/Color")
                 ?? Shader.Find("Universal Render Pipeline/Unlit")
                 ?? Shader.Find("Sprites/Default")
                 ?? Shader.Find("Legacy Shaders/Unlit/Color")
                 ?? Shader.Find("Hidden/InternalErrorShader");
        var mat = new Material(sh);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", c);
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", c);
        try
        {
            mat.color = c;
        }
        catch
        {
            // some shaders reject .color
        }

        Mats[key] = mat;
        return mat;
    }
}
