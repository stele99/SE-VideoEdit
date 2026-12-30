using SEVideo.Core;

namespace SEVideo.Tests;

public class FeatureTests(Media m) : IClassFixture<Media>
{
    static Project Small() { var p = Project.CreateDefault(); p.Settings = new() { Width = 640, Height = 360 }; return p; }
    (Project P, Clip V, Clip A) Num(double at = 0) { var p = Small(); var l = p.InsertMedia(MediaProbe.Probe(m.Numbered), at, null); return (p, l[0], l[1]); }
    static int Shown(Renderer r, Project p, double t) { using var f = r.Render(p, t, 640, 360); return Media.ReadNumber(f); }

    [Fact]
    public void Tempo_zeigt_richtige_Bilder_und_rueckt_Folgendes_nach()
    {
        var (p, v, a) = Num(); p.Split(4, Array.Empty<int>()); var next = p.TrackOf(v.Id)!.Clips.First(c => c != v);
        p.SetSpeed(new() { v.Id, a.Id }, .5, true);
        Assert.Equal(8, v.Duration, 6); Assert.Equal(8, a.Duration, 6); Assert.Equal(8, next.Start, 6); Assert.Equal(p.Find(next.Id)!.Start, p.TrackOf(a.Id)!.Clips.First(c => c != a).Start, 6);
        using var r = new Renderer(); Assert.Equal(0, Shown(r, p, 0)); Assert.Equal(25, Shown(r, p, 2)); Assert.Equal(50, Shown(r, p, 4.04)); Assert.Equal(100, Shown(r, p, 8));
        var right = p.Find(p.Split(4, new[] { v.Id, a.Id })[0])!; Assert.Equal(2, right.Offset, 6); Assert.Equal(50, Shown(r, p, 4));
        p.TrimStart(right.Id, new(), 5); Assert.Equal(2.5, right.Offset, 6);
        p.SetSpeed(new() { v.Id }, 2, false); Assert.Equal(1, v.Duration, 6); Assert.Equal(48, Shown(r, p, .96));
    }

    [Theory, InlineData(.5), InlineData(.8), InlineData(1.5), InlineData(3)]
    public void Tempo_haelt_Tonhoehe_und_Pegel(double speed)
    {
        var p = Small(); var c = p.InsertMedia(MediaProbe.Probe(m.Tone440), 0, null)[0]; p.SetSpeed(new() { c.Id }, speed, false);
        using var x = new Mixer(); int n = 48000; var whole = new float[n * 2]; x.Mix(p, 24000, n, whole);
        Assert.InRange(Media.Amp(whole, 0, 440, 0, n), .46, .53); Assert.True(Media.Amp(whole, 0, 440 * speed, 0, n) < .03);
        // In kleinen Blöcken kommt dasselbe heraus, ohne Sprünge
        using var y = new Mixer(); var part = new float[1000 * 2]; float worst = 0, last = whole[0];
        for (int i = 0; i < 48; i++) { y.Mix(p, 24000 + i * 1000, 1000, part); for (int k = 0; k < 1000; k++) worst = Math.Max(worst, Math.Abs(part[k * 2] - whole[(i * 1000 + k) * 2])); }
        Assert.True(worst < 1e-4, $"Abweichung {worst}");
        for (int i = 1; i < n; i++) { Assert.True(Math.Abs(whole[i * 2] - last) < .08, $"Knacken bei {i}"); last = whole[i * 2]; }
    }

    [Fact]
    public void Standbild_haelt_an_und_schiebt_den_Rest()
    {
        var (p, v, a) = Num(); var f = p.InsertFreeze(v.Id, 2, 3)!;
        using var r = new Renderer(); Assert.Equal(49, Shown(r, p, 1.96)); Assert.Equal(50, Shown(r, p, 2)); Assert.Equal(50, Shown(r, p, 4.96)); Assert.Equal(50, Shown(r, p, 5)); Assert.Equal(51, Shown(r, p, 5.04));
        Assert.Equal(9, p.Length, 6); Assert.Equal(5, p.TrackOf(a.Id)!.Clips.Max(c => c.Start), 6); p.TrimEnd(f.Id, new(), 4, false); Assert.Equal(2, f.Duration, 6);
    }

    [Fact]
    public void Lautstaerkepunkte_wirken_und_bleiben_beim_Trennen_am_Ton()
    {
        var p = Small(); var c = p.InsertMedia(MediaProbe.Probe(m.Tone440), 1, null)[0]; c.Volume = new() { new(2, 0), new(3, -20), new(5, -20), new(6, 0) };
        using var x = new Mixer(); double Amp(double t) { var b = new float[4800 * 2]; x.Mix(p, (long)(t * 48000), 4800, b); return Media.Amp(b, 0, 440, 0, 4800); }
        Assert.Equal(.5, Amp(1.5), 2); Assert.Equal(.05, Amp(5), 2); Assert.Equal(.5 * Math.Pow(10, -.5), Amp(3.45), 2); Assert.Equal(.5, Amp(8), 2);
        p.Split(5, Array.Empty<int>()); Assert.Equal(.05, Amp(5), 2); Assert.Equal(.05, Amp(4.85), 2); Assert.Equal(.5, Amp(8), 2);
    }

