using System.Collections.Concurrent;
using Sdcb.FFmpeg.Raw;
using static Sdcb.FFmpeg.Raw.ffmpeg;

namespace SEVideo.Core;

public enum ExportFormat { Mp4, Mp3 }

public sealed class ExportSettings
{
    public string Path { get; set; } = "";
    public ExportFormat Format { get; set; } = ExportFormat.Mp4;
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public int FpsNum { get; set; } = 25;
    public int FpsDen { get; set; } = 1;
    /// <summary>libx264, h264_nvenc, h264_amf oder h264_qsv</summary>
    public string Encoder { get; set; } = "libx264";
    /// <summary>x264-Voreinstellung (Tempo gegen Dateigröße).</summary>
    public string Preset { get; set; } = "medium";
    /// <summary>Konstante Qualität (CRF). Wird ignoriert, wenn VideoKbps gesetzt ist.</summary>
    public int Quality { get; set; } = 20;
    /// <summary>0 = konstante Qualität</summary>
    public int VideoKbps { get; set; }
    public bool IncludeAudio { get; set; } = true;
    public int AudioKbps { get; set; } = 192;
    public double From { get; set; }
    public double To { get; set; }

    /// <summary>Voraussichtliche Dateigröße in Byte; 0, wenn sie sich bei konstanter Qualität erst beim Rendern ergibt.</summary>
    public long EstimatedBytes()
    {
        bool video = Format == ExportFormat.Mp4; if (video && VideoKbps <= 0 || To <= From) return 0;
        double len = To - From, kbps = (video ? VideoKbps : 0) + (!video || IncludeAudio ? AudioKbps : 0);
        // Verwaltungsdaten im MP4: einige Byte je Bild und Tonpaket
        double extra = video ? len * ((double)FpsNum / FpsDen * 14 + (IncludeAudio ? 47 * 10 : 0)) : 0;
        return (long)(kbps * 125 * len + extra);
    }

    /// <summary>Übliche Bitrate für gute H.264-Qualität bei dieser Größe und Bildrate, auf zwei Stellen gerundet.</summary>
    public static int SuggestKbps(int width, int height, double fps)
    {
        double k = Math.Clamp(width * (double)height * fps * .15 / 1000, 300, 100000), step = Math.Pow(10, Math.Floor(Math.Log10(k)) - 1);
        return (int)(Math.Round(k / step) * step);
    }
}

public static unsafe class Exporter
{
    public static readonly (string Id, string Name)[] Hardware = { ("h264_nvenc", "NVIDIA (NVENC)"), ("h264_amf", "AMD (AMF)"), ("h264_qsv", "Intel (Quick Sync)") };

    /// <summary>Prüft durch probeweises Öffnen, ob ein Hardware-Encoder auf diesem PC läuft.</summary>
    public static bool Works(string encoder)
    {
        AVCodecContext* c = null;
        try { c = OpenVideo(new ExportSettings { Encoder = encoder, Width = 640, Height = 360 }, false); return true; }
        catch (MediaException) { return false; }
        finally { if (c != null) avcodec_free_context(&c); }
    }

    static AVCodecContext* OpenVideo(ExportSettings s, bool globalHeader)
    {
        var codec = avcodec_find_encoder_by_name(s.Encoder);
        if (codec == null) throw new MediaException("Encoder nicht vorhanden: " + s.Encoder);
        var c = avcodec_alloc_context3(codec);
        c->width = s.Width; c->height = s.Height;
        c->time_base = new AVRational { Num = s.FpsDen, Den = s.FpsNum };
        c->framerate = new AVRational { Num = s.FpsNum, Den = s.FpsDen };
        c->sample_aspect_ratio = new AVRational { Num = 1, Den = 1 };
        c->pix_fmt = s.Encoder == "h264_qsv" ? AVPixelFormat.Nv12 : AVPixelFormat.Yuv420p;
        c->gop_size = Math.Max(1, (int)Math.Round(2.0 * s.FpsNum / s.FpsDen));
        c->color_range = AVColorRange.Mpeg;
        c->colorspace = AVColorSpace.Bt709; c->color_primaries = AVColorPrimaries.Bt709; c->color_trc = AVColorTransferCharacteristic.Bt709;
        if (globalHeader) c->flags |= (int)AV_CODEC_FLAG.GlobalHeader;
        void Opt(string k, string v) => av_opt_set(c->priv_data, k, v, 0);
        if (s.VideoKbps > 0) { c->bit_rate = s.VideoKbps * 1000L; c->rc_max_rate = c->bit_rate * 3 / 2; c->rc_buffer_size = (int)Math.Min(int.MaxValue, c->bit_rate * 2); }
        string q = s.Quality.ToString();
        switch (s.Encoder)
        {
            case "libx264":
                Opt("preset", s.Preset); Opt("profile", "high");
                if (s.VideoKbps == 0) Opt("crf", q);
                break;
            case "h264_nvenc":
                Opt("preset", "p5"); Opt("rc", "vbr"); if (s.VideoKbps == 0) { c->bit_rate = 0; Opt("cq", q); }
                break;
            case "h264_amf":
                if (s.VideoKbps == 0) { Opt("rc", "cqp"); Opt("qp_i", q); Opt("qp_p", q); } else Opt("rc", "vbr_peak");
                break;
            case "h264_qsv":
                if (s.VideoKbps == 0) c->global_quality = s.Quality;
                break;
        }
        int r = avcodec_open2(c, codec, null);
        if (r < 0) { var x = c; avcodec_free_context(&x); throw new MediaException($"Encoder {s.Encoder} kann nicht gestartet werden: {Ff.Error(r)}"); }
        return c;
    }

