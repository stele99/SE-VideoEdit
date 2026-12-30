using System.Security.Cryptography;
using System.Text;

namespace SEVideo.Core;

/// <summary>Hüllkurve einer Tondatei: Spitzenwerte für links/rechts, 200 pro Sekunde.</summary>
public sealed class Peaks
{
    public const int PerSecond = 200;
    const int Hop = AudioReader.Rate / PerSecond;
    /// <summary>Abwechselnd links/rechts, 0..255.</summary>
    public byte[] Data = Array.Empty<byte>();
    public volatile int Count;
    public volatile bool Done;

    public static string CacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SEVideo", "cache");
    internal static string CacheFile(string path, string version = "v1", string ext = ".peaks")
    {
        var fi = new FileInfo(path);
        var h = SHA256.HashData(Encoding.UTF8.GetBytes($"{version}|{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}"));
        return Path.Combine(CacheDir, Convert.ToHexString(h, 0, 12) + ext);
    }

    /// <summary>Berechnet die Hüllkurve; progress wird während des Lesens aufgerufen, damit sie wachsend sichtbar ist.</summary>
    public void Build(string path, double duration, Action? progress = null, CancellationToken ct = default)
    {
        string? cache = null;
        try
        {
            cache = CacheFile(path);
            if (File.Exists(cache)) { Data = File.ReadAllBytes(cache); Count = Data.Length / 2; Done = true; progress?.Invoke(); return; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        int total = Math.Max(1, (int)Math.Ceiling(duration * PerSecond));
        Data = new byte[total * 2];
        using var r = new AudioReader(path);
        const int Block = Hop * 200;
        var buf = new float[Block * 2];
        for (int i = 0; i < total; i += 200)
        {
            ct.ThrowIfCancellationRequested();
            r.Read((long)i * Hop, Block, buf);
            for (int k = 0; k < 200 && i + k < total; k++)
            {
                float l = 0, rr = 0;
                for (int s = k * Hop * 2, e = s + Hop * 2; s < e; s += 2) { l = Math.Max(l, Math.Abs(buf[s])); rr = Math.Max(rr, Math.Abs(buf[s + 1])); }
                Data[(i + k) * 2] = (byte)Math.Min(255, l * 255 + .5f); Data[(i + k) * 2 + 1] = (byte)Math.Min(255, rr * 255 + .5f);
            }
            Count = Math.Min(total, i + 200);
            if (i % 12000 == 0) progress?.Invoke();
        }
        Done = true;
        if (cache != null)
            try { Directory.CreateDirectory(CacheDir); File.WriteAllBytes(cache, Data); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        progress?.Invoke();
    }

    /// <summary>Höchster Pegel (0..1) im Quellbereich.</summary>
    public double Max(double from, double to)
    {
        int a = Math.Clamp((int)(from * PerSecond), 0, Count), b = Math.Clamp((int)Math.Ceiling(to * PerSecond), 0, Count), m = 0;
        for (int i = a * 2; i < b * 2; i++) m = Math.Max(m, Data[i]);
        return m / 255.0;
    }
}