    [Theory, InlineData(Transition.WipeRight), InlineData(Transition.WipeDown), InlineData(Transition.Push), InlineData(Transition.Circle), InlineData(Transition.Black), InlineData(Transition.Dissolve)]
    public void Uebergaenge(Transition k)
    {
        var p = Small(); var a = p.InsertMedia(MediaProbe.Probe(m.Red), 0, null)[0]; var b = p.InsertMedia(MediaProbe.Probe(m.Blue), 4, null)[0]; b.Trans = k;
        using var r = new Renderer(); using var s = r.Render(p, 4, 640, 360); using var h = r.Render(p, 4.48, 640, 360); using var e = r.Render(p, 4.96, 640, 360);
        bool Red((byte B, byte G, byte R, byte A) q) => q.R > 180 && q.B < 60; bool Blue((byte B, byte G, byte R, byte A) q) => q.B > 180 && q.R < 60;
        if (k != Transition.Circle && k != Transition.Black) { Assert.True(Red(s.At(500, 300))); Assert.True(Blue(e.At(100, 60))); }
        switch (k)
        {
            case Transition.WipeRight: Assert.True(Blue(h.At(100, 180)) && Red(h.At(540, 180))); break;
            case Transition.WipeDown: Assert.True(Blue(h.At(320, 40)) && Red(h.At(320, 320))); break;
            case Transition.Push: Assert.True(Red(h.At(100, 180)) && Blue(h.At(540, 180))); break;
            case Transition.Circle: Assert.True(Blue(h.At(320, 180)) && Red(h.At(5, 5))); break;
            case Transition.Black: var q = h.At(320, 180); Assert.True(q.R < 30 && q.B < 30); break;
        }
    }

    [Fact]
    public void Drehung_und_Kamerafahrt()
    {
        var p = Small(); var c = p.InsertMedia(MediaProbe.Probe(m.Quad), 0, null)[0]; using var r = new Renderer();
        c.Angle = 180; using (var f = r.Render(p, 0, 640, 360)) { var q = f.At(100, 80); Assert.InRange(q.G, 195, 205); Assert.InRange(q.R, 195, 205); var w = f.At(560, 300); Assert.InRange(w.R, 195, 205); Assert.True(w.G < 5); }
        c.Angle = 45; using (var f = r.Render(p, 0, 640, 360)) { Assert.Equal(0, f.At(3, 3).R); Assert.True(f.At(320, 330).B > 150 && f.At(320, 330).R < 30 || f.At(320, 330).R > 150); }
        c.Angle = 0; c.Zoom = 100; c.MoveTo = new() { Zoom = 200, PosX = 50, PosY = 50 }; // endet auf dem roten Viertel
        using (var f = r.Render(p, 0, 640, 360)) { Assert.True(f.At(600, 40).G > 180); }
        using (var f = r.Render(p, 4.96, 640, 360)) { Assert.True(f.At(600, 40).R > 190 && f.At(600, 40).G < 10); Assert.True(f.At(620, 340).R > 190); }
        var right = p.Find(p.Split(2.52, Array.Empty<int>())[0])!; Assert.Equal(150.4, right.Zoom, 1); Assert.Equal(200, right.MoveTo!.Zoom); Assert.Equal(right.Zoom, c.MoveTo.Zoom, 6);
    }

