using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SEVideo.Core;

namespace SEVideo;

/// <summary>Timeline mit Spurköpfen, Lineal, Clips und Abspielposition.</summary>
public sealed class Timeline : Grid
{
    public const double RulerH = 38, HeaderW = 232, TitleH = 15;
    readonly MainWindow _w;
    readonly Canvas _heads = new() { ClipToBounds = true, Background = B("#1B1B1B") };
    readonly StackPanel _headStack = new();
    readonly Lanes _lanes; readonly Ruler _ruler; readonly Overlay _over;
    readonly ScrollBar _h = new() { Orientation = Orientation.Horizontal }, _v = new() { Orientation = Orientation.Vertical };
    readonly TextBlock _tc = new() { FontSize = 19, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) };
    readonly Dictionary<int, double> _heights = new();
    readonly DispatcherTimer _auto = new() { Interval = TimeSpan.FromMilliseconds(30) };
    bool _sync;

    public double Pps { get; private set; } = 14.4;
    public double ScrollX { get; private set; }
    public double ScrollY { get; private set; }
    public new double Cursor { get; private set; }
    public bool Snap { get; set; } = true;
    public bool Ripple { get; set; }
    public bool IgnoreGroups { get; set; }
    internal Doc Doc => _w.Doc;
    internal Project P => _w.Doc.P;
    internal MainWindow Win => _w;
    internal double LanesWidth => _lanes.ActualWidth;
    internal FrameworkElement LanesElement => _lanes;

    static readonly Dictionary<string, SolidColorBrush> _brushes = new();
    internal static SolidColorBrush B(string c)
    {
        if (_brushes.TryGetValue(c, out var b)) return b;
        b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze();
        return _brushes[c] = b;
    }
    internal static Pen MakePen(Brush b, double w = 1) { var p = new Pen(b, w); p.Freeze(); return p; }

    public Timeline(MainWindow w)
    {
        _w = w;
        Background = B("#141414");
        ColumnDefinitions.Add(new() { Width = new(HeaderW) }); ColumnDefinitions.Add(new()); ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        RowDefinitions.Add(new() { Height = new(RulerH) }); RowDefinitions.Add(new()); RowDefinitions.Add(new() { Height = GridLength.Auto });
        _lanes = new(this); _ruler = new(this); _over = new(this);
        var tcBox = new Border { Background = B("#1F1F1F"), Child = _tc };
        _heads.Children.Add(_headStack); _headStack.Width = HeaderW;
        Put(tcBox, 0, 0); Put(_ruler, 0, 1); Put(_heads, 1, 0); Put(_lanes, 1, 1); Put(_over, 0, 1); SetRowSpan(_over, 2); Put(_h, 2, 1); Put(_v, 1, 2);
        _h.ValueChanged += (_, e) => { if (!_sync) { ScrollX = e.NewValue; Redraw(); } };
        _v.ValueChanged += (_, e) => { if (!_sync) { ScrollY = e.NewValue; Redraw(); } };
        _lanes.SizeChanged += (_, _) => Redraw();
        _heads.MouseWheel += (_, e) => { SetScrollY(ScrollY - e.Delta / 2.0); e.Handled = true; };
        _heads.ContextMenuOpening += (_, e) => { if (e.OriginalSource == _heads) { _heads.ContextMenu = _w.TrackMenu(null); } };
        _heads.ContextMenu = new();
        _auto.Tick += (_, _) => _lanes.AutoScroll();
    }
    void Put(UIElement e, int r, int c) { SetRow(e, r); SetColumn(e, c); Children.Add(e); }

    public double TimeAt(double x) => (x + ScrollX) / Pps;
    public double XOf(double t) => t * Pps - ScrollX;
    internal double HeightOf(Track t) => _heights.TryGetValue(t.Id, out double h) ? h : 72;
    internal void SetHeight(Track t, double h) { _heights[t.Id] = Math.Clamp(h, 46, 300); Rebuild(); }
    internal IEnumerable<(Track T, double Y, double H)> Rows()
    {
        double y = -ScrollY;
        foreach (var t in P.Tracks) { double h = HeightOf(t); yield return (t, y, h); y += h; }
    }
    internal Track? TrackAt(double y) { foreach (var r in Rows()) if (y >= r.Y && y < r.Y + r.H) return r.T; return null; }

    /// <summary>Projekt hat sich geändert.</summary>
    public void Rebuild()
    {
        // Spurköpfe nur neu aufbauen, wenn sich die Spurliste ändert; sonst Werte auffrischen
        var heads = _headStack.Children.OfType<TrackHeader>().ToList();
        if (!heads.Select(h => h.TrackId).SequenceEqual(P.Tracks.Select(t => t.Id)))
        {
            _headStack.Children.Clear();
            int v = 0, a = 0;
            foreach (var t in P.Tracks) _headStack.Children.Add(new TrackHeader(this, t.Id, t.Kind, t.Kind == TrackKind.Video ? ++v : ++a));
            heads = _headStack.Children.OfType<TrackHeader>().ToList();
        }
        foreach (var h in heads) h.Refresh();
        Redraw();
    }

    public void Redraw()
    {
        double w = _lanes.ActualWidth, h = _lanes.ActualHeight;
        if (w <= 0) return;
        _sync = true;
        double total = Math.Max(P.Length + 60, P.Length * 1.15) * Pps, tall = P.Tracks.Sum(HeightOf) + 40;
        _h.Maximum = Math.Max(0, Math.Max(total - w, ScrollX)); _h.ViewportSize = w; _h.LargeChange = w * .8; _h.SmallChange = 40; _h.Value = ScrollX;
        _v.Maximum = Math.Max(0, tall - h); _v.ViewportSize = h; _v.LargeChange = h * .8; _v.SmallChange = 20;
        ScrollY = Math.Min(ScrollY, _v.Maximum); _v.Value = ScrollY;
        _sync = false;
        Canvas.SetTop(_headStack, -ScrollY);
        _lanes.InvalidateVisual(); _ruler.InvalidateVisual(); _over.InvalidateVisual();
        _tc.Text = Fmt.Tc(P, Cursor);
    }

    public void RedrawLanes() => _lanes.InvalidateVisual();

    public void SetCursor(double t, bool follow = false)
    {
        Cursor = t;
        _tc.Text = Fmt.Tc(P, t);
        if (follow)
        {
            double x = XOf(t), w = _lanes.ActualWidth;
            if (w > 0 && (x < 0 || x > w - 20)) { ScrollX = Math.Max(0, t * Pps - (x < 0 ? w * .3 : 30)); Redraw(); return; }
        }
        _over.InvalidateVisual();
    }

    /// <summary>Holt einen Clip senkrecht und waagerecht ins Bild.</summary>
    public void Reveal(int id)
    {
        if (P.Find(id) is not { } c || P.TrackOf(id) is not { } t) return; var r = Rows().First(x => x.T == t);
        if (r.Y < 0) SetScrollY(ScrollY + r.Y); else if (r.Y + r.H > _lanes.ActualHeight) SetScrollY(ScrollY + r.Y + r.H - _lanes.ActualHeight);
        double x = XOf(c.Start); if (x < 0 || x > _lanes.ActualWidth - 40) SetScrollX(ScrollX + x - _lanes.ActualWidth * .3);
    }
    public void SetScrollX(double v) { ScrollX = Math.Max(0, v); Redraw(); }
    public void SetScrollY(double v) { ScrollY = Math.Clamp(v, 0, _v.Maximum); Redraw(); }

    public void Zoom(double factor, double? atX = null)
    {
        double w = _lanes.ActualWidth, x = atX ?? (XOf(Cursor) is var cx && cx >= 0 && cx <= w ? cx : w / 2), t = TimeAt(x);
        Pps = Math.Clamp(Pps * factor, 0.05, 40 * P.Settings.Fps);
        ScrollX = Math.Max(0, t * Pps - x);
        Redraw();
    }
    public void ZoomAll()
    {
        double w = _lanes.ActualWidth; if (w <= 0) w = 1200;
        Pps = Math.Clamp(w * .94 / Math.Max(2, P.Length), 0.05, 40 * P.Settings.Fps);
        ScrollX = 0; Redraw();
    }

    /// <summary>Rastet t an Clipkanten, Cursor, Bereich und Nullpunkt ein, sofern „Haften“ aktiv ist.</summary>
    internal double SnapTime(double t, HashSet<int> except, bool withCursor, out double? line)
    {
        line = null;
        if (Snap == Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return t;
        double best = 10 / Pps, res = t;
        void Try(double c) { double d = Math.Abs(c - t); if (d < best) { best = d; res = c; } }
        Try(0);
        if (withCursor) Try(P.Quant(Cursor));
        if (P.HasRange) { Try(P.RangeStart); Try(P.RangeEnd); }
        foreach (var c in (Doc.LiveBase ?? P).AllClips) if (!except.Contains(c.Id)) { Try(c.Start); Try(c.End); }
        foreach (var m in P.Markers) Try(m.Time);
        if (res != t || best == 0) line = res;
        return res;
    }

    internal void Hint(string? text, Point at, double? snapLine) { _over.Text = text; _over.At = at; _over.SnapLine = snapLine; _over.InvalidateVisual(); }
    internal Rect? Band { get => _over.Band; set { _over.Band = value; _over.InvalidateVisual(); } }
    internal void AutoTimer(bool on) { if (on) _auto.Start(); else _auto.Stop(); }

    // Für Bedienung und Oberflächentests
    internal void Down(Point p, ModifierKeys m = 0, int clicks = 1) => _lanes.Down(p, m, clicks);
    internal void Move(Point p) => _lanes.Move(p);
    internal void Up(Point p) => _lanes.Up(p);
    internal void RulerDown(Point p, int clicks = 1) => _ruler.Down(p, clicks);
    internal void RulerMove(Point p) => _ruler.Move(p);
    internal void RulerUp() => _ruler.Up();
    public void CancelDrag() => _lanes.Cancel();
    internal bool Dragging => _lanes.Active;
}

