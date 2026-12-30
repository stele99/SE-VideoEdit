using Sdcb.FFmpeg.Raw;
using static Sdcb.FFmpeg.Raw.ffmpeg;

namespace SEVideo.Core;

/// <summary>Rechnet Bildgröße und Farbformat um, bei großen Bildern auf mehreren Kernen. Das Ergebnis ist dasselbe wie mit einem.</summary>
sealed unsafe class Scaler : IDisposable
{
    SwsContext* _c; AVFrame* _src = av_frame_alloc(), _dst = av_frame_alloc(); (int, int, AVPixelFormat, int, int, AVPixelFormat, int) _key;
    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])] static void Keep(void* o, byte* d) { } // Speicher gehört dem Aufrufer

    /// <summary>False, wenn FFmpeg das Format nicht umrechnen kann.</summary>
    public bool Prepare(int sw, int sh, AVPixelFormat sf, int dw, int dh, AVPixelFormat df, int flags)
    {
        var key = (sw, sh, sf, dw, dh, df, flags); if (_c != null && key == _key) return true;
        if (_c != null) { sws_freeContext(_c); _c = null; }
        var c = sws_alloc_context(); 
        // FFmpeg schreibt bei krummen Breiten etwas über das Zeilenende hinaus; mit mehreren Kernen träfe das fertige Nachbarzeilen
        int threads = dw % 32 == 0 && Math.Max((long)sw * sh, (long)dw * dh) >= 640 * 480 ? Math.Clamp(Environment.ProcessorCount / 4, 1, 4) : 1;
        foreach (var (n, v) in new (string, long)[] { ("srcw", sw), ("srch", sh), ("src_format", (int)sf), ("dstw", dw), ("dsth", dh), ("dst_format", (int)df), ("sws_flags", flags), ("threads", threads) }) av_opt_set_int(c, n, v, 0);
        if (sws_init_context(c, null, null) < 0) { sws_freeContext(c); return false; }
        _c = c; _key = key; return true;
    }

    public void Colors(int* from, int fullFrom, int* to, int fullTo) => sws_setColorspaceDetails(_c, from, fullFrom, to, fullTo, 0, 1 << 16, 1 << 16);

    static readonly av_buffer_create_free_func Free = new() { Pointer = (IntPtr)(delegate* unmanaged[Cdecl]<void*, byte*, void>)&Keep };
    static void Wrap(AVFrame* f, byte*[] data, int[] stride, int w, int h, AVPixelFormat fmt)
    {
        av_frame_unref(f); f->width = w; f->height = h; f->format = (int)fmt;
        for (int i = 0; i < 4; i++) { f->data[i] = (IntPtr)data[i]; f->linesize[i] = stride[i]; }
        f->buf[0] = (IntPtr)av_buffer_create(data[0], 1, Free, null, 0); // ohne Puffer würde FFmpeg das Bild kopieren
    }

    public void Run(byte*[] src, int[] srcStride, byte*[] dst, int[] dstStride)
    {
        var (sw, sh, sf, dw, dh, df, _) = _key;
        Wrap(_src, src, srcStride, sw, sh, sf); Wrap(_dst, dst, dstStride, dw, dh, df);
        int r = sws_scale_frame(_c, _dst, _src); av_frame_unref(_src); av_frame_unref(_dst);
        Ff.Check(r, "Bild umrechnen");
    }

    public void Dispose()
    {
        if (_c != null) { sws_freeContext(_c); _c = null; }
        if (_src != null) { var f = _src; av_frame_free(&f); _src = null; }
        if (_dst != null) { var f = _dst; av_frame_free(&f); _dst = null; }
    }
}
