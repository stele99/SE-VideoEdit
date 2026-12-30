using SEVideo.Core;

namespace SEVideo.Tests;

[Collection("media")]
public class ExportTests(Media m)
{
    ExportSettings S(string n) => new() { Path = m.P(n), Width = 640, Height = 360, Preset = "veryfast", Quality = 18 };

    [Fact]
    public void Mp4_Laenge_Bildfolge_Farbe_und_Ton_stimmen()
    {
        var p = Project.CreateDefault(); p.Settings.Width = 640; p.Settings.Height = 360;
        p.InsertMedia(MediaProbe.Probe(m.Numbered), 0, null);
        var img = p.InsertMedia(MediaProbe.Probe(m.Quad), 6, p.Tracks[1])[0]; img.Duration = 1;
        var s = S("out.mp4"); s.To = p.Length; double last = 0; Exporter.Run(p, s, (v, _) => last = v);
        Assert.Equal(1, last); Assert.False(File.Exists(s.Path + ".teil"));
        var i = MediaProbe.Probe(s.Path);
        Assert.Equal(7, i.Duration, 1); Assert.Equal((640, 360, "h264", "aac"), (i.Width, i.Height, i.VideoCodec, i.AudioCodec)); Assert.Equal(25, i.Fps, 3);
        using var r = new VideoReader(s.Path);
        for (int f = 0; f < 150; f++) { using var g = r.GetFrame(f / 25.0, 0, 0, 1, 1, 320, 180)!; Assert.Equal(f, Media.ReadNumber(g)); }
        using var q = r.GetFrame(6.5, 0, 0, 1, 1, 320, 180)!;
        void Near((byte B, byte G, byte R, byte A) c, int rr, int gg, int bb) => Assert.True(Math.Abs(c.R - rr) < 8 && Math.Abs(c.G - gg) < 8 && Math.Abs(c.B - bb) < 8, $"{c}");
        Near(q.At(40, 40), 200, 0, 0); Near(q.At(280, 40), 0, 200, 0); Near(q.At(40, 140), 0, 0, 200); Near(q.At(280, 140), 200, 200, 200);
        using var a = new AudioReader(s.Path); var b = new float[96000]; a.Read(96000, 48000, b);
        Assert.InRange(Media.Amp(b, 0, 1000, 0, 48000), .36, .44); Assert.InRange(Media.Amp(b, 1, 500, 0, 48000), .36, .44); Assert.InRange(Media.Amp(b, 0, 500, 0, 48000), 0, .01);
    }

    [Fact]
    public void Dateigroesse_wird_richtig_vorhergesagt()
    {
        Assert.Equal((7800, 3500), (ExportSettings.SuggestKbps(1920, 1080, 25), ExportSettings.SuggestKbps(1280, 720, 25)));
        var s = new ExportSettings { VideoKbps = 8000, AudioKbps = 192, To = 600 }; Assert.InRange(s.EstimatedBytes(), 614_000_000, 619_000_000); s.IncludeAudio = false; Assert.InRange(s.EstimatedBytes(), 600_000_000, 602_000_000); s.VideoKbps = 0; Assert.Equal(0, s.EstimatedBytes());
        var p = Project.CreateDefault(); p.InsertMedia(MediaProbe.Probe(m.Numbered), 0, null); var a = S("groesse.mp3"); a.Format = ExportFormat.Mp3; a.To = 6; Exporter.Run(p, a); Assert.InRange(new FileInfo(a.Path).Length / (double)a.EstimatedBytes(), .97, 1.05);
    }

