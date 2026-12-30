using Sdcb.FFmpeg.Raw;
using static Sdcb.FFmpeg.Raw.ffmpeg;

namespace SEVideo.Core;

public sealed class MediaException(string msg) : Exception(msg);

public static unsafe class Ff
{
    public const int Again = -11;
    static Ff() { av_log_set_level(8); }
    public static void Init() { }
    public static string Error(int code)
    {
        byte* b = stackalloc byte[256];
        av_strerror(code, b, 256);
        return System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)b) ?? code.ToString();
    }
    public static int Check(int r, string what) => r < 0 ? throw new MediaException($"{what}: {Error(r)}") : r;
    public static double D(this AVRational r) => r.Den == 0 ? 0 : (double)r.Num / r.Den;
}

/// <summary>Geöffnete Datei mit genau einem dekodierten Stream.</summary>
public abstract unsafe class StreamReader : IDisposable
{
    protected AVFormatContext* Fmt;
    protected AVCodecContext* Ctx;
    protected AVStream* St;
    protected AVPacket* Pkt;
    protected AVFrame* Cur;
    protected int Index = -1;
    protected double TimeBase, Zero;
    bool _eofSent;
    public string Path { get; }

    protected StreamReader(string path, AVMediaType type)
    {
        Ff.Init();
        Path = path;
        try
        {
            AVFormatContext* f = null;
            Ff.Check(avformat_open_input(&f, path, null, null), "Datei kann nicht geöffnet werden");
            Fmt = f;
            Ff.Check(avformat_find_stream_info(Fmt, null), "Datei kann nicht gelesen werden");
            Index = MediaProbe.BestStream(Fmt, type);
            if (Index < 0) throw new MediaException("Kein passender Stream gefunden");
            St = Fmt->streams[Index];
            for (int i = 0; i < Fmt->nb_streams; i++) if (i != Index) Fmt->streams[i]->discard = AVDiscard.All;
            var dec = avcodec_find_decoder(St->codecpar->codec_id);
            if (dec == null) throw new MediaException("Codec wird nicht unterstützt: " + avcodec_get_name(St->codecpar->codec_id));
            Ctx = avcodec_alloc_context3(dec);
            Ff.Check(avcodec_parameters_to_context(Ctx, St->codecpar), "Codec");
            Ctx->pkt_timebase = St->time_base;
            Ctx->thread_count = type == AVMediaType.Video ? Math.Min(8, Environment.ProcessorCount) : 1;
            Ff.Check(avcodec_open2(Ctx, dec, null), "Codec kann nicht geöffnet werden");
            TimeBase = St->time_base.D();
            Zero = Fmt->start_time != AV_NOPTS_VALUE ? Fmt->start_time / 1e6 : 0;
            Pkt = av_packet_alloc();
            Cur = av_frame_alloc();
        }
        catch { Dispose(); throw; }
    }

    protected bool Decode(AVFrame* into)
    {
        while (true)
        {
            int r = avcodec_receive_frame(Ctx, into);
            if (r >= 0) return true;
            if (r != Ff.Again) return false;
            if (_eofSent) return false;
            while (true)
            {
                av_packet_unref(Pkt);
                int e = av_read_frame(Fmt, Pkt);
                if (e < 0) { avcodec_send_packet(Ctx, null); _eofSent = true; break; }
                if (Pkt->stream_index != Index) continue;
                avcodec_send_packet(Ctx, Pkt); // defekte Pakete werden übersprungen
                av_packet_unref(Pkt);
                break;
            }
        }
    }

    protected void SeekTo(double t)
    {
        long ts = (long)((Math.Max(0, t) + Zero) / TimeBase);
        // MPEG-TS/PS: die Zeitsuche findet das erste Schlüsselbild nicht zuverlässig, daher an den Dateianfang
        bool start = t <= 0 && (Fmt->iformat->flags & (int)AVFMT.TsDiscont) != 0 && av_seek_frame(Fmt, -1, 0, 2) >= 0;
        if (!start && av_seek_frame(Fmt, Index, ts, 1) < 0) av_seek_frame(Fmt, Index, ts, 0);
        avcodec_flush_buffers(Ctx);
        _eofSent = false;
    }

