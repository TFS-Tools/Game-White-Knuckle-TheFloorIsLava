// One lava skin: a child of a level renderer that covers its upward-facing triangles.

using System.Collections.Generic;
using UnityEngine;

namespace TheFloorIsLava.Lava;

/// <summary>
/// Lava skin on one level renderer. It is a child of that renderer, so it moves, hides
/// and unloads together with the level. It also answers "is this point on lava?".
/// </summary>
internal sealed class LavaPatch : MonoBehaviour
{
    private static readonly List<LavaPatch> All = new();
    private static readonly HashSet<int> Sources = new();
    private int _sourceId;

    /// <summary>True when this level renderer already carries a lava skin.</summary>
    public static bool HasSkin(MeshRenderer mr) => mr != null && Sources.Contains(mr.GetInstanceID());

    /// <summary>Instance id of the M_Level (or scene root) that owns this patch.</summary>
    public int OwnerId;

    public Mesh? Mesh;
    public MeshRenderer? Renderer;
    public int TriangleCount;
    public int SkinTriangles;

    // Unlifted top triangles in world space at bake time, plus a 2D grid over X/Z.
    private Vector3[] _tris = System.Array.Empty<Vector3>();
    private Dictionary<long, List<int>> _grid = new();
    private float _cell = 1f;
    private Matrix4x4 _bakeLocalToWorld;
    private Bounds _bakeBounds;

    public static IReadOnlyList<LavaPatch> Live => All;

    public static int LiveCount
    {
        get
        {
            Prune();
            return All.Count;
        }
    }

    public void Init(int ownerId, Mesh mesh, MeshRenderer skin, MeshRenderer mr, List<Vector3> worldTris, Bounds worldBounds)
    {
        OwnerId = ownerId;
        _sourceId = mr.GetInstanceID();
        Sources.Add(_sourceId);
        Mesh = mesh;
        Renderer = skin;
        TriangleCount = worldTris.Count / 3;
        SkinTriangles = (int)(mesh.GetIndexCount(0) / 3);
        _tris = worldTris.ToArray();
        _bakeLocalToWorld = transform.localToWorldMatrix;
        _bakeBounds = worldBounds;
        _bakeBounds.Expand(new Vector3(0.1f, 0.6f, 0.1f));

        var size = Mathf.Max(worldBounds.size.x, worldBounds.size.z);
        _cell = Mathf.Clamp(size / 24f, 0.75f, 6f);
        _grid = new Dictionary<long, List<int>>();
        for (var t = 0; t < TriangleCount; t++)
        {
            var a = _tris[t * 3];
            var b = _tris[t * 3 + 1];
            var c = _tris[t * 3 + 2];
            var x0 = Cell(Mathf.Min(a.x, Mathf.Min(b.x, c.x)));
            var x1 = Cell(Mathf.Max(a.x, Mathf.Max(b.x, c.x)));
            var z0 = Cell(Mathf.Min(a.z, Mathf.Min(b.z, c.z)));
            var z1 = Cell(Mathf.Max(a.z, Mathf.Max(b.z, c.z)));
            for (var x = x0; x <= x1; x++)
            {
                for (var z = z0; z <= z1; z++)
                {
                    var key = Key(x, z);
                    if (!_grid.TryGetValue(key, out var list))
                        _grid[key] = list = new List<int>(4);
                    list.Add(t);
                }
            }
        }

        All.Add(this);
    }

    /// <summary>Removes the skin now (registry at once, GameObject at end of frame).</summary>
    public void Kill()
    {
        All.Remove(this);
        Sources.Remove(_sourceId);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        All.Remove(this);
        Sources.Remove(_sourceId);
        if (Mesh != null)
            Destroy(Mesh);
    }

    public static void Prune()
    {
        for (var i = All.Count - 1; i >= 0; i--)
        {
            if (All[i] == null)
                All.RemoveAt(i);
        }
    }

    /// <summary>
    /// True when <paramref name="worldPoint"/> lies on a visible lava surface
    /// (within <paramref name="tolerance"/> meters vertically).
    /// </summary>
    public static bool IsLavaAt(Vector3 worldPoint, float tolerance)
    {
        for (var i = All.Count - 1; i >= 0; i--)
        {
            var p = All[i];
            if (p == null)
            {
                All.RemoveAt(i);
                continue;
            }
            // Hidden by draw distance or ShowVisuals still burns; only inactive levels do not.
            if (!p.isActiveAndEnabled)
                continue;
            if (p.Contains(worldPoint, tolerance))
                return true;
        }
        return false;
    }

    private bool Contains(Vector3 world, float tolerance)
    {
        // Move the point back into the frame the triangles were baked in (handles moving platforms).
        var now = transform.localToWorldMatrix;
        var q = now == _bakeLocalToWorld
            ? world
            : _bakeLocalToWorld.MultiplyPoint3x4(now.inverse.MultiplyPoint3x4(world));

        if (!_bakeBounds.Contains(q))
            return false;
        if (!_grid.TryGetValue(Key(Cell(q.x), Cell(q.z)), out var list))
            return false;

        foreach (var t in list)
        {
            if (SurfaceY(_tris[t * 3], _tris[t * 3 + 1], _tris[t * 3 + 2], q.x, q.z, out var y) &&
                Mathf.Abs(q.y - y) <= tolerance)
                return true;
        }
        return false;
    }

    /// <summary>Height of the triangle plane at (x, z), if (x, z) is inside the triangle seen from above.</summary>
    private static bool SurfaceY(Vector3 a, Vector3 b, Vector3 c, float x, float z, out float y)
    {
        y = 0f;
        var d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
        if (Mathf.Abs(d) < 1e-8f)
            return false;
        var w1 = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / d;
        var w2 = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / d;
        var w3 = 1f - w1 - w2;
        const float eps = -0.02f;
        if (w1 < eps || w2 < eps || w3 < eps)
            return false;
        y = w1 * a.y + w2 * b.y + w3 * c.y;
        return true;
    }

    private int Cell(float v) => Mathf.FloorToInt(v / _cell);

    private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
}
