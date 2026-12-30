using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace SEVideo.Core;

/// <summary>Bewertung einer Aufnahme, vier Werte pro Sekunde, alle 0..255.</summary>
public sealed class ClipAnalysis
{
    public const double Step = .25;
    public const int SigLen = 48;
    /// <summary>Güte: scharf, hell genug, ruhig. 0 = unbrauchbar.</summary>
    public byte[] Quality { get; set; } = [];
    public byte[] Faces { get; set; } = [];
    public byte[] Motion { get; set; } = [];
    public byte[] Speech { get; set; } = [];
    /// <summary>Lachen, Applaus, Jubel.</summary>
    public byte[] Joy { get; set; } = [];
    /// <summary>Musik; nur bei der reinen Tonauswertung gefüllt.</summary>
    public byte[] Music { get; set; } = [];
    /// <summary>Mittlerer Pegel, 0 = -60 dB, 255 = 0 dB.</summary>
    public byte[] Loud { get; set; } = [];
    /// <summary>Spitzenpegel auf derselben Skala.</summary>
    public byte[] Peak { get; set; } = [];
    public byte[] Score { get; set; } = [];
    /// <summary>Grobes Farbbild (4 x 4) je Schritt, um fast gleiche Stellen zu erkennen.</summary>
    public byte[] Sig { get; set; } = [];
    /// <summary>Erster Schritt jeder Szene; beginnt immer mit 0.</summary>
    public List<int> Scenes { get; set; } = new();
    public int Count => Score.Length;

    public int At(double t) => Math.Clamp((int)Math.Round(t / Step), 0, Math.Max(0, Count - 1));
    public double ScoreAt(double t) => Count == 0 ? 0 : Score[At(t)] / 255.0;

    /// <summary>Szene um t. Der Schnitt liegt irgendwo zwischen zwei Schritten, daher endet sie am letzten sicheren.</summary>
    public (double From, double To) SceneAt(double t, double duration)
    {
        int i = At(t), k = Scenes.FindLastIndex(s => s <= i);
        if (k < 0) return (0, duration);
        return (Scenes[k] * Step, k + 1 < Scenes.Count ? (Scenes[k + 1] - 1) * Step : duration);
    }

    public double Mean(byte[] v, double from, double to)
    {
        if (v.Length == 0) return 0;
        int a = At(from), b = Math.Max(a, At(to)); double s = 0;
        for (int i = a; i <= b; i++) s += v[i];
        return s / (b - a + 1) / 255;
    }

    public double PeakDb(double from, double to) { if (Peak.Length == 0) return -60; int a = At(from), b = Math.Max(a, At(to)); byte m = 0; for (int i = a; i <= b; i++) m = Math.Max(m, Peak[i]); return m / 255.0 * 60 - 60; }
    /// <summary>Mittlerer Pegel ohne die stillen Teile.</summary>
    public double MeanDb(double from, double to)
    {
        if (Loud.Length == 0) return -60; int a = At(from), b = Math.Max(a, At(to)), n = 0; byte max = 0; double e = 0;
        for (int i = a; i <= b; i++) max = Math.Max(max, Loud[i]); for (int i = a; i <= b; i++) if (Loud[i] > max - 64) { e += Math.Pow(10, (Loud[i] / 255.0 * 60 - 60) / 10); n++; }
        return n == 0 ? -60 : 10 * Math.Log10(e / n);
    }

