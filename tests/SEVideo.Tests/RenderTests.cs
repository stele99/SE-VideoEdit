using SEVideo.Core;

namespace SEVideo.Tests;

[Collection("media")]
public class RenderTests(Media m)
{
    static Project Proj(int w = 640, int h = 360) { var p = Project.CreateDefault(); p.Settings.Width = w; p.Settings.Height = h; return p; }
    static void Near((byte B, byte G, byte R, byte A) c, int r, int g, int b, int tol = 12)
        => Assert.True(Math.Abs(c.R - r) <= tol && Math.Abs(c.G - g) <= tol && Math.Abs(c.B - b) <= tol, $"erwartet {r},{g},{b} – erhalten {c.R},{c.G},{c.B}");

    [Fact]
    public void Framegenau_vorwaerts_rueckwaerts_und_kreuz_und_quer()
    {
        var p = Proj(); p.InsertMedia(MediaProbe.Probe(m.Numbered), 0, null);
        using var r = new Renderer();
        var order = Enumerable.Range(0, 60).Concat(Enumerable.Range(0, 20).Select(i => 149 - i * 7)).Concat(new[] { 3, 140, 4, 70, 71, 72, 0, 149 });
        foreach (int f in order) { using var img = r.Render(p, p.FromFrame(f), 320, 180); Assert.Equal(f, Media.ReadNumber(img)); }
    }

    [Fact]
    public void Schnitt_zeigt_die_richtigen_Quellbilder()
    {
        var p = Proj(); p.InsertMedia(MediaProbe.Probe(m.Numbered), 0, null);
        p.Split(2, Array.Empty<int>()); var right = p.Split(4, Array.Empty<int>());
        var mid = p.Tracks[1].Clips.Single(c => c.Start == 2);
        p.Delete(p.WithGroups(new[] { mid.Id }), true);
        using var r = new Renderer();
        foreach (var (f, want) in new[] { (49, 49), (50, 100), (51, 101), (99, 149) }) { using var i = r.Render(p, p.FromFrame(f), 320, 180); Assert.Equal(want, Media.ReadNumber(i)); }
    }

