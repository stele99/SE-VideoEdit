using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SEVideo.Core;

namespace SEVideo;

public static class Imaging
{
    public static BitmapSource ToBitmap(this Frame f)
    {
        var b = BitmapSource.Create(f.W, f.H, 96, 96, f.Opaque ? PixelFormats.Bgr32 : PixelFormats.Pbgra32, null, f.Data, f.Stride);
        b.Freeze();
        return b;
    }

    /// <summary>Unbearbeitetes Quellbild eines Clips zur Projektzeit t, eingepasst in maxW x maxH.</summary>
    public static Frame? SourceFrame(Project p, Clip c, double t, int maxW, int maxH)
    {
        var m = p.MediaOf(c);
        if (m is not { HasVideo: true }) return null;
        double k = Math.Min(1, Math.Min((double)maxW / m.Width, (double)maxH / m.Height));
        int w = Math.Max(2, (int)(m.Width * k)), h = Math.Max(2, (int)(m.Height * k));
        double st = c.SourceAt(c.Start + Math.Clamp(t - c.Start, 0, Math.Max(0, c.Duration - p.Frame)));
        try { using var r = new VideoReader(c.Path); return r.GetFrame(st, 0, 0, 1, 1, w, h, c.Video.Deinterlace); }
        catch (Exception e) when (e is MediaException or IOException) { return null; }
    }
}

/// <summary>Miniaturbilder für Timeline und Medienliste; neueste Anfragen zuerst.</summary>
public sealed class ThumbService : IDisposable
{
    public const int Height = 72;
    readonly ConcurrentDictionary<(string, long), BitmapSource?> _cache = new();
    readonly LinkedList<(MediaInfo M, long Ms)> _todo = new();
    readonly object _lock = new();
    readonly SemaphoreSlim _sig = new(0);
    volatile bool _quit; readonly ManualResetEventSlim _closed = new(true);
    public event Action? Updated;

    public ThumbService() => new Thread(Work) { IsBackground = true, Name = "Thumbs", Priority = ThreadPriority.BelowNormal }.Start();

    public BitmapSource? Get(MediaInfo m, double t)
    {
        long ms = m.IsImage ? 0 : (long)(t * 1000);
        if (_cache.TryGetValue((m.Path, ms), out var b)) return b;
        lock (_lock)
        {
            if (_todo.Any(x => x.M.Path == m.Path && x.Ms == ms)) return null;
            _todo.AddFirst((m, ms));
            while (_todo.Count > 200) _todo.RemoveLast();
        }
        _sig.Release();
        return null;
    }

    /// <summary>Gibt alle geöffneten Dateien frei und verwirft offene Aufträge für diese Pfade.</summary>
    public void CloseFiles(ICollection<string> paths)
    {
        lock (_lock) for (var n = _todo.First; n != null;) { var x = n.Next; if (paths.Contains(n.Value.M.Path)) _todo.Remove(n); n = x; }
        _closed.Reset(); _sig.Release(); _closed.Wait(1500);
    }

    void Work()
    {
        var readers = new List<VideoReader>();
        var bad = new HashSet<string>();
        while (!_quit)
        {
            _sig.Wait();
            if (!_closed.IsSet) { readers.ForEach(r => r.Dispose()); readers.Clear(); _closed.Set(); }
            (MediaInfo M, long Ms) job;
            lock (_lock) { if (_todo.Count == 0) continue; job = _todo.First!.Value; _todo.RemoveFirst(); }
            if (_quit) break;
            if (_cache.Count > 3000) _cache.Clear();
            BitmapSource? bmp = null;
            if (!bad.Contains(job.M.Path))
                try
                {
                    var r = readers.FirstOrDefault(x => x.Path == job.M.Path);
                    if (r == null)
                    {
                        r = new VideoReader(job.M.Path); readers.Add(r);
                        if (readers.Count > 4) { readers[0].Dispose(); readers.RemoveAt(0); }
                    }
                    int w = Math.Clamp((int)Math.Round((double)Height * job.M.Width / job.M.Height), 8, 400);
                    // Bis Full HD exakt; darüber genügt das nächste Schlüsselbild, sonst dauert es bei 4K zu lange
                    using var f = r.GetFrame(job.Ms / 1000.0, 0, 0, 1, 1, w, Height, false, exact: (long)job.M.Width * job.M.Height <= 1920 * 1200);
                    if (f != null) { PixelOps.Premultiply(f); bmp = f.ToBitmap(); }
                }
                catch (Exception e) when (e is MediaException or IOException) { bad.Add(job.M.Path); }
            _cache[(job.M.Path, job.Ms)] = bmp;
            Updated?.Invoke();
        }
        readers.ForEach(r => r.Dispose());
    }
    public void Dispose() { _quit = true; _sig.Release(); }
}

public sealed class PeakService
{
    readonly ConcurrentDictionary<string, Peaks> _all = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim _slots = new(2);
    public event Action? Updated;
    public Peaks Get(MediaInfo m) => _all.GetOrAdd(m.Path, _ =>
    {
        var p = new Peaks();
        Task.Run(async () =>
        {
            await _slots.WaitAsync();
            try { p.Build(m.Path, m.Duration, () => Updated?.Invoke()); }
            catch (Exception e) { App.Log(e); }
            finally { _slots.Release(); }
        });
        return p;
    });
}

public static class Fmt
{
    /// <summary>Zeitcode hh:mm:ss:ff; bei 29,97/59,94 mit Semikolon wie in VEGAS.</summary>
    public static string Tc(Project p, double t)
    {
        long f = Math.Max(0, p.ToFrame(t));
        double fps = p.Settings.Fps;
        long s = (long)Math.Floor(f / fps + 1e-9);
        long ff = f - (long)Math.Ceiling(s * fps - 1e-9);
        return $"{s / 3600:00}:{s / 60 % 60:00}:{s % 60:00}{(p.Settings.FpsDen == 1001 ? ';' : ':')}{ff:00}";
    }
    public static string Db(double db) => db <= -60 ? "-∞ dB" : $"{db:+0.0;-0.0;0.0} dB";
    public static string Fps(int num, int den) => den == 0 ? "?" : ((double)num / den).ToString("0.###");
    public static string Size(long b) => b > 1 << 30 ? $"{b / 1073741824.0:0.0} GB" : b > 1 << 20 ? $"{b / 1048576.0:0.0} MB" : $"{b / 1024.0:0} KB";
}
