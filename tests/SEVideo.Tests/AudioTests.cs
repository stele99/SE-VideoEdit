using SEVideo.Core;

namespace SEVideo.Tests;

[Collection("media")]
public class AudioTests(Media m)
{
    static float[] Mix(Project p, double from, double sec, int block = 1024)
    {
        using var x = new Mixer(); int n = (int)(sec * 48000); var all = new float[n * 2]; var b = new float[block * 2]; long s = (long)(from * 48000);
        for (int i = 0; i < n; i += block) { int k = Math.Min(block, n - i); x.Mix(p, s + i, k, b); Array.Copy(b, 0, all, i * 2, k * 2); }
        return all;
    }
    (Project, Clip) Song() { var p = Project.CreateDefault(); return (p, p.InsertMedia(MediaProbe.Probe(m.Tone440), 0, null)[0]); }
    static double MaxStep(float[] x) { double d = 0; for (int i = 2; i < x.Length; i++) d = Math.Max(d, Math.Abs(x[i] - x[i - 2])); return d; }

    [Fact]
    public void Lautstaerke_je_Clip_Spur_Master_Panorama_Stumm()
    {
        var (p, c) = Song();
        Assert.Equal(0.5, Media.Amp(Mix(p, 2, .5), 0, 440, 0, 24000), 2);
        c.GainDb = -6.0206; Assert.Equal(0.25, Media.Amp(Mix(p, 2, .5), 0, 440, 0, 24000), 2);
        p.TrackOf(c.Id)!.VolumeDb = -6.0206; Assert.Equal(0.125, Media.Amp(Mix(p, 2, .5), 0, 440, 0, 24000), 2);
        p.MasterDb = 6.0206; Assert.Equal(0.25, Media.Amp(Mix(p, 2, .5), 0, 440, 0, 24000), 2);
        c.Audio.Pan = 100; var x = Mix(p, 2, .5); Assert.Equal(0, Media.Amp(x, 0, 440, 0, 24000), 3); Assert.Equal(0.25, Media.Amp(x, 1, 440, 0, 24000), 2);
        c.Mute = true; Assert.All(Mix(p, 2, .1), v => Assert.Equal(0, v));
    }

    [Fact]
    public void Schnitt_ist_knackfrei_und_Position_samplegenau()
    {
        var (p, c) = Song(); var whole = Mix(p, 0, 4);
        p.Split(1, Array.Empty<int>()); p.Split(2.52, Array.Empty<int>()); var cut = Mix(p, 0, 4);
        double d = 0; for (int i = 0; i < whole.Length; i++) d = Math.Max(d, Math.Abs(whole[i] - cut[i])); Assert.True(d < 0.03, $"Abweichung {d}");
        var jump = Mix(p, 3, .5); for (int i = 0; i < jump.Length; i++) Assert.Equal(whole[3 * 96000 + i], jump[i], 3);
    }

    [Fact]
    public void Blenden_und_Ueberblendung()
    {
        var (p, c) = Song(); c.FadeIn = 2; c.FadeOut = 2;
        double A(double t) => Media.Amp(Mix(p, t, .02), 0, 440, 0, 960) / 0.5;
        Assert.InRange(A(0), 0, .05); Assert.InRange(A(1), .66, .76); Assert.InRange(A(5), .97, 1.03); Assert.InRange(A(9), .64, .76); Assert.InRange(A(9.98), 0, .05);
        c.FadeIn = c.FadeOut = 0;
        Media.Wav(m.P("t900.wav"), 10, t => (0.5 * Math.Sin(2 * Math.PI * 900 * t), 0));
        p.InsertMedia(MediaProbe.Probe(m.P("t900.wav")), 8, p.TrackOf(c.Id));
        var x = Mix(p, 8.95, .1); Assert.InRange(Media.Amp(x, 0, 440, 0, 4800) / .5, .66, .76); Assert.InRange(Media.Amp(x, 0, 900, 0, 4800) / .5, .66, .76);
        Assert.InRange(Media.Amp(Mix(p, 10.5, .1), 0, 440, 0, 4800), 0, .01);
    }

    [Fact]
    public void Equalizer_wirkt_und_ist_blockunabhaengig()
    {
        Media.Wav(m.P("mix.wav"), 5, t => (0.1 * (Math.Sin(2 * Math.PI * 60 * t) + Math.Sin(2 * Math.PI * 1000 * t) + Math.Sin(2 * Math.PI * 12000 * t)), 0));
        var p = Project.CreateDefault(); var c = p.InsertMedia(MediaProbe.Probe(m.P("mix.wav")), 0, null)[0];
        c.Audio.Bass = 12; c.Audio.Treble = -12; var x = Mix(p, 1, 1);
        Assert.InRange(Media.Amp(x, 0, 60, 0, 48000), .33, .42); Assert.InRange(Media.Amp(x, 0, 1000, 0, 48000), .085, .115); Assert.InRange(Media.Amp(x, 0, 12000, 0, 48000), .02, .035);
        var y = Mix(p, 1, 1, 777); for (int i = 0; i < x.Length; i++) Assert.Equal(x[i], y[i], 3);
        Assert.True(MaxStep(x) < 0.12);
        c.Audio = new() { LowCut = 200 }; Assert.True(Media.Amp(Mix(p, 1, 1), 0, 60, 0, 48000) < .005);
    }

    [Fact]
    public void Huellkurve()
    {
        var k = new Peaks(); k.Build(m.Tone440, 10); Assert.True(k.Done); Assert.InRange(k.Max(1, 2), .49, .51); Assert.Equal(0, k.Max(11, 12));
    }
}