    protected double TimeOf(AVFrame* f)
        => f->best_effort_timestamp == AV_NOPTS_VALUE ? double.NaN : f->best_effort_timestamp * TimeBase - Zero;

    public virtual void Dispose()
    {
        if (Pkt != null) { var p = Pkt; av_packet_free(&p); Pkt = null; }
        if (Cur != null) { var p = Cur; av_frame_free(&p); Cur = null; }
        if (Ctx != null) { var p = Ctx; avcodec_free_context(&p); Ctx = null; }
        if (Fmt != null) { var p = Fmt; avformat_close_input(&p); Fmt = null; }
        GC.SuppressFinalize(this);
    }
    ~StreamReader() => Dispose();
}

public sealed unsafe class VideoReader : StreamReader
{
    AVFrame* _next;
    readonly Scaler _sws = new();
    double _curT = double.NaN, _nextT = double.NaN;
    bool _end;
    readonly double _frameDur;
    readonly int _rot;      // Grad im Uhrzeigersinn laut Datei
    readonly bool _image;
    /// <summary>Quellzeit des zuletzt gelieferten Bildes.</summary>
    public double Position => _curT;
    public bool IsImage => _image;
    /// <summary>Überspringt Bilder, auf die kein anderes aufbaut: schneller, dafür nicht bildgenau.</summary>
    public bool Fast { init { if (value) Ctx->skip_frame = AVDiscard.Nonref; } }

    public VideoReader(string path) : base(path, AVMediaType.Video)
    {
        _next = av_frame_alloc();
        _image = MediaProbe.IsImageFormat(Fmt, path);
        _rot = MediaProbe.Rotation(St, path, _image);
        double fps = av_guess_frame_rate(Fmt, St, null).D();
        _frameDur = fps > 0 ? 1 / fps : 0.04;
        // AVI kennt keine Anzeigezeiten: mit B-Frames erscheint alles um die Umsortierung verspätet
        if (path.EndsWith(".avi", StringComparison.OrdinalIgnoreCase) && Decode(_next))
        {
            double first = TimeOf(_next);
            if (first > 0 && first < 0.2) Zero += first;
            av_frame_unref(_next);
        }
    }

    void Promote() { var c = Cur; Cur = _next; _next = c; _curT = _nextT; _nextT = double.NaN; }

    bool Advance()
    {
        if (_end) return false;
        // _next -> Cur, dann neues _next dekodieren
        if (!double.IsNaN(_nextT)) Promote();
        av_frame_unref(_next);
        if (!Decode(_next)) { _end = true; return false; }
        double t = TimeOf(_next);
        if (double.IsNaN(t)) t = double.IsNaN(_curT) ? 0 : _curT + _frameDur;
        _nextT = t;
        return true;
    }

    void Restart(double t)
    {
        SeekTo(t);
        av_frame_unref(Cur); av_frame_unref(_next);
        _curT = _nextT = double.NaN; _end = false;
        Advance(); Advance();
        if (double.IsNaN(_curT) && !double.IsNaN(_nextT)) Promote();
    }

    /// <summary>Stellt das Bild ein, das zur Quellzeit t sichtbar ist.</summary>
    public bool Position_(double t, bool exact = true)
    {
        if (_image) { if (double.IsNaN(_curT)) Restart(0); return Cur->width > 0; }
        t = Math.Max(0, t) + 1e-4;
        if (!exact) { Restart(t); return Cur->width > 0; }
        bool backwards = !double.IsNaN(_curT) && t < _curT;
        if (double.IsNaN(_curT) || backwards || t > _curT + 1.5 && !_end)
        {
            Restart(t);
            // Manche Container springen zu weit: dann schrittweise früher ansetzen.
            for (double back = 1; (double.IsNaN(_curT) || _curT > t) && back < 40; back *= 3)
            {
                bool atZero = t - back <= 0;
                Restart(t - back);
                if (atZero) break;
            }
        }
        while (!double.IsNaN(_nextT) && _nextT <= t) { if (!Advance()) break; }
        return Cur->width > 0;
    }