sealed class Ruler(Timeline t) : FrameworkElement
{
    static readonly double[] Steps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1200, 1800, 3600, 7200 };
    enum Mode { None, Scrub, Range }
    Mode _mode; double _from;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w <= 0) return;
        dc.PushClip(new RectangleGeometry(new(0, 0, w, h)));
        dc.DrawRectangle(Timeline.B("#1F1F1F"), null, new(0, 0, w, h));
        dc.DrawRectangle(Timeline.B("#191919"), null, new(0, 0, w, 13));
        var p = t.P;
        if (p.HasRange)
        {
            double a = t.XOf(p.RangeStart), b = t.XOf(p.RangeEnd);
            dc.DrawRectangle(Timeline.B("#1E7FE0"), null, new(a, 3, Math.Max(1, b - a), 7));
            dc.DrawGeometry(Timeline.B("#F5D90A"), null, Tri(a, true)); dc.DrawGeometry(Timeline.B("#F5D90A"), null, Tri(b, false));
        }
        double fps = p.Settings.Fps, step = 0;
        foreach (double f in new[] { 1, 2, 5, 10 }) if (f < fps && f / fps * t.Pps >= 84) { step = f / fps; break; }
        if (step == 0) step = Steps.FirstOrDefault(s => s * t.Pps >= 84); if (step == 0) step = 14400;
        var pen = Timeline.MakePen(Timeline.B("#8A8A8A")); var minor = Timeline.MakePen(Timeline.B("#555555"));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (long i = Math.Max(0, (long)(t.TimeAt(0) / step)); i * step * t.Pps - t.ScrollX < w; i++)
        {
            double x = Math.Round(t.XOf(i * step)) + .5;
            dc.DrawLine(pen, new(x, 16), new(x, h));
            for (int k = 1; k < 10; k++) { double mx = Math.Round(t.XOf((i + k / 10.0) * step)) + .5; dc.DrawLine(minor, new(mx, h - (k == 5 ? 7 : 4)), new(mx, h)); }
            dc.DrawText(new FormattedText(Fmt.Tc(p, i * step), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new("Segoe UI"), 10, Timeline.B("#C8C8C8"), dpi), new(x + 3, 15));
        }
        foreach (var m in p.Markers)
        {
            double x = Math.Round(t.XOf(m.Time)) + .5; if (x < -200 || x > w) continue;
            var f = new FormattedText(m.Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new("Segoe UI"), 10, Brushes.White, dpi);
            dc.DrawRectangle(Timeline.B("#D9822B"), null, new(x, 0, m.Name == "" ? 7 : f.Width + 8, 12.5)); dc.DrawLine(Timeline.MakePen(Timeline.B("#D9822B")), new(x, 0), new(x, h)); dc.DrawText(f, new(x + 4, -1));
        }
        dc.Pop();
    }
    /// <summary>Marker unter der Maus (nur im oberen Streifen).</summary>
    internal Marker? MarkerAt(Point p) => p.Y > 13 ? null : t.P.Markers.LastOrDefault(m => p.X >= t.XOf(m.Time) - 3 && p.X <= t.XOf(m.Time) + Math.Max(9, m.Name.Length * 6 + 8));
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        var m = MarkerAt(e.GetPosition(this)); double at = Math.Max(0, t.P.Quant(t.TimeAt(e.GetPosition(this).X))); ContextMenu = m != null ? t.Win.MarkerMenu(m) : t.Win.RulerMenu(at);
    }
    static Geometry Tri(double x, bool right)
    {
        var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new(x, 1), true, true); c.LineTo(new(x + (right ? 8 : -8), 1), true, false); c.LineTo(new(x, 11), true, false); }
        g.Freeze(); return g;
    }

    public void Down(Point p, int clicks)
    {
        double time = Math.Max(0, t.P.Quant(t.TimeAt(p.X)));
        if (MarkerAt(p) is { } mk) { if (clicks == 2) t.Win.RenameMarker(mk); else t.Win.SeekTo(mk.Time); return; }
        if (p.Y < 13)
        {
            if (clicks == 2) { t.Doc.Edit("Bereich entfernen", x => x.RangeStart = x.RangeEnd = 0); return; }
            _mode = Mode.Range; t.Doc.BeginLive();
            var pr = t.P;
            // Vorhandene Grenze anfassen, sonst neuen Bereich aufziehen
            _from = pr.HasRange && Math.Abs(t.XOf(pr.RangeStart) - p.X) < 8 ? pr.RangeEnd : pr.HasRange && Math.Abs(t.XOf(pr.RangeEnd) - p.X) < 8 ? pr.RangeStart : t.SnapTime(time, new(), true, out _);
        }
        else { _mode = Mode.Scrub; t.Win.SeekTo(time); }
    }
    public void Move(Point p)
    {
        if (_mode == Mode.None) { Cursor = p.Y < 13 ? Cursors.SizeWE : Cursors.Arrow; return; }
        double time = Math.Max(0, t.P.Quant(t.TimeAt(p.X)));
        if (_mode == Mode.Scrub) { t.Win.SeekTo(time); return; }
        time = t.P.Quant(t.SnapTime(time, new(), true, out _));
        t.Doc.Live(x => { x.RangeStart = Math.Min(_from, time); x.RangeEnd = Math.Max(_from, time); });
    }
    public void Up()
    {
        if (_mode == Mode.Range)
        {
            var b = t.Doc.LiveBase!;
            if (b.RangeStart == t.P.RangeStart && b.RangeEnd == t.P.RangeEnd) t.Doc.CancelLive(); else t.Doc.CommitLive("Bereich setzen");
        }
        _mode = Mode.None;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); Down(e.GetPosition(this), e.ClickCount); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) => Move(e.GetPosition(this));
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) => Up();
    protected override void OnMouseWheel(MouseWheelEventArgs e) => t.Zoom(e.Delta > 0 ? 1.25 : .8, e.GetPosition(this).X);
}

