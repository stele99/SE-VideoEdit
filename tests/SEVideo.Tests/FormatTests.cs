using Sdcb.FFmpeg.Raw;
using SEVideo.Core;
using static Sdcb.FFmpeg.Raw.ffmpeg;

namespace SEVideo.Tests;

/// <summary>Framegenauigkeit und Geometrie in älteren und fremden Formaten.</summary>
[Collection("media")]
public unsafe class FormatTests(Media m)
{
    /// <summary>Schreibt 100 nummerierte Bilder mit beliebigem Codec/Container.</summary>
    string Make(string file, string codec, int w = 640, int h = 360, int sarN = 1, int sarD = 1, int rotate = 0, AVPixelFormat pf = AVPixelFormat.Yuv420p, bool vfr = false)
    {
        string path = m.P(file); AVFormatContext* oc0 = null; Ff.Check(avformat_alloc_output_context2(&oc0, null, null, path), "oc"); var oc = oc0;
        var c = avcodec_find_encoder_by_name(codec); Assert.True(c != null, codec); var x = avcodec_alloc_context3(c);
        x->width = w; x->height = h; x->pix_fmt = pf; x->time_base = new() { Num = 1, Den = 25 }; x->framerate = new() { Num = 25, Den = 1 }; x->bit_rate = 4_000_000; x->gop_size = 15; x->sample_aspect_ratio = new() { Num = sarN, Den = sarD };
        if (codec is "mpeg2video" or "mpeg4" or "libx264") x->max_b_frames = 2;
        if ((oc->oformat->flags & (int)AVFMT.Globalheader) != 0) x->flags |= (int)AV_CODEC_FLAG.GlobalHeader;
        if (codec == "libx265") av_opt_set(x->priv_data, "x265-params", "log-level=error", 0);
        if (codec == "libvpx-vp9") { av_opt_set(x->priv_data, "deadline", "realtime", 0); av_opt_set(x->priv_data, "cpu-used", "8", 0); }
        Ff.Check(avcodec_open2(x, c, null), "open " + codec); var st = avformat_new_stream(oc, null); avcodec_parameters_from_context(st->codecpar, x); st->time_base = x->time_base; st->sample_aspect_ratio = x->sample_aspect_ratio;
        if (rotate != 0)
        {
            var sd = av_packet_side_data_new(&st->codecpar->coded_side_data, &st->codecpar->nb_coded_side_data, AVPacketSideDataType.Displaymatrix, 36, 0); int* mt = (int*)sd->data; for (int i = 0; i < 9; i++) mt[i] = 0;
            double a = rotate * Math.PI / 180; mt[0] = (int)Math.Round(Math.Cos(a) * 65536); mt[1] = (int)Math.Round(Math.Sin(a) * 65536); mt[3] = -mt[1]; mt[4] = mt[0]; mt[8] = 1 << 30;
        }
        Ff.Check(avio_open(&oc->pb, path, 2), "io"); Ff.Check(avformat_write_header(oc, null), "header");
        var f = av_frame_alloc(); f->format = (int)pf; f->width = w; f->height = h; Ff.Check(av_frame_get_buffer(f, 0), "buf"); var pk = av_packet_alloc();
        void Drain() { while (avcodec_receive_packet(x, pk) >= 0) { if (pk->duration == 0) pk->duration = 1; av_packet_rescale_ts(pk, x->time_base, st->time_base); pk->stream_index = 0; Ff.Check(av_interleaved_write_frame(oc, pk), "write"); } }
        for (int n = 0; n < 100; n++)
        {
            if (vfr && n % 3 == 1) continue;
            av_frame_make_writable(f);
            for (int y = 0; y < h; y++) for (int i = 0; i < w; i++) ((byte*)f->data[0])[y * f->linesize[0] + i] = (byte)((n >> (i * 8 / w) & 1) != 0 ? 225 : 30);
            // obere Hälfte rötlich: macht die Ausrichtung prüfbar
            int cw = pf == AVPixelFormat.Yuv444p ? w : w / 2, ch = pf is AVPixelFormat.Yuv420p or AVPixelFormat.Yuvj420p ? h / 2 : h;
            for (int y = 0; y < ch; y++) for (int i = 0; i < cw; i++) { ((byte*)f->data[1])[y * f->linesize[1] + i] = 128; ((byte*)f->data[2])[y * f->linesize[2] + i] = (byte)(y < ch / 2 ? 190 : 128); }
            f->pts = n; Ff.Check(avcodec_send_frame(x, f), "enc"); Drain();
        }
        avcodec_send_frame(x, null); Drain(); av_write_trailer(oc); avio_closep(&oc->pb); avformat_free_context(oc); var x1 = x; var f1 = f; var p1 = pk; avcodec_free_context(&x1); av_frame_free(&f1); av_packet_free(&p1); return path;
    }