    /// <summary>Liefert den Ausschnitt (0..1, in Anzeige-Ausrichtung) des Bildes zur Zeit t skaliert auf w x h.</summary>
    public Frame? GetFrame(double t, double cx, double cy, double cw, double ch, int w, int h, bool deinterlace = false, bool exact = true)
    {
        if (!Position_(t, exact)) return null;
        // Ausschnitt in die ungedrehte Quelle umrechnen
        (double x, double y, double rw, double rh) = _rot switch
        {
            90 => (cy, 1 - cx - cw, ch, cw),
            180 => (1 - cx - cw, 1 - cy - ch, cw, ch),
            270 => (1 - cy - ch, cx, ch, cw),
            _ => (cx, cy, cw, ch)
        };
        bool swap = _rot is 90 or 270;
        var f = Convert(x, y, rw, rh, swap ? h : w, swap ? w : h, deinterlace);
        if (_rot == 0) return f;
        var r = PixelOps.Rotate(f, _rot);
        f.Dispose();
        return r;
    }

    Frame Convert(double cx, double cy, double cw, double ch, int w, int h, bool deint)
    {
        var fmt = (AVPixelFormat)Cur->format;
        var desc = av_pix_fmt_desc_get(fmt);
        int sw = Cur->width, sh = Cur->height, lines = 1;
        if (deint && sh >= 200) { lines = 2; sh /= 2; }
        int ax = 1 << desc->log2_chroma_w, ay = 1 << desc->log2_chroma_h;
        int x0 = 0, y0 = 0, pw = sw, ph = sh;
        const ulong Pal = 2, Bitstream = 4;
        bool canCrop = (desc->flags & Bitstream) == 0;
        if (canCrop)
        {
            x0 = Math.Clamp((int)Math.Round(cx * sw / ax) * ax, 0, Math.Max(0, sw - ax));
            y0 = Math.Clamp((int)Math.Round(cy * sh / ay) * ay, 0, Math.Max(0, sh - ay));
            pw = Math.Clamp((int)Math.Round(cw * sw), 1, sw - x0);
            ph = Math.Clamp((int)Math.Round(ch * sh), 1, sh - y0);
        }
        var src = new byte*[4]; var strides = new int[4];
        for (int p = 0; p < 4; p++) { src[p] = (byte*)Cur->data[p]; strides[p] = Cur->linesize[p] * lines; }
        var seen = 0;
        for (int c = 0; c < desc->nb_components; c++)
        {
            var comp = desc->comp[c];
            int p = comp.plane;
            if ((seen & 1 << p) != 0 || src[p] == null) continue;
            seen |= 1 << p;
            if (p == 1 && (desc->flags & Pal) != 0) continue;
            bool chroma = c is 1 or 2 && p != 0;
            src[p] += (long)(chroma ? y0 >> desc->log2_chroma_h : y0) * strides[p] + (long)(chroma ? x0 >> desc->log2_chroma_w : x0) * comp.step;
        }
        bool down = pw > w * 1.5 || ph > h * 1.5;
        int flags = (down ? 0x20 : 0x2) | 0x40000; // AREA beim Verkleinern, sonst BILINEAR; ACCURATE_RND
        if (!_sws.Prepare(pw, ph, fmt, w, h, AVPixelFormat.Bgra, flags)) throw new MediaException("Bildformat wird nicht unterstützt");
        int cs = Cur->colorspace switch
        {
            AVColorSpace.Bt709 => 1,
            AVColorSpace.Bt470bg or AVColorSpace.Smpte170m => 5,
            AVColorSpace.Bt2020Ncl or AVColorSpace.Bt2020Cl => 9,
            _ => Cur->height >= 720 ? 1 : 5
        };
        int full = Cur->color_range == AVColorRange.Jpeg || fmt is AVPixelFormat.Yuvj420p or AVPixelFormat.Yuvj422p or AVPixelFormat.Yuvj444p ? 1 : 0;
        if (_image && Cur->colorspace == AVColorSpace.Unspecified) cs = 5;
        int* coef = sws_getCoefficients(cs);
        _sws.Colors(coef, full, coef, 1);
        var dst = Frame.Rent(w, h);
        fixed (byte* d = dst.Data)
            _sws.Run(src, strides, new byte*[] { d, null, null, null }, new[] { w * 4, 0, 0, 0 });
        dst.Opaque = (desc->flags & (1 << 7)) == 0 && (desc->flags & Pal) == 0;
        const ulong Rgb = 1 << 5; // aus YUV schreibt FFmpeg die Deckkraft schon selbst
        if (dst.Opaque && !(desc->nb_components == 3 && (desc->flags & Rgb) == 0)) PixelOps.SetOpaque(dst);
        return dst;
    }

