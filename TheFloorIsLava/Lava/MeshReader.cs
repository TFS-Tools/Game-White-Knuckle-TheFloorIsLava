// Reads mesh positions and triangles, also from meshes that are not CPU-readable.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TheFloorIsLava.Lava;

/// <summary>Object-space positions and triangle indices of one mesh (all triangle submeshes).</summary>
internal sealed class MeshData
{
    public Vector3[] Positions = Array.Empty<Vector3>();
    public int[] Triangles = Array.Empty<int>();

    /// <summary>Per submesh: first index into <see cref="Triangles"/> and index count (0 for non-triangle submeshes).</summary>
    public int[] SubStart = Array.Empty<int>();
    public int[] SubCount = Array.Empty<int>();
}

/// <summary>
/// Gets mesh triangles. Most White Knuckle level meshes are not readable on the CPU,
/// so for those we copy the vertex and index buffers back from the GPU.
/// Results are cached per mesh, because levels reuse the same meshes many times.
/// </summary>
internal static class MeshReader
{
    private static readonly Dictionary<int, MeshData?> Cache = new();
    private static readonly Dictionary<int, Pending> InFlight = new();

    public static int GpuReads { get; private set; }
    public static int GpuFails { get; private set; }
    public static string LastError { get; private set; } = "";

    private sealed class Pending
    {
        public Mesh Mesh = null!;
        public AsyncGPUReadbackRequest VertexReq;
        public AsyncGPUReadbackRequest IndexReq;
        // Readback data lives only in the frame the request completes, so the callbacks copy it.
        public byte[]? VertexBytes;
        public byte[]? IndexBytes;
        public bool VertexDone;
        public bool IndexDone;
        public bool Failed;
        public GraphicsBuffer? VertexBuf;
        public GraphicsBuffer? IndexBuf;
        public int Stream;
        public int Stride;
        public int Offset;
        public VertexAttributeFormat Format;
        public int Dimension;
    }

    public static void ClearCache()
    {
        foreach (var p in InFlight.Values)
            DisposeBuffers(p);
        InFlight.Clear();
        Cache.Clear();
    }

    /// <summary>
    /// Returns true when the result is known. <paramref name="data"/> is null when the mesh
    /// cannot be read. Returns false while a GPU copy is still running: call again later.
    /// </summary>
    public static bool TryGet(Mesh mesh, out MeshData? data)
    {
        data = null;
        if (mesh == null)
            return true;

        var id = mesh.GetInstanceID();
        if (Cache.TryGetValue(id, out data))
            return true;

        if (InFlight.TryGetValue(id, out var pending))
        {
            if (!pending.VertexDone || !pending.IndexDone)
                return false;
            InFlight.Remove(id);
            data = Finish(pending);
            Cache[id] = data;
            return true;
        }

        if (mesh.isReadable)
        {
            data = ReadCpu(mesh);
            Cache[id] = data;
            return true;
        }

        pending = StartGpu(mesh);
        if (pending == null)
        {
            Cache[id] = null;
            return true;
        }
        InFlight[id] = pending;
        return false;
    }

    /// <summary>Blocks until every queued GPU copy is done (used by tests and the menu bake).</summary>
    public static void WaitAll()
    {
        foreach (var p in InFlight.Values)
        {
            p.VertexReq.WaitForCompletion();
            p.IndexReq.WaitForCompletion();
        }
    }

