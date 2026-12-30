namespace SEVideo.Core;

/// <summary>Mischt alle Tonspuren zu 48 kHz Stereo. Nicht threadsicher; je Thread eine Instanz.</summary>
public sealed class Mixer : IDisposable
{
    public const int Rate = AudioReader.Rate;
    readonly List<(string Path, AudioReader R)> _readers = new();
    readonly HashSet<string> _broken = new();
    float[] _tmp = Array.Empty<float>();
    readonly Dictionary<(string, int), float[]> _eq = new();
    readonly Dictionary<(int, string, double), Stretch> _stretch = new(); long _tick;

    public static double Db(double db) => db <= -60 ? 0 : Math.Pow(10, db / 20);

    AudioReader? Get(string path, long pos)
    {
        if (_broken.Contains(path)) return null;
        int best = -1; long bd = long.MaxValue;
        for (int i = 0; i < _readers.Count; i++)
        {
            var (p, r) = _readers[i];
            if (p != path) continue;
            if (pos >= r.BufferStart && pos <= r.BufferEnd + Rate) { long d = Math.Abs(r.BufferEnd - pos); if (d < bd) { bd = d; best = i; } }
        }
        if (best < 0 && _readers.Count(x => x.Path == path) >= 3) best = _readers.FindIndex(x => x.Path == path);
        if (best < 0)
        {
            try { _readers.Add((path, new AudioReader(path))); }
            catch (Exception e) when (e is MediaException or IOException) { _broken.Add(path); return null; }
            if (_readers.Count > 12) { _readers[0].R.Dispose(); _readers.RemoveAt(0); }
            return _readers[^1].R;
        }
        // Zuletzt benutzte ans Ende
        var it = _readers[best]; _readers.RemoveAt(best); _readers.Add(it);
        return it.R;
    }

    /// <summary>Mischt n Stereosamples ab Projektposition pos nach dst.</summary>
    public void Mix(Project p, long pos, int n, float[] dst)
    {
        Array.Clear(dst, 0, n * 2);
        var tracks = p.Tracks.Where(t => t.Kind == TrackKind.Audio).ToList();
        bool solo = tracks.Any(t => t.Solo);
        double t0 = (double)pos / Rate, t1 = (double)(pos + n) / Rate;
        foreach (var tr in tracks)
        {
            if (tr.Mute || solo && !tr.Solo) continue;
            double tg = Db(tr.VolumeDb);
            if (tg == 0) continue;
            List<(Clip A, Clip B, double From, double To)>? xf = null;
            foreach (var c in tr.Clips)
            {
                if (c.Mute || c.Freeze || c.End <= t0 || c.Start >= t1) continue;
                double g = tg * Db(c.GainDb);
                if (g == 0) continue;
                xf ??= Project.Crossfades(tr).ToList();
                MixClip(tr, c, xf, g, pos, n, dst);
            }
        }
        float m = (float)Db(p.MasterDb);
        for (int i = 0; i < n * 2; i++) { dst[i] = Soft(dst[i] * m); }
    }

    /// <summary>Bis 80 % unverändert, darüber sanft begrenzt statt hart abgeschnitten.</summary>
    static float Soft(float v) { float a = Math.Abs(v); return a <= .8f ? v : MathF.CopySign(.8f + .2f * MathF.Tanh((a - .8f) / .2f), v); }

    void MixClip(Track tr, Clip c, List<(Clip A, Clip B, double From, double To)> xf, double gain, long pos, int n, float[] dst)
    {
        long cs = (long)Math.Round(c.Start * Rate), ce = (long)Math.Round(c.End * Rate), off = (long)Math.Round(c.Offset * Rate);
        long a = Math.Max(pos, cs), b = Math.Min(pos + n, ce);
        int len = (int)(b - a);
        if (len <= 0) return;
        bool slow = Math.Abs(c.Speed - 1) > 1e-6;
        long sp = slow ? a - cs + (long)Math.Round(c.Offset * Rate / c.Speed) : a - cs + off;
        int pad = c.Audio.HasEq ? Taps / 2 : 0;
        if (_tmp.Length < (len + 2 * pad) * 2) _tmp = new float[(len + 2 * pad) * 2 + 4096];
        if (slow)
        {
            var key = (c.Id, c.Path, c.Speed);
            if (!_stretch.TryGetValue(key, out var st))
            {
                if (_stretch.Count > 16) _stretch.Remove(_stretch.MinBy(x => x.Value.Used).Key);
                _stretch[key] = st = new Stretch(c.Speed);
            }
            st.Used = ++_tick; bool ok = true;
            st.Read(sp - pad, len + 2 * pad, _tmp, (q, m, d) => { if (Get(c.Path, q) is { } x) x.Read(q, m, d); else { ok = false; Array.Clear(d, 0, m * 2); } });
            if (!ok) return;
        }
        else
        {
            var r = Get(c.Path, sp - pad); if (r == null) return;
            r.Read(sp - pad, len + 2 * pad, _tmp);
        }
        if (pad > 0) Equalize(c.Audio, len);

        // Panorama: Clip und Spur zusammen
        double pan = Math.Clamp((c.Audio.Pan + tr.Pan) / 100, -1, 1);
        double gl = gain * Math.Min(1, 1 - pan), gr = gain * Math.Min(1, 1 + pan);
        double fi = c.FadeIn * Rate, fo = c.FadeOut * Rate;
        var ins = xf.Where(x => x.B == c).Select(x => (F: x.From * Rate, L: (x.To - x.From) * Rate)).ToArray();
        var outs = xf.Where(x => x.A == c).Select(x => (F: x.From * Rate, L: (x.To - x.From) * Rate)).ToArray();
        // Wird der Clip mittendrin von einem anderen vollständig überdeckt, schweigt er dort.
        var cover = tr.Clips.Where(o => o != c && !o.Mute && (o.Start > c.Start + 1e-4 || Math.Abs(o.Start - c.Start) <= 1e-4 && o.Id > c.Id) && o.End <= c.End + 1e-4)
            .Select(o => (S: o.Start * Rate, E: o.End * Rate)).ToArray();
        // Lautstärkepunkte: alle 32 Samples auswerten, dazwischen gerade verbinden
        bool env = c.Volume.Count > 0; double v0 = 1, v1 = 1;
        double Env(int i) => Db(c.VolumeAt(c.Offset + (a + i - cs) * c.Speed / Rate));
        for (int i = 0; i < len; i++)
        {
            double at = a + i, e = 1;
            if (env) { int k = i & 31; if (k == 0) { v0 = i == 0 ? Env(0) : v1; v1 = Env(i + 32); } e = v0 + (v1 - v0) * k / 32; }
            if (fi > 0 && at < cs + fi) e *= Math.Sin((at - cs) / fi * Math.PI / 2);
            if (fo > 0 && at > ce - fo) e *= Math.Sin((ce - at) / fo * Math.PI / 2);
            foreach (var x in ins) if (at < x.F + x.L) e *= Math.Sin(Math.Clamp((at - x.F) / x.L, 0, 1) * Math.PI / 2);
            foreach (var x in outs) if (at > x.F) e *= Math.Cos(Math.Clamp((at - x.F) / x.L, 0, 1) * Math.PI / 2);
            foreach (var x in cover) if (at >= x.S && at < x.E) e = 0;
            int o = (int)(a - pos + i) * 2;
            dst[o] += (float)(_tmp[i * 2] * gl * e);
            dst[o + 1] += (float)(_tmp[i * 2 + 1] * gr * e);
        }
    }

