namespace SEVideo.Core;

/// <summary>Schnittfunktionen. Alle arbeiten direkt auf dem Projekt; Rückgängig läuft über Kopien.</summary>
public sealed partial class Project
{
    const double Eps = 1e-4;

    public Track AddTrack(TrackKind kind, string? name = null)
    {
        int n = Tracks.Count(t => t.Kind == kind) + 1;
        var tr = new Track { Id = NewId(), Kind = kind, Name = name ?? (kind == TrackKind.Video ? $"Video {n}" : $"Audio {n}") };
        // Neue Videospuren kommen nach oben (überlagern), neue Audiospuren nach unten.
        if (kind == TrackKind.Video && name == null) Tracks.Insert(0, tr);
        else if (kind == TrackKind.Video)
        {
            int last = Tracks.FindLastIndex(t => t.Kind == TrackKind.Video);
            Tracks.Insert(last + 1, tr);
        }
        else Tracks.Add(tr);
        return tr;
    }

    public void RegisterMedia(MediaInfo m)
    {
        Media.RemoveAll(x => string.Equals(x.Path, m.Path, StringComparison.OrdinalIgnoreCase));
        Media.Add(m);
    }

    /// <summary>Legt Medium auf die Timeline. Enthält es Bild und Ton, entstehen zwei verknüpfte Clips.</summary>
    public List<Clip> InsertMedia(MediaInfo m, double start, Track? target)
    {
        RegisterMedia(m);
        start = Math.Max(0, Quant(start));
        double len = m.IsImage ? 5 : m.Duration;
        double dur = Math.Max(Frame, FromFrame((long)Math.Floor(len / Frame + 1e-3)));
        var made = new List<Clip>();
        bool both = m.HasVideo && m.HasAudio;
        int group = both ? NewId() : 0;
        Clip Make() => new() { Id = NewId(), Path = m.Path, Name = System.IO.Path.GetFileNameWithoutExtension(m.Path), Start = start, Duration = dur, Group = group };
        if (m.HasVideo)
        {
            var vt = target is { Kind: TrackKind.Video } ? target : MainTrack(TrackKind.Video);
            var c = Make(); vt.Clips.Add(c); made.Add(c);
        }
        if (m.HasAudio)
        {
            Track at;
            if (target is { Kind: TrackKind.Audio }) at = target;
            else
            {
                at = MainTrack(TrackKind.Audio);
                // Ton einer überlagerten Spur nicht mit vorhandenem Ton überblenden, wenn eine andere Spur frei ist.
                bool Free(Track t) => !t.Clips.Any(c => c.Start < start + dur - Eps && c.End > start + Eps);
                if (both && !Free(at)) at = Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio && Free(t)) ?? AddTrack(TrackKind.Audio);
            }
            var c = Make(); at.Clips.Add(c); made.Add(c);
        }
        return made;
    }

    /// <summary>Fügt Text, Abspann oder Farbfläche ein – auf die Spur mit diesem Namen, sofern dort Platz ist, sonst auf eine neue ganz oben.</summary>
    public Clip InsertText(TextSpec s, string name, double start, double dur, string track)
    {
        start = Math.Max(0, Quant(start)); dur = Math.Max(Frame, Quant(dur));
        var t = Tracks.FirstOrDefault(t => t.Kind == TrackKind.Video && t.Name == track && !t.Clips.Any(c => c.Start < start + dur - Eps && c.End > start + Eps));
        // Die noch leere oberste Spur mitbenutzen, statt die Timeline unnötig wachsen zu lassen
        if (t == null && Tracks.Count(x => x.Kind == TrackKind.Video) > 1 && Tracks.First(x => x.Kind == TrackKind.Video) is { Clips.Count: 0, Key.Enabled: false, Name: "Überlagerung" or "Text" or "Untertitel" } free) { t = free; t.Name = track; }
        if (t == null) { EdgeTrack(TrackKind.Video, true); t = Tracks.First(x => x.Kind == TrackKind.Video); t.Name = track; }
        var c = new Clip { Id = NewId(), Name = name, Start = start, Duration = dur, Text = s };
        t.Clips.Add(c); return c;
    }

    /// <summary>Setzt das Tempo; die Clips behalten ihren Inhalt und ändern ihre Länge. Mit push rücken folgende Clips so weit, dass nichts überdeckt wird.</summary>
    public void SetSpeed(HashSet<int> ids, double speed, bool push)
    {
        speed = Math.Clamp(speed, 0.1, 8);
        var set = AllClips.Where(c => ids.Contains(c.Id) && !IsStill(c)).ToList(); if (set.Count == 0) return;
        foreach (var g in set.GroupBy(c => c.Group == 0 ? -c.Id : c.Group).OrderByDescending(g => g.Min(c => c.Start)))
        {
            double oldEnd = g.Max(c => c.End);
            foreach (var c in g)
            {
                double src = c.Duration * c.Speed; c.Speed = speed;
                double max = MediaOf(c) is { } m ? FromFrame((long)Math.Floor((m.Duration - c.Offset) / speed / Frame + 1e-3)) : 1e9;
                c.Duration = Math.Max(Frame, Math.Min(max, Quant(src / speed))); LimitFades(c);
            }
            double dt = g.Max(c => c.End) - oldEnd; if (!push || Math.Abs(dt) < Frame / 2) continue;
            Shift(Followers(Tracks.Where(t => t.Clips.Any(g.Contains)).ToList(), oldEnd, g.Select(c => c.Id).ToHashSet()), dt);
        }
    }

    /// <summary>Hält das Bild bei t für dur Sekunden an; alles ab t rückt nach hinten. Über t hinweglaufende Clips anderer Spuren bleiben liegen.</summary>
    public Clip? InsertFreeze(int id, double t, double dur)
    {
        t = Quant(t); dur = Math.Max(Frame, Quant(dur));
        var c = Find(id); if (c == null || IsStill(c) || t < c.Start - Eps || t > c.End - Frame / 2) return null;
        var f = c.Clone(); f.FixCrop(t); f.Offset = c.SourceAt(t);
        Split(t, Partners(c).Select(x => x.Id).ToList());
        var track = Tracks.First(x => x.Clips.Any(y => y.Id == id));
        foreach (var x in AllClips) if (x.Start >= t - Eps) x.Start = Quant(x.Start + dur);
        for (int i = 0; i < Markers.Count; i++) if (Markers[i].Time >= t - Eps) Markers[i] = Markers[i] with { Time = Markers[i].Time + dur };
        f.Id = NewId(); f.Freeze = true; f.Speed = 1; f.Start = t; f.Duration = dur; f.Group = 0; f.FadeIn = f.FadeOut = 0; f.Name = c.Name + " (Standbild)"; f.Trans = Transition.Dissolve;
        if (f.MoveTo != null) { f.Pose = c.MoveTo ?? c.Pose; f.MoveTo = null; }
        track.Clips.Add(f); return f;
    }

    Track MainTrack(TrackKind k) => k == TrackKind.Video
        ? Tracks.LastOrDefault(t => t.Kind == k) ?? AddTrack(k)
        : Tracks.FirstOrDefault(t => t.Kind == k) ?? AddTrack(k);

    /// <summary>Erweitert eine Auswahl um alle verknüpften Clips.</summary>
    public HashSet<int> WithGroups(IEnumerable<int> ids)
    {
        var set = new HashSet<int>(ids);
        var groups = AllClips.Where(c => c.Group != 0 && set.Contains(c.Id)).Select(c => c.Group).ToHashSet();
        foreach (var c in AllClips) if (groups.Contains(c.Group)) set.Add(c.Id);
        return set;
    }

    /// <summary>Clip und sein Gegenstück aus derselben Aufnahme (Bild bzw. Ton) – ohne sonstige Mitglieder einer Gruppe.</summary>
    public List<Clip> Partners(Clip c)
    {
        var res = new List<Clip> { c };
        if (c.Group == 0) return res;
        var kind = TrackOf(c.Id)?.Kind;
        int size = AllClips.Count(x => x.Group == c.Group);
        static double Overlap(Clip a, Clip b) => Math.Min(a.End, b.End) - Math.Max(a.Start, b.Start);
        var other = Tracks.Where(t => t.Kind != kind).SelectMany(t => t.Clips)
            .Where(x => x.Group == c.Group && string.Equals(x.Path, c.Path, StringComparison.OrdinalIgnoreCase))
            .Where(x => size == 2 || Overlap(x, c) > Eps && Math.Abs(x.SourceAt(c.Start) - c.Offset) < Frame / 2 * Math.Max(1, c.Speed))
            .MaxBy(x => Overlap(x, c));
        if (other != null) res.Add(other);
        return res;
    }

    /// <summary>true, wenn die Gruppe mehr als nur Bild und Ton einer Aufnahme enthält.</summary>
    public bool IsCustomGroup(int group) => group != 0 && AllClips.FirstOrDefault(c => c.Group == group) is { } f && AllClips.Count(c => c.Group == group) > Partners(f).Count;

    /// <summary>Trennt Clips an Position t. Ohne passende Auswahl werden alle Clips unter der Position getrennt.</summary>
    public List<int> Split(double t, IReadOnlyCollection<int> selection)
    {
        t = Quant(t);
        bool Hit(Clip c) => c.Start + Frame / 2 < t && c.End - Frame / 2 > t;
        var targets = AllClips.Where(c => selection.Contains(c.Id) && Hit(c)).ToList();
        if (targets.Count == 0) targets = AllClips.Where(Hit).ToList();
        var newGroups = new Dictionary<int, int>();
        var right = new List<int>();
        foreach (var c in targets)
        {
            var track = TrackOf(c.Id)!;
            var r = c.Clone();
            r.Id = NewId();
            double left = t - c.Start;
            r.Start = t; r.Duration = c.End - t;
            if (!IsStill(c)) r.Offset = c.Offset + left * c.Speed; else r.ShiftKeys(-left * c.Speed);
            // Kamerafahrt und Abspann laufen über den Schnitt hinweg weiter
            double part = left / c.Duration;
            if (c.MoveTo != null) { var mid = c.PoseAt(t); r.Pose = mid; c.MoveTo = mid; }
            if (r.Text != null) { r.Text.Anim = TextAnim.None; c.Text!.To = r.Text.From = c.Text.From + (c.Text.To - c.Text.From) * part; }
            r.Trans = Transition.Dissolve;
            c.Duration = left;
            c.FadeIn = Math.Min(c.FadeIn, left); c.FadeOut = 0;
            r.FadeIn = 0; r.FadeOut = Math.Min(r.FadeOut, r.Duration);
            if (c.Group != 0)
            {
                if (!newGroups.TryGetValue(c.Group, out int g)) newGroups[c.Group] = g = NewId();
                r.Group = g;
            }
            track.Clips.Add(r);
            right.Add(r.Id);
        }
        // Gruppenmitglieder, die ganz hinter dem Schnitt liegen, gehören zur hinteren Hälfte
        foreach (var c in AllClips) if (c.Start >= t - Eps && !right.Contains(c.Id) && newGroups.TryGetValue(c.Group, out int g)) c.Group = g;
        return right;
    }

    HashSet<int> Followers(IEnumerable<Track> tracks, double from, HashSet<int> except)
    {
        var ids = tracks.SelectMany(t => t.Clips).Where(c => !except.Contains(c.Id) && c.Start >= from - Eps).Select(c => c.Id);
        var set = WithGroups(ids);
        set.ExceptWith(except);
        return set;
    }

    void Shift(IEnumerable<int> ids, double dt)
    {
        var set = ids as HashSet<int> ?? ids.ToHashSet();
        if (set.Count == 0) return;
        dt = Math.Max(dt, -AllClips.Where(c => set.Contains(c.Id)).Select(c => c.Start).DefaultIfEmpty(0).Min());
        foreach (var c in AllClips) if (set.Contains(c.Id)) c.Start = Quant(c.Start + dt);
    }

    /// <summary>Verschiebt Clips zeitlich und (für Clips der Art kind) um trackDelta Spuren. addTracks legt fehlende Spuren am Rand an, sonst bleibt der Block an der letzten Spur stehen.</summary>
    public void Move(HashSet<int> ids, double dt, int trackDelta, TrackKind kind, bool ripple, bool addTracks = false)
    {
        var clips = AllClips.Where(c => ids.Contains(c.Id)).ToList();
        if (clips.Count == 0) return;
        double min = clips.Min(c => c.Start);
        dt = Math.Max(Quant(dt), -min);
        var affected = Tracks.Where(t => t.Clips.Any(c => ids.Contains(c.Id))).ToList();
        if (ripple) Shift(Followers(affected, min, ids), dt);
        foreach (var c in clips) c.Start = Math.Max(0, Quant(c.Start + dt));

        if (trackDelta == 0) return;
        var lanes = Tracks.Where(t => t.Kind == kind).ToList();
        var from = lanes.SelectMany((t, i) => t.Clips.Where(c => ids.Contains(c.Id)).Select(c => (c, i))).ToList();
        if (from.Count == 0) return;
        if (addTracks)
        {
            for (int need = -trackDelta - from.Min(x => x.i); need > 0; need--) EdgeTrack(kind, true);
            for (int need = from.Max(x => x.i) + trackDelta - (lanes.Count - 1); need > 0; need--) EdgeTrack(kind, false);
            lanes = Tracks.Where(t => t.Kind == kind).ToList();
            from = lanes.SelectMany((t, i) => t.Clips.Where(c => ids.Contains(c.Id)).Select(c => (c, i))).ToList();
        }
        trackDelta = Math.Clamp(trackDelta, -from.Min(x => x.i), lanes.Count - 1 - from.Max(x => x.i));
        if (trackDelta == 0) return;
        foreach (var (c, i) in from) { lanes[i].Clips.Remove(c); }
        foreach (var (c, i) in from) { lanes[i + trackDelta].Clips.Add(c); }
    }

    void EdgeTrack(TrackKind kind, bool top)
    {
        int at = top ? Tracks.FindIndex(t => t.Kind == kind) : Tracks.FindLastIndex(t => t.Kind == kind) + 1;
        Tracks.Insert(at, new Track { Id = NewId(), Kind = kind, Name = $"{(kind == TrackKind.Video ? "Video" : "Audio")} {Tracks.Count(t => t.Kind == kind) + 1}" });
    }

    /// <summary>Verschiebt den Anfang. Verknüpfte Clips mit gleicher Kante gehen mit, wenn sie in ids stehen.</summary>
    public void TrimStart(int anchorId, HashSet<int> ids, double newStart)
    {
        var a = Find(anchorId); if (a == null) return;
        var set = AllClips.Where(c => c == a || ids.Contains(c.Id) && Math.Abs(c.Start - a.Start) < Frame / 2).ToList();
        double dt = Quant(newStart) - a.Start;
        foreach (var c in set)
        {
            dt = Math.Max(dt, -c.Start);
            if (!IsStill(c)) dt = Math.Max(dt, -HandleBefore(c));
            dt = Math.Min(dt, c.Duration - Frame);
        }
        foreach (var c in set)
        {
            double end = c.End;
            c.Start = Quant(c.Start + dt);
            c.Duration = end - c.Start;
            if (!IsStill(c)) c.Offset = Math.Max(0, c.Offset + dt * c.Speed); else c.ShiftKeys(-dt * c.Speed);
            LimitFades(c);
        }
    }

    public void TrimEnd(int anchorId, HashSet<int> ids, double newEnd, bool ripple)
    {
        var a = Find(anchorId); if (a == null) return;
        var set = AllClips.Where(c => c == a || ids.Contains(c.Id) && Math.Abs(c.End - a.End) < Frame / 2).ToList();
        double oldEnd = a.End, dt = Quant(newEnd) - a.End;
        foreach (var c in set)
        {
            dt = Math.Min(dt, HandleAfter(c));
            dt = Math.Max(dt, Frame - c.Duration);
        }
        var keep = set.Select(c => c.Id).ToHashSet();
        var tracks = Tracks.Where(t => t.Clips.Any(set.Contains)).ToList();
        var follow = ripple ? Followers(tracks, oldEnd, keep) : null;
        foreach (var c in set) { c.Duration = Quant(c.End + dt) - c.Start; LimitFades(c); }
        if (follow != null) Shift(follow, dt);
    }

    static void LimitFades(Clip c)
    {
        c.FadeIn = Math.Clamp(c.FadeIn, 0, c.Duration);
        c.FadeOut = Math.Clamp(c.FadeOut, 0, c.Duration - c.FadeIn);
    }

    /// <summary>Ungenutztes Quellmaterial hinter dem Clip (auf ganze Frames).</summary>
    public double HandleAfter(Clip c)
    {
        if (IsStill(c)) return 1e6;
        var m = MediaOf(c);
        if (m == null) return 0;
        return Math.Max(0, FromFrame((long)Math.Floor((m.Duration - c.Offset - c.Duration * c.Speed) / c.Speed / Frame + 1e-3)));
    }
    public double HandleBefore(Clip c)
        => IsStill(c) ? 1e6 : Math.Max(0, FromFrame((long)Math.Floor(c.Offset / c.Speed / Frame + 1e-3)));

    public void Delete(HashSet<int> ids, bool ripple)
    {
        var tracks = Tracks.Where(t => t.Clips.Any(c => ids.Contains(c.Id))).ToList();
        var removed = AllClips.Where(c => ids.Contains(c.Id)).Select(c => (c.Start, c.End)).OrderBy(x => x.Start).ToList();
        foreach (var t in Tracks) t.Clips.RemoveAll(c => ids.Contains(c.Id));
        if (!ripple) return;
        // Entstandene Lücken = gelöschte Bereiche ohne die, in denen auf denselben Spuren noch etwas liegt.
        var gaps = Merge(removed);
        foreach (var c in tracks.SelectMany(t => t.Clips))
            gaps = gaps.SelectMany(g => Subtract(g, (c.Start, c.End))).ToList();
        foreach (var g in gaps.OrderByDescending(g => g.Item1))
            Shift(Followers(tracks, g.Item2, new()), -(g.Item2 - g.Item1));
    }

    static List<(double, double)> Merge(List<(double Start, double End)> l)
    {
        var res = new List<(double, double)>();
        foreach (var (s, e) in l)
            if (res.Count > 0 && s <= res[^1].Item2 + Eps) res[^1] = (res[^1].Item1, Math.Max(res[^1].Item2, e));
            else res.Add((s, e));
        return res;
    }
    static IEnumerable<(double, double)> Subtract((double, double) g, (double, double) c)
    {
        if (c.Item2 <= g.Item1 + Eps || c.Item1 >= g.Item2 - Eps) { yield return g; yield break; }
        if (c.Item1 > g.Item1 + Eps) yield return (g.Item1, c.Item1);
        if (c.Item2 < g.Item2 - Eps) yield return (c.Item2, g.Item2);
    }

    public void Group(HashSet<int> ids)
    {
        int g = NewId();
        foreach (var c in AllClips) if (ids.Contains(c.Id)) c.Group = g;
    }

    /// <summary>
    /// Löst Verknüpfungen. Eine selbst angelegte Gruppe zerfällt zuerst in ihre Clips, Bild und Ton einer Aufnahme
    /// bleiben dabei zusammen; erst ein weiterer Aufruf trennt auch diese.
    /// </summary>
    public void Ungroup(HashSet<int> ids)
    {
        var pairs = new List<List<Clip>>();
        foreach (int g in AllClips.Where(c => ids.Contains(c.Id)).Select(c => c.Group).Distinct().Where(IsCustomGroup).ToList())
        {
            var seen = new HashSet<int>();
            foreach (var c in AllClips.Where(c => c.Group == g).ToList())
            {
                var p = Partners(c); if (p.Count < 2 || p.Any(x => seen.Contains(x.Id))) continue;
                seen.UnionWith(p.Select(x => x.Id)); pairs.Add(p);
            }
        }
        foreach (var c in AllClips.Where(c => ids.Contains(c.Id)).ToList()) c.Group = 0;
        foreach (var p in pairs.Where(p => p.All(c => ids.Contains(c.Id)))) { int n = NewId(); foreach (var c in p) c.Group = n; }
    }

    /// <summary>
    /// Überblendet zwei aneinanderliegende Clips. Nutzt zuerst ungenutztes Material an der Schnittstelle;
    /// reicht das nicht, rückt der hintere Teil entsprechend nach vorn.
    /// </summary>
    public bool Crossfade(int firstId, int secondId, double dur)
    {
        var a = Find(firstId); var b = Find(secondId);
        if (a == null || b == null) return false;
        double cut = b.Start;
        var ga = Partners(a).Select(x => x.Id).ToHashSet(); var gb = Partners(b).Select(x => x.Id).ToHashSet();
        // Nur Paare auf derselben Spur, die sich an diesem Schnitt berühren.
        var pairs = Tracks.SelectMany(t => t.Clips.Where(x => ga.Contains(x.Id) && !gb.Contains(x.Id) && x.End >= cut - Frame * 1.5 && x.Start < cut)
            .SelectMany(x => t.Clips.Where(y => gb.Contains(y.Id) && Math.Abs(y.Start - cut) < Frame * 1.5).Select(y => (x, y)))).ToList();
        if (pairs.Count == 0) return false;
        double have = pairs.Min(p => p.x.End - p.y.Start);
        double maxDur = pairs.Min(p => Math.Min(p.x.Duration, p.y.Duration)) - Frame;
        double need = Quant(Math.Min(dur, maxDur)) - have;
        if (need < Frame / 2) return have > Frame / 2;

        double ext = Quant(Math.Min(need / 2, pairs.Min(p => HandleAfter(p.x))));
        double pre = Quant(Math.Min(need - ext, pairs.Min(p => HandleBefore(p.y))));
        ext = Quant(Math.Min(need - pre, pairs.Min(p => HandleAfter(p.x))));
        foreach (var (x, y) in pairs)
        {
            x.Duration = Quant(x.End + ext) - x.Start; x.FadeOut = 0;
            double end = y.End;
            y.Start = Quant(y.Start - pre); y.Duration = end - y.Start;
            if (!IsStill(y)) y.Offset = Math.Max(0, y.Offset - pre * y.Speed); else y.ShiftKeys(pre * y.Speed);
            y.FadeIn = 0;
        }
        double rest = need - ext - pre;
        if (rest > Frame / 2)
        {
            var tracks = Tracks.Where(t => pairs.Any(p => t.Clips.Contains(p.x))).ToList();
            Shift(Followers(tracks, pairs.Min(p => p.y.Start), ga), -rest);
        }
        return true;
    }

    /// <summary>Überlappungen auf einer Spur: b beginnt in a und endet danach.</summary>
    public static IEnumerable<(Clip A, Clip B, double From, double To)> Crossfades(Track t)
    {
        var l = t.Clips.OrderBy(c => c.Start).ThenBy(c => c.Id).ToList();
        for (int i = 0; i < l.Count; i++)
            for (int j = i + 1; j < l.Count && l[j].Start < l[i].End - Eps; j++)
                if (l[j].Start > l[i].Start + Eps && l[j].End > l[i].End + Eps)
                    yield return (l[i], l[j], l[j].Start, l[i].End);
    }

    /// <summary>Ändert die Bildrate und legt alle Kanten auf das neue Raster.</summary>
    public void SetSettings(ProjectSettings s)
    {
        Settings = s.Clone();
        foreach (var c in AllClips)
        {
            double end = Quant(c.End);
            c.Start = Quant(c.Start);
            c.Duration = Math.Max(Frame, end - c.Start);
            // Nach dem Runden nie über das Quellende hinausragen.
            if (!IsStill(c) && MediaOf(c) is { } m && c.Offset + c.Duration * c.Speed > m.Duration + Eps && c.Duration > Frame * 1.5)
                c.Duration = Math.Max(Frame, FromFrame((long)Math.Floor((m.Duration - c.Offset) / c.Speed / Frame + 1e-3)));
            LimitFades(c);
        }
        RangeStart = Quant(RangeStart); RangeEnd = Quant(RangeEnd);
    }
}