    public override void Dispose()
    {
        if (_next != null) { var p = _next; av_frame_free(&p); _next = null; }
        _sws?.Dispose();
        base.Dispose();
    }
}

/// <summary>Liest Ton als 48 kHz Stereo mit samplegenauem Zugriff.</summary>
public sealed unsafe class AudioReader : StreamReader
{
    public const int Rate = 48000;
    SwrContext* _swr;
    int _swrRate, _swrCh; AVSampleFormat _swrFmt;
    float[] _buf = new float[Rate * 2 * 4];
    int _count;         // Samples (pro Kanal) im Puffer
    long _start;        // Position des ersten Puffersamples
    bool _end, _synced;
    public long BufferStart => _start;
    public long BufferEnd => _start + _count;

    public AudioReader(string path) : base(path, AVMediaType.Audio) { }

    /// <summary>Schreibt n Stereosamples ab Position pos nach dst (Stille außerhalb der Datei).</summary>
    public void Read(long pos, int n, float[] dst, int dstOffset = 0)
    {
        Array.Clear(dst, dstOffset, n * 2);
        long end = pos + n;
        if (pos < 0) { if (end <= 0) return; dstOffset += (int)-pos * 2; n = (int)end; pos = 0; }
        if (!_synced || pos < _start || pos > BufferEnd + Rate * 2) Reset(pos);
        while (BufferEnd < end && !_end)
        {
            // Alten Puffer verwerfen, aber eine Sekunde Rücklauf behalten
            long keepFrom = Math.Min(pos, BufferEnd) - Rate;
            if (keepFrom > _start + Rate)
            {
                int drop = (int)(keepFrom - _start);
                Array.Copy(_buf, drop * 2, _buf, 0, (_count - drop) * 2);
                _start += drop; _count -= drop;
            }
            Fill();
        }
        long a = Math.Max(pos, _start), b = Math.Min(end, BufferEnd);
        if (b > a) Array.Copy(_buf, (a - _start) * 2, dst, dstOffset + (a - pos) * 2, (b - a) * 2);
    }

    void Reset(long pos)
    {
        double t = (double)pos / Rate;
        for (double back = 0.15; ; back *= 8)
        {
            SeekTo(t - back);
            if (_swr != null) { var s = _swr; swr_free(&s); _swr = null; }
            _count = 0; _start = 0; _synced = false; _end = false;
            Fill();
            if (_end || _start <= pos || t - back <= 0) break;
        }
        if (_count == 0) _start = pos;
        _synced = true;
    }

    void Fill()
    {
        av_frame_unref(Cur);
        if (!Decode(Cur)) { Convert(null, 0); _end = true; return; }
        double t = TimeOf(Cur);
        if (_count == 0 && !_synced) { _start = double.IsNaN(t) ? 0 : (long)Math.Round(t * Rate); _synced = true; }
        else if (!double.IsNaN(t))
        {
            // Lücken in der Datei mit Stille füllen, damit der Ton synchron bleibt
            long gap = (long)Math.Round(t * Rate) - BufferEnd - (_swr != null ? swr_get_delay(_swr, Rate) : 0);
            if (gap > Rate / 20 && gap < Rate * 600L)
            {
                Ensure((int)gap);
                Array.Clear(_buf, _count * 2, (int)gap * 2);
                _count += (int)gap;
            }
        }
        Convert(Cur, Cur->nb_samples);
    }

