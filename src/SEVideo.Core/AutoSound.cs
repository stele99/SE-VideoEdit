namespace SEVideo.Core;

public enum SoundRole { Music, Voice, Keep }
public enum AmbientSound { Lower, Keep, Off }

public sealed class SoundOptions
{
    /// <summary>Mittlerer Pegel der Musik, solange niemand spricht (dB).</summary>
    public double MusicDb { get; set; } = -23;
    /// <summary>So weit wird die Musik unter Sprache abgesenkt (dB, negativ).</summary>
    public double DuckDb { get; set; } = -4;
    /// <summary>So weit wird Sprache innerhalb der Clips angehoben (dB).</summary>
    public double LiftDb { get; set; } = 5;
    /// <summary>Sprechpausen bis zu dieser Länge lassen die Musik nicht wieder lauter werden (s).</summary>
    public double Bridge { get; set; } = 10;
    /// <summary>Clips ohne Sprache, solange Musik läuft.</summary>
    public AmbientSound Ambient { get; set; } = AmbientSound.Lower;
    /// <summary>Leise und laute Clips aneinander angleichen.</summary>
    public bool Level { get; set; } = true;
    /// <summary>Musik bis zum Filmende fortsetzen oder dort ausblenden.</summary>
    public bool Fit { get; set; } = true;
    /// <summary>Rolle der reinen Tondateien; was fehlt, wird erkannt.</summary>
    public Dictionary<string, SoundRole> Roles { get; } = new();
}

public sealed record SoundReport(int Clips, int Voices, int Music, double Talk, int Added);

/// <summary>Gleicht den Ton des ganzen Projekts ab: Sprache gleich laut, Musik darunter leiser.</summary>
public static class AutoSound
{
    /// <summary>Wofür eine reine Tondatei gedacht ist. Sehr kurze Dateien sind Geräusche und bleiben, wie sie sind.</summary>
    public static SoundRole Guess(MediaInfo m, ClipAnalysis a)
    {
        if (m.Duration < 8) return SoundRole.Keep;
        double sp = a.Mean(a.Speech, 0, m.Duration), mu = a.Mean(a.Music, 0, m.Duration);
        return sp > .35 && sp > mu ? SoundRole.Voice : SoundRole.Music;
    }

    /// <summary>Hörbare Tonclips; stumme und Standbilder zählen nicht.</summary>
    static IEnumerable<(Track T, Clip C)> Audible(Project p)
    {
        var l = p.Tracks.Where(t => t.Kind == TrackKind.Audio && !t.Mute).ToList(); if (l.Any(t => t.Solo)) l = l.Where(t => t.Solo).ToList();
        return l.SelectMany(t => t.Clips.Where(c => !c.Mute && !c.Freeze).Select(c => (t, c)));
    }
    public static List<MediaInfo> Sources(Project p) => Audible(p).Select(x => p.MediaOf(x.C)).OfType<MediaInfo>().Where(m => m.HasAudio).DistinctBy(m => m.Path).ToList();

