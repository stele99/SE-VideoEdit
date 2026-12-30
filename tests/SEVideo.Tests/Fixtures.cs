using SEVideo.Core;

namespace SEVideo.Tests;

/// <summary>Erzeugt einmalig Testmedien: Clip mit lesbarer Framenummer, Töne, Farbflächen.</summary>
public sealed class Media : IDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("sevideo-test-").FullName;
    public string Numbered => P("num.mp4");   // 640x360, 25 fps, 6 s, Framenummer als Balkencode, Ton 1000 Hz links/500 Hz rechts
    public string Tone440 => P("t440.wav");
    public string Red => P("red.bmp");
    public string Blue => P("blue.bmp");
    public string Green => P("green.bmp");    // grüner Hintergrund, rotes Quadrat in der Mitte
    public string Quad => P("quad.bmp");      // vier Farbecken: rot, grün / blau, weiß
    public string P(string n) => Path.Combine(Dir, n);

    public Media()
    {
        Wav(Tone440, 10, t => (0.5 * Math.Sin(2 * Math.PI * 440 * t), 0.5 * Math.Sin(2 * Math.PI * 440 * t)));
        Wav(P("stereo.wav"), 6, t => (0.4 * Math.Sin(2 * Math.PI * 1000 * t), 0.4 * Math.Sin(2 * Math.PI * 500 * t)));
        Bmp(Red, 320, 180, (x, y) => (220, 30, 30));
        Bmp(Blue, 320, 180, (x, y) => (30, 30, 220));
        Bmp(Green, 320, 180, (x, y) => x is > 120 and < 200 && y is > 50 and < 130 ? (220, 30, 30) : (0, 200, 0));
        Bmp(Quad, 320, 180, (x, y) => (x < 160, y < 90) switch { (true, true) => (200, 0, 0), (false, true) => (0, 200, 0), (true, false) => (0, 0, 200), _ => (200, 200, 200) });
        var p = new Project { Settings = new() { Width = 640, Height = 360 } };
        var v = p.AddTrack(TrackKind.Video, "V"); var a = p.AddTrack(TrackKind.Audio, "A");
        for (int i = 0; i < 150; i++)
        {
            int n = i;
            string f = P($"n{i}.bmp");
            Bmp(f, 640, 360, (x, y) => { int bit = x / 80; bool on = (n >> bit & 1) != 0; return on ? (235, 235, 235) : (20, 20, 20); });
            var c = p.InsertMedia(MediaProbe.Probe(f), i / 25.0, v)[0];
            c.Duration = p.Frame;
        }
        p.InsertMedia(MediaProbe.Probe(P("stereo.wav")), 0, a);
        Exporter.Run(p, new ExportSettings { Path = Numbered, Width = 640, Height = 360, To = 6, Quality = 16, Preset = "veryfast" });
    }

    public static int ReadNumber(Frame f)
    {
        int n = 0;
        for (int b = 0; b < 8; b++) if (f.At((int)((b + 0.5) * f.W / 8), f.H / 2).G > 128) n |= 1 << b;
        return n;
    }

    public static void Wav(string path, double sec, Func<double, (double, double)> f)
    {
        int n = (int)(sec * 48000);
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + n * 4); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(48000); w.Write(192000); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(n * 4);
        for (int i = 0; i < n; i++) { var (l, r) = f(i / 48000.0); w.Write((short)(l * 32767)); w.Write((short)(r * 32767)); }
    }

    public static void Bmp(string path, int w, int h, Func<int, int, (int R, int G, int B)> f)
    {
        int row = (w * 3 + 3) / 4 * 4;
        var d = new byte[54 + row * h];
        using var ms = new MemoryStream(d); using var bw = new BinaryWriter(ms);
        bw.Write("BM"u8); bw.Write(d.Length); bw.Write(0); bw.Write(54); bw.Write(40); bw.Write(w); bw.Write(h); bw.Write((short)1); bw.Write((short)24); bw.Write(0); bw.Write(row * h); bw.Write(0L); bw.Write(0L);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (r, g, b) = f(x, y); int o = 54 + (h - 1 - y) * row + x * 3;
                d[o] = (byte)b; d[o + 1] = (byte)g; d[o + 2] = (byte)r;
            }
        File.WriteAllBytes(path, d);
    }

    /// <summary>Amplitude einer Frequenz (Goertzel) in einem Kanal.</summary>
    public static double Amp(float[] x, int ch, double hz, int from, int n)
    {
        double re = 0, im = 0;
        for (int i = 0; i < n; i++) { double w = 2 * Math.PI * hz * i / 48000; re += x[(from + i) * 2 + ch] * Math.Cos(w); im += x[(from + i) * 2 + ch] * Math.Sin(w); }
        return 2 * Math.Sqrt(re * re + im * im) / n;
    }

    public void Dispose() { try { Directory.Delete(Dir, true); } catch (IOException) { } }
}

[CollectionDefinition("media")] public class MediaCollection : ICollectionFixture<Media> { }