sealed class Overlay : FrameworkElement
{
    readonly Timeline _t;
    public string? Text; public Point At; public double? SnapLine; public Rect? Band;
    static readonly Pen Play = Timeline.MakePen(Timeline.B("#F0603C")), SnapPen = Timeline.MakePen(Timeline.B("#3FD0FF"), 1.5), BandPen = Timeline.MakePen(Brushes.White);
    public Overlay(Timeline t) { _t = t; IsHitTestVisible = false; ClipToBounds = true; }
    protected override void OnRender(DrawingContext dc)
    {
        double h = ActualHeight, w = ActualWidth;
        if (SnapLine is { } s) { double sx = Math.Round(_t.XOf(s)) + .5; dc.DrawLine(SnapPen, new(sx, Timeline.RulerH), new(sx, h)); }
        double x = Math.Round(_t.XOf(_t.Cursor)) + .5;
        if (x >= 0 && x <= w)
        {
            dc.DrawLine(Play, new(x, 14), new(x, h));
            var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new(x - 5, 15), true, true); c.LineTo(new(x + 5, 15), true, false); c.LineTo(new(x + 5, 21), true, false); c.LineTo(new(x, 27), true, false); c.LineTo(new(x - 5, 21), true, false); }
            dc.DrawGeometry(Brushes.White, null, g);
        }
        if (Band is { } b) { b.Offset(0, Timeline.RulerH); dc.DrawRectangle(Timeline.B("#301E7FE0"), BandPen, b); }
        if (Text != null)
        {
            var f = new FormattedText(Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new("Segoe UI"), 12, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double tx = Math.Clamp(At.X + 14, 0, Math.Max(0, w - f.Width - 12)), ty = Math.Clamp(At.Y + Timeline.RulerH - 28, 0, Math.Max(0, h - f.Height - 6));
            dc.DrawRoundedRectangle(Timeline.B("#E6202020"), Timeline.MakePen(Timeline.B("#707070")), new(tx, ty, f.Width + 12, f.Height + 6), 3, 3);
            dc.DrawText(f, new(tx + 6, ty + 3));
        }
    }
}

sealed class Lanes : FrameworkElement
{
    enum Zone { None, Body, Left, Right, FadeIn, FadeOut, Gain, Point, Crop, Fx, Menu }
    enum Mode { None, Press, Move, Left, Right, FadeIn, FadeOut, Gain, Point, Stretch, Band, Pan }
    readonly Timeline _t;
    Mode _mode; Zone _zone; int _point; Clip? _clip; Point _down, _last; double _downTime, _panX, _panY; HashSet<int> _ids = new(); bool _wasSelected, _ctrl, _alone, _range; int _anchor; HashSet<int> _custom = new(); HashSet<int> _bandBase = new();
    /// <summary>Gruppen gerade nicht beachten: Schalter „Gruppen“ aus oder Alt gedrückt.</summary>
    bool Solo => _t.IgnoreGroups || _alone;
    public bool Active => _mode is not Mode.None;

    static readonly Pen BlueCurve = Timeline.MakePen(Timeline.B("#1414C8"), 1.4), SelPen = Timeline.MakePen(Timeline.B("#FFD84A"), 2), EdgePen = Timeline.MakePen(Timeline.B("#101010")), GainPen = Timeline.MakePen(Timeline.B("#1A1AD0"), 1.4), GridPen = Timeline.MakePen(Timeline.B("#2C2C2C")), RowPen = Timeline.MakePen(Timeline.B("#3A3A3A"));
    static readonly Typeface Face = new("Segoe UI"), IconFace = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public Lanes(Timeline t)
    {
        _t = t; ClipToBounds = true; AllowDrop = true;
        ContextMenu = new();
    }