    /// <summary>Verstärkung in dB, mit der dieser Abschnitt so laut wird wie die übrigen, ohne zu übersteuern.</summary>
    public double LevelGain(double from, double to, bool voice, double ceiling = -2)
    {
        const double Target = -20;
        if (Loud.Length == 0 || Peak.Length == 0) return 0;
        int a = At(from), b = Math.Max(a, At(to)); double Db(byte v) => v / 255.0 * 60 - 60;
        double max = -60, peak = -60; for (int i = a; i <= b; i++) { max = Math.Max(max, Db(Loud[i])); peak = Math.Max(peak, Db(Peak[i])); }
        if (max < -55) return 0; // praktisch Stille
        // Sprechpausen zählen nicht mit
        double e = 0; int n = 0; for (int i = a; i <= b; i++) if (Db(Loud[i]) > max - 10) { e += Math.Pow(10, Db(Loud[i]) / 10); n++; }
        double gain = Math.Clamp(Target - 10 * Math.Log10(e / n), -12, voice ? 14 : 5);
        return Math.Round(gain > 0 ? Math.Max(0, Math.Min(gain, ceiling - peak)) : gain, 1);
    }

    public double Distance(int i, ClipAnalysis o, int j)
    {
        if (Sig.Length < (i + 1) * SigLen || o.Sig.Length < (j + 1) * SigLen) return 255;
        int d = 0;
        for (int k = 0; k < SigLen; k++) d += Math.Abs(Sig[i * SigLen + k] - o.Sig[j * SigLen + k]);
        return (double)d / SigLen;
    }

    /// <summary>Die besten Stellen, nach Zeit sortiert.</summary>
    public List<double> Highlights(double duration)
    {
        var res = new List<int>();
        if (Count == 0) return new();
        int max = Score.Max(); if (max == 0) return new();
        int cap = Math.Clamp((int)(duration / 5) + 1, 1, 400), gap = (int)(3.5 / Step);
        var free = Enumerable.Repeat(true, Count).ToArray();
        foreach (int i in Enumerable.Range(0, Count).OrderByDescending(i => Score[i]).ThenBy(i => i))
        {
            if (res.Count >= cap || Score[i] < max * .35) break;
            if (!free[i]) continue;
            res.Add(i);
            // Nur innerhalb der Szene sperren: gleich nach einem Schnitt darf wieder etwas Gutes kommen
            int s = Scenes.FindLastIndex(x => x <= i), a = s >= 0 ? Scenes[s] : 0, b = s >= 0 && s + 1 < Scenes.Count ? Scenes[s + 1] : Count;
            for (int k = Math.Max(a, i - gap); k < Math.Min(b, i + gap); k++) free[k] = false;
        }
        res.Sort();
        return res.Select(i => Math.Min(i * Step, duration)).ToList();
    }
}

/// <summary>Wertet Aufnahmen lokal aus: Bildgüte, Szenen, Gesichter (YuNet) und Geräusche (YAMNet).</summary>
public sealed class Analyzer : IDisposable
{
    readonly InferenceSession _face, _sound;
    public static string ModelDir => Path.Combine(AppContext.BaseDirectory, "modelle");

    public Analyzer()
    {
        OrtEnv.Instance().DisableTelemetryEvents(); // nichts verlässt den Rechner
        InferenceSession Open(string f)
        {
            var p = Path.Combine(ModelDir, f);
            if (!File.Exists(p)) throw new MediaException($"Das KI-Modell „{f}“ fehlt im Ordner „modelle“ neben SEVideo.exe.");
            using var o = new SessionOptions { IntraOpNumThreads = 2 };
            return new InferenceSession(p, o);
        }
        _face = Open("yunet.onnx"); _sound = Open("yamnet.onnx");
    }
    public void Dispose() { _face.Dispose(); _sound.Dispose(); }

