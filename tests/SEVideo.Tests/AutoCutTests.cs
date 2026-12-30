using SEVideo.Core;

namespace SEVideo.Tests;

public class AutoCutTests(Media med) : IClassFixture<Media>
{
    /// <summary>Aufnahme mit vorgegebener Güte je Sekunde und Szenenanfängen in Sekunden.</summary>
    static CutSource Src(string name, double dur, Func<double, double> score, params double[] scenes)
    {
        int n = (int)(dur * 4); var a = new ClipAnalysis { Score = Enumerable.Range(0, n).Select(i => (byte)(score(i / 4.0) * 255)).ToArray(), Speech = new byte[n], Joy = new byte[n], Loud = new byte[n], Faces = new byte[n], Sig = new byte[n * ClipAnalysis.SigLen] };
        int seed = name.Sum(c => c) * 7; for (int i = 0; i < a.Sig.Length; i++) a.Sig[i] = (byte)(seed + i / 192 * 31 + i % 48 * 5);
        a.Scenes = scenes.Prepend(0).Select(s => (int)(s * 4)).ToList();
        return new() { Media = new() { Path = @"C:\x\" + name, Duration = dur, HasVideo = true, HasAudio = true, Width = 640, Height = 360, FpsNum = 25, Taken = new DateTime(2000, 1, 1).AddDays(name[0]) }, A = a };
    }
    static double Hill(double t, double at, double w = 3) => Math.Exp(-(t - at) * (t - at) / (2 * w * w));
    static void NoOverlap(List<CutPiece> l) { foreach (var g in l.GroupBy(p => p.Source)) { var o = g.OrderBy(p => p.From).ToList(); for (int i = 1; i < o.Count; i++) Assert.True(o[i].From >= o[i - 1].To - 1e-6, $"{o[i - 1].To} > {o[i].From}"); } }

    [Fact]
    public void Trifft_die_Wunschlaenge_und_nimmt_die_besten_Stellen()
    {
        var a = Src("a.mp4", 120, t => .1 + .8 * Hill(t, 30) + .7 * Hill(t, 90)); var b = Src("b.mp4", 60, t => .1 + .6 * Hill(t, 20));
        var l = AutoCut.Plan([a, b], new() { Target = 12, Shot = 4, Fade = 0 });
        Assert.InRange(l.Sum(p => p.Length), 11, 13); NoOverlap(l);
        Assert.Contains(l, p => p.Source == a && p.From <= 30 && p.To >= 30); Assert.Contains(l, p => p.Source == a && p.From <= 90 && p.To >= 90); Assert.Contains(l, p => p.Source == b && p.From <= 20 && p.To >= 20);
    }

    [Fact]
    public void Einstellungen_sind_je_nach_Inhalt_verschieden_lang()
    {
        // Kurze Momente (schmaler Hügel) und lang anhaltende (breiter Hügel) im Wechsel
        var src = Enumerable.Range(0, 16).Select(i => Src((char)('a' + i) + ".mp4", 40, t => .05 + .8 * Hill(t, 20, i % 2 == 0 ? .8 + i * .05 : 5 + i * .3))).ToList();
        var l = AutoCut.Plan(src, new() { Target = 64, Shot = 4, Fade = 0 }); Assert.InRange(l.Sum(p => p.Length), 62, 66);
        double Mean(int odd) => l.Where(p => src.IndexOf(p.Source) % 2 == odd).Average(p => p.Length); Assert.True(Mean(1) > Mean(0) * 1.4, $"{Mean(1):0.0} / {Mean(0):0.0}");
        Assert.True(l.Select(p => Math.Round(p.Length, 1)).Distinct().Count() >= 6); Assert.All(l, p => Assert.InRange(p.Length, 1.5, 7.5));
        // Wird weitergesprochen, darf es länger dauern
        var a = Src("a.mp4", 40, t => .05 + .8 * Hill(t, 20, 1)); var b = Src("b.mp4", 40, t => .05 + .8 * Hill(t, 20, 1)); for (int i = 64; i < 104; i++) { b.A!.Speech[i] = 240; b.A.Loud[i] = 200; }
        var m = AutoCut.Plan([a, b], new() { Target = 8, Shot = 4, Fade = 0 }); Assert.True(m.Single(p => p.Source == b).Length > m.Single(p => p.Source == a).Length * 1.3);
    }

    [Fact]
    public void Eigene_Punkte_kommen_immer_vor_entfernte_nie()
    {
        var a = Src("a.mp4", 100, t => .1 + .8 * Hill(t, 30) + .5 * Hill(t, 60)); a.User.AddRange([5, 77.3]); a.Removed.AddRange(a.Auto.Where(t => t is > 20 and < 40).ToList());
        foreach (double fade in new[] { 0, .6 })
            foreach (double target in new[] { 4, 15, 40.0 })
            {
                var l = AutoCut.Plan([a], new() { Target = target, Shot = 4, Fade = fade }); NoOverlap(l);
                Assert.Contains(l, p => p.From <= 5 && p.To >= 5); Assert.Contains(l, p => p.From <= 77.3 && p.To >= 77.3); Assert.DoesNotContain(l, p => p.Focus.Any(f => f is > 20 and < 40));
            }
    }

    [Fact]
    public void Schneidet_nie_ueber_einen_Szenenwechsel()
    {
        var a = Src("a.mp4", 60, t => .5 + .4 * Math.Sin(t), 10, 13, 30, 41.5); a.User.Add(12.5);
        foreach (double fade in new[] { 0, .6 })
            foreach (var p in AutoCut.Plan([a], new() { Target = 40, Shot = 4, Fade = fade }))
                Assert.DoesNotContain(new[] { 10, 13, 30, 41.5 }, s => p.From - fade / 2 < s - 1e-6 && p.To + fade / 2 > s - .25 + 1e-6);
    }

    [Fact]
    public void Zufaellige_Aufnahmen_und_Wuensche_ergeben_immer_einen_gueltigen_Schnitt()
    {
        var r = new Random(11);
        for (int k = 0; k < 3000; k++)
        {
            var src = Enumerable.Range(0, r.Next(1, 6)).Select(i =>
            {
                double d = .6 + Math.Pow(r.NextDouble(), 2) * 90; var sc = Enumerable.Range(0, r.Next(0, 8)).Select(_ => 1 + r.Next((int)(d * 4)) / 4.0).Where(x => x < d - .5).Distinct().Order().ToArray();
                var s = Src((char)('a' + i) + ".mp4", d, t => r.NextDouble(), sc); s.User.AddRange(Enumerable.Range(0, r.Next(0, 5)).Select(_ => r.NextDouble() * d).Order()); r.NextBytes(s.A!.Speech); r.NextBytes(s.A.Loud); return s;
            }).ToList();
            var o = new CutOptions { Target = 2 + r.NextDouble() * 100, Shot = new[] { 2.4, 4, 7 }[r.Next(3)], Fade = r.Next(2) * .6, ByDate = r.Next(2) == 0, Sound = (CutSound)r.Next(3) };
            if (r.Next(2) == 0) { o.Music = new() { Path = @"C:\x\m.mp3", Duration = 5 + r.NextDouble() * 60, HasAudio = true }; o.Beats = Enumerable.Range(0, (int)(o.Music.Duration / .5)).Select(i => i * .5).ToList(); }
            var plan = AutoCut.Plan(src, o); NoOverlap(plan);
            Assert.All(plan, p => Assert.True(p.Length > .05 && p.From >= -1e-6 && p.To <= p.Source.Media.Duration + 1e-6, $"{k}: {p.From}..{p.To} von {p.Source.Media.Duration}"));
            foreach (var s in src) foreach (var u in s.User) Assert.True(plan.Any(p => p.Source == s && p.From <= u + .5 && p.To >= u - .5), $"{k}: Fokus {u} von {s.Media.Duration} fehlt");
            var pr = Project.CreateDefault(); pr.InsertAutoCut(plan, o);
            var v = pr.Tracks.First(t => t.Name == "Video").Clips.OrderBy(c => c.Start).ToList(); Assert.Equal(plan.Count, v.Count);
            for (int i = 0; i < v.Count; i++) { Assert.True(v[i].Duration > 0 && v[i].Offset >= 0 && v[i].Offset + v[i].Duration <= pr.MediaOf(v[i])!.Duration + 1e-3, $"{k}: Clip {i}"); if (i > 0) Assert.True(v[i].Start <= v[i - 1].End + 1e-6 && v[i].Start > v[i - 1].Start, $"{k}: Lücke vor {i}"); }
        }
    }

    [Theory, InlineData("2010-04-11, 13.39.44", "2010-04-11 13:39:44"), InlineData("2017-12-29 11.28.52", "2017-12-29 11:28:52"), InlineData("2001-09-01  sommerfest-2", "2001-09-01 00:00:00"), InlineData("VID_20190203_141516", "2019-02-03 14:15:16"),
     InlineData("2007_10-2008_03", "2007-10-01 00:00:00"), InlineData("2009 Okoberfest", "2009-01-01 00:00:00"), InlineData("2012 Fest", "2012-02-04 21:00:00"), InlineData("IMG_1234", "2012-02-04 21:00:00"), InlineData("MVI 2010-02-31", "2010-02-01 00:00:00")]
    public void Aufnahmezeit_aus_dem_Dateinamen(string name, string want) => Assert.Equal(DateTime.Parse(want, System.Globalization.CultureInfo.InvariantCulture), MediaProbe.TakenFromName(@"S:\x\" + name + ".mp4", new DateTime(2012, 2, 4, 21, 0, 0)));

    [Theory, InlineData(4.0), InlineData(7.0)]
    public void Auch_kurze_Aufnahmen_kommen_vor(double shot)
    {
        var src = Enumerable.Range(0, 20).Select(i => Src((char)('a' + i) + ".mp4", 2.8, t => .5)).ToList();
        var l = AutoCut.Plan(src, new() { Target = 20, Shot = shot, Fade = .6 }); Assert.InRange(l.Sum(p => p.Length), 17, 22);
    }

    [Fact]
    public void Lautstaerke_wird_angeglichen_ohne_zu_uebersteuern()
    {
        // Gleicher Ton, einmal sehr leise, einmal laut, einmal leise mit einem lauten Knall
        using var an = new Analyzer(); var red = MediaProbe.Probe(med.Red); var src = new List<CutSource>(); int k = 0;
        foreach (var (amp, bang) in new[] { (.04, 0.0), (.8, 0.0), (.04, .5) })
        {
            var wav = med.P($"pegel{++k}.wav"); Media.Wav(wav, 6, t => { double x = amp * Math.Sin(2 * Math.PI * 300 * t) + (t is > 3 and < 3.05 ? bang * Math.Sin(2 * Math.PI * 900 * t) : 0); return (x, x); });
            var q = new Project { Settings = new() { Width = 320, Height = 180 } }; var v = q.AddTrack(TrackKind.Video, "v"); var a = q.AddTrack(TrackKind.Audio, "a"); q.InsertMedia(red, 0, v)[0].Duration = 6; q.InsertMedia(MediaProbe.Probe(wav), 0, a);
            var f = med.P($"pegel{k}.mp4"); Exporter.Run(q, new() { Path = f, Width = 320, Height = 180, To = 6, Preset = "ultrafast" }); var m = MediaProbe.Probe(f); src.Add(new() { Media = m, A = an.Run(m) });
        }
        double G(int i, bool voice) => src[i].A!.LevelGain(1, 5, voice); double amp0 = .04 * Mixer.Db(G(0, true)), amp1 = .8 * Mixer.Db(G(1, true));
        Assert.InRange(20 * Math.Log10(amp1 / amp0), -1.5, 5); Assert.True(G(0, false) <= 5); Assert.True(G(1, true) < -10); Assert.True(.54 * Mixer.Db(G(2, true)) < .85, $"Knall mit {G(2, true)} dB");
        CutPiece P(int i) => new() { Source = src[i], From = 1, To = 5, Focus = { 3 } }; var plan = new List<CutPiece> { P(0), P(1), P(2) };
        var on = Project.CreateDefault(); on.InsertAutoCut(plan, new()); Assert.True(on.Tracks.First(t => t.Name == "Ton").Clips[1].GainDb < -10); var off = Project.CreateDefault(); off.InsertAutoCut(plan, new() { Level = false }); Assert.All(off.Tracks.First(t => t.Name == "Ton").Clips, c => Assert.Equal(0, c.GainDb));
    }

    [Fact]
    public void Ein_Tag_fuellt_nicht_den_ganzen_Film()
    {
        CutSource At(string n, DateTime d, double v) { var s = Src(n, 30, t => .1 + v * Hill(t, 15)); s.Media.Taken = d; return s; }
        var fest = Enumerable.Range(0, 12).Select(i => At($"f{i}.mp4", new DateTime(2011, 10, 29, 16, i * 4, 0), .85)); var sonst = Enumerable.Range(0, 6).Select(i => At($"s{i}.mp4", new DateTime(2011, 1 + i, 5, 10, 0, 0), .55));
        var l = AutoCut.Plan(fest.Concat(sonst).ToList(), new() { Target = 40, Shot = 4 }); Assert.True(l.Count(p => p.Source.Media.Taken.Month != 10) >= 4, "nur " + l.Count(p => p.Source.Media.Taken.Month != 10) + " andere Tage"); Assert.True(l.Count(p => p.Source.Media.Taken.Month == 10) >= 2);
    }

    [Fact]
    public void Viertausend_Aufnahmen_sind_schnell_geplant()
    {
        var r = new Random(5); var src = Enumerable.Range(0, 4000).Select(i => { var s = Src((char)('a' + i % 26) + $"{i}.mp4", 25, t => r.NextDouble()); s.Media.Taken = new DateTime(2012, 1, 1).AddHours(i * 2); return s; }).ToList(); foreach (var s in src) _ = s.Auto.Count();
        var sw = System.Diagnostics.Stopwatch.StartNew(); var l = AutoCut.Plan(src, new() { Target = 600, Shot = 4, Fade = .6 }); Assert.InRange(l.Sum(p => p.Length), 580, 620); Assert.True(sw.ElapsedMilliseconds < 1500, sw.ElapsedMilliseconds + " ms");
    }

    [Fact]
    public void Reihenfolge_nach_Aufnahmezeit_oder_Liste()
    {
        var z = Src("z.mp4", 30, t => .5); var c = Src("c.mp4", 30, t => .5);
        Assert.Same(c, AutoCut.Plan([z, c], new() { Target = 8, ByDate = true })[0].Source); Assert.Same(z, AutoCut.Plan([z, c], new() { Target = 8, ByDate = false })[0].Source);
    }

    [Fact]
    public void Schnitte_liegen_auf_dem_Takt()
    {
        var src = Enumerable.Range(0, 6).Select(k => Src((char)('a' + k) + ".mp4", 60, t => .1 + .8 * Hill(t, 10 + 7 * k) + .5 * Hill(t, 45))).ToList();
        var beats = Enumerable.Range(0, 200).Select(i => .3 + i * .55).ToList(); var l = AutoCut.Plan(src, new() { Target = 40, Shot = 4, Fade = .6, Beats = beats, Music = new() { Path = "m", Duration = 120, HasAudio = true } });
        double pos = 0; NoOverlap(l); Assert.InRange(l.Sum(p => p.Length), 35, 45);
        foreach (var p in l) { pos += p.Length; Assert.True(beats.Min(b => Math.Abs(b - pos)) < 1e-6, $"{pos} liegt neben dem Takt"); }
    }

    [Theory, InlineData(0.0), InlineData(.6)]
    public void Timeline_wird_lueckenlos_mit_Musik_und_Absenkung(double fade)
    {
        var a = Src("a.mp4", 40, t => .1 + .8 * Hill(t, 10) + .7 * Hill(t, 30)); var b = Src("b.mp4", 9, t => .5); for (int i = 0; i < b.A!.Speech.Length; i++) b.A.Speech[i] = 250;
        var o = new CutOptions { Target = 14, Shot = 4, Fade = fade, Music = new() { Path = @"C:\x\m.mp3", Duration = 6, HasAudio = true } }; var plan = AutoCut.Plan([a, b], o);
        var p = Project.CreateDefault(); p.InsertText(new(), "Titel", 0, 3, "Text"); p.InsertAutoCut(plan, o);
        var v = p.Tracks.First(t => t.Name == "Video").Clips.OrderBy(c => c.Start).ToList(); var s = p.Tracks.First(t => t.Name == "Ton").Clips.OrderBy(c => c.Start).ToList(); var m = p.Tracks.First(t => t.Name == "Musik").Clips.OrderBy(c => c.Start).ToList();
        Assert.Equal(plan.Count, v.Count); Assert.Equal(3, v[0].Start, 6); Assert.Equal(3 + plan.Sum(x => x.Length), v[^1].End, 1);
        Assert.Equal(fade > 0 ? v.Count - 1 : 0, Project.Crossfades(p.Tracks.First(t => t.Name == "Video")).Count());
        for (int i = 0; i < v.Count; i++)
        {
            Assert.Equal((v[i].Start, v[i].End, v[i].Offset, v[i].Group), (s[i].Start, s[i].End, s[i].Offset, s[i].Group));
            var f = plan[i].Focus[0]; Assert.InRange(f, v[i].Offset - .05, v[i].Offset + v[i].Duration + .05); Assert.True(v[i].Offset >= 0 && v[i].Offset + v[i].Duration <= p.MediaOf(v[i])!.Duration + 1e-3);
            Assert.Equal(p.Quant(v[i].Start), v[i].Start, 9); if (i > 0) Assert.True(v[i].Start <= v[i - 1].End + 1e-6);
            bool talk = plan[i].Source == b; Assert.Equal(talk ? 0 : -12, s[i].GainDb); double mid = (v[i].Start + v[i].End) / 2; var mc = m.First(c => c.Start <= mid && c.End > mid); Assert.Equal(talk, mc.VolumeAt(mc.SourceAt(mid)) < -10);
        }
        Assert.Equal(3, m[0].Start, 6); Assert.Equal(v[^1].End, m[^1].End, 6); for (int i = 1; i < m.Count; i++) Assert.Equal(m[i - 1].End, m[i].Start, 6);
        foreach (var c in m) for (int i = 1; i < c.Volume.Count; i++) Assert.True(c.Volume[i].At >= c.Volume[i - 1].At);
    }

    [Theory, InlineData(92.0), InlineData(120.0), InlineData(140.0)]
    public void Findet_den_Takt(double bpm)
    {
        var rnd = new Random(3); double beat = 60 / bpm; var f = med.P($"takt{bpm}.wav");
        Media.Wav(f, 30, t => { double q = (t - .2 + beat * 8) % beat, h = (t - .2 + beat * 8) % (beat / 2); double x = .6 * Math.Sin(2 * Math.PI * 60 * q) * Math.Exp(-q * 14) + .12 * (rnd.NextDouble() - .5) * Math.Exp(-h * 60) + .08 * Math.Sin(2 * Math.PI * 330 * t); return (x, x); });
        var b = Beats.Find(f, 30); Assert.InRange(b.Count, 30 / beat * .85, 30 / beat * 1.1);
        double off = b.Skip(2).SkipLast(2).Average(t => { double q = ((t - .2) / beat % 1 + 1) % 1; return Math.Min(q, 1 - q) * beat; }); Assert.True(off < .04, $"im Mittel {off * 1000:0} ms daneben");
    }

    [Fact]
    public void Auswertung_erkennt_Schnitte_Schwarzbild_Unschaerfe_und_Sprache()
    {
        var speech = med.P("rede.wav"); dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!; dynamic file = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream")!)!;
        file.Open(speech, 3); voice.AudioOutputStream = file; voice.Speak("Herzlich willkommen zu unserem Fest. Wir freuen uns sehr, dass ihr alle gekommen seid. Der Kuchen steht schon auf dem Tisch."); file.Close();
        (int, int, int) Tex(int x, int y, int k) { int v = ((x / 9 + k) * 7919 ^ (y / 7) * 104729) >> 3 & 127; return k == 0 ? (90 + v, 60 + v / 2, 40) : (30, 70 + v, 110 + v / 2); }
        Media.Bmp(med.P("s1.bmp"), 640, 360, (x, y) => Tex(x, y, 0)); Media.Bmp(med.P("s2.bmp"), 640, 360, (x, y) => (4, 4, 4)); Media.Bmp(med.P("s3.bmp"), 640, 360, (x, y) => Tex(x, y, 1));
        var p = new Project { Settings = new() { Width = 640, Height = 360 } }; var v = p.AddTrack(TrackKind.Video, "v"); var a = p.AddTrack(TrackKind.Audio, "a");
        foreach (var (f, at, blur) in new[] { ("s1.bmp", 0, 0), ("s2.bmp", 4, 0), ("s3.bmp", 8, 0), ("s3.bmp", 12, 90) }) { var c = p.InsertMedia(MediaProbe.Probe(med.P(f)), at, v)[0]; c.Duration = 4; c.Video.Blur = blur; }
        var sm = MediaProbe.Probe(speech); p.InsertMedia(sm, 8, a)[0].Duration = Math.Min(8, sm.Duration); var path = med.P("szenen.mp4"); Exporter.Run(p, new() { Path = path, Width = 640, Height = 360, To = 16, Preset = "veryfast" });
        using var an = new Analyzer(); var m = MediaProbe.Probe(path); var r = an.Run(m); Assert.Equal(64, r.Count);
        Assert.Contains(16, r.Scenes); Assert.Contains(32, r.Scenes); Assert.InRange(r.Scenes.Count, 3, 4);
        Assert.True(r.Mean(r.Score, 5, 7) < .02); double sharp = r.Mean(r.Quality, 9, 11), soft = r.Mean(r.Quality, 13, 15); Assert.True(sharp > soft * 2, $"scharf {sharp:0.00}, unscharf {soft:0.00}");
        double talk = r.Mean(r.Speech, 9, 12), quiet = r.Mean(r.Speech, 1, 6); Assert.True(talk > .6 && quiet < .1, $"Sprache {talk:0.00}, Stille {quiet:0.00}");
        Assert.DoesNotContain(r.Highlights(m.Duration), t => t is > 4 and < 8); var again = an.Run(m); Assert.Equal(r.Score, again.Score); // zweites Mal aus dem Zwischenspeicher
        Assert.Throws<OperationCanceledException>(() => { File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-9)); an.Run(m, null, new CancellationToken(true)); });
    }
}