    // ---- Equalizer: linearphasiger FIR-Filter über FFT. Zustandslos, daher ohne Knacken an Blockgrenzen. ----
    const int Taps = 4096;

    static double Curve(AudioFx f, double hz)
    {
        double db = 0;
        double low = 1 / (1 + Math.Pow(hz / 250, 2)), high = 1 / (1 + Math.Pow(4000 / Math.Max(hz, 1), 2));
        db += f.Bass * low + f.Treble * high + f.Mid * Math.Exp(-Math.Pow(Math.Log2(Math.Max(hz, 1) / 1200) / 1.2, 2));
        double g = Math.Pow(10, db / 20);
        if (f.LowCut > 0) g /= Math.Sqrt(1 + Math.Pow(f.LowCut / Math.Max(hz, 1), 8));
        if (f.HighCut > 0) g /= Math.Sqrt(1 + Math.Pow(hz / f.HighCut, 8));
        return g;
    }

    float[] Response(AudioFx f, int size)
    {
        var key = (FormattableString.Invariant($"{f.Bass}|{f.Mid}|{f.Treble}|{f.LowCut}|{f.HighCut}"), size);
        if (_eq.TryGetValue(key, out var h)) return h;
        if (_eq.Count > 64) _eq.Clear();
        var re = new double[Taps]; var im = new double[Taps];
        for (int i = 0; i < Taps; i++) re[i] = Curve(f, Math.Min(i, Taps - i) * (double)Rate / Taps);
        Fft(re, im, true);
        var r2 = new double[size]; var i2 = new double[size];
        for (int i = -Taps / 2 + 1; i < Taps / 2; i++)
            r2[(i + size) % size] = re[(i + Taps) % Taps] * (0.5 + 0.5 * Math.Cos(2 * Math.PI * i / Taps));
        Fft(r2, i2, false);
        return _eq[key] = r2.Select(x => (float)x).ToArray();
    }

    double[] _re = Array.Empty<double>(), _im = Array.Empty<double>();
    void Equalize(AudioFx f, int len)
    {
        int total = len + Taps, size = 8192;
        while (size < total) size *= 2;
        var h = Response(f, size);
        if (_re.Length != size) { _re = new double[size]; _im = new double[size]; }
        Array.Clear(_re); Array.Clear(_im);
        for (int i = 0; i < total; i++) { _re[i] = _tmp[i * 2]; _im[i] = _tmp[i * 2 + 1]; }
        Fft(_re, _im, false);
        for (int i = 0; i < size; i++) { _re[i] *= h[i]; _im[i] *= h[i]; }
        Fft(_re, _im, true);
        for (int i = 0; i < len; i++) { _tmp[i * 2] = (float)_re[i + Taps / 2]; _tmp[i * 2 + 1] = (float)_im[i + Taps / 2]; }
    }

    internal static void Fft(double[] re, double[] im, bool inverse)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = 2 * Math.PI / len * (inverse ? 1 : -1), wr = Math.Cos(ang), wi = Math.Sin(ang);
            int half = len / 2;
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = i; k < i + half; k++)
                {
                    double xr = re[k + half] * cr - im[k + half] * ci, xi = re[k + half] * ci + im[k + half] * cr;
                    re[k + half] = re[k] - xr; im[k + half] = im[k] - xi; re[k] += xr; im[k] += xi;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
        if (inverse) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
    }

    public void ForgetErrors() => _broken.Clear();
    public void Dispose() { foreach (var r in _readers) r.R.Dispose(); _readers.Clear(); }
}