    [Fact]
    public void Ueberblendung_mischt_und_Blende_geht_auf_Schwarz()
    {
        var p = Proj(); var a = p.InsertMedia(MediaProbe.Probe(m.Red), 0, null)[0]; var b = p.InsertMedia(MediaProbe.Probe(m.Blue), 4, null)[0];
        a.FadeIn = 2; using var r = new Renderer();
        using (var f = r.Render(p, 4.48, 320, 180)) Near(f.At(100, 100), 125, 30, 125);
        using (var f = r.Render(p, 0.98, 320, 180)) Near(f.At(100, 100), 110, 15, 15);
        using (var f = r.Render(p, 0, 320, 180)) Near(f.At(100, 100), 0, 0, 0);
        using (var f = r.Render(p, 6, 320, 180)) Near(f.At(100, 100), 30, 30, 220);
        using (var f = r.Render(p, 20, 320, 180)) Near(f.At(100, 100), 0, 0, 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChromaKey_auf_Spur_oder_Clip_laesst_untere_Spur_durch(bool onTrack)
    {
        var p = Proj(); p.InsertMedia(MediaProbe.Probe(m.Blue), 0, p.Tracks[1]);
        var o = p.InsertMedia(MediaProbe.Probe(m.Green), 0, p.Tracks[0])[0];
        using var r = new Renderer();
        using (var f = r.Render(p, 1, 320, 180)) Near(f.At(20, 20), 0, 200, 0);
        (onTrack ? p.Tracks[0].Key : o.Key).Enabled = true;
        using (var f = r.Render(p, 1, 320, 180)) { Near(f.At(20, 20), 30, 30, 220); Near(f.At(160, 90), 220, 30, 30); }
    }

    [Fact]
    public void Zuschnitt_Drehung_Spiegelung_und_Bild_im_Bild()
    {
        var p = Proj(); var c = p.InsertMedia(MediaProbe.Probe(m.Quad), 0, null)[0]; using var r = new Renderer();
        c.Crop.Left = 0.5; c.Crop.Bottom = 0.5; // nur grünes Viertel
        using (var f = r.Render(p, 1, 320, 180)) { Near(f.At(5, 5), 0, 200, 0); Near(f.At(310, 170), 0, 200, 0); }
        c.Crop = new(); c.Video.FlipH = true;
        using (var f = r.Render(p, 1, 320, 180)) Near(f.At(5, 5), 0, 200, 0);
        c.Video.FlipH = false; c.Video.Rotation = 90; // blau (unten links) wandert nach oben links
        using (var f = r.Render(p, 1, 320, 180)) { Near(f.At(5, 90), 0, 0, 0); Near(f.At(130, 20), 0, 0, 200); Near(f.At(190, 20), 200, 0, 0); Near(f.At(130, 160), 200, 200, 200); }
        c.Scale = ScaleMode.Fill; c.Zoom = 50; // 160x142,.. verdeckt den Rand nicht mehr
        using (var f = r.Render(p, 1, 320, 180)) { Near(f.At(5, 90), 0, 0, 0); Near(f.At(120, 60), 0, 0, 200); }
        c.Video.Rotation = 0; c.Scale = ScaleMode.Fit; c.PosX = 25; c.PosY = 25; // unten rechts
        using (var f = r.Render(p, 1, 320, 180)) { Near(f.At(100, 50), 0, 0, 0); Near(f.At(170, 100), 200, 0, 0); Near(f.At(310, 170), 200, 200, 200); }
    }

    [Fact]
    public void Gezoomter_Clip_zeigt_denselben_Ausschnitt_auch_gedreht()
    {
        var p = Proj(); var c = p.InsertMedia(MediaProbe.Probe(m.Quad), 0, null)[0]; using var r = new Renderer();
        c.Zoom = 300; c.PosX = 100; c.PosY = 100; // Mittelpunkt rechts unten außerhalb, sichtbar bleibt oben links
        using (var f = r.Render(p, 1, 320, 180)) { Near(f.At(5, 5), 200, 0, 0); Near(f.At(315, 175), 200, 0, 0); }
        c.Video.Rotation = 180;
        using (var f = r.Render(p, 1, 320, 180)) Near(f.At(5, 5), 200, 200, 200);
        c.Video.Rotation = 0; c.Video.FlipV = true;
        using (var f = r.Render(p, 1, 320, 180)) Near(f.At(5, 5), 0, 0, 200);
    }

    [Fact]
    public void Farbeffekte_wirken()
    {
        var p = Proj(); var c = p.InsertMedia(MediaProbe.Probe(m.Red), 0, null)[0]; using var r = new Renderer();
        c.Video.Saturation = -100;
        using (var f = r.Render(p, 1, 320, 180)) { var x = f.At(100, 100); Assert.True(Math.Abs(x.R - x.G) < 3 && Math.Abs(x.G - x.B) < 3 && x.R > 50); }
        c.Video.Saturation = 0; c.Video.Brightness = 40;
        using (var f = r.Render(p, 1, 320, 180)) Near(f.At(100, 100), 255, 81, 81, 4);
        c.Video = new() { Vignette = 100 };
        using (var f = r.Render(p, 1, 320, 180)) Assert.True(f.At(1, 1).R < 60 && f.At(160, 90).R > 210);
        c.Video = new() { Blur = 60, Sharpen = 50 };
        using (var f = r.Render(p, 1, 320, 180)) Near(f.At(100, 100), 220, 30, 30, 4);
    }

    [Fact]
    public void Weichzeichner_verwischt_Kanten()
    {
        var p = Proj(); var c = p.InsertMedia(MediaProbe.Probe(m.Quad), 0, null)[0]; c.Video.Blur = 100; using var r = new Renderer();
        using var f = r.Render(p, 1, 640, 360); var x = f.At(320, 90); Assert.InRange(x.R, 70, 130); Assert.InRange(x.G, 70, 130); Near(f.At(60, 60), 200, 0, 0);
    }
}