    static AVCodecContext* OpenAudio(string name, int kbps, bool globalHeader)
    {
        var codec = avcodec_find_encoder_by_name(name);
        if (codec == null) throw new MediaException("Encoder nicht vorhanden: " + name);
        var c = avcodec_alloc_context3(codec);
        c->sample_rate = Mixer.Rate; c->sample_fmt = AVSampleFormat.Fltp; c->bit_rate = kbps * 1000L;
        c->time_base = new AVRational { Num = 1, Den = Mixer.Rate };
        av_channel_layout_default(&c->ch_layout, 2);
        if (globalHeader) c->flags |= (int)AV_CODEC_FLAG.GlobalHeader;
        int r = avcodec_open2(c, codec, null);
        if (r < 0) { avcodec_free_context(&c); throw new MediaException("Ton-Encoder: " + Ff.Error(r)); }
        return c;
    }

    /// <summary>Exportiert synchron. progress erhält 0..1. Bei Abbruch oder Fehler bleibt keine halbe Datei zurück.</summary>
    public static void Run(Project source, ExportSettings s, Action<double, Frame?>? progress = null, CancellationToken ct = default)
    {
        Ff.Init();
        var p = source.Clone();
        if (s.To <= s.From) throw new MediaException("Der Exportbereich ist leer.");
        if (s.Format == ExportFormat.Mp4 && (s.Width < 16 || s.Height < 16 || s.Width % 2 != 0 || s.Height % 2 != 0))
            throw new MediaException("Breite und Höhe müssen gerade Zahlen ab 16 sein.");
        // Nie in eine Quelldatei schreiben
        string full = System.IO.Path.GetFullPath(s.Path);
        if (p.AllClips.Any(c => c.Path != "" && string.Equals(System.IO.Path.GetFullPath(c.Path), full, StringComparison.OrdinalIgnoreCase)))
            throw new MediaException("Die Zieldatei wird im Projekt als Quelle benutzt. Bitte einen anderen Namen wählen.");
        string tmp = full + ".teil";
        try
        {
            Encode(p, s, tmp, progress, ct);
            File.Move(tmp, full, true);
        }
        finally { if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { } }
    }

