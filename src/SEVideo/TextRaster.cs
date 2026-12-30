using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SEVideo.Core;

namespace SEVideo;

/// <summary>Setzt Text mit WPF. Gerechnet wird in 1080er-Einheiten, damit Umbruch und Lage in Vorschau und Export gleich sind.</summary>
public sealed class TextRaster : ITextRaster
{
    readonly Dispatcher _d;
    readonly Dictionary<string, (Frame? F, long Used)> _cache = new(); long _tick, _bytes;
    readonly Dictionary<string, (double, double, double, double)> _bounds = new();

    public TextRaster()
    {
        using var ready = new ManualResetEventSlim(); Dispatcher? d = null;
        var t = new Thread(() => { d = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true, Name = "Text" };
        t.SetApartmentState(ApartmentState.STA); t.Start(); ready.Wait(); _d = d!;
    }

    static string Key(TextSpec s) => string.Join("\u0001", s.Kind, s.Text, s.Font, s.Size, s.Bold, s.Italic, s.Color, s.Outline, s.OutlineColor, s.Shadow, s.BoxColor, s.BoxOpacity, s.Align, s.VAlign, s.LineHeight);
    static Color C(string s, double op = 1) { var (r, g, b) = PixelOps.ParseColor(s); return Color.FromArgb((byte)Math.Round(255 * Math.Clamp(op, 0, 1)), r, g, b); }
    static double Unit(int w, int h) => Math.Min(w, h) / 1080.0;

    /// <summary>Gesetzter Text samt Ursprung und Textkasten in 1080er-Einheiten.</summary>
    static (FormattedText F, Point At, Rect Box) Lay(TextSpec s, int w, int h)
    {
        double k = Unit(w, h), rw = w / k, rh = h / k, mx = rw * .05, my = rh * .06, tw = rw - 2 * mx, size = Math.Clamp(s.Size, 4, 1500);
        var f = new FormattedText(s.Text.Replace("\r", ""), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new(new FontFamily(s.Font), s.Italic ? FontStyles.Italic : FontStyles.Normal, s.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, new SolidColorBrush(C(s.Color)), null, TextFormattingMode.Ideal, 1)
        { MaxTextWidth = tw, LineHeight = Math.Max(1, size * s.LineHeight), TextAlignment = s.Align switch { 0 => TextAlignment.Left, 2 => TextAlignment.Right, _ => TextAlignment.Center } };
        double y = s.Kind == TextKind.Roll ? 0 : s.VAlign switch { 0 => my, 2 => rh - my - f.Height, _ => (rh - f.Height) / 2 }, wd = Math.Max(1, f.Width), x = s.Align switch { 0 => mx, 2 => mx + tw - wd, _ => mx + (tw - wd) / 2 };
        return (f, new(mx, y), new(x, y, wd, Math.Max(1, f.Height)));
    }

    public (double X, double Y, double W, double H) Bounds(TextSpec s, int w, int h) => _d.Invoke(() =>
    {
        string key = Key(s) + $"\u0002{w}x{h}"; if (_bounds.TryGetValue(key, out var b)) return b;
        double k = Unit(w, h); var r = Lay(s, w, h).Box; if (_bounds.Count > 500) _bounds.Clear();
        return _bounds[key] = (r.X * k, r.Y * k, r.Width * k, r.Height * k);
    });

    public Frame? Tile(TextSpec s, int w, int h, int tile, int chars) => _d.Invoke(() =>
    {
        string key = Key(s) + $"\u0002{w}x{h}:{tile}:{chars}";
        if (_cache.TryGetValue(key, out var hit)) { _cache[key] = (hit.F, ++_tick); return hit.F; }
        var f = Draw(s, w, h, tile, chars); _cache[key] = (f, ++_tick); _bytes += (long)w * h * 4;
        while (_bytes > 200_000_000 && _cache.Count > 3) { var old = _cache.MinBy(x => x.Value.Used); _cache.Remove(old.Key); _bytes -= (long)old.Value.F!.W * old.Value.F.H * 4; }
        return f;
    });

    static Frame Draw(TextSpec s, int w, int h, int tile, int chars)
    {
        double k = Unit(w, h); var (f, at, box) = Lay(s, w, h); var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(0, -(double)tile * h)); dc.PushTransform(new ScaleTransform(k, k));
            if (s.BoxOpacity > 0) { double p = s.Size * .3; dc.DrawRoundedRectangle(new SolidColorBrush(C(s.BoxColor, s.BoxOpacity / 100)), null, new(box.X - p, box.Y - p * .45, box.Width + 2 * p, box.Height + p * .9), s.Size * .08, s.Size * .08); }
            if (chars >= 0) dc.PushClip(f.BuildHighlightGeometry(at, 0, Math.Min(chars, s.Text.Replace("\r", "").Length)) ?? Geometry.Empty);
            if (s.Shadow || s.Outline > 0)
            {
                var g = f.BuildGeometry(at);
                if (s.Shadow) { double o = s.Size * .035; dc.PushTransform(new TranslateTransform(o, o)); foreach (double q in new[] { .14, .09, .04, 0 }) dc.DrawGeometry(q == 0 ? new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)) : null, q == 0 ? null : new Pen(new SolidColorBrush(Color.FromArgb(34, 0, 0, 0)), s.Size * q + s.Outline * 2) { LineJoin = PenLineJoin.Round }, g); dc.Pop(); }
                if (s.Outline > 0) dc.DrawGeometry(null, new Pen(new SolidColorBrush(C(s.OutlineColor)), s.Outline * 2) { LineJoin = PenLineJoin.Round }, g);
            }
            dc.DrawText(f, at);
        }
        var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(v);
        var r = Frame.Rent(w, h); r.Opaque = false; b.CopyPixels(new Int32Rect(0, 0, w, h), r.Data, r.Stride, 0); return r;
    }
}