    private static MeshData? ReadCpu(Mesh mesh)
    {
        try
        {
            var tris = new List<int>();
            var starts = new int[mesh.subMeshCount];
            var counts = new int[mesh.subMeshCount];
            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                starts[s] = tris.Count;
                if (mesh.GetTopology(s) == MeshTopology.Triangles)
                    tris.AddRange(mesh.GetTriangles(s));
                counts[s] = tris.Count - starts[s];
            }
            return new MeshData
            {
                Positions = mesh.vertices, Triangles = tris.ToArray(), SubStart = starts, SubCount = counts,
            };
        }
        catch (Exception e)
        {
            LastError = $"cpu '{mesh.name}': {e.Message}";
            return null;
        }
    }

    private static Pending? StartGpu(Mesh mesh)
    {
        GraphicsBuffer? vb = null;
        GraphicsBuffer? ib = null;
        try
        {
            if (!mesh.HasVertexAttribute(VertexAttribute.Position) || mesh.vertexCount == 0)
                return null;

            var stream = mesh.GetVertexAttributeStream(VertexAttribute.Position);
            var format = mesh.GetVertexAttributeFormat(VertexAttribute.Position);
            var dim = mesh.GetVertexAttributeDimension(VertexAttribute.Position);
            if (dim < 3 || (format != VertexAttributeFormat.Float32 && format != VertexAttributeFormat.Float16))
            {
                LastError = $"gpu '{mesh.name}': position format {format}x{dim}";
                GpuFails++;
                return null;
            }

            vb = mesh.GetVertexBuffer(stream);
            ib = mesh.GetIndexBuffer();
            if (vb == null || ib == null)
            {
                LastError = $"gpu '{mesh.name}': no GPU buffer";
                GpuFails++;
                vb?.Dispose();
                ib?.Dispose();
                return null;
            }

            var p = new Pending
            {
                Mesh = mesh,
                VertexBuf = vb,
                IndexBuf = ib,
                Stream = stream,
                Stride = mesh.GetVertexBufferStride(stream),
                Offset = mesh.GetVertexAttributeOffset(VertexAttribute.Position),
                Format = format,
                Dimension = dim,
            };
            p.VertexReq = AsyncGPUReadback.Request(vb, r =>
            {
                if (r.hasError) p.Failed = true;
                else p.VertexBytes = r.GetData<byte>().ToArray();
                p.VertexDone = true;
            });
            p.IndexReq = AsyncGPUReadback.Request(ib, r =>
            {
                if (r.hasError) p.Failed = true;
                else p.IndexBytes = r.GetData<byte>().ToArray();
                p.IndexDone = true;
            });
            return p;
        }
        catch (Exception e)
        {
            LastError = $"gpu '{mesh.name}': {e.GetType().Name}: {e.Message}";
            GpuFails++;
            vb?.Dispose();
            ib?.Dispose();
            return null;
        }
    }

    private static MeshData? Finish(Pending p)
    {
        try
        {
            if (p.Mesh == null || p.Failed || p.VertexBytes == null || p.IndexBytes == null)
            {
                LastError = $"gpu readback error '{(p.Mesh != null ? p.Mesh.name : "?")}'";
                GpuFails++;
                return null;
            }

            var vbytes = p.VertexBytes;
            var ibytes = p.IndexBytes;
            var count = p.Mesh.vertexCount;
            var pos = new Vector3[count];
            for (var i = 0; i < count; i++)
            {
                var o = i * p.Stride + p.Offset;
                if (p.Format == VertexAttributeFormat.Float32)
                {
                    if (o + 12 > vbytes.Length)
                        break;
                    pos[i] = new Vector3(F32(vbytes, o), F32(vbytes, o + 4), F32(vbytes, o + 8));
                }
                else
                {
                    if (o + 6 > vbytes.Length)
                        break;
                    pos[i] = new Vector3(F16(vbytes, o), F16(vbytes, o + 2), F16(vbytes, o + 4));
                }
            }

            var wide = p.Mesh.indexFormat == IndexFormat.UInt32;
            var tris = new List<int>();
            var subs = p.Mesh.subMeshCount;
            var starts = new int[subs];
            var counts = new int[subs];
            for (var s = 0; s < subs; s++)
            {
                starts[s] = tris.Count;
                var sm = p.Mesh.GetSubMesh(s);
                if (sm.topology != MeshTopology.Triangles)
                    continue;
                for (var k = 0; k + 2 < sm.indexCount; k += 3)
                {
                    var a = Index(ibytes, sm.indexStart + k, wide) + sm.baseVertex;
                    var b = Index(ibytes, sm.indexStart + k + 1, wide) + sm.baseVertex;
                    var c = Index(ibytes, sm.indexStart + k + 2, wide) + sm.baseVertex;
                    if ((uint)a >= (uint)count || (uint)b >= (uint)count || (uint)c >= (uint)count)
                        continue;
                    tris.Add(a);
                    tris.Add(b);
                    tris.Add(c);
                }
                counts[s] = tris.Count - starts[s];
            }

            GpuReads++;
            return new MeshData { Positions = pos, Triangles = tris.ToArray(), SubStart = starts, SubCount = counts };
        }
        catch (Exception e)
        {
            LastError = $"gpu finish: {e.GetType().Name}: {e.Message}";
            GpuFails++;
            return null;
        }
        finally
        {
            DisposeBuffers(p);
        }
    }

    private static void DisposeBuffers(Pending p)
    {
        p.VertexBuf?.Dispose();
        p.IndexBuf?.Dispose();
        p.VertexBuf = null;
        p.IndexBuf = null;
    }

    private static int Index(byte[] b, int i, bool wide)
    {
        if (wide)
        {
            var o = i * 4;
            if (o + 4 > b.Length)
                return -1;
            return b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
        }
        var o2 = i * 2;
        if (o2 + 2 > b.Length)
            return -1;
        return b[o2] | (b[o2 + 1] << 8);
    }

    private static float F32(byte[] b, int o)
    {
        var bits = b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
        return BitConverter.Int32BitsToSingle(bits);
    }

    private static float F16(byte[] b, int o) =>
        Mathf.HalfToFloat((ushort)(b[o] | (b[o + 1] << 8)));
}