    // ---------- Zeichnen ----------
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Timeline.B("#141414"), null, new(0, 0, w, h));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        _custom = _t.P.AllClips.Select(c => c.Group).Distinct().Where(_t.P.IsCustomGroup).ToHashSet();
        foreach (var (tr, y, th) in _t.Rows())
        {
            if (y > h || y + th < 0) continue;
            dc.DrawRectangle(Timeline.B("#212121"), null, new(0, y, w, th - 1));
            dc.DrawLine(RowPen, new(0, y + th - .5), new(w, y + th - .5));
            foreach (var c in tr.Clips.OrderBy(c => c.Start).ThenBy(c => c.Id))
            {
                double x0 = _t.XOf(c.Start), x1 = _t.XOf(c.End);
                if (x1 < 0 || x0 > w) continue;
                DrawClip(dc, tr, c, new(x0, y + 1, Math.Max(1, x1 - x0), th - 3), w, dpi);
            }
            foreach (var (a, b, f, to) in Project.Crossfades(tr))
            {
                double x0 = _t.XOf(f), x1 = _t.XOf(to); if (x1 < 0 || x0 > w) continue;
                double top = y + 1 + Timeline.TitleH, bot = y + th - 3;
                Curve(dc, x0, x1, top, bot, u => tr.Kind == TrackKind.Audio ? Math.Sin(u * Math.PI / 2) : u, false);
                Curve(dc, x0, x1, top, bot, u => tr.Kind == TrackKind.Audio ? Math.Cos(u * Math.PI / 2) : 1 - u, false);
            }
        }
        if (!_t.P.AllClips.Any())
        {
            var f = new FormattedText("Videos, Bilder oder Musik hierher ziehen – oder Datei ▸ Medien importieren (Strg+I)", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 14, Timeline.B("#8C8C8C"), dpi);
            dc.DrawText(f, new(Math.Max(10, (w - f.Width) / 2), Math.Max(10, _t.P.Tracks.Take(1).Sum(_t.HeightOf) + 34 - _t.ScrollY)));
        }
    }

    static void Curve(DrawingContext dc, double x0, double x1, double top, double bot, Func<double, double> f, bool shade, bool shadeRight = false)
    {
        int n = (int)Math.Clamp((x1 - x0) / 4, 6, 40);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            Point At(int i) => new(x0 + (x1 - x0) * i / n, bot - (bot - top) * f((double)i / n));
            c.BeginFigure(At(0), shade, shade);
            for (int i = 1; i <= n; i++) c.LineTo(At(i), true, true);
            if (shade) c.LineTo(new(shadeRight ? x1 : x0, top), false, false);
        }
        g.Freeze();
        dc.DrawGeometry(shade ? Timeline.B("#80000000") : null, BlueCurve, g);
    }

    void DrawClip(DrawingContext dc, Track tr, Clip c, Rect r, double w, double dpi)
    {
        bool video = tr.Kind == TrackKind.Video, sel = _t.Doc.Selection.Contains(c.Id);
        var m = _t.P.MediaOf(c);
        bool missing = c.Text == null && (m == null || _t.Win.IsMissing(c.Path));
        var vis = Rect.Intersect(r, new(-4, r.Y, w + 8, r.Height));
        if (vis.IsEmpty) return;
        dc.PushClip(new RectangleGeometry(vis));
        bool off = c.Mute || tr.Mute;
        dc.DrawRectangle(Timeline.B(missing ? "#7A2020" : c.Text != null ? "#27564E" : video ? "#4A4468" : "#C78793"), null, vis);
        double top = r.Y + Timeline.TitleH, bh = r.Bottom - top;
        if (!missing)
        {
            if (c.Text != null) TextBody(dc, c, new(r.X, top, r.Width, bh), w, dpi);
            else if (video) Thumbs(dc, c, m!, new(r.X, top, r.Width, bh), w);
            else Wave(dc, c, m!, new(r.X, top, r.Width, bh), w);
        }
        // Titelzeile
        dc.DrawRectangle(Timeline.B(c.Text != null ? sel ? "#4FA595" : "#3A7F72" : video ? sel ? "#8F84C6" : "#6C63A0" : sel ? "#D0707F" : "#A8656F"), null, new(vis.X, r.Y, vis.Width, Timeline.TitleH));
        if (r.Width > 24)
        {
            var ft = new FormattedText((missing ? "Datei fehlt: " : "") + (c.Text is { Kind: not TextKind.Fill } tx ? tx.Kind == TextKind.Roll ? "Abspann" : "Text" : c.Name) + (Math.Abs(c.Speed - 1) > 1e-6 ? $"  ({c.Speed * 100:0.#} %)" : "") + (c.Mute ? "  (stumm)" : ""), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10.5, Brushes.White, dpi) { MaxTextWidth = Math.Max(10, r.Right - Math.Max(r.X, 0) - 14), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            bool grp = _custom.Contains(c.Group) && r.Width > 48;
            if (grp) { Icon(dc, "\uE71B", Math.Max(r.X, 0) + 9, r.Y + 1.5, Timeline.B("#FFD84A"), dpi); ft.MaxTextWidth = Math.Max(10, ft.MaxTextWidth - 16); }
            dc.DrawText(ft, new(Math.Max(r.X, 0) + (grp ? 25 : 9), r.Y + .5));
        }
        // Blenden
        if (c.FadeIn > 0) Curve(dc, r.X, r.X + c.FadeIn * _t.Pps, top, r.Bottom, u => video ? u : Math.Sin(u * Math.PI / 2), true);
        if (c.FadeOut > 0) Curve(dc, r.Right - c.FadeOut * _t.Pps, r.Right, top, r.Bottom, u => video ? 1 - u : Math.Cos(u * Math.PI / 2), true, true);
        // Pegellinie
        if (r.Width > 12 && (!video || c.Opacity < 100 || sel)) 
        {
            if (video || c.Volume.Count == 0) { double gy = GainY(c, video, top, bh); dc.DrawLine(GainPen, new(vis.X, gy), new(vis.Right, gy)); }
            else
            {
                var pts = c.Volume.Select(v => new Point(_t.XOf(c.TimeOfSource(v.At)), DbY(c.GainDb + v.Db, top, bh))).ToList(); var prev = new Point(Math.Min(r.X, pts[0].X), pts[0].Y);
                foreach (var q in pts.Append(new(Math.Max(r.Right, pts[^1].X), pts[^1].Y))) { dc.DrawLine(GainPen, prev, q); prev = q; }
                foreach (var q in pts) dc.DrawRectangle(Brushes.White, GainPen, new(q.X - 3, q.Y - 3, 6, 6));
            }
        }
        if (off) dc.DrawRectangle(Timeline.B("#99202020"), null, vis);
        // Schaltflächen unten rechts
        if (r.Width > 74 && bh > 34)
        {
            double bx = r.Right - 4, by = r.Bottom - 17;
            int n = video && c.Text == null ? 3 : 2;
            dc.DrawRectangle(Timeline.B("#A0302C48"), null, new(bx - n * 18, by, n * 18, 15));
            Icon(dc, "\uE712", bx - 16, by + 1, Brushes.White, dpi);
            bool fx = video ? c.Video.HasAny || c.Key.Enabled || c.MoveTo != null || c.Angle != 0 : c.Audio.HasAny;
            var t = new FormattedText("fx", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new(new("Segoe UI"), FontStyles.Italic, FontWeights.Bold, FontStretches.Normal), 11, fx ? Timeline.B("#7CFF8A") : Brushes.White, dpi);
            dc.DrawText(t, new(bx - 33, by - .5));
            if (video && c.Text == null) Icon(dc, "\uE7A8", bx - 52, by + 1, c.Crop.IsEmpty && !c.Panned ? Brushes.White : Timeline.B("#7CFF8A"), dpi);
        }
        // Griffe für Ein-/Ausblenden
        if (r.Width > 26)
        {
            dc.DrawEllipse(Timeline.B("#2430E0"), EdgePen, new(Math.Clamp(r.X + c.FadeIn * _t.Pps, r.X + 4, r.Right), r.Y + 5), 3.5, 3.5);
            dc.DrawEllipse(Timeline.B("#2430E0"), EdgePen, new(Math.Clamp(r.Right - c.FadeOut * _t.Pps, r.X, r.Right - 4), r.Y + 5), 3.5, 3.5);
        }
        dc.Pop();
        dc.DrawRectangle(null, sel ? SelPen : EdgePen, new(Math.Max(r.X, -4) + .5, r.Y + .5, Math.Max(1, Math.Min(r.Right, w + 4) - Math.Max(r.X, -4) - 1), r.Height - 1));
    }

    static void Icon(DrawingContext dc, string s, double x, double y, Brush b, double dpi)
        => dc.DrawText(new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, IconFace, 12, b, dpi), new(x, y));

    static double DbY(double db, double top, double h) => top + h * Math.Clamp((12 - db) / 48, 0, 1);
    static double GainY(Clip c, bool video, double top, double h) => video ? top + 1 + (h - 2) * (1 - c.Opacity / 100) : DbY(c.GainDb, top, h);
    /// <summary>Höhe der Pegellinie an der Stelle x (mit Lautstärkepunkten verläuft sie nicht waagerecht).</summary>
    double LineY(Clip c, bool video, double top, double h, double x) => video || c.Volume.Count == 0 ? GainY(c, video, top, h) : DbY(c.GainDb + c.VolumeAt(c.SourceAt(_t.TimeAt(x))), top, h);
    void TextBody(DrawingContext dc, Clip c, Rect r, double w, double dpi)
    {
        var s = c.Text!; if (r.Width < 14 || r.Height < 12) return;
        if (s.Kind == TextKind.Fill) { var (cr, g, b) = PixelOps.ParseColor(s.Color); dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(cr, g, b)), null, Rect.Intersect(new(r.X + 4, r.Y + 4, r.Width - 8, Math.Max(1, r.Height - 8)), new(-4, r.Y, w + 8, r.Height))); return; }
        double x = Math.Max(r.X, 0) + 7, wd = r.Right - x - 6; if (wd < 8) return;
        dc.DrawText(new FormattedText(s.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 12, Brushes.White, dpi) { MaxTextWidth = wd, MaxTextHeight = Math.Max(14, r.Height - 4), Trimming = TextTrimming.CharacterEllipsis }, new(x, r.Y + 3));
    }
    static double GainFrom(double y, bool video, double top, double h)
    {
        if (video) return Math.Clamp(Math.Round((1 - (y - top - 1) / (h - 2)) * 100), 0, 100);
        double f = Math.Clamp((y - top) / h, 0, 1);
        return f >= .99 ? -60 : Math.Round((12 - 48 * f) * 5) / 5;
    }

    void Thumbs(DrawingContext dc, Clip c, MediaInfo m, Rect r, double w)
    {
        if (r.Height < 8) return;
        double tw = Math.Max(12, r.Height * m.Width / Math.Max(1, m.Height));
        double step = Math.Pow(2, Math.Ceiling(Math.Log2(tw / _t.Pps))); // Raster, damit beim Scrollen und Trimmen nichts neu geladen wird
        int i0 = Math.Max(0, (int)((0 - r.X) / tw)), i1 = (int)((Math.Min(w, r.Right) - r.X) / tw);
        for (int i = i0; i <= i1; i++)
        {
            double st = c.Freeze ? c.Offset : c.Offset + i * tw / _t.Pps * c.Speed, q = m.IsImage ? 0 : Math.Floor(st / step) * step;
            if (!m.IsImage) q = Math.Min(q, Math.Max(0, m.Duration - .1));
            var b = _t.Win.Thumbs.Get(m, q);
            if (b != null) dc.DrawImage(b, new(r.X + i * tw, r.Y, tw, r.Height));
        }
    }

    void Wave(DrawingContext dc, Clip c, MediaInfo m, Rect r, double w)
    {
        var pk = _t.Win.PeakData.Get(m);
        int n = pk.Count; if (n == 0 || r.Height < 10) return;
        double gain = Mixer.Db(c.GainDb) / 255;
        int x0 = (int)Math.Max(0, Math.Floor(r.X)), x1 = (int)Math.Min(w, Math.Ceiling(r.Right));
        if (x1 <= x0) return;
        double perPx = Peaks.PerSecond / _t.Pps * c.Speed;
        int lanes = r.Height > 44 ? 2 : 1;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
            for (int ch = 0; ch < lanes; ch++)
            {
                double lh = r.Height / lanes, mid = r.Y + lh * (ch + .5), amp = lh / 2 - 1;
                var v = new double[x1 - x0];
                for (int x = x0; x < x1; x++)
                {
                    double s = c.Offset * Peaks.PerSecond + (x - r.X) * perPx;
                    int a = Math.Clamp((int)s, 0, n - 1), b = Math.Clamp((int)(s + perPx), a, n - 1), mx = 0;
                    for (int i = a; i <= b; i++) mx = Math.Max(mx, lanes == 2 ? pk.Data[i * 2 + ch] : Math.Max(pk.Data[i * 2], pk.Data[i * 2 + 1]));
                    double vg = c.Volume.Count == 0 ? gain : gain * Mixer.Db(c.VolumeAt(s / Peaks.PerSecond));
                    v[x - x0] = Math.Max(.6, Math.Min(1, mx * vg) * amp);
                }
                g.BeginFigure(new(x0, mid - v[0]), true, true);
                for (int i = 1; i < v.Length; i++) g.LineTo(new(x0 + i, mid - v[i]), false, false);
                for (int i = v.Length - 1; i >= 0; i--) g.LineTo(new(x0 + i, mid + v[i]), false, false);
            }
        geo.Freeze();
        dc.DrawGeometry(Timeline.B("#F0D9DD"), null, geo);
    }

    // ---------- Treffer ----------
    (Clip? C, Track? T, Zone Z, Rect R) Hit(Point p)
    {
        foreach (var (tr, y, th) in _t.Rows())
        {
            if (p.Y < y || p.Y >= y + th) continue;
            // Obenauf liegt der später beginnende Clip
            foreach (var c in tr.Clips.OrderByDescending(c => c.Start).ThenByDescending(c => c.Id))
            {
                double x0 = _t.XOf(c.Start), x1 = _t.XOf(c.End);
                if (p.X < x0 - 2 || p.X > x1 + 2) continue;
                var r = new Rect(x0, y + 1, Math.Max(1, x1 - x0), th - 3);
                double wd = r.Width, top = r.Y + Timeline.TitleH, bh = r.Bottom - top;
                bool video = tr.Kind == TrackKind.Video;
                if (wd > 26 && p.Y < r.Y + 12)
                {
                    double fi = Math.Clamp(x0 + c.FadeIn * _t.Pps, x0 + 4, x1), fo = Math.Clamp(x1 - c.FadeOut * _t.Pps, x0, x1 - 4);
                    if (Math.Abs(p.X - fo) < 7) return (c, tr, Zone.FadeOut, r);
                    if (Math.Abs(p.X - fi) < 7) return (c, tr, Zone.FadeIn, r);
                }
                double e = wd > 24 ? 6 : wd / 4;
                if (p.X < x0 + e) return (c, tr, Zone.Left, r);
                if (p.X > x1 - e) return (c, tr, Zone.Right, r);
                if (wd > 74 && bh > 34 && p.Y >= r.Bottom - 18)
                {
                    double d = r.Right - 4 - p.X;
                    if (d < 18) return (c, tr, Zone.Menu, r);
                    if (d < 36) return (c, tr, Zone.Fx, r);
                    if (d < 54 && video && c.Text == null) return (c, tr, Zone.Crop, r);
                }
                for (int i = 0; !video && i < c.Volume.Count; i++) if (Math.Abs(p.X - _t.XOf(c.TimeOfSource(c.Volume[i].At))) < 7 && Math.Abs(p.Y - DbY(c.GainDb + c.Volume[i].Db, top, bh)) < 7) { _point = i; return (c, tr, Zone.Point, r); }
                if (p.Y > top - 1 && Math.Abs(p.Y - LineY(c, video, top, bh, p.X)) < 4) return (c, tr, Zone.Gain, r);
                return (c, tr, Zone.Body, r);
            }
            return (null, tr, Zone.None, default);
        }
        return (null, null, Zone.None, default);
    }

    // ---------- Maus ----------
    public void Down(Point p, ModifierKeys mods, int clicks)
    {
        if (_mode != Mode.None) return;
        var (c, tr, z, _) = Hit(p);
        _down = _last = p; _downTime = _t.TimeAt(p.X); _clip = c; _zone = z; _ctrl = mods.HasFlag(ModifierKeys.Control); _alone = mods.HasFlag(ModifierKeys.Alt); _range = false;
        if (c == null)
        {
            if (!_ctrl) _anchor = 0;
            _bandBase = _ctrl ? new(_t.Doc.Selection) : new();
            if (!_ctrl) _t.Doc.Select(Array.Empty<int>());
            _mode = Mode.Band;
            return;
        }
        var group = Solo ? new HashSet<int> { c.Id } : _t.P.WithGroups(new[] { c.Id });
        _wasSelected = _t.Doc.Selection.Contains(c.Id);
        if (z is Zone.Crop or Zone.Fx or Zone.Menu)
        {
            _t.Doc.Select(group);
            int id = c.Id;
            if (z == Zone.Crop) Dispatcher.BeginInvoke(() => _t.Win.OpenCrop(id));
            else if (z == Zone.Fx) _t.Win.ShowInspector();
            else { ContextMenu = _t.Win.ClipMenu(); ContextMenu.PlacementTarget = this; ContextMenu.IsOpen = true; }
            return;
        }
        if (clicks == 2 && !mods.HasFlag(ModifierKeys.Shift))
        {
            int id = c.Id;
            if (z == Zone.Gain && tr!.Kind == TrackKind.Video) _t.Doc.Edit("Deckkraft zurücksetzen", x => x.Find(id)!.Opacity = 100);
            else if (z == Zone.Gain) { double at = c.SourceAt(_downTime), db = c.VolumeAt(at); _t.Doc.Edit("Lautstärkepunkt", x => { var k = x.Find(id)!; k.Volume.Add(new(at, db)); k.Volume.Sort((a, b) => a.At.CompareTo(b.At)); }); _t.Win.Say("Lautstärkepunkt gesetzt – ziehen verändert ihn, Rechtsklick entfernt ihn."); }
            else if (z == Zone.Point) return;
            else if (c.Text != null) _t.Win.EditText();
            else _t.Win.ShowInspector();
            return;
        }
        if (mods.HasFlag(ModifierKeys.Shift) && !_ctrl && _t.P.Find(_anchor) != null) { _range = true; _mode = Mode.Press; return; } // ausgewählt wird beim Loslassen: Umschalt+Ziehen kehrt weiter das Haften um
        _anchor = c.Id;
        if (_ctrl && z == Zone.Body)
        {
            if (_wasSelected) { var s = new HashSet<int>(_t.Doc.Selection); s.ExceptWith(group); _t.Doc.Select(s); return; }
            _t.Doc.Select(group, true);
        }
        else if (!_wasSelected || _alone) _t.Doc.Select(group);
        Grab(group);
        _mode = Mode.Press;
    }

    void Grab(HashSet<int> group)
    {
        var (z, c) = (_zone, _clip!);
        // Pegel: nur dieser Clip, es sei denn, es sind bewusst weitere Clips außerhalb seiner Gruppe markiert
        _ids = z == Zone.Body || z == Zone.Gain && !_t.Doc.Selection.IsSubsetOf(group) ? new(_t.Doc.Selection) : z == Zone.Gain ? new() { c.Id } : group;
    }

    /// <summary>Alle Clips vom zuletzt angeklickten bis zu diesem, über alle Spuren dazwischen.</summary>
    void SelectRange(Clip to)
    {
        var from = _t.P.Find(_anchor); if (from == null) return; var tr = _t.P.Tracks; int Row(Clip c) => tr.FindIndex(x => x.Clips.Any(k => k.Id == c.Id));
        int r0 = Row(from), r1 = Row(to); double a = Math.Min(from.Start, to.Start) - 1e-4, b = Math.Max(from.End, to.End) + 1e-4;
        var ids = tr.Skip(Math.Min(r0, r1)).Take(Math.Abs(r0 - r1) + 1).SelectMany(x => x.Clips).Where(c => c.Start >= a && c.End <= b).Select(c => c.Id).ToHashSet();
        _t.Doc.Select(_t.IgnoreGroups ? ids : _t.P.WithGroups(ids));
    }

    void StartDrag()
    {
        if (_range) { _range = false; _anchor = _clip!.Id; var g = Solo ? new HashSet<int> { _clip.Id } : _t.P.WithGroups(new[] { _clip.Id }); if (!_wasSelected) _t.Doc.Select(g); Grab(g); }
        _mode = _zone switch { Zone.Right when _ctrl && _clip is { Text: null, Freeze: false } => Mode.Stretch, Zone.Point => Mode.Point, Zone.Left => Mode.Left, Zone.Right => Mode.Right, Zone.FadeIn => Mode.FadeIn, Zone.FadeOut => Mode.FadeOut, Zone.Gain => Mode.Gain, _ => Mode.Move };
        _t.Doc.BeginLive(); _t.AutoTimer(true);
    }

    public void Move(Point p)
    {
        _last = p;
        switch (_mode)
        {
            case Mode.None: SetCursor(p); return;
            case Mode.Pan: _t.SetScrollX(_panX - (p.X - _down.X)); _t.SetScrollY(_panY - (p.Y - _down.Y)); return;
            case Mode.Press:
                if (Math.Abs(p.X - _down.X) < 4 && Math.Abs(p.Y - _down.Y) < 4) return;
                if (_zone == Zone.Body && Math.Abs(p.X - _down.X) < 4 && Math.Abs(p.Y - _down.Y) < 8) return;
                StartDrag(); break;
            case Mode.Band:
                {
                    double ax = _t.XOf(_downTime);
                    var b = new Rect(new Point(ax, _down.Y), p);
                    if (_t.Band == null && b.Width < 4 && b.Height < 4) return;
                    _t.Band = b;
                    var hit = _t.Rows().Where(r => r.Y < b.Bottom && r.Y + r.H > b.Top).SelectMany(r => r.T.Clips).Where(c => _t.XOf(c.Start) < b.Right && _t.XOf(c.End) > b.Left).Select(c => c.Id);
                    var ids = _t.IgnoreGroups ? hit.ToHashSet() : _t.P.WithGroups(hit);
                    ids.UnionWith(_bandBase); _t.Doc.Select(ids);
                    return;
                }
        }
        Drag(p);
    }

    void Drag(Point p)
    {
        var bs = _t.Doc.LiveBase; if (bs == null || _clip == null) return;
        var c = bs.Find(_clip.Id); var tr = bs.TrackOf(_clip.Id); if (c == null || tr == null) return;
        bool video = tr.Kind == TrackKind.Video; double t = _t.TimeAt(p.X), dt = t - _downTime; double? line = null; string hint;
        int id = c.Id; var ids = _ids; bool ripple = _t.Ripple;
        var single = Solo ? new HashSet<int> { id } : bs.Partners(c).Select(x => x.Id).ToHashSet();
        switch (_mode)
        {
            case Mode.Move:
                {
                    var moving = bs.AllClips.Where(x => ids.Contains(x.Id)).ToList();
                    double best = double.MaxValue, snapped = dt;
                    var except = new HashSet<int>(ids);
                    if (ripple) { double min = moving.Min(x => x.Start); foreach (var x in bs.AllClips) if (x.Start >= min) except.Add(x.Id); }
                    foreach (double e in moving.SelectMany(x => new[] { x.Start, x.End }).Distinct())
                    {
                        double s = _t.SnapTime(e + dt, except, true, out var l);
                        if (l != null && Math.Abs(s - e - dt) < best) { best = Math.Abs(s - e - dt); snapped = s - e; line = l; }
                    }
                    var lanes = bs.Tracks.Where(x => x.Kind == tr.Kind).Select(x => x.Id).ToList();
                    int d = LaneAt(bs, tr.Kind, p.Y) is { } ln ? ln - lanes.IndexOf(tr.Id) : 0;
                    _t.Doc.Live(x => x.Move(ids, snapped, d, tr.Kind, ripple, true));
                    hint = Fmt.Tc(bs, _t.P.Find(id)!.Start) + (_t.P.Tracks.Count > bs.Tracks.Count ? "  ·  neue Spur" : "");
                    break;
                }
            case Mode.Left:
                {
                    double s = _t.SnapTime(c.Start + dt, single, true, out line);
                    _t.Doc.Live(x => x.TrimStart(id, single, s)); hint = "Länge " + Fmt.Tc(bs, _t.P.Find(id)!.Duration); break;
                }
            case Mode.Right:
                {
                    var ex = new HashSet<int>(single); if (ripple) foreach (var x in bs.AllClips) if (x.Start >= c.End - 1e-4) ex.Add(x.Id);
                    double s = _t.SnapTime(c.End + dt, ex, true, out line);
                    _t.Doc.Live(x => x.TrimEnd(id, single, s, ripple)); hint = "Länge " + Fmt.Tc(bs, _t.P.Find(id)!.Duration); break;
                }
            case Mode.Stretch:
                {
                    double s = _t.SnapTime(c.End + dt, single, true, out line), len = Math.Max(bs.Frame, s - c.Start), sp = bs.IsStill(c) ? 1 : Math.Clamp(c.Duration * c.Speed / len, .1, 8);
                    if (Math.Abs(sp - 1) < .01) sp = 1; _t.Doc.Live(x => x.SetSpeed(single, sp, ripple)); hint = $"Tempo {sp * 100:0.#} %"; break;
                }
            case Mode.Point:
                {
                    if (_point >= c.Volume.Count) return; var row = _t.Rows().First(r => r.T.Id == tr.Id); double v = GainFrom(p.Y, false, row.Y + 1 + Timeline.TitleH, row.H - 3 - Timeline.TitleH); if (Math.Abs(v) < .8) v = 0;
                    double lo = _point > 0 ? c.Volume[_point - 1].At + .01 : c.Offset, hi = _point < c.Volume.Count - 1 ? c.Volume[_point + 1].At - .01 : Math.Max(lo, c.SourceAt(c.End)), at = Math.Clamp(c.Volume[_point].At + dt * c.Speed, Math.Min(lo, hi), hi);
                    _t.Doc.Live(x => x.Find(id)!.Volume[_point] = new(at, v <= -60 ? -60 : v - c.GainDb)); hint = "Lautstärke " + Fmt.Db(v); break;
                }
            case Mode.FadeIn:
                {
                    double v = bs.Quant(Math.Clamp(t - c.Start, 0, c.Duration - c.FadeOut)); if (v * _t.Pps < 5) v = 0;
                    _t.Doc.Live(x => { foreach (var k in Linked(x, id, true)) k.FadeIn = Math.Min(v, k.Duration - k.FadeOut); }); hint = $"Einblenden {v:0.00} s"; break;
                }
            case Mode.FadeOut:
                {
                    double v = bs.Quant(Math.Clamp(c.End - t, 0, c.Duration - c.FadeIn)); if (v * _t.Pps < 5) v = 0;
                    _t.Doc.Live(x => { foreach (var k in Linked(x, id, false)) k.FadeOut = Math.Min(v, k.Duration - k.FadeIn); }); hint = $"Ausblenden {v:0.00} s"; break;
                }
            case Mode.Gain:
                {
                    var row = _t.Rows().First(r => r.T.Id == tr.Id); double top = row.Y + 1 + Timeline.TitleH, bh = row.H - 3 - Timeline.TitleH;
                    double v = GainFrom(p.Y, video, top, bh);
                    if (!video && Math.Abs(v) < .8) v = 0;
                    double delta = v - (video ? c.Opacity : c.GainDb + c.VolumeAt(c.SourceAt(_downTime)));
                    _t.Doc.Live(x =>
                    {
                        foreach (var k in x.Tracks.Where(q => q.Kind == tr.Kind).SelectMany(q => q.Clips).Where(k => k.Id == id || ids.Contains(k.Id)))
                            if (video) k.Opacity = Math.Clamp(k.Opacity + delta, 0, 100); else k.GainDb = k.Id == id && c.Volume.Count == 0 ? v : Math.Clamp(k.GainDb + delta, -60, 24);
                    });
                    hint = video ? $"Deckkraft {v:0} %" : "Lautstärke " + Fmt.Db(v); break;
                }
            default: return;
        }
        _t.Hint(hint, p, line);
    }

    /// <summary>Zielspur (Nummer unter den Spuren dieser Art) nach dem Stand vor dem Ziehen, damit neu angelegte Spuren
    /// das Ziel nicht verrücken. Über der obersten Videospur (-1) bzw. unter der letzten Audiospur entsteht eine neue.</summary>
    int? LaneAt(Project bs, TrackKind kind, double py)
    {
        double y = -_t.ScrollY; int i = 0;
        if (kind == TrackKind.Video && _t.ScrollY == 0 && py < -8) return bs.Tracks[0].Kind == kind ? -1 : null;
        foreach (var x in bs.Tracks) { double h = _t.HeightOf(x); if (py >= y && py < y + h) return x.Kind == kind ? i : null; y += h; if (x.Kind == kind) i++; }
        return kind == TrackKind.Audio && py >= y + 8 && bs.Tracks[^1].Kind == kind ? i : null;
    }

    /// <summary>Clip und verknüpfte Partner mit derselben Kante (Bild- und Tonblende laufen gemeinsam).</summary>
    IEnumerable<Clip> Linked(Project p, int id, bool start)
    {
        var c = p.Find(id)!; if (Solo) return new[] { c };
        return p.Partners(c).Where(k => k == c || Math.Abs(start ? k.Start - c.Start : k.End - c.End) < p.Frame / 2).ToList();
    }

    public void Up(Point p)
    {
        var m = _mode; _mode = Mode.None; _t.AutoTimer(false); _t.Hint(null, p, null);
        switch (m)
        {
            case Mode.None: case Mode.Pan: return;
            case Mode.Band:
                bool dragged = _t.Band != null; _t.Band = null;
                if (!dragged) _t.Win.SeekTo(Math.Max(0, _t.P.Quant(_t.TimeAt(p.X))));
                return;
            case Mode.Press:
                if (_range && _clip != null) { _range = false; SelectRange(_clip); return; }
                if (_zone == Zone.Body && _clip != null)
                {
                    if (_wasSelected && !_ctrl) _t.Doc.Select(Solo ? new HashSet<int> { _clip.Id } : _t.P.WithGroups(new[] { _clip.Id }));
                    _t.Win.SeekTo(Math.Max(0, _t.P.Quant(_t.TimeAt(p.X))));
                }
                return;
            default:
                _t.Doc.CommitLive(m switch { Mode.Move => "Clip verschieben", Mode.Left or Mode.Right => "Clip trimmen", Mode.Stretch => "Tempo ändern", Mode.Point => "Lautstärkepunkt", Mode.FadeIn => "Einblenden", Mode.FadeOut => "Ausblenden", _ => "Pegel ändern" });
                return;
        }
    }

    public void Cancel()
    {
        if (_mode == Mode.None) return;
        _mode = Mode.None; _t.AutoTimer(false); _t.Band = null; _t.Hint(null, default, null); _t.Doc.CancelLive();
        ReleaseMouseCapture();
    }

    public void AutoScroll()
    {
        if (_mode is Mode.None or Mode.Press or Mode.Pan) return;
        double d = _last.X < 0 ? _last.X : _last.X > ActualWidth ? _last.X - ActualWidth : 0;
        if (d == 0) return;
        _t.SetScrollX(_t.ScrollX + Math.Clamp(d, -40, 40)); Move(_last);
    }

    void SetCursor(Point p)
    {
        Cursor = Hit(p).Z switch { Zone.Left or Zone.Right => Cursors.SizeWE, Zone.FadeIn or Zone.FadeOut => Cursors.Hand, Zone.Gain => Cursors.SizeNS, Zone.Point => Cursors.SizeAll, Zone.Crop or Zone.Fx or Zone.Menu => Cursors.Hand, _ => Cursors.Arrow };
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _t.Win.FocusTimeline();
        Down(e.GetPosition(this), Keyboard.Modifiers, e.ClickCount);
        if (_mode != Mode.None) CaptureMouse();
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e) => Move(e.GetPosition(this));
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_mode is Mode.None or Mode.Pan) return;
        Up(e.GetPosition(this)); ReleaseMouseCapture();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (_mode != Mode.None) Cancel(); }
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && _mode == Mode.None) { _mode = Mode.Pan; _down = e.GetPosition(this); _panX = _t.ScrollX; _panY = _t.ScrollY; CaptureMouse(); e.Handled = true; }
        base.OnMouseDown(e);
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && _mode == Mode.Pan) { _mode = Mode.None; ReleaseMouseCapture(); }
        base.OnMouseUp(e);
    }
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        if (_mode != Mode.None) { e.Handled = true; return; }
        var (c, _, z, _) = Hit(e.GetPosition(this));
        if (c != null && z == Zone.Point) { int id = c.Id, n = _point; ContextMenu = null; _t.Doc.Edit("Lautstärkepunkt entfernen", x => x.Find(id)!.Volume.RemoveAt(n)); e.Handled = true; return; }
        if (c != null && !_t.Doc.Selection.Contains(c.Id)) _t.Doc.Select(_t.IgnoreGroups ? new HashSet<int> { c.Id } : _t.P.WithGroups(new[] { c.Id }));
        if (c == null) _t.Doc.Select(Array.Empty<int>());
        ContextMenu = c != null ? _t.Win.ClipMenu() : _t.Win.EmptyMenu(Math.Max(0, _t.P.Quant(_t.TimeAt(e.GetPosition(this).X))));
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Shift) _t.SetScrollX(_t.ScrollX - e.Delta);
        else if (Keyboard.Modifiers == ModifierKeys.Control) _t.SetScrollY(_t.ScrollY - e.Delta / 2.0);
        else _t.Zoom(e.Delta > 0 ? 1.25 : .8, e.GetPosition(this).X);
        e.Handled = true;
    }

    // ---------- Ablegen von Dateien ----------
    protected override void OnDragOver(DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent(DataFormats.FileDrop); e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true;
        if (!ok) return;
        var p = e.GetPosition(this); double t = _t.SnapTime(Math.Max(0, _t.TimeAt(p.X)), new(), true, out var line);
        _t.Hint(Fmt.Tc(_t.P, t), p, line ?? t);
    }
    protected override void OnDragLeave(DragEventArgs e) => _t.Hint(null, default, null);
    protected override void OnDrop(DragEventArgs e)
    {
        _t.Hint(null, default, null); e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        var p = e.GetPosition(this);
        _ = _t.Win.Import(files, _t.SnapTime(Math.Max(0, _t.TimeAt(p.X)), new(), true, out _), _t.TrackAt(p.Y)?.Id);
    }
}
