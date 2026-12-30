using System.Text.Json;

namespace SEVideo.Core;

/// <summary>Eine Aufnahme für den automatischen Schnitt samt den vom Nutzer gesetzten Punkten.</summary>
public sealed class CutSource
{
    public required MediaInfo Media { get; init; }
    public ClipAnalysis? A { get; set; }
    public bool Use { get; set; } = true;
    public List<double> User { get; set; } = new();
    public List<double> Removed { get; set; } = new();
    List<double>? _auto;

    /// <summary>Erkannte Highlights ohne die entfernten und ohne solche direkt neben einem eigenen Punkt.</summary>
    public IEnumerable<double> Auto => A == null ? [] : (_auto ??= A.Highlights(Media.Duration)).Where(t => !Removed.Any(r => Math.Abs(r - t) < .6) && !User.Any(u => Math.Abs(u - t) < 1.5));

    sealed record Marks(List<double> User, List<double> Removed);
    static string File_(string path) => Peaks.CacheFile(path, "f1", ".fokus");
    public void LoadMarks()
    {
        try { var f = File_(Media.Path); if (File.Exists(f) && JsonSerializer.Deserialize<Marks>(File.ReadAllText(f)) is { User: not null, Removed: not null } m) { User = m.User; Removed = m.Removed; } }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
    }
    public void SaveMarks()
    {
        try { Directory.CreateDirectory(Peaks.CacheDir); File.WriteAllText(File_(Media.Path), JsonSerializer.Serialize(new Marks(User, Removed))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

public enum CutSound { Smart, Full, Off }

public sealed class CutOptions
{
    /// <summary>Gewünschte Filmlänge in Sekunden.</summary>
    public double Target { get; set; } = 120;
    /// <summary>Durchschnittliche Länge einer Einstellung; je nach Inhalt wird sie kürzer oder länger.</summary>
    public double Shot { get; set; } = 4;
    /// <summary>Dauer der Überblendung; 0 = harter Schnitt.</summary>
    public double Fade { get; set; } = .5;
    public bool ByDate { get; set; } = true;
    public MediaInfo? Music { get; set; }
    public List<double> Beats { get; set; } = new();
    public CutSound Sound { get; set; } = CutSound.Smart;
    /// <summary>Leise und laute Aufnahmen aneinander angleichen.</summary>
    public bool Level { get; set; } = true;
}

/// <summary>Gewählter Abschnitt einer Aufnahme (Quellzeit).</summary>
public sealed class CutPiece
{
    public required CutSource Source { get; init; }
    public double From { get; set; }
    public double To { get; set; }
    public double Lo { get; init; }
    public double Hi { get; set; }
    public List<double> Focus { get; init; } = new();
    public bool User { get; init; }
    public double Length => To - From;
}

public static class AutoCut
{
    /// <summary>Wie Math.Clamp, verträgt aber Rundungsreste, bei denen max knapp unter min liegt.</summary>
    static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(v, hi));

    public static List<CutPiece> Plan(IReadOnlyList<CutSource> sources, CutOptions o)
    {
        double min = Math.Max(1, o.Shot * .5), h = o.Fade / 2;
        var res = new List<CutPiece>();
        var use = sources.Where(s => s.Use && s.A != null && s.Media.Duration > .5).ToList();
        // Wie lange eine Stelle trägt, wird mit allen anderen verglichen: So bleibt das Tempo im Schnitt, wie gewünscht
        var spans = use.SelectMany(s => s.Auto.Concat(s.User).Select(t => Span(s, t, o.Shot))).Order().ToArray();
        double Want(CutSource s, double t)
        {
            double x = Span(s, t, o.Shot); int a = Array.BinarySearch(spans, x); if (a < 0) a = ~a; int b = a; while (a > 0 && spans[a - 1] >= x) a--; while (b < spans.Length && spans[b] <= x) b++;
            double rank = spans.Length < 2 ? .5 : (a + b) / 2.0 / spans.Length; return o.Shot * (rank < .5 ? .55 + .9 * rank : 1 + 1.5 * (rank - .5));
        }

        // 1. Eigene Punkte kommen immer hinein; nahe Punkte derselben Szene teilen sich eine Einstellung
        foreach (var s in use)
            foreach (var u in s.User.OrderBy(x => x))
            {
                if (res.LastOrDefault() is { } l && l.Source == s && u >= l.Lo && u <= l.Hi && u - l.Focus[^1] < o.Shot) { l.Focus.Add(u); l.To = Clamp(u + o.Shot * .5, l.To, l.Hi); continue; }
                if (Window(s, u, o, min, true, Want(s, u)) is not { } p) continue;
                if (res.LastOrDefault() is { } q && q.Source == s && p.From < q.To) 
                {
                    double mid = Math.Max((q.Focus[^1] + u) / 2, q.From);
                    // Zu eng für zwei Einstellungen: eine gemeinsame, notfalls über den Schnitt hinweg
                    if (mid - q.From < .4 || p.To - Math.Max(p.From, mid) < .4 || p.To - u < 0) { q.To = Math.Max(q.To, Math.Min(p.To, u + .2)); q.Hi = Math.Max(q.Hi, q.To); q.Focus.Add(Math.Min(u, q.To)); continue; }
                    q.To = Math.Min(q.To, mid); p.From = Math.Max(p.From, mid);
                }
                res.Add(p);
            }

        // 2. Mit den besten übrigen Stellen auffüllen, verteilt über alle Aufnahmen
        // Je Kandidat mitgeführt, damit auch tausende Aufnahmen sofort geplant sind
        var rest = use.SelectMany(s => s.Auto.Select(t => new Candidate { S = s, T = t, V = s.A!.ScoreAt(t) })).ToList();
        foreach (var c in rest) foreach (var p in res) c.Near(p);
        double sum = res.Sum(p => p.Length);
        while (sum < o.Target - min / 2 && rest.Count > 0)
        {
            var c = rest.MaxBy(x => x.Value)!; if (c.Value <= 0) break;
            rest.Remove(c);
            if (Window(c.S, c.T, o, min, false, Want(c.S, c.T)) is not { } w) continue;
            // Freien Platz zu Nachbarn derselben Aufnahme lassen
            double lo = w.Lo, hi = w.Hi, at = w.Focus[0]; // am Clipanfang leicht nach innen gerückt, wegen der Überblendung
            foreach (var p in res.Where(p => p.Source == c.S)) { if (p.Focus[0] <= at) lo = Math.Max(lo, p.To + .5 + o.Fade); else hi = Math.Min(hi, p.From - .5 - o.Fade); }
            double a = Math.Max(w.From, lo), b = Math.Min(w.To, hi);
            if (b - a < Math.Min(min, w.Length) - 1e-6 || at < a - 1e-6 || at > b + 1e-6) continue;
            res.Add(new() { Source = c.S, From = a, To = b, Lo = w.Lo, Hi = w.Hi, Focus = { at } }); sum += b - a;
            foreach (var x in rest) x.Near(res[^1]);
        }

        var order = (o.ByDate ? use.OrderBy(s => s.Media.Taken).ToList() : use).Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i);
        res = res.OrderBy(p => order[p.Source]).ThenBy(p => p.From).ToList();
        Fit(res, o, min);
        if (o.Beats.Count > 1) OnBeat(res, o, min);
        return res;
    }

    sealed class Candidate
    {
        public required CutSource S; public double T, V; double _many; bool _twin;
        public double Value => V * (_twin ? .55 : 1) / (1 + _many);
        /// <summary>Mindert den Wert, wenn p dasselbe Ereignis zeigt: gleiche Aufnahme, kurz nacheinander oder am selben Tag.</summary>
        public void Near(CutPiece p)
        {
            double at = p.Focus[0]; var (a, b) = (S.Media.Taken, p.Source.Media.Taken);
            if (p.Source == S) { _many += .6 / (1 + S.Media.Duration / 90); double gap = Math.Abs(at - T); if (gap < 120) _many += .8 * (1 - gap / 120); }
            else if (a.Date == b.Date) { _many += .12; if (a.TimeOfDay != default && b.TimeOfDay != default && Math.Abs((a - b).TotalMinutes) < 10) _many += .25; }
            if (!_twin && p.Source.A!.Distance(p.Source.A.At(at), S.A!, S.A!.At(T)) < 7) _twin = true;
        }
    }

    /// <summary>Ausschnitt um einen Punkt: bleibt in der Szene und schneidet möglichst nicht in Sprache.</summary>
    static CutPiece? Window(CutSource s, double t, CutOptions o, double min, bool user, double want)
    {
        double dur = s.Media.Duration, h = o.Fade / 2; var a = s.A!; var (lo, hi) = a.SceneAt(t, dur);
        lo += h; hi -= h;
        if (hi - lo < min)
        {
            // Kurze Aufnahmen dürfen auch kürzer gezeigt werden, nur nicht als bloßes Aufblitzen
            if (!user && hi - lo < Math.Max(1.2, o.Shot * .3)) return null;
        }
        if (hi - lo < 1.2)
        {
            lo = Math.Min(h, dur / 4); hi = Math.Max(lo + .2, dur - h);
        }
        double len = Math.Min(want, hi - lo), start = Clamp(t - len * .45, lo, hi - len), best = double.MinValue, from = start;
        t = Clamp(t, lo, hi);
        for (double d = -1; d <= 1; d += .25)
        {
            double x = start + d; if (x < lo - 1e-9 || x + len > hi + 1e-9 || t < x || t > x + len) continue;
            double v = a.Mean(a.Score, x, x + len) - .22 * (Sp(a, x) + Sp(a, x + len)) - .02 * Math.Abs(d);
            if (v > best) { best = v; from = x; }
        }
        return new() { Source = s, From = from, To = from + len, Lo = lo, Hi = hi, Focus = { t }, User = user };
    }
    /// <summary>So viele Sekunden um t bleibt es interessant: Es wird weiter gesprochen oder gelacht, oder die Güte hält an.</summary>
    static double Span(CutSource s, double t, double shot)
    {
        var a = s.A!; if (a.Count == 0) return 0; var (lo, hi) = a.SceneAt(t, s.Media.Duration); int c = a.At(t), i0 = a.At(lo), i1 = a.At(hi), max = (int)(shot * 1.5 / ClipAnalysis.Step); double floor = a.Score[c] * .75;
        bool On(int i) => a.Score[i] >= floor || a.Joy.Length > i && a.Joy[i] > 128 || a.Speech.Length > i && a.Loud.Length > i && a.Speech[i] / 255.0 * a.Loud[i] / 255.0 > .35;
        int Go(int step) { int n = 0, gap = 0; for (int i = c + step, k = 1; k <= max && i >= i0 && i <= i1; i += step, k++) if (On(i)) { n = k; gap = 0; } else if (++gap > 3) break; return n; }
        return (Go(-1) + Go(1)) * ClipAnalysis.Step;
    }
    static double Sp(ClipAnalysis a, double t) => a.Speech.Length == 0 ? 0 : a.Speech[a.At(t)] / 255.0 * a.Loud[a.At(t)] / 255.0;

    static (double Lo, double Hi) Room(List<CutPiece> l, int i, double fade)
    {
        var p = l[i]; double lo = p.Lo, hi = p.Hi;
        if (i > 0 && l[i - 1].Source == p.Source) lo = Math.Max(lo, l[i - 1].To + fade);
        if (i + 1 < l.Count && l[i + 1].Source == p.Source) hi = Math.Min(hi, l[i + 1].From - fade);
        return (Math.Min(lo, p.From), Math.Max(hi, p.To));
    }

    static void Resize(List<CutPiece> l, int i, double len, double fade)
    {
        var p = l[i]; var (lo, hi) = Room(l, i, fade); len = Clamp(len, .2, hi - lo);
        double mid = (p.From + p.To) / 2, a = Clamp(mid - len / 2, lo, hi - len);
        // Der Fokus bleibt immer im Bild
        double f0 = p.Focus[0], f1 = p.Focus[^1]; if (f1 - f0 > len) f1 = f0;
        if (a > f0) a = Math.Max(lo, f0); if (a + len < f1) a = Math.Min(hi - len, f1 - len);
        p.From = a; p.To = a + len;
    }

    /// <summary>Längen gleichmäßig anpassen, bis die Wunschlänge erreicht ist.</summary>
    static void Fit(List<CutPiece> l, CutOptions o, double min)
    {
        for (int round = 0; round < 8 && l.Count > 0; round++)
        {
            double sum = l.Sum(p => p.Length); if (Math.Abs(sum - o.Target) < .05) return;
            double k = o.Target / sum;
            for (int i = 0; i < l.Count; i++) { double span = l[i].Focus[^1] - l[i].Focus[0]; Resize(l, i, Clamp(l[i].Length * k, Math.Min(l[i].Length, Math.Max(min, span + .5)), Math.Max(l[i].Length, o.Shot * 1.8)), o.Fade); }
        }
    }

    static void OnBeat(List<CutPiece> l, CutOptions o, double min)
    {
        var beats = new List<double>(); double loop = o.Music?.Duration ?? 0;
        for (double at = 0; ; at += loop) { beats.AddRange(o.Beats.Select(b => b + at)); if (loop < 5 || beats[^1] > l.Sum(p => p.Length) + 60) break; }
        double pos = 0, want = 0;
        for (int i = 0; i < l.Count; i++)
        {
            want += l[i].Length; var (lo, hi) = Room(l, i, o.Fade); double max = hi - lo, need = Math.Min(l[i].Length, Math.Max(min, l[i].Focus[^1] - l[i].Focus[0] + .3));
            var c = beats.Where(b => b >= pos + need && b <= pos + max).ToList();
            if (c.Count > 0) Resize(l, i, c.MinBy(b => Math.Abs(b - want)) - pos, o.Fade);
            pos += l[i].Length;
        }
    }
}

public sealed partial class Project
{
    /// <summary>Legt den geplanten Schnitt hinter das Vorhandene. Liefert die neuen Clips.</summary>
    public List<Clip> InsertAutoCut(IReadOnlyList<CutPiece> plan, CutOptions o)
    {
        var made = new List<Clip>(); if (plan.Count == 0) return made;
        double start = Quant(Length); int n = plan.Count;
        foreach (var m in plan.Select(p => p.Source.Media).Distinct()) RegisterMedia(m);
        Track v = MainTrack(TrackKind.Video), a = MainTrack(TrackKind.Audio);
        var cut = new double[n + 1]; cut[0] = start; double pos = start;
        for (int i = 0; i < n; i++) { pos += plan[i].Length; cut[i + 1] = Math.Min(Math.Max(cut[i] + Frame, Quant(pos)), Quant(cut[i] + Whole(plan[i].Source.Media.Duration))); }
        // Überblendung nie länger als die halbe kürzeste Nachbareinstellung und nur, soweit beide Aufnahmen Material haben
        double Whole(double t) => FromFrame((long)Math.Floor(t / Frame + 1e-3));
        double Spare(int i) => (plan[i].Source.Media.Duration - (cut[i + 1] - cut[i])) / (i > 0 && i < n - 1 ? 2 : 1);
        double Half(int i) { if (i <= 0 || i >= n || o.Fade <= 0) return 0; double x = Math.Min(o.Fade, Math.Min(cut[i] - cut[i - 1], cut[i + 1] - cut[i]) / 2) / 2; return Math.Max(0, Whole(Math.Min(x, Math.Min(Spare(i - 1), Spare(i))))); }
        var talk = new List<(double From, double To)>();
        for (int i = 0; i < n; i++)
        {
            var p = plan[i]; var m = p.Source.Media; double h0 = Half(i), h1 = Half(i + 1);
            double s = cut[i] - h0, dur = cut[i + 1] + h1 - s, off = Math.Max(0, Math.Min(p.From - h0, m.Duration - dur));
            bool sound = m.HasAudio && o.Sound != CutSound.Off; int group = sound ? NewId() : 0;
            var an = p.Source.A!; bool voice = an.Mean(an.Speech, p.From, p.To) > .35 || an.Mean(an.Joy, p.From, p.To) > .3;
            Clip Make() => new() { Id = NewId(), Path = m.Path, Name = System.IO.Path.GetFileNameWithoutExtension(m.Path), Start = s, Duration = dur, Offset = off, Group = group };
            var c = Make(); if (o.Fade > 0) { if (i == 0) c.FadeIn = Math.Min(.5, dur / 3); if (i == n - 1) c.FadeOut = Math.Min(1, dur / 3); } v.Clips.Add(c); made.Add(c);
            if (!sound) continue;
            var t = Make(); if (o.Level) t.GainDb = an.LevelGain(p.From, p.To, voice); t.FadeIn = i == 0 ? Math.Min(.3, dur / 3) : h0 > 0 ? 0 : Frame; t.FadeOut = i == n - 1 ? Math.Min(1, dur / 3) : h1 > 0 ? 0 : Frame;
            if (o.Music != null && o.Sound == CutSound.Smart) { if (voice) talk.Add((cut[i], cut[i + 1])); else t.GainDb -= 12; }
            a.Clips.Add(t); made.Add(t);
        }
        if (o.Music is { } mu)
        {
            RegisterMedia(mu); var track = Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio && t != a && t.Name == "Musik") ?? AddTrack(TrackKind.Audio, "Musik");
            double end = cut[n], each = FromFrame((long)Math.Floor(mu.Duration / Frame + 1e-3));
            for (double at = start; at < end - Frame / 2 && each > Frame; at += each)
            {
                var c = new Clip { Id = NewId(), Path = mu.Path, Name = System.IO.Path.GetFileNameWithoutExtension(mu.Path), Start = at, Duration = Quant(Math.Min(each, end - at)) };
                if (at + each >= end - Frame / 2) c.FadeOut = Math.Min(2, c.Duration / 3);
                Duck(c, talk); track.Clips.Add(c); made.Add(c);
            }
        }
        return made;
    }

    /// <summary>Senkt die Musik ab, solange gesprochen oder gelacht wird.</summary>
    static void Duck(Clip c, List<(double From, double To)> talk)
    {
        const double Low = -13, Ramp = .4; var l = new List<(double From, double To)>();
        foreach (var t in talk) { if (l.Count > 0 && t.From - l[^1].To < 1) l[^1] = (l[^1].From, t.To); else l.Add(t); }
        foreach (var (f, t) in l)
        {
            if (t <= c.Start || f >= c.End) continue; double a = f - c.Start, b = t - c.Start;
            if (c.Volume.Count == 0 && a > Ramp) c.Volume.Add(new(0, 0));
            if (a > Ramp / 2) c.Volume.Add(new(Math.Max(0, a - Ramp / 2), 0));
            c.Volume.Add(new(Math.Max(0, a + Ramp / 2), Low)); c.Volume.Add(new(Math.Max(a + Ramp / 2, b - Ramp / 2), Low));
            c.Volume.Add(new(b + Ramp / 2, 0));
        }
    }
}
