using SEVideo.Core;
namespace SEVideo.Tests;

public class AutoSoundTests(Media med) : IClassFixture<Media>
{
    static ClipAnalysis An(double dur, Func<double, double> speech, double loud = -20, double music = 0)
    {
        int n = (int)(dur / ClipAnalysis.Step); byte Db(double d) => (byte)Math.Clamp((d + 60) / 60 * 255, 0, 255); byte[] F(Func<double, double> f) => Enumerable.Range(0, n).Select(i => (byte)(255 * f(i * ClipAnalysis.Step))).ToArray();
        return new() { Speech = F(speech), Joy = new byte[n], Music = F(_ => music), Loud = Enumerable.Repeat(Db(loud), n).ToArray(), Peak = Enumerable.Repeat(Db(loud + 9), n).ToArray(), Score = new byte[n] };
    }
    static MediaInfo V(string n, double d) => new() { Path = n, Duration = d, HasVideo = true, HasAudio = true, Width = 640, Height = 360, FpsNum = 25, FpsDen = 1 };
    static MediaInfo S(string n, double d) => new() { Path = n, Duration = d, HasAudio = true };
    static Track T(Project p, string n) => p.Tracks.First(t => t.Name == n);

    [Fact]
    public void Musik_wird_nur_unter_Sprache_leiser_und_bis_zum_Ende_fortgesetzt()
    {
        var p = Project.CreateDefault(); var film = V("film.mp4", 60); var song = S("lied.mp3", 25); p.InsertMedia(film, 0, null); p.InsertMedia(song, 0, T(p, "Musik"));
        var an = new Dictionary<string, ClipAnalysis> { ["film.mp4"] = An(60, t => t is >= 10 and < 15 or >= 40 and < 44 ? .9 : 0, -32), ["lied.mp3"] = An(25, _ => .05, -12, .9) };
        var r = AutoSound.Apply(p, an, new()); var m = T(p, "Musik").Clips.OrderBy(c => c.Start).ToList();
        Assert.Equal((1, 1, 1, 2), (r.Clips, r.Voices, r.Music, r.Added)); Assert.Equal(60, m[^1].End, 6); Assert.True(m[^1].FadeOut >= 2); Assert.Equal(2, Project.Crossfades(T(p, "Musik")).Count());
        double At(double t) { var c = m.First(c => c.Start <= t && c.End > t); return c.VolumeAt(c.SourceAt(t)); }
        foreach (var t in new[] { 10.0, 12, 14.9, 40, 43.9 }) Assert.Equal(-4, At(t), 1); foreach (var t in new[] { 0.0, 5, 9, 17, 30, 38, 46, 59 }) Assert.Equal(0, At(t), 1);
        Assert.All(m, c => Assert.InRange(c.GainDb, -11.6, -10.4)); Assert.InRange(T(p, "Ton").Clips[0].GainDb, 11, 13);
        var ton = T(p, "Ton").Clips[0]; Assert.Equal(5, ton.VolumeAt(12), 1); Assert.Equal(0, ton.VolumeAt(25), 1); // Sprache leicht angehoben, der Rest nicht
        T(p, "Musik").VolumeDb = 7; T(p, "Ton").VolumeDb = 4.5; AutoSound.Apply(p, an, new()); Assert.Equal(0, T(p, "Musik").VolumeDb); Assert.Equal(0, T(p, "Ton").VolumeDb);
        // Zweites Mal ändert nichts mehr
        string js = p.ToJson(); AutoSound.Apply(p, an, new()); Assert.Equal(js, p.ToJson());
    }