    void Convert(AVFrame* f, int samples)
    {
        if (f != null)
        {
            int ch = f->ch_layout.nb_channels;
            if (_swr == null || _swrRate != f->sample_rate || _swrCh != ch || _swrFmt != (AVSampleFormat)f->format)
            {
                if (_swr != null) { var o = _swr; swr_free(&o); _swr = null; }
                AVChannelLayout outL, inL = f->ch_layout;
                av_channel_layout_default(&outL, 2);
                if (inL.order == AVChannelOrder.Unspec) av_channel_layout_default(&inL, ch);
                SwrContext* s = null;
                Ff.Check(swr_alloc_set_opts2(&s, &outL, AVSampleFormat.Flt, Rate, &inL, (AVSampleFormat)f->format, f->sample_rate, 0, null), "Resampler");
                Ff.Check(swr_init(s), "Resampler");
                _swr = s; _swrRate = f->sample_rate; _swrCh = ch; _swrFmt = (AVSampleFormat)f->format;
            }
        }
        if (_swr == null) return;
        int max = (int)(swr_get_delay(_swr, Rate) + (long)samples * Rate / Math.Max(1, _swrRate) + 64);
        Ensure(max);
        fixed (float* p = &_buf[_count * 2])
        {
            byte* o = (byte*)p;
            int got = swr_convert(_swr, &o, max, f == null ? null : f->extended_data, samples);
            if (got > 0) _count += got;
        }
    }

    void Ensure(int more)
    {
        if ((_count + more + 1) * 2 > _buf.Length) Array.Resize(ref _buf, Math.Max(_buf.Length * 2, (_count + more + 1) * 2));
    }

    public override void Dispose()
    {
        if (_swr != null) { var s = _swr; swr_free(&s); _swr = null; }
        base.Dispose();
    }
}