    [Theory]
    [InlineData("a.mpg", "mpeg2video")]
    [InlineData("a.ts", "mpeg2video")]
    [InlineData("h.ts", "libx264")]
    [InlineData("a.avi", "mpeg4")]
    [InlineData("m.avi", "mjpeg")]
    [InlineData("a.wmv", "wmv2")]
    [InlineData("a.mkv", "libx265")]
    [InlineData("a.webm", "libvpx-vp9")]
    [InlineData("a.mov", "libx264")]
    public void Springen_ist_framegenau(string file, string codec)
    {
        var path = Make(file, codec, pf: codec == "mjpeg" ? AVPixelFormat.Yuvj420p : AVPixelFormat.Yuv420p); var i = MediaProbe.Probe(path);
        Assert.InRange(i.Duration, 3.8, 4.2); Assert.Equal(25, i.Fps, 2);
        using var r = new VideoReader(path); var bad = new List<string>();
        foreach (int f in Enumerable.Range(0, 40).Concat(new[] { 99, 5, 98, 50, 51, 20, 77, 3, 0, 64, 32, 97 })) { using var g = r.GetFrame(f / 25.0, 0, 0, 1, 1, 320, 180); int got = g == null ? -1 : Media.ReadNumber(g); if (got != f) bad.Add($"{f}->{got}"); }
        Assert.True(bad.Count == 0, string.Join(" ", bad));
    }

    [Fact]
    public void Variable_Bildrate_haelt_das_letzte_Bild()
    {
        using var r = new VideoReader(Make("vfr.mkv", "libx264", vfr: true));
        foreach (int f in new[] { 0, 1, 2, 3, 4, 50, 49, 10 }) { using var g = r.GetFrame(f / 25.0, 0, 0, 1, 1, 320, 180)!; Assert.Equal(f % 3 == 1 ? f - 1 : f, Media.ReadNumber(g)); }
    }

    [Fact]
    public void Pal_Pixelseitenverhaeltnis_und_Zeilenentflechtung()
    {
        var path = Make("pal.mpg", "mpeg2video", 720, 576, 64, 45); var i = MediaProbe.Probe(path); Assert.Equal((1024, 576), (i.Width, i.Height));
        using var r = new VideoReader(path); using var g = r.GetFrame(1, 0, 0, 1, 1, 512, 288, true)!; Assert.Equal(25, Media.ReadNumber(g));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Handyvideos_werden_aufrecht_gezeigt(int cw)
    {
        var path = Make($"rot{cw}.mp4", "libx264", rotate: cw); var i = MediaProbe.Probe(path); Assert.Equal(cw == 180 ? (640, 360) : (360, 640), (i.Width, i.Height));
        using var r = new VideoReader(path); using var g = r.GetFrame(1, 0, 0, 1, 1, i.Width, i.Height)!; bool Red((byte B, byte G, byte R, byte A) c) => c.R - c.G > 40;
        // Die rötliche obere Hälfte des Rohbilds muss nach der Drehung rechts/unten/links liegen
        var (a, b) = cw switch { 90 => (g.At(300, 320), g.At(60, 320)), 180 => (g.At(320, 300), g.At(320, 60)), _ => (g.At(60, 320), g.At(300, 320)) }; Assert.True(Red(a) && !Red(b), $"{a} {b}");
        // Zuschnitt auf die nicht rötliche Hälfte
        var (x, y, w, h) = cw switch { 90 => (0.0, 0.0, .5, 1.0), 180 => (0.0, 0.0, 1.0, .5), _ => (.5, 0.0, .5, 1.0) }; using var k = r.GetFrame(1, x, y, w, h, 100, 100)!; for (int q = 5; q < 100; q += 30) Assert.False(Red(k.At(q, 50)) || Red(k.At(50, q)));
    }
}