    [Fact]
    public void Clips_ohne_Sprache_treten_nur_bei_Musik_zurueck()
    {
        var p = Project.CreateDefault(); p.InsertMedia(V("a.mp4", 20), 0, null); p.InsertMedia(V("b.mp4", 20), 20, null); p.InsertMedia(S("lied.mp3", 12), 0, T(p, "Musik"));
        var an = new Dictionary<string, ClipAnalysis> { ["a.mp4"] = An(20, _ => 0), ["b.mp4"] = An(20, _ => 0), ["lied.mp3"] = An(12, _ => 0, -20, .9) };
        AutoSound.Apply(p, an, new() { Fit = false }); var t = T(p, "Ton").Clips.OrderBy(c => c.Start).ToList(); Assert.InRange(t[0].GainDb, -10.5, -9.5); Assert.InRange(t[1].GainDb, -.5, .5); Assert.Equal(12, T(p, "Musik").Clips.Single().End, 6);
        AutoSound.Apply(p, an, new() { Fit = false, Ambient = AmbientSound.Off }); Assert.Equal(-60, T(p, "Ton").Clips.OrderBy(c => c.Start).First().GainDb);
    }

    [Fact]
    public void Rollen_Stummschaltung_und_Musikende()
    {
        Assert.Equal(SoundRole.Music, AutoSound.Guess(S("x", 60), An(60, _ => .3, -20, .9))); Assert.Equal(SoundRole.Voice, AutoSound.Guess(S("x", 60), An(60, _ => .9))); Assert.Equal(SoundRole.Keep, AutoSound.Guess(S("x", 2), An(2, _ => 0)));
        var p = Project.CreateDefault(); p.InsertMedia(V("a.mp4", 20), 0, null); p.InsertMedia(S("lied.mp3", 90), 0, T(p, "Musik")); p.InsertMedia(S("rede.wav", 10), 5, p.AddTrack(TrackKind.Audio, "Sprecher"));
        var an = new Dictionary<string, ClipAnalysis> { ["a.mp4"] = An(20, _ => .9), ["lied.mp3"] = An(90, _ => 0, -20, .9), ["rede.wav"] = An(10, _ => .9) }; T(p, "Ton").Mute = true;
        AutoSound.Apply(p, an, new()); var m = T(p, "Musik").Clips.Single(); Assert.Equal(20, m.End, 6); Assert.Equal(0, m.VolumeAt(2), 1); Assert.Equal(-4, m.VolumeAt(10), 1); Assert.Equal(0, m.VolumeAt(18), 1); // stumme Spur senkt nichts ab
        AutoSound.Apply(p, an, new() { Roles = { ["lied.mp3"] = SoundRole.Keep } }); Assert.Equal(-4, m.VolumeAt(10), 1);
    }

    [Fact]
    public void Absenkung_stimmt_bei_beschnittener_und_schnellerer_Musik()
    {
        var p = Project.CreateDefault(); p.InsertMedia(V("a.mp4", 40), 0, null); var c = p.InsertMedia(S("lied.mp3", 200), 0, T(p, "Musik"))[0]; c.Offset = 50; c.Speed = 1.5; c.Start = 11; c.Duration = 20;
        var an = new Dictionary<string, ClipAnalysis> { ["a.mp4"] = An(40, t => t is >= 9 and < 13 or >= 20 and < 23 ? .9 : 0), ["lied.mp3"] = An(200, _ => 0, -20, .9) };
        AutoSound.Apply(p, an, new() { Fit = false, DuckDb = -6, Bridge = 4.5 }); double At(double t) => c.VolumeAt(c.SourceAt(t)); Assert.Equal(-6, At(11), 1); Assert.Equal(-6, At(12.8), 1); Assert.Equal(0, At(16), 1); Assert.Equal(-6, At(21), 1); Assert.Equal(0, At(30), 1);
        // Voreinstellung: kurze Pausen werden überbrückt, die Musik läuft ruhig durch
        var env = c.Volume; AutoSound.Apply(p, an, new() { Fit = false }); foreach (var t in new[] { 11.0, 13, 16, 19, 21 }) Assert.Equal(-4, At(t), 1); Assert.Equal(0, At(30), 1); c.Volume = env;
        Assert.All(c.Volume, v => Assert.InRange(v.At, c.SourceAt(11) - 1e-6, c.SourceAt(31) + 1e-6));
    }