public static unsafe class MediaProbe
{
    public static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".tif", ".tiff" };
    public static readonly string[] VideoExt = { ".mp4", ".mov", ".m4v", ".mkv", ".avi", ".mpg", ".mpeg", ".mts", ".m2ts", ".ts", ".wmv", ".webm", ".flv", ".3gp", ".vob", ".dv", ".ogv", ".gif", ".mxf" };
    public static readonly string[] AudioExt = { ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".opus", ".wma", ".aif", ".aiff", ".ac3" };
    public static bool IsSupported(string p)
    {
        var e = System.IO.Path.GetExtension(p).ToLowerInvariant();
        return ImageExt.Contains(e) || VideoExt.Contains(e) || AudioExt.Contains(e);
    }

    internal static int BestStream(AVFormatContext* f, AVMediaType type)
    {
        int i = av_find_best_stream(f, type, -1, -1, null, 0);
        // Albumcover in Musikdateien sind kein Video
        return i >= 0 && type == AVMediaType.Video && (f->streams[i]->disposition & AV_DISPOSITION_ATTACHED_PIC) != 0 ? -1 : i;
    }

    internal static bool IsImageFormat(AVFormatContext* f, string path)
        => ImageExt.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

    internal static int Rotation(AVStream* st, string path, bool image)
    {
        if (image) return ExifRotation(path);
        var par = st->codecpar;
        for (int i = 0; i < par->nb_coded_side_data; i++)
        {
            var sd = par->coded_side_data[i];
            if (sd.type != AVPacketSideDataType.Displaymatrix || sd.size < 36) continue;
            int* m = (int*)sd.data;
            int deg = (int)Math.Round(Math.Atan2(m[1], m[0]) * 180 / Math.PI / 90) * 90;
            return (deg % 360 + 360) % 360;
        }
        return 0;
    }

    static int ExifRotation(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var b = new byte[Math.Min(fs.Length, 128 * 1024)];
            int len = fs.ReadAtLeast(b, b.Length, false);
            if (len < 20 || b[0] != 0xFF || b[1] != 0xD8) return 0;
            int p = 2;
            while (p + 10 < len && b[p] == 0xFF)
            {
                int size = b[p + 2] << 8 | b[p + 3];
                if (b[p + 1] == 0xE1 && b[p + 4] == 'E' && b[p + 5] == 'x')
                {
                    int t = p + 10; bool le = b[t] == 'I';
                    int U16(int o) => le ? b[o] | b[o + 1] << 8 : b[o] << 8 | b[o + 1];
                    int U32(int o) => le ? U16(o) | U16(o + 2) << 16 : U16(o) << 16 | U16(o + 2);
                    int ifd = t + U32(t + 4), n = U16(ifd);
                    for (int i = 0; i < n; i++)
                        if (U16(ifd + 2 + i * 12) == 0x112)
                            return U16(ifd + 2 + i * 12 + 8) switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
                    return 0;
                }
                p += 2 + size;
            }
        }
        catch (Exception e) when (e is IOException or IndexOutOfRangeException or UnauthorizedAccessException) { }
        return 0;
    }

    /// <summary>Datum aus dem Dateinamen. Es geht vor, denn beim Umwandeln entstehen neue Dateidaten.</summary>
    public static DateTime TakenFromName(string path, DateTime other)
    {
        var n = System.IO.Path.GetFileNameWithoutExtension(path); int I(System.Text.RegularExpressions.Group g) => g.Success ? int.Parse(g.ValueSpan) : 0;
        var m = System.Text.RegularExpressions.Regex.Match(n, @"(?<!\d)((?:19|20)\d\d)[-_. ]?(0[1-9]|1[0-2])[-_. ]?(0[1-9]|[12]\d|3[01])(?:(?!\d)(?:[ ,_T-]{1,3}([01]\d|2[0-3])[-_.:h]?([0-5]\d)(?:[-_.:m]?([0-5]\d))?)?)?(?!\d)");
        if (m.Success && I(m.Groups[3]) <= DateTime.DaysInMonth(I(m.Groups[1]), I(m.Groups[2]))) return new(I(m.Groups[1]), I(m.Groups[2]), I(m.Groups[3]), I(m.Groups[4]), I(m.Groups[5]), I(m.Groups[6]));
        m = System.Text.RegularExpressions.Regex.Match(n, @"(?<!\d)((?:19|20)\d\d)(?:[-_. ](0[1-9]|1[0-2]))?(?!\d)"); if (!m.Success) return other;
        int y = I(m.Groups[1]), mo = I(m.Groups[2]); return other.Year == y && (mo == 0 || other.Month == mo) ? other : new(y, Math.Max(1, mo), 1);
    }

    public static MediaInfo Probe(string path)
    {
        Ff.Init();
        AVFormatContext* f = null;
        Ff.Check(avformat_open_input(&f, path, null, null), "Datei kann nicht geöffnet werden");
        try
        {
            Ff.Check(avformat_find_stream_info(f, null), "Datei kann nicht gelesen werden");
            var m = new MediaInfo { Path = path };
            int v = BestStream(f, AVMediaType.Video), a = BestStream(f, AVMediaType.Audio);
            m.IsImage = v >= 0 && IsImageFormat(f, path);
            double dur = f->duration != AV_NOPTS_VALUE ? f->duration / 1e6 : 0;
            if (v >= 0)
            {
                var st = f->streams[v];
                m.HasVideo = true;
                m.VideoCodec = avcodec_get_name(st->codecpar->codec_id);
                double sar = av_guess_sample_aspect_ratio(f, st, null).D(); if (sar <= 0) sar = 1;
                int w = (int)Math.Round(st->codecpar->width * sar), h = st->codecpar->height;
                if (w <= 0 || h <= 0) throw new MediaException("Videostream ohne Bildgröße");
                (m.Width, m.Height) = Rotation(st, path, m.IsImage) is 90 or 270 ? (h, w) : (w, h);
                var r = av_guess_frame_rate(f, st, null);
                if (r.Num > 0 && r.Den > 0 && r.D() <= 240) { m.FpsNum = r.Num; m.FpsDen = r.Den; } else { m.FpsNum = 25; m.FpsDen = 1; }
            }
            if (a >= 0 && !m.IsImage)
            {
                var par = f->streams[a]->codecpar;
                m.HasAudio = par->sample_rate > 0; m.AudioCodec = avcodec_get_name(par->codec_id);
                m.AudioRate = par->sample_rate; m.AudioChannels = par->ch_layout.nb_channels;
            }
            var made = av_dict_get(f->metadata, "creation_time", null, 0);
            m.Taken = TakenFromName(path, made != null && DateTime.TryParse(System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)made->value), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var when) && when.Year > 1990 ? when : File.GetLastWriteTime(path));
            if (!m.HasVideo && !m.HasAudio) throw new MediaException("Weder Bild noch Ton gefunden");
            if (!m.IsImage)
            {
                if (dur <= 0)
                    for (int i = 0; i < f->nb_streams; i++)
                    {
                        var s = f->streams[i];
                        if (s->duration != AV_NOPTS_VALUE && s->duration > 0) dur = Math.Max(dur, s->duration * s->time_base.D());
                    }
                if (dur <= 0) throw new MediaException("Länge der Datei ist unbekannt");
                m.Duration = dur;
            }
            return m;
        }
        finally { avformat_close_input(&f); }
    }
}