    public static SoundReport Apply(Project p, IReadOnlyDictionary<string, ClipAnalysis> an, SoundOptions o)
    {
        SoundRole Role(MediaInfo m) => m.HasVideo ? SoundRole.Voice : o.Roles.TryGetValue(m.Path, out var r) ? r : Guess(m, an[m.Path]);
        List<(Track T, Clip C, MediaInfo M, ClipAnalysis A, SoundRole R)> All() => Audible(p).Select(x => (x.T, x.C, M: p.MediaOf(x.C)!)).Where(x => x.M is { HasAudio: true } && an.ContainsKey(x.M.Path)).Select(x => (x.T, x.C, x.M, an[x.M.Path], Role(x.M))).ToList();
        int added = o.Fit ? Fit(p, All().Where(x => x.R == SoundRole.Music).Select(x => (x.T, x.C, x.M)).ToList()) : 0;
        var all = All(); var music = all.Where(x => x.R == SoundRole.Music).ToList();

        // 1. Originalton und Sprecher
        var talk = new List<(double From, double To)>(); int voices = 0, clips = 0;
        foreach (var (_, c, m, a, r) in all.Where(x => x.R == SoundRole.Voice))
        {
            var t = Talk(c, a, !m.HasVideo); bool voice = t.Sum(x => x.To - x.From) is var s && (s >= .8 || s > c.Duration * .3); clips++;
            if (voice) { voices++; talk.AddRange(t); }
            double from = c.SourceAt(c.Start), to = c.SourceAt(c.End), g = c.GainDb;
            // Einzelne Spitzen dürfen bei Sprache etwas in die sanfte Begrenzung laufen, sonst bliebe sie wegen eines Klatschens zu leise
            if (o.Level) { double top = voice ? 1 : -3; g = a.LevelGain(from, to, voice, top); double pk = a.PeakDb(from, to); if (pk > -55) g = Math.Min(g, top - pk); }
            c.Volume = voice ? Envelope(c, Merge(t, 1.7), o.LiftDb, .5, .9) : new();
            if (!voice && music.Any(x => x.C.Start < c.End - .5 && x.C.End > c.Start + .5))
                g = o.Ambient switch { AmbientSound.Lower => (o.Level ? g : 0) - 10, AmbientSound.Off => -60, _ => g };
            c.GainDb = Math.Round(Math.Clamp(g, -60, 24), 1);
        }
        // Die Musik soll ruhig durchlaufen: Pausen überbrücken, einzelne Wortfetzen bewegen sie gar nicht
        var words = Merge(talk, 0); talk = Merge(talk, o.Bridge).Where(g => words.Where(x => x.From >= g.From && x.To <= g.To).Sum(x => x.To - x.From) >= 1.2).ToList();

        // Der Spurregler würde sonst alles wieder verschieben
        foreach (var t in all.Where(x => x.R == SoundRole.Music || x.R == SoundRole.Voice && o.Level).Select(x => x.T).Distinct()) t.VolumeDb = 0;
        // 2. Musik: jedes Stück gleich laut, unter Sprache leiser
        foreach (var (_, c, m, a, _) in music)
        {
            double loud = a.MeanDb(0, m.Duration), pk = a.PeakDb(0, m.Duration);
            c.GainDb = loud < -55 ? 0 : Math.Round(Math.Min(Math.Clamp(o.MusicDb - loud, -30, 12), -4 - pk), 1);
            c.Volume = Envelope(c, talk, o.DuckDb, 1, 2);
        }
        return new(clips, voices, music.Select(x => x.M.Path).Distinct().Count(), talk.Sum(t => t.To - t.From), added);
    }

    /// <summary>Abschnitte (Projektzeit), in denen im Clip gesprochen oder gelacht wird.</summary>
    static List<(double From, double To)> Talk(Clip c, ClipAnalysis a, bool speaker)
    {
        var l = new List<(double From, double To)>(); if (a.Speech.Length == 0) return l;
        double max = 0; for (double t = c.Start; t < c.End; t += ClipAnalysis.Step) max = Math.Max(max, a.Loud[a.At(c.SourceAt(t))]);
        bool On(int i) => a.Loud[i] > max - 60 && (a.Speech[i] >= 128 || a.Joy[i] >= 128) || speaker && a.Loud[i] > max - 75; // ein Sprecher zählt, sobald er zu hören ist
        for (double t = c.Start; t < c.End; t += ClipAnalysis.Step)
            if (On(a.At(c.SourceAt(t)))) { double e = Math.Min(c.End, t + ClipAnalysis.Step); if (l.Count > 0 && t - l[^1].To < 1e-6) l[^1] = (l[^1].From, e); else l.Add((t, e)); }
        // Kurze Lücken gehören zum Satz, einzelne Aussetzer der Erkennung nicht
        return Merge(l, 1).Where(x => x.To - x.From >= .5).ToList();
    }

    static List<(double From, double To)> Merge(IEnumerable<(double From, double To)> l, double gap)
    {
        var r = new List<(double From, double To)>();
        foreach (var x in l.OrderBy(x => x.From)) if (r.Count > 0 && x.From - r[^1].To < gap) r[^1] = (r[^1].From, Math.Max(r[^1].To, x.To)); else r.Add(x);
        return r;
    }

