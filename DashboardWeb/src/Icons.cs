using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using BepInEx;
using UnityEngine;

namespace DashboardWeb;

/// <summary>
/// Converts the game's original sprites (item/tech/vein icons) into PNG bytes, lazily and on the
/// main thread. Disk-cached under BepInEx\config\DashboardWeb\icons.
/// </summary>
internal sealed class IconService
{
    private static readonly Regex RefPattern = new Regex(@"^(?<kind>item|tech|vein):(?<id>\d{1,10})$", RegexOptions.CultureInvariant);

    private readonly Dictionary<string, byte[]> _memory = new(StringComparer.Ordinal);
    private readonly HashSet<string> _queued = new(StringComparer.Ordinal);
    private readonly Queue<string> _queue = new();
    private int _queuedCount;
    private readonly string _diskDir;
    private readonly object _diskGate = new();
    private bool _diskDirReady;

    public IconService()
    {
        _diskDir = Path.Combine(Paths.ConfigPath, "DashboardWeb", "icons");
    }

    public static bool IsValidRef(string iconRef) => !string.IsNullOrEmpty(iconRef) && RefPattern.IsMatch(iconRef);

    public bool TryGetPng(string iconRef, out byte[] png)
    {
        lock (_memory)
        {
            if (_memory.TryGetValue(iconRef, out png!)) return png.Length > 0;
        }

        if (TryLoadFromDisk(iconRef, out png))
        {
            lock (_memory) _memory[iconRef] = png;
            return true;
        }
        return false;
    }

    public void Request(string iconRef)
    {
        if (!IsValidRef(iconRef)) return;
        lock (_memory)
        {
            if (_memory.ContainsKey(iconRef) || _queued.Contains(iconRef)) return;
            _queued.Add(iconRef);
            _queue.Enqueue(iconRef);
            _queuedCount++;
        }
    }

    /// <summary>Main thread: converts at most a few icons per frame to avoid hitches.</summary>
    public void Tick()
    {
        // One volatile read per frame when the queue is empty; no lock or allocation.
        if (Volatile.Read(ref _queuedCount) == 0) return;
        long started = Stopwatch.GetTimestamp();
        for (int i = 0; i < 4; i++)
        {
            string iconRef;
            lock (_memory)
            {
                if (_queue.Count == 0) return;
                iconRef = _queue.Dequeue();
                _queued.Remove(iconRef);
                _queuedCount--;
            }

            try
            {
                if (TryGenerate(iconRef, out byte[] png))
                {
                    lock (_memory) _memory[iconRef] = png;
                    // Disk persistence is not on the critical path: serve from memory and
                    // write on a worker so first-screen icon extraction does not stall frames.
                    ThreadPool.QueueUserWorkItem(_ => SaveToDisk(iconRef, png));
                }
                // A sprite may be absent during loading. A later client retry can queue it again.
            }
            catch (Exception ex)
            {
                // The game may still be loading (LDB not ready); retry on a later request instead of
                // permanently caching a negative result.
                DashboardWebPlugin.Log?.LogDebug($"DashboardWeb: icon {iconRef} failed: {ex.GetType().Name}: {ex.Message}");
            }
            if (Stopwatch.GetTimestamp() - started >= Stopwatch.Frequency / 700) break; // ~1.4 ms/frame
        }
    }

    private bool TryGenerate(string iconRef, out byte[] png)
    {
        png = Array.Empty<byte>();
        Match match = RefPattern.Match(iconRef);
        if (!match.Success) return false;
        string kind = match.Groups["kind"].Value;
        if (!int.TryParse(match.Groups["id"].Value, out int id) || id <= 0) return false;

        Sprite? sprite = null;
        switch (kind)
        {
            case "item": sprite = LDB.items.Select(id)?.iconSprite; break;
            case "tech": sprite = LDB.techs.Select(id)?.iconSprite; break;
            case "vein": sprite = LDB.veins.Select(id)?.iconSprite; break;
        }
        if (sprite == null) return false;

        Texture2D? texture = sprite.texture;
        if (texture == null) return false;

        Rect rect = sprite.textureRect;
        if (rect.width < 1f || rect.height < 1f)
            rect = sprite.rect;
        if (rect.width < 1f || rect.height < 1f) return false;

        int width = Mathf.Clamp(Mathf.RoundToInt(rect.width), 1, 256);
        int height = Mathf.Clamp(Mathf.RoundToInt(rect.height), 1, 256);

        RenderTexture? rt = null;
        Texture2D? copy = null;
        RenderTexture? previous = RenderTexture.active;
        try
        {
            rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var scale = new Vector2(rect.width / texture.width, rect.height / texture.height);
            var offset = new Vector2(rect.x / texture.width, rect.y / texture.height);
            Graphics.Blit(texture, rt, scale, offset);
            RenderTexture.active = rt;
            copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            copy.Apply(false, false);
            png = copy.EncodeToPNG();
            return png != null && png.Length > 0;
        }
        finally
        {
            RenderTexture.active = previous;
            if (rt != null) RenderTexture.ReleaseTemporary(rt);
            if (copy != null) UnityEngine.Object.Destroy(copy);
        }
    }

    private bool TryLoadFromDisk(string iconRef, out byte[] png)
    {
        png = Array.Empty<byte>();
        try
        {
            string path = DiskPathOf(iconRef);
            if (!File.Exists(path)) return false;
            png = File.ReadAllBytes(path);
            if (png.Length == 0)
            {
                png = Array.Empty<byte>();
                return false;
            }
            return true;
        }
        catch
        {
            png = Array.Empty<byte>();
            return false;
        }
    }

    private void SaveToDisk(string iconRef, byte[] png)
    {
        try
        {
            lock (_diskGate)
            {
                if (!_diskDirReady)
                {
                    Directory.CreateDirectory(_diskDir);
                    _diskDirReady = true;
                }
            }
            File.WriteAllBytes(DiskPathOf(iconRef), png);
        }
        catch (Exception ex)
        {
            DashboardWebPlugin.Log?.LogDebug($"DashboardWeb: icon cache write failed: {ex.Message}");
        }
    }

    private string DiskPathOf(string iconRef)
    {
        string safe = iconRef.Replace(':', '-');
        return Path.Combine(_diskDir, safe + ".png");
    }
}
