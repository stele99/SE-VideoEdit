namespace SEVideo.Core;

/// <summary>
/// Ändert das Tempo bei gleicher Tonhöhe (WSOLA): überlappende Abschnitte werden an der ähnlichsten Stelle angesetzt.
/// Positionen zählen Ausgabesamples; Ausgabe o entspricht Quelle o * speed.
/// </summary>
sealed class Stretch(double speed)
{
    const int Hop = 1024, N = Hop * 2, Seek = 512;
    static readonly float[] Win = Enumerable.Range(0, N).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N))).ToArray();
    readonly Dictionary<long, float[]> _done = new();
    long _next = long.MinValue, _src; float[] _tail = new float[N], _buf = Array.Empty<float>();
    public long Used;

    public void Read(long pos, int n, float[] dst, Action<long, int, float[]> read)
    {
        for (int o = 0; o < n;)
        {
            long seg = Math.DivRem(pos + o, Hop, out long r); if (r < 0) { seg--; r += Hop; }
            if (!_done.TryGetValue(seg, out var d))
            {
                if (seg != _next) { _done.Clear(); Grain(seg - 1, true, read); }
                d = Grain(seg, false, read);
                if (_done.Count > 48) foreach (var k in _done.Keys.Where(k => k < seg - 32).ToList()) _done.Remove(k);
                _done[seg] = d; _next = seg + 1;
            }
            int m = Math.Min(n - o, Hop - (int)r); Array.Copy(d, (int)r * 2, dst, o * 2, m * 2); o += m;
        }
    }

    float[] Grain(long k, bool first, Action<long, int, float[]> read)
    {
        long want = (long)Math.Round(k * Hop * speed), cont = _src + Hop;
        long lo = first ? want : Math.Min(cont, want - Seek), hi = (first ? want : Math.Max(cont, want + Seek)) + N;
        int len = (int)(hi - lo); if (_buf.Length < len * 2) _buf = new float[len * 2];
        read(lo, len, _buf);
        if (!first)
        {
            // Stelle suchen, die am besten an die Fortsetzung des vorigen Abschnitts passt: erst grob, dann genau
            int c = (int)(cont - lo), w = (int)(want - lo), best = 0; double top = double.MinValue;
            double Score(int d, int step)
            {
                double xy = 0, yy = 1e-9;
                for (int i = 0; i < Hop; i += step) { float a = _buf[(c + i) * 2] + _buf[(c + i) * 2 + 1], b = _buf[(w + d + i) * 2] + _buf[(w + d + i) * 2 + 1]; xy += a * b; yy += b * b; }
                return xy / Math.Sqrt(yy) - Math.Abs(d) * 1e-7;
            }
            for (int d = -Seek; d <= Seek; d += 4) { double v = Score(d, 4); if (v > top) { top = v; best = d; } }
            int mid = best; top = double.MinValue;
            for (int d = Math.Max(-Seek, mid - 4); d <= Math.Min(Seek, mid + 4); d++) { double v = Score(d, 1); if (v > top) { top = v; best = d; } }
            want += best;
        }
        int s = (int)(want - lo); var res = new float[Hop * 2]; var tail = new float[Hop * 2];
        for (int i = 0; i < Hop; i++)
            for (int ch = 0; ch < 2; ch++)
            {
                res[i * 2 + ch] = _tail[i * 2 + ch] + _buf[(s + i) * 2 + ch] * Win[i];
                tail[i * 2 + ch] = _buf[(s + Hop + i) * 2 + ch] * Win[Hop + i];
            }
        _tail = tail; _src = want; return res;
    }
}