    /// <summary>Lautstärkepunkte: kurz vor dem ersten Wort auf den neuen Pegel, danach langsamer zurück.</summary>
    static List<VolPoint> Envelope(Clip c, List<(double From, double To)> talk, double low, double pre, double post)
    {
        const double Lead = .1, Hold = .3; var env = new List<(double T, double Db)>();
        foreach (var (f, t) in talk.Where(x => x.From - pre < c.End && x.To + post > c.Start)) env.AddRange([(f - pre, 0), (f - Lead, low), (t + Hold, low), (t + post, 0)]);
        if (env.Count == 0 || low == 0) return new();
        double At(double t)
        {
            if (t <= env[0].T) return env[0].Db;
            for (int i = 1; i < env.Count; i++) if (t <= env[i].T) { var (a, b) = (env[i - 1], env[i]); return b.T - a.T < 1e-9 ? b.Db : a.Db + (b.Db - a.Db) * (t - a.T) / (b.T - a.T); }
            return env[^1].Db;
        }
        var pts = new List<(double T, double Db)> { (c.Start, At(c.Start)) }; pts.AddRange(env.Where(e => e.T > c.Start + .01 && e.T < c.End - .01)); pts.Add((c.End, At(c.End)));
        return pts.Select(x => new VolPoint(c.SourceAt(x.T), Math.Round(x.Db, 1))).ToList();
    }

    /// <summary>Beschneidet die Musik am Filmende oder setzt sie bis dorthin fort. Liefert die Zahl neuer Clips.</summary>
    static int Fit(Project p, List<(Track T, Clip C, MediaInfo M)> music)
    {
        double end = p.Tracks.Where(t => t.Kind == TrackKind.Video).SelectMany(t => t.Clips).Select(c => c.End).DefaultIfEmpty(0).Max();
        if (music.Count == 0 || end < 2) return 0;
        foreach (var x in music.Where(x => x.C.Start > end - .5).ToList()) { x.T.Clips.Remove(x.C); music.Remove(x); }
        if (music.Count == 0) return 0;
        foreach (var x in music.Where(x => x.C.End > end)) x.C.Duration = end - x.C.Start;
        music = music.OrderBy(x => x.C.End).ToList(); int added = 0; var last = music[^1];
        if (last.C.End < end - p.Frame / 2)
        {
            // Zuerst das letzte Stück zu Ende spielen lassen, dann von vorn
            double Next(Clip c, Track t) => t.Clips.Where(k => k != c && k.Start >= c.End - 1e-4).Select(k => k.Start).DefaultIfEmpty(double.MaxValue).Min();
            double Whole(double d) => p.FromFrame((long)Math.Floor(d / p.Frame + 1e-3));
            double full = Whole((last.M.Duration - last.C.Offset) / last.C.Speed);
            last.C.Duration = Math.Max(last.C.Duration, Math.Min(Math.Min(full, end - last.C.Start), Next(last.C, last.T) - last.C.Start));
            var songs = music.OrderBy(x => x.C.Start).Select(x => x.M).DistinctBy(m => m.Path).Where(m => m.Duration >= 8).ToList(); int k = songs.IndexOf(last.M) + 1; double pos = last.C.End; var tr = last.T;
            if (songs.Count > 0 && pos < end - 1 && tr.Clips.Any(c => c != last.C && c.End > pos - 2 && c.Start < end)) tr = p.Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio && !t.Mute && !t.Clips.Any(c => c.End > pos - 2 && c.Start < end)) ?? p.AddTrack(TrackKind.Audio, "Musik 2");
            while (songs.Count > 0 && pos < end - 1)
            {
                var m = songs[k++ % songs.Count]; double x = p.Quant(Math.Min(2, m.Duration / 4)), st = Math.Max(0, pos - x), d = Math.Min(Whole(m.Duration), end - st);
                var c = new Clip { Id = p.NewId(), Path = m.Path, Name = Path.GetFileNameWithoutExtension(m.Path), Start = st, Duration = d }; if (tr != last.T && added == 0) c.FadeIn = x;
                tr.Clips.Add(c); music.Add((tr, c, m)); pos = st + d; added++;
            }
        }
        // Kein Stück bricht hart ab
        foreach (var (t, c, m) in music)
        {
            bool after = music.Any(y => y.C != c && y.T == t && y.C.Start < c.End - 1e-3 && y.C.End > c.End), before = music.Any(y => y.C != c && y.T == t && y.C.End > c.Start + 1e-3 && y.C.Start < c.Start);
            if (after) c.FadeOut = 0; else if (c.End > end - .05) c.FadeOut = Math.Min(3, c.Duration / 3); else if (c.SourceAt(c.End) < m.Duration - .5) c.FadeOut = Math.Max(c.FadeOut, Math.Min(1.5, c.Duration / 3));
            if (before) c.FadeIn = 0; else if (c.Offset > .5) c.FadeIn = Math.Max(c.FadeIn, Math.Min(.5, c.Duration / 3));
        }
        return added;
    }
}