    [Fact]
    public void Einzelne_Wortfetzen_bewegen_die_Musik_nicht()
    {
        var p = Project.CreateDefault(); p.InsertMedia(V("a.mp4", 60), 0, null); p.InsertMedia(S("lied.mp3", 60), 0, T(p, "Musik"));
        var an = new Dictionary<string, ClipAnalysis> { ["a.mp4"] = An(60, t => t is >= 10 and < 11 or >= 40 and < 43 ? .9 : 0), ["lied.mp3"] = An(60, _ => 0, -20, .9) };
        AutoSound.Apply(p, an, new()); var m = T(p, "Musik").Clips.Single(); Assert.Equal(0, m.VolumeAt(10.5), 1); Assert.Equal(-4, m.VolumeAt(41), 1); Assert.Equal(5, T(p, "Ton").Clips[0].VolumeAt(10.5), 1);
    }

    [Fact]
    public void Im_fertigen_Ton_steht_die_Sprache_deutlich_ueber_der_Musik()
    {
        var speech = med.P("ansage.wav"); dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!; dynamic file = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream")!)!;
        file.Open(speech, 3); voice.AudioOutputStream = file; voice.Speak("Herzlich willkommen zu unserem Fest. Wir freuen uns sehr, dass ihr alle gekommen seid. Der Kuchen steht schon auf dem Tisch."); file.Close();
        var song = med.P("lied.wav"); double[] notes = { 261.6, 329.6, 392, 523.3, 392, 329.6 }; Media.Wav(song, 12, t => { double q = t % .3, f = notes[(int)(t / .3) % 6], x = .5 * (Math.Sin(2 * Math.PI * f * t) + .5 * Math.Sin(4 * Math.PI * f * t)) * Math.Exp(-q * 5) + .15 * Math.Sin(2 * Math.PI * 130.8 * t); return (x, x); });
        Media.Bmp(med.P("b.bmp"), 64, 64, (x, y) => (90, 90, 90)); var p = Project.CreateDefault(); p.InsertMedia(MediaProbe.Probe(med.P("b.bmp")), 0, null)[0].Duration = 30;
        var sm = MediaProbe.Probe(speech); var mm = MediaProbe.Probe(song); p.InsertMedia(sm, 10, T(p, "Ton")); p.InsertMedia(mm, 0, T(p, "Musik"));
        using var ai = new Analyzer(); var an = new[] { sm, mm }.ToDictionary(m => m.Path, m => ai.Listen(m)); Assert.Equal(SoundRole.Voice, AutoSound.Guess(sm, an[speech])); Assert.Equal(SoundRole.Music, AutoSound.Guess(mm, an[song]));
        var r = AutoSound.Apply(p, an, new()); Assert.Equal(1, r.Voices); Assert.Equal(30, T(p, "Musik").Clips.Max(c => c.End), 6);
        double Rms(Project q, double from, double to) { using var mix = new Mixer(); int n = (int)((to - from) * 48000); var b = new float[n * 2]; mix.Mix(q, (long)(from * 48000), n, b); Assert.True(b.Max(Math.Abs) <= 1, "übersteuert"); return 10 * Math.Log10(b.Average(x => (double)x * x) + 1e-12); }
        var only = p.Clone(); T(only, "Musik").Mute = true; var mus = p.Clone(); T(mus, "Ton").Mute = true; double e = 10 + sm.Duration - .5;
        double sp = Rms(only, 10.5, e), under = Rms(mus, 10.5, e), free = Rms(mus, 2, 8); Rms(p, 0, 30);
        Assert.True(sp - under > 5, $"Sprache {sp:0.0}, Musik darunter {under:0.0}"); Assert.InRange(free - under, 1.5, 5); Assert.InRange(free, -28, -19);
        AutoSound.Apply(p, an, new() { LiftDb = 0 }); only = p.Clone(); T(only, "Musik").Mute = true; Assert.InRange(sp - Rms(only, 10.5, e), 3, 5.2);
    }
}