    static void Encode(Project p, ExportSettings s, string path, Action<double, Frame?>? progress, CancellationToken ct)
    {
        bool video = s.Format == ExportFormat.Mp4, audio = !video || s.IncludeAudio;
        AVFormatContext* oc = null; AVCodecContext* vc = null, ac = null; AVStream* vs = null, asx = null;
        AVPacket* pkt = av_packet_alloc(); AVFrame* af = av_frame_alloc(); using var sws = new Scaler();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // Bildaufbau, Umwandeln und Tonmischung laufen gleichzeitig; hier wird nur noch kodiert und geschrieben
        using var queue = new BlockingCollection<Frame>(4);
        using var ready = new BlockingCollection<(IntPtr Pic, Frame? Show)>(); using var spare = new BlockingCollection<IntPtr>(); using var sound = new BlockingCollection<List<IntPtr>>(96); var pics = new List<IntPtr>();
        Task? render = null, convert = null, mixing = null;
        try
        {
            AVFormatContext* made = null;
            Ff.Check(avformat_alloc_output_context2(&made, null, video ? "mp4" : "mp3", path), "Ausgabe");
            oc = made;
            bool gh = (oc->oformat->flags & (int)AVFMT.Globalheader) != 0;
            if (video)
            {
                vc = OpenVideo(s, gh);
                vs = avformat_new_stream(oc, null);
                Ff.Check(avcodec_parameters_from_context(vs->codecpar, vc), "Videostream");
                vs->time_base = vc->time_base; vs->avg_frame_rate = vc->framerate;
                for (int i = 0; i < 4; i++)
                {
                    var vf = av_frame_alloc(); pics.Add((IntPtr)vf);
                    vf->format = (int)vc->pix_fmt; vf->width = s.Width; vf->height = s.Height;
                    vf->colorspace = AVColorSpace.Bt709; vf->color_range = AVColorRange.Mpeg; vf->color_primaries = AVColorPrimaries.Bt709; vf->color_trc = AVColorTransferCharacteristic.Bt709;
                    Ff.Check(av_frame_get_buffer(vf, 0), "Bildpuffer"); spare.Add((IntPtr)vf);
                }
                if (!sws.Prepare(s.Width, s.Height, AVPixelFormat.Bgra, s.Width, s.Height, vc->pix_fmt, 0x2 | 0x40000)) throw new MediaException("Bildformat wird nicht unterstützt");
                int* c709 = sws_getCoefficients(1); sws.Colors(c709, 1, c709, 0);
            }
            if (audio)
            {
                ac = OpenAudio(video ? "aac" : "libmp3lame", s.AudioKbps, gh);
                asx = avformat_new_stream(oc, null);
                Ff.Check(avcodec_parameters_from_context(asx->codecpar, ac), "Tonstream");
                asx->time_base = ac->time_base;
                af->format = (int)AVSampleFormat.Fltp; af->nb_samples = ac->frame_size; af->sample_rate = Mixer.Rate;
                av_channel_layout_default(&af->ch_layout, 2);
                Ff.Check(av_frame_get_buffer(af, 0), "Tonpuffer");
            }
            Ff.Check(avio_open(&oc->pb, path, 2), "Zieldatei kann nicht geschrieben werden");
            AVDictionary* opts = null;
            if (video) av_dict_set(&opts, "movflags", "+faststart", 0);
            int hr = avformat_write_header(oc, &opts);
            av_dict_free(&opts);
            Ff.Check(hr, "Dateikopf");

            void Write(AVCodecContext* c, AVStream* st, AVFrame* f)
            {
                Ff.Check(avcodec_send_frame(c, f), "Kodieren");
                while (true)
                {
                    int r = avcodec_receive_packet(c, pkt);
                    if (r == Ff.Again || r == AVERROR_EOF) break;
                    Ff.Check(r, "Kodieren");
                    av_packet_rescale_ts(pkt, c->time_base, st->time_base);
                    pkt->stream_index = st->index;
                    Ff.Check(av_interleaved_write_frame(oc, pkt), "Schreiben (Datenträger voll?)");
                }
            }

            double len = s.To - s.From;
            long totalSamples = (long)Math.Round(len * Mixer.Rate), donePos = 0, first = (long)Math.Round(s.From * Mixer.Rate);
            var token = stop.Token; int block = audio ? ac->frame_size : 0;
            // Fertige Tonpakete je Block; geschrieben werden sie immer an derselben Stelle zwischen den Bildern
            List<IntPtr> Encoded(AVFrame* f)
            {
                var l = new List<IntPtr>(); Ff.Check(avcodec_send_frame(ac, f), "Ton kodieren");
                while (true)
                {
                    var k = av_packet_alloc(); int r = avcodec_receive_packet(ac, k);
                    if (r < 0) { av_packet_free(&k); if (r == Ff.Again || r == AVERROR_EOF) return l; Ff.Check(r, "Ton kodieren"); }
                    l.Add((IntPtr)k);
                }
            }
            if (audio) mixing = Task.Run(() =>
            {
                try
                {
                    using var mixer = new Mixer(); var mix = new float[block * 2];
                    for (long at = 0; at < totalSamples; at += block)
                    {
                        int n = (int)Math.Min(block, totalSamples - at); mixer.Mix(p, first + at, n, mix);
                        Ff.Check(av_frame_make_writable(af), "Tonpuffer"); af->nb_samples = n; float* l = (float*)af->data[0], r = (float*)af->data[1];
                        for (int i = 0; i < n; i++) { l[i] = mix[i * 2]; r[i] = mix[i * 2 + 1]; }
                        af->pts = at; sound.Add(Encoded(af), token);
                    }
                    sound.Add(Encoded(null), token);
                }
                finally { sound.CompleteAdding(); }
            });
            void WriteSound()
            {
                if (!sound.TryTake(out var l, Timeout.Infinite, ct)) { mixing!.GetAwaiter().GetResult(); throw new MediaException("Der Ton konnte nicht gemischt werden."); }
                foreach (var x in l)
                {
                    var k = (AVPacket*)x; av_packet_rescale_ts(k, ac->time_base, asx->time_base); k->stream_index = asx->index;
                    int r = av_interleaved_write_frame(oc, k); av_packet_free(&k); Ff.Check(r, "Schreiben (Datenträger voll?)");
                }
            }
            void AudioUntil(long target) { for (target = Math.Min(target, totalSamples); donePos < target; donePos = Math.Min(totalSamples, donePos + block)) WriteSound(); }

            if (video)
            {
                long frames = Math.Max(1, (long)Math.Round(len * s.FpsNum / s.FpsDen));
                double fps = (double)s.FpsNum / s.FpsDen;
                // Abweichendes Seitenverhältnis: Projektbild einpassen, Rest schwarz
                double k = Math.Min((double)s.Width / p.Settings.Width, (double)s.Height / p.Settings.Height);
                int iw = (int)Math.Round(p.Settings.Width * k), ih = (int)Math.Round(p.Settings.Height * k);
                if (Math.Abs(iw - s.Width) <= 2) iw = s.Width;
                if (Math.Abs(ih - s.Height) <= 2) ih = s.Height;
                render = Task.Run(() =>
                {
                    try
                    {
                        using var rend = new Renderer();
                        for (long i = 0; i < frames && !token.IsCancellationRequested; i++)
                        {
                            // Auf den Projekt-Frame einrasten, der in der Mitte des Ausgabe-Frames sichtbar ist
                            double t = p.FromFrame((long)Math.Floor((s.From + (i + 0.5) / fps) / p.Frame + 1e-6));
                            rend.Preroll(p, t); var f = rend.Render(p, t, iw, ih);
                            if (iw != s.Width || ih != s.Height)
                            {
                                var full = Frame.Rent(s.Width, s.Height, true);
                                PixelOps.SetOpaque(full);
                                PixelOps.Over(full, f, (s.Width - iw) / 2, (s.Height - ih) / 2, 1);
                                f.Dispose(); f = full;
                            }
                            try { queue.Add(f, token); } catch { f.Dispose(); throw; }
                        }
                    }
                    finally { queue.CompleteAdding(); }
                });
                convert = Task.Run(() =>
                {
                    try
                    {
                        long k = 0;
                        foreach (var f in queue.GetConsumingEnumerable(token))
                        {
                            k++; bool show = progress != null && k % 10 == 1, passed = false;
                            try
                            {
                                var pic = spare.Take(token); var vf = (AVFrame*)pic; Ff.Check(av_frame_make_writable(vf), "Bildpuffer");
                                fixed (byte* src = f.Data)
                                    sws.Run(new byte*[] { src, null, null, null }, new[] { f.Stride, 0, 0, 0 },
                                        new byte*[] { (byte*)vf->data[0], (byte*)vf->data[1], (byte*)vf->data[2], null },
                                        new[] { vf->linesize[0], vf->linesize[1], vf->linesize[2], 0 });
                                ready.Add((pic, show ? f : null), token); passed = show;
                            }
                            finally { if (!passed) f.Dispose(); }
                        }
                    }
                    finally { ready.CompleteAdding(); }
                });
                long n = 0;
                foreach (var (pic, shown) in ready.GetConsumingEnumerable(ct))
                {
                    using (shown)
                    {
                        var vf = (AVFrame*)pic; vf->pts = n++;
                        Write(vc, vs, vf); spare.Add(pic);
                        if (audio) AudioUntil((long)(n / fps * Mixer.Rate));
                        progress?.Invoke((double)n / frames, shown);
                    }
                }
                // Beim Umwandeln gescheitert? Dann wartet der Bildaufbau noch auf Platz
                if (convert.IsFaulted) stop.Cancel();
                Finish(convert); Finish(render);
                ct.ThrowIfCancellationRequested();
                void Finish(Task t) => t.GetAwaiter().GetResult();
                if (audio) AudioUntil(totalSamples);
            }
            else
            {
                while (donePos < totalSamples)
                {
                    ct.ThrowIfCancellationRequested();
                    AudioUntil(donePos + Mixer.Rate / 2);
                    progress?.Invoke((double)donePos / totalSamples, null);
                }
            }
            if (video) Write(vc, vs, null);
            if (audio) WriteSound();
            Ff.Check(av_write_trailer(oc), "Datei abschließen");
            progress?.Invoke(1, null);
        }
        finally
        {
            stop.Cancel();
            foreach (var t in new[] { render, convert, mixing }) try { t?.Wait(); } catch (AggregateException) { }
            while (ready.TryTake(out var left)) left.Show?.Dispose();
            while (sound.TryTake(out var rest)) foreach (var x in rest) { var k = (AVPacket*)x; av_packet_free(&k); }
            while (queue.TryTake(out var f)) f.Dispose();
            if (oc != null) { if (oc->pb != null) avio_closep(&oc->pb); avformat_free_context(oc); }
            if (vc != null) { var x = vc; avcodec_free_context(&x); }
            if (ac != null) { var x = ac; avcodec_free_context(&x); }
            AVFrame* a1 = af; AVPacket* p1 = pkt;
            foreach (var x in pics) { var v1 = (AVFrame*)x; av_frame_free(&v1); }
            av_frame_free(&a1); av_packet_free(&p1);
        }
    }
}