    [Fact]
    public void Zuschnitt_mit_Keyframes_und_Neigung()
    {
        var p = Small(); var c = p.InsertMedia(MediaProbe.Probe(m.Quad), 0, null)[0]; using var r = new Renderer(); double d = c.Duration;
        (byte B, byte G, byte R, byte A) At(double t, int x, int y) { using var f = r.Render(p, t, 640, 360); return f.At(x, y); }
        // Vom ganzen Bild auf das rote Viertel (oben links) zoomen
        var red = new CropRect { Right = .5, Bottom = .5 }; c.Keys = [new(1, new(), 0), new(3, red, 0)]; c.KeysLinear = true;
        var a = At(.5, 600, 40); Assert.True(a.G > 180 && a.R < 20); var z = At(3.5, 600, 340); Assert.True(z.R > 190 && z.G < 10);
        Assert.Equal(.25, c.CropAt(2).Crop.Right, 6); c.KeysLinear = false; Assert.Equal(.25, c.CropAt(2).Crop.Right, 6); Assert.True(c.CropAt(1.4).Crop.Right < .09);
        // Ruhender Keyframe = gleicher Ausschnitt wie ohne Keyframes, in jeder Lage
        foreach (int rot in new[] { 0, 90, 180, 270 }) foreach (var (fh, fv) in new[] { (false, false), (true, false), (true, true) }) foreach (var mode in Enum.GetValues<ScaleMode>())
        {
            var k = new CropRect { Left = .3, Top = .1, Right = .2, Bottom = .35 }; c.Video.Rotation = rot; c.Video.FlipH = fh; c.Video.FlipV = fv; c.Scale = mode; c.Crop = k; c.Keys = [];
            var back = k.Oriented(c.Video).Source(c.Video); Assert.Equal((k.Left, k.Top, k.Right, k.Bottom), (back.Left, back.Top, back.Right, back.Bottom));
            using var x = r.Render(p, 1, 640, 360); c.Keys = [new(0, k, 0)]; using var y = r.Render(p, 1, 640, 360);
            double sum = 0; for (int i = 0; i < 640 * 360 * 4; i++) sum += Math.Abs(x.Data[i] - y.Data[i]); Assert.True(sum / (640 * 360 * 4) < 2.5, $"{rot} {fh} {fv} {mode}: {sum / (640 * 360 * 4):0.00}");
        }
        // 180 Grad geneigt: Grün (oben rechts) landet unten links
        c.Video = new(); c.Scale = ScaleMode.Fit; c.Crop = new(); c.Keys = []; c.Tilt = 180; var q = At(1, 40, 320); Assert.True(q.G > 180 && q.R < 20);
        // Trennen, Trimmen und Zeitlupe lassen die Fahrt unverändert weiterlaufen
        c.Tilt = 0; c.Keys = [new(1, new(), 0), new(3, red, 20)]; var want = c.CropAt(2.6); var right = p.Find(p.Split(2, Array.Empty<int>())[0])!;
        Assert.Equal(want.Crop.Right, right.CropAt(2.6).Crop.Right, 6); Assert.Equal(want.Tilt, right.CropAt(2.6).Tilt, 6); right.Speed = .5; Assert.Equal(want.Tilt, right.CropAt(3.2).Tilt, 6);
        Assert.Equal(p.ToJson(), Project.FromJson(p.ToJson()).ToJson()); Assert.Equal(p.ToJson(), p.Clone().ToJson());
        // Standbild: Einstiegspunkt bleibt stehen, die Fahrt geht trotzdem weiter
        var s = Small(); var b = s.InsertMedia(MediaProbe.Probe(m.Quad), 0, null)[0]; b.Freeze = true; b.Keys = [new(1, new(), 0), new(3, red, 20)]; want = b.CropAt(2.6); var br = s.Find(s.Split(2, Array.Empty<int>())[0])!; Assert.Equal(want.Tilt, br.CropAt(2.6).Tilt, 6);
        b.Keys = [new(1, new(), 0), new(3, red, 20)]; b.FixCrop(2); Assert.Equal(10, b.Tilt, 6); Assert.Empty(b.Keys);
    }

    [Fact]
    public void Farbflaeche_und_Text_im_Projekt()
    {
        var p = Small(); p.InsertMedia(MediaProbe.Probe(m.Red), 0, null);
        var c = p.InsertText(new() { Kind = TextKind.Fill, Color = "#00C800" }, "Farbe", 1, 2, "Text"); c.Zoom = 50; c.PosX = 25;
        using var r = new Renderer(); using (var f = r.Render(p, 2, 640, 360)) { Assert.Equal(200, f.At(480, 180).G); Assert.True(f.At(100, 180).R > 200); }
        int n = p.Tracks.Count; p.InsertText(new() { Text = "A" }, "A", 5, 2, "Text"); Assert.Equal(n, p.Tracks.Count); p.InsertText(new() { Text = "B" }, "B", 6, 2, "Text"); Assert.Equal(n + 1, p.Tracks.Count);
        p.Markers.Add(new(1.5, "Start")); c.Volume.Add(new(1, 2)); Assert.Equal(p.ToJson(), Project.FromJson(p.ToJson()).ToJson()); Assert.Equal(p.ToJson(), p.Clone().ToJson());
        var o = m.P("textfrei.mp4"); Exporter.Run(p, new() { Path = o, Width = 640, Height = 360, To = 2, Preset = "ultrafast" }); Assert.True(File.Exists(o));
    }

    [Fact]
    public void Untertitel_lesen_und_schreiben()
    {
        var l = Srt.Parse("1\r\n00:00:01,500 --> 00:00:03,000\r\n<i>Hallo</i>\r\nWelt\r\n\r\n2\n01:00:00.25 --> 01:00:02,000\nÄpfel\n");
        Assert.Equal(2, l.Count); Assert.Equal(new(1.5, 3, "Hallo\nWelt"), l[0]); Assert.Equal(3600.25, l[1].From, 6); Assert.Equal(l, Srt.Parse(Srt.Write(l)));
        File.WriteAllBytes(m.P("alt.srt"), System.Text.Encoding.Latin1.GetBytes("Grüße")); Assert.Equal("Grüße", Srt.ReadFile(m.P("alt.srt")));
    }
}
