// Session file trace for diagnosing lava bake / level hooks during a climb.

using System;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;

namespace TheFloorIsLava;

/// <summary>
/// Writes a dedicated run trace to BepInEx/TheFloorIsLava-runtrace.txt
/// (and mirrors important lines to the BepInEx log).
/// </summary>
internal static class RunTrace
{
    private static readonly object Gate = new();
    private static StreamWriter? _writer;
    private static string? _path;
    private static bool _enabled = true;

    public static string? Path => _path;

    public static void SetEnabled(bool enabled) => _enabled = enabled;

    public static void EnsureOpen()
    {
        if (!_enabled || _writer != null)
            return;

        lock (Gate)
        {
            if (_writer != null)
                return;
            try
            {
                _path = System.IO.Path.Combine(Paths.BepInExRootPath, "TheFloorIsLava-runtrace.txt");
                _writer = new StreamWriter(_path, append: false, Encoding.UTF8) { AutoFlush = true };
                WriteRaw($"=== TheFloorIsLava run trace {DateTime.Now:yyyy-MM-dd HH:mm:ss} v{Plugin.Version} ===");
                WriteRaw($"Game root: {Paths.GameRootPath}");
                WriteRaw("Tags: [COVER]=per-level summary  [HIT]=interesting painted  [MISS]=interesting skipped/failed");
                WriteRaw("MISS reasons: REJECT:<ClassifyReject> | FAIL:<BuildFail> | INACTIVE | ZERO-BOUNDS");
                WriteRaw("Focus names: L_*/LU_*/platform/pipe/beam/silo/hull/floor/ledge/vent/structure/…");
                WriteRaw("");
            }
            catch (Exception e)
            {
                Plugin.LogInfo($"RunTrace open failed: {e.Message}");
            }
        }
    }

    public static void Close(string reason)
    {
        lock (Gate)
        {
            if (_writer == null)
                return;
            try
            {
                WriteRaw($"=== trace closed ({reason}) {DateTime.Now:HH:mm:ss} ===");
                _writer.Flush();
                _writer.Dispose();
            }
            catch { /* ignore */ }
            _writer = null;
        }
    }

    public static void Event(string category, string message)
    {
        if (!_enabled)
            return;
        EnsureOpen();
        var line = $"[{Time.unscaledTime,8:F2}] [{category}] {message}";
        WriteRaw(line);
        // COVER/MISS/HIT stay file-only to keep BepInEx log readable.
        if (category is "COVER" or "MISS" or "HIT")
            return;
        Plugin.LogInfo($"TRACE {category}: {message}");
    }

    public static void Detail(string category, string message)
    {
        if (!_enabled)
            return;
        EnsureOpen();
        WriteRaw($"[{Time.unscaledTime,8:F2}] [{category}] {message}");
    }

    private static void WriteRaw(string line)
    {
        lock (Gate)
        {
            try { _writer?.WriteLine(line); }
            catch { /* ignore */ }
        }
    }
}