    static string? Cache(string path, bool sound = false) { try { return sound ? Peaks.CacheFile(path, "t1", ".ton") : Peaks.CacheFile(path, "s2", ".szenen"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }

    /// <summary>Wertet nur den Ton aus; viel schneller als Run und auch für reine Tondateien.</summary>
    public ClipAnalysis Listen(MediaInfo m, CancellationToken ct = default)
    {
        foreach (var f in m.HasVideo ? new[] { Cache(m.Path, true), Cache(m.Path) } : new[] { Cache(m.Path, true) })
            if (f != null && File.Exists(f))
                try { if (JsonSerializer.Deserialize<ClipAnalysis>(File.ReadAllText(f)) is { Count: > 0 } c) return c; }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        int n = Math.Max(1, (int)(m.Duration / ClipAnalysis.Step));
        var a = new ClipAnalysis { Speech = new byte[n], Joy = new byte[n], Music = new byte[n], Loud = new byte[n], Peak = new byte[n], Score = new byte[n] };
        Sound(m, a, n, ct);
        if (Cache(m.Path, true) is { } cache)
            try { Directory.CreateDirectory(Peaks.CacheDir); File.WriteAllText(cache, JsonSerializer.Serialize(a)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return a;
    }

    public ClipAnalysis Run(MediaInfo m, Action<double>? progress = null, CancellationToken ct = default)
    {
        var cache = Cache(m.Path);
        if (cache != null && File.Exists(cache))
            try { if (JsonSerializer.Deserialize<ClipAnalysis>(File.ReadAllText(cache)) is { Count: > 0 } c) return c; }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        int n = Math.Max(1, (int)(m.Duration / ClipAnalysis.Step));
        var a = new ClipAnalysis { Faces = new byte[n], Speech = new byte[n], Joy = new byte[n], Loud = new byte[n], Peak = new byte[n] };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var sound = m.HasAudio ? Task.Run(() => { try { Sound(m, a, n, stop.Token); } catch (MediaException) { } }, CancellationToken.None) : Task.CompletedTask;
        try { Picture(m, a, n, progress, ct); }
        catch { stop.Cancel(); try { sound.Wait(CancellationToken.None); } catch (AggregateException) { } throw; }
        try { sound.Wait(CancellationToken.None); } catch (AggregateException e) when (e.InnerException is OperationCanceledException) { throw new OperationCanceledException(ct); }
        Rate(a, n);
        if (cache != null)
            try { Directory.CreateDirectory(Peaks.CacheDir); File.WriteAllText(cache, JsonSerializer.Serialize(a)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return a;
    }

    static byte B(double v) => (byte)Math.Clamp(v * 255 + .5, 0, 255);

    void Picture(MediaInfo m, ClipAnalysis a, int n, Action<double>? progress, CancellationToken ct)
    {
        double k = Math.Min(640.0 / m.Width, 640.0 / m.Height);
        int w = Math.Clamp((int)(m.Width * k), 16, 640), h = Math.Clamp((int)(m.Height * k), 16, 640);
        const int GW = 96, GH = 54, Bins = 64;
        var lap = new double[n]; var light = new double[n]; var acc = new double[n]; var motion = new double[n]; var cutDist = new double[n]; var ok = new bool[n];
        a.Sig = new byte[n * ClipAnalysis.SigLen];
        byte[] luma = new byte[w * h]; float[] grid = new float[GW * GH], prev = new float[GW * GH]; double[] hist = new double[Bins], ph = new double[Bins];
        (int X, int Y) pv = default; bool have = false; double shakeStep = 0;
        var input = new DenseTensor<float>(new[] { 1, 3, 640, 640 });
        using var r = new VideoReader(m.Path) { Fast = !m.Path.EndsWith(".avi", StringComparison.OrdinalIgnoreCase) };
        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var f = r.GetFrame(i * ClipAnalysis.Step, 0, 0, 1, 1, w, h);
            if (f == null) continue;
            ok[i] = true;
            var d = f.Data;
            Array.Clear(hist); Array.Clear(grid); var sig = new long[ClipAnalysis.SigLen]; var cnt = new int[16]; var gc = new int[GW * GH];
            for (int y = 0; y < h; y++)
                for (int x = 0, o = y * f.Stride, gy = y * GH / h * GW, sy = y * 4 / h * 4; x < w; x++, o += 4)
                {
                    int b = d[o], g = d[o + 1], rr = d[o + 2], l = (rr * 77 + g * 150 + b * 29) >> 8;
                    luma[y * w + x] = (byte)l;
                    if ((x & 1) != 0) continue;
                    int q = gy + x * GW / w; grid[q] += l; gc[q]++;
                    hist[(rr >> 6) << 4 | (g >> 6) << 2 | b >> 6]++;
                    int s = sy + x * 4 / w; sig[s * 3] += b; sig[s * 3 + 1] += g; sig[s * 3 + 2] += rr; cnt[s]++;
                }
            double mean = 0, sq = 0, sum = 0;
            for (int q = 0; q < grid.Length; q++) { if (gc[q] > 0) grid[q] /= gc[q]; mean += grid[q]; sq += grid[q] * grid[q]; }
            mean /= grid.Length; double dev = Math.Sqrt(Math.Max(0, sq / grid.Length - mean * mean));
            for (int s = 0; s < ClipAnalysis.SigLen; s++) a.Sig[i * ClipAnalysis.SigLen + s] = (byte)(sig[s] / Math.Max(1, cnt[s / 3]));
            for (int y = 1; y < h - 1; y += 2)
                for (int x = 1, o = y * w + 1; x < w - 1; x++, o++) sum += Math.Abs(4 * luma[o] - luma[o - 1] - luma[o + 1] - luma[o - w] - luma[o + w]);
            lap[i] = sum / (w * h / 2.0) / (dev + 8);
            // Dunkel, überstrahlt oder ohne Zeichnung (Schwarzbild, Hand vor der Linse)
            light[i] = Math.Clamp((mean - 14) / 40, 0, 1) * Math.Clamp((250 - mean) / 30, 0, 1) * Math.Clamp((dev - 3) / 14, 0, 1);
            double tot = hist.Sum(); for (int q = 0; q < Bins; q++) hist[q] /= tot;
            if (have)
            {
                double hd = 0, gd = 0; for (int q = 0; q < Bins; q++) hd += Math.Abs(hist[q] - ph[q]);
                for (int q = 0; q < grid.Length; q++) gd += Math.Abs(grid[q] - prev[q]);
                cutDist[i] = hd / 2 + gd / grid.Length / 110;
                var v = Shift(prev, grid, GW, GH);
                motion[i] = gd / grid.Length / 255;
                shakeStep = Math.Sqrt((v.X - pv.X) * (v.X - pv.X) + (v.Y - pv.Y) * (v.Y - pv.Y)); acc[i] = shakeStep; pv = v;
            }
            (prev, grid) = (grid, prev); (ph, hist) = (hist, ph); have = true;
            if ((i & 1) == 0) { a.Faces[i] = B(FaceValue(f, w, h, input)); if (i > 1) a.Faces[i - 1] = (byte)((a.Faces[i] + a.Faces[i - 2]) / 2); }
            if ((i & 7) == 0) progress?.Invoke((double)i / n);
        }
        // Harte Schnitte: deutlicher Sprung, der auch gegenüber der Umgebung heraussticht
        a.Scenes.Add(0);
        for (int i = 1; i < n; i++)
        {
            if (cutDist[i] < .5) continue;
            double around = 0; int c = 0;
            for (int j = Math.Max(1, i - 4); j <= Math.Min(n - 1, i + 4); j++) if (j != i) { around += cutDist[j]; c++; }
            if (cutDist[i] > 2.2 * around / Math.Max(1, c) && cutDist[i] >= cutDist[Math.Min(n - 1, i + 1)] && i - a.Scenes[^1] >= 2) a.Scenes.Add(i);
        }
        var good = lap.Where((_, i) => ok[i] && light[i] > .3).OrderBy(x => x).ToArray();
        double sharpRef = good.Length > 0 ? good[good.Length * 7 / 10] : 1;
        a.Quality = new byte[n]; a.Motion = new byte[n];
        for (int i = 0; i < n; i++)
        {
            // Beim Schnitt springt das Bild: das ist kein Wackeln
            bool cut = a.Scenes.Contains(i) || i > 0 && a.Scenes.Contains(i - 1);
            double sh = Math.Clamp(lap[i] / Math.Max(1e-6, sharpRef), 0, 1), st = cut ? 1 : 1 - .75 * Math.Clamp((acc[i] - 2) / 8, 0, 1);
            a.Quality[i] = ok[i] ? B(light[i] * (.15 + .85 * Math.Pow(sh, 1.5)) * st) : (byte)0;
            a.Motion[i] = cut ? (byte)0 : B(motion[i] * 8);
        }
    }

    /// <summary>Verschiebung zwischen zwei Rasterbildern über Zeilen- und Spaltensummen.</summary>
    static (int X, int Y) Shift(float[] a, float[] b, int w, int h)
    {
        static int Best(double[] p, double[] q, int max)
        {
            int best = 0; double min = double.MaxValue, m0 = p.Average() - q.Average();
            for (int s = -max; s <= max; s++)
            {
                double e = 0; int c = 0;
                for (int i = Math.Max(0, -s); i < Math.Min(p.Length, p.Length - s); i++) { e += Math.Abs(p[i] - q[i + s] - m0); c++; }
                e = e / c + Math.Abs(s) * 1e-3;
                if (e < min) { min = e; best = s; }
            }
            return best;
        }
        double[] ax = new double[w], bx = new double[w], ay = new double[h], by = new double[h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { ax[x] += a[y * w + x] / h; bx[x] += b[y * w + x] / h; ay[y] += a[y * w + x] / w; by[y] += b[y * w + x] / w; }
        return (Best(ax, bx, w / 6), Best(ay, by, h / 6));
    }

    /// <summary>0..1: wie gut Gesichter im Bild zu sehen sind (Größe, Sicherheit, Anzahl).</summary>
    double FaceValue(Frame f, int w, int h, DenseTensor<float> t)
    {
        double v = 0; int n = 0;
        foreach (var (_, _, fw, fh, p) in Faces(f, w, h, t).Take(6)) { v = Math.Max(v, p * Math.Clamp(Math.Sqrt(fw * fh) / Math.Sqrt((double)w * h) * 4.5, .25, 1)); n++; }
        return n == 0 ? 0 : Math.Min(1, v + .08 * (n - 1));
    }

    public List<(double X, double Y, double W, double H, double P)> Faces(Frame f) => Faces(f, f.W, f.H, new DenseTensor<float>(new[] { 1, 3, 640, 640 }));

    List<(double X, double Y, double W, double H, double P)> Faces(Frame f, int w, int h, DenseTensor<float> t)
    {
        var s = t.Buffer.Span; s.Clear();
        for (int y = 0; y < Math.Min(h, 640); y++)
            for (int x = 0, o = y * f.Stride, q = y * 640; x < Math.Min(w, 640); x++, o += 4, q++) { s[q] = f.Data[o]; s[q + 409600] = f.Data[o + 1]; s[q + 819200] = f.Data[o + 2]; }
        using var res = _face.Run(new[] { NamedOnnxValue.CreateFromTensor("input", t) });
        var map = res.ToDictionary(x => x.Name, x => ((DenseTensor<float>)x.AsTensor<float>()).Buffer);
        var all = new List<(double X, double Y, double W, double H, double P)>();
        foreach (int st in new[] { 8, 16, 32 })
        {
            var cls = map["cls_" + st].Span; var obj = map["obj_" + st].Span; var box = map["bbox_" + st].Span; int c = 640 / st;
            for (int i = 0; i < c * c; i++)
            {
                double p = Math.Sqrt(Math.Clamp(cls[i], 0, 1) * Math.Clamp(obj[i], 0, 1)); if (p < .7) continue;
                double cx = (i % c + box[i * 4]) * st, cy = (i / c + box[i * 4 + 1]) * st, bw = Math.Exp(box[i * 4 + 2]) * st, bh = Math.Exp(box[i * 4 + 3]) * st;
                all.Add((cx - bw / 2, cy - bh / 2, bw, bh, p));
            }
        }
        var keep = new List<(double X, double Y, double W, double H, double P)>();
        foreach (var x in all.OrderByDescending(x => x.P))
            if (!keep.Any(k => { double iw = Math.Min(k.X + k.W, x.X + x.W) - Math.Max(k.X, x.X), ih = Math.Min(k.Y + k.H, x.Y + x.H) - Math.Max(k.Y, x.Y); return iw > 0 && ih > 0 && iw * ih > .3 * (k.W * k.H + x.W * x.H - iw * ih); })) keep.Add(x);
        return keep;
    }

    // Klassen aus der YAMNet-Liste
    const int MusicId = 132;
    static readonly int[] SpeechIds = { 0, 1, 2, 3 }, JoyIds = { 13, 14, 15, 16, 17, 18, 58, 61, 62 };

    void Sound(MediaInfo m, ClipAnalysis a, int n, CancellationToken ct)
    {
        using var r = new AudioReader(m.Path);
        const int Block = 16000 * 30, Hop = 7680; // 30 s, Fensterabstand 0,48 s
        var buf = new float[(Block * 3 + 6) * 2]; var mono = new float[Block];
        for (long at = 0; at * 3 < m.Duration * AudioReader.Rate; at += Block - Hop * 2)
        {
            ct.ThrowIfCancellationRequested();
            r.Read(at * 3, Block * 3 + 6, buf);
            // Tiefpass über fünf Werte genügt für die Einordnung
            for (int i = 0; i < Block; i++) { float s = 0; for (int k = 0; k < 5; k++) s += buf[(i * 3 + k) * 2] + buf[(i * 3 + k) * 2 + 1]; mono[i] = s / 10; }
            using var res = _sound.Run(new[] { NamedOnnxValue.CreateFromTensor("waveform", new DenseTensor<float>(mono, new[] { Block })) });
            var t = ((DenseTensor<float>)res.First(x => x.Name == "output_0").AsTensor<float>()); int frames = t.Dimensions[0]; var sc = t.Buffer.Span;
            for (int i = 0; i < frames; i++)
            {
                double mid = (at + i * (double)Hop + Hop) / 16000; int c = (int)Math.Round(mid / ClipAnalysis.Step); if (i * Hop + Hop > Block) break;
                double sp = 0, jo = 0, e = 0;
                foreach (int k in SpeechIds) sp = Math.Max(sp, sc[i * 521 + k]);
                foreach (int k in JoyIds) jo = Math.Max(jo, sc[i * 521 + k]);
                for (int k = i * Hop; k < Math.Min(Block, i * Hop + Hop * 2); k++) e += mono[k] * mono[k];
                double db = 10 * Math.Log10(e / (Hop * 2) + 1e-10); float pk = 0;
                for (int k = i * Hop * 6, end = Math.Min(Block, i * Hop + Hop * 2) * 6; k < end; k++) pk = Math.Max(pk, Math.Abs(buf[k]));
                byte peak = (byte)Math.Clamp(Math.Ceiling((20 * Math.Log10(pk + 1e-6) + 60) / 60 * 255), 0, 255);
                for (int j = Math.Max(0, c - 1); j <= Math.Min(n - 1, c + 1); j++)
                {
                    if (a.Music.Length > 0) a.Music[j] = Math.Max(a.Music[j], B(sc[i * 521 + MusicId]));
                    a.Speech[j] = Math.Max(a.Speech[j], B(sp)); a.Joy[j] = Math.Max(a.Joy[j], B(Math.Min(1, jo * 1.6))); a.Loud[j] = Math.Max(a.Loud[j], B((db + 60) / 60)); a.Peak[j] = Math.Max(a.Peak[j], peak);
                }
            }
        }
    }

    static void Rate(ClipAnalysis a, int n)
    {
        var raw = new double[n]; double loud = a.Loud.Length > 0 ? a.Loud.Average(x => x) : 0;
        for (int i = 0; i < n; i++)
        {
            // Etwas Bewegung belebt, Gewirbel stört
            double mo = a.Motion[i] / 255.0, life = mo < .35 ? mo / .35 : Math.Max(0, 1 - (mo - .35) / .65), up = Math.Clamp((a.Loud[i] - loud) / 60, 0, 1);
            raw[i] = a.Quality[i] / 255.0 * (.22 + .34 * a.Faces[i] / 255 + .26 * a.Joy[i] / 255 + .14 * a.Speech[i] / 255 + .14 * life + .06 * up);
        }
        a.Score = new byte[n];
        for (int s = 0; s < a.Scenes.Count; s++)
        {
            int from = a.Scenes[s], to = s + 1 < a.Scenes.Count ? a.Scenes[s + 1] : n;
            for (int i = from; i < to; i++)
            {
                double v = 0, g = 0; // geglättet über gut eine Sekunde, ohne über den Schnitt zu greifen
                for (int k = -4; k <= 4; k++) { if (i + k < from || i + k >= to) continue; double q = 5 - Math.Abs(k); v += raw[i + k] * q; g += q; }
                a.Score[i] = B(Math.Min(1, v / g));
            }
        }
    }
}

/// <summary>Findet die Taktschläge eines Musikstücks.</summary>
public static class Beats
{
    public static List<double> Find(string path, double duration, CancellationToken ct = default)
    {
        const int Hop = 480; int n = (int)(Math.Min(duration, 1200) * AudioReader.Rate / Hop); if (n < 400) return new();
        var on = new double[n]; var buf = new float[Hop * 100 * 2]; double low = 0, last1 = 0, last2 = 0;
        using (var r = new AudioReader(path))
            for (int b = 0; b < n; b += 100)
            {
                ct.ThrowIfCancellationRequested(); r.Read((long)b * Hop, Hop * 100, buf);
                for (int i = 0; i < 100 && b + i < n; i++)
                {
                    double el = 0, eh = 0;
                    for (int s = i * Hop; s < (i + 1) * Hop; s++) { double x = (buf[s * 2] + buf[s * 2 + 1]) / 2; low += (x - low) * .02; el += low * low; eh += (x - low) * (x - low); }
                    double l1 = Math.Log(el / Hop + 1e-6), l2 = Math.Log(eh / Hop + 1e-6);
                    on[b + i] = Math.Max(0, l1 - last1) + .6 * Math.Max(0, l2 - last2); if (b + i == 0) on[0] = 0; last1 = l1; last2 = l2;
                }
            }
        double mean = on.Average(), dev = Math.Sqrt(on.Average(x => (x - mean) * (x - mean))); if (dev < 1e-6) return new();
        for (int i = 0; i < n; i++) on[i] = Math.Min(6, (on[i] - mean) / dev);
        // Tempo zwischen 60 und 180 Schlägen, mit Vorliebe um 115
        double best = double.MinValue; int lag = 50;
        for (int l = 33; l <= 100; l++)
        {
            double c = 0; for (int k = 1; k <= 4; k++) { double s = 0; int q = l * k; for (int i = q; i < n; i++) s += on[i] * on[i - q]; c += s / (n - q) / k; }
            c *= Math.Exp(-.5 * Math.Pow(Math.Log2(l / 52.0) / .7, 2)); if (c > best) { best = c; lag = l; }
        }
        // Schläge so legen, dass sie betont sind und gleichmäßig liegen
        var sc = new double[n]; var from = new int[n];
        for (int i = 0; i < n; i++)
        {
            double m = 0; int p = -1;
            for (int j = Math.Max(0, i - lag * 2); j <= i - lag / 2; j++) { double x = sc[j] - 100 * Math.Pow(Math.Log((double)(i - j) / lag), 2); if (x > m) { m = x; p = j; } }
            sc[i] = on[i] + m; from[i] = p;
        }
        int e = n - 1; for (int i = Math.Max(0, n - lag); i < n; i++) if (sc[i] > sc[e]) e = i;
        var res = new List<double>(); for (; e >= 0; e = from[e]) res.Add(e * (double)Hop / AudioReader.Rate);
        res.Reverse(); return res;
    }
}