    [Fact]
    public void Bild_und_Ton_sind_im_Export_synchron()
    {
        // Weißblitz und Ton setzen beide exakt bei 2,0 s ein
        Media.Bmp(m.P("w.bmp"), 64, 36, (_, _) => (255, 255, 255)); Media.Wav(m.P("beep.wav"), 1, t => (.8 * Math.Sin(2 * Math.PI * 1000 * t), 0));
        var p = Project.CreateDefault(); p.InsertMedia(MediaProbe.Probe(m.P("w.bmp")), 2, null)[0].Duration = 1; p.InsertMedia(MediaProbe.Probe(m.P("beep.wav")), 2, null);
        var s = S("sync.mp4"); s.To = 3; s.FpsNum = 30000; s.FpsDen = 1001; Exporter.Run(p, s);
        using var r = new VideoReader(s.Path); double flash = -1;
        for (int f = 0; f < 89 && flash < 0; f++) { using var g = r.GetFrame(f * 1001 / 30000.0, 0, 0, 1, 1, 32, 18)!; if (g.At(9, 9).G > 128) flash = f * 1001 / 30000.0; }
        using var a = new AudioReader(s.Path); var b = new float[3 * 96000]; a.Read(0, 3 * 48000, b); int on = 0; while (Math.Abs(b[on * 2]) < .2) on++;
        Assert.InRange(flash, 1.96, 2.04); Assert.InRange(on / 48000.0, 1.985, 2.015);
    }

    [Fact]
    public void Mp3_nur_Ton_und_Bereich()
    {
        var p = Project.CreateDefault(); p.InsertMedia(MediaProbe.Probe(m.Tone440), 0, null);
        var s = S("out.mp3"); s.Format = ExportFormat.Mp3; s.From = 2; s.To = 5; Exporter.Run(p, s);
        var i = MediaProbe.Probe(s.Path); Assert.False(i.HasVideo); Assert.Equal("mp3", i.AudioCodec); Assert.InRange(i.Duration, 2.95, 3.1);
        using var a = new AudioReader(s.Path); var b = new float[96000]; a.Read(48000, 48000, b); Assert.InRange(Media.Amp(b, 0, 440, 0, 48000), .47, .53);
    }

    [Fact]
    public void Abbruch_und_Fehler_hinterlassen_keine_Datei_und_Quelle_ist_geschuetzt()
    {
        var p = Project.CreateDefault(); p.InsertMedia(MediaProbe.Probe(m.Numbered), 0, null);
        var s = S("abort.mp4"); s.To = 6; using var ct = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => Exporter.Run(p, s, (v, _) => { if (v > .2) ct.Cancel(); }, ct.Token));
        Assert.False(File.Exists(s.Path)); Assert.False(File.Exists(s.Path + ".teil"));
        s.Path = m.Numbered; long len = new FileInfo(m.Numbered).Length; Assert.Throws<MediaException>(() => Exporter.Run(p, s)); Assert.Equal(len, new FileInfo(m.Numbered).Length);
        s.Path = m.P("x.mp4"); s.Width = 641; Assert.Throws<MediaException>(() => Exporter.Run(p, s));
    }

    [Fact]
    public void Anderes_Format_wird_eingepasst()
    {
        var p = Project.CreateDefault(); p.InsertMedia(MediaProbe.Probe(m.Red), 0, null)[0].Duration = .4;
        var s = S("sq.mp4"); s.Width = 360; s.Height = 640; s.To = .4; Exporter.Run(p, s);
        using var r = new VideoReader(s.Path); using var g = r.GetFrame(.2, 0, 0, 1, 1, 360, 640)!;
        Assert.True(g.At(180, 40).R < 12); Assert.True(g.At(180, 320).R > 200);
    }

    [Fact]
    public void Hardware_Encoder_liefern_gueltige_Dateien_falls_vorhanden()
    {
        var p = Project.CreateDefault(); p.InsertMedia(MediaProbe.Probe(m.Numbered), 0, null);
        foreach (var (id, _) in Exporter.Hardware.Where(h => Exporter.Works(h.Id)))
        {
            var s = S(id + ".mp4"); s.Encoder = id; s.To = 2; Exporter.Run(p, s);
            using var r = new VideoReader(s.Path); foreach (int f in new[] { 0, 1, 30, 49 }) { using var g = r.GetFrame(f / 25.0, 0, 0, 1, 1, 320, 180)!; Assert.Equal(f, Media.ReadNumber(g)); }
        }
    }
}
