using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SEVideo.Core;

namespace SEVideo;

/// <summary>Rahmen über dem Vorschaubild: ausgewählten Clip oder Text direkt verschieben, vergrößern und drehen.</summary>
public sealed class PreviewEdit : FrameworkElement
{
    enum Mode { None, Press, Move, Scale, Rotate }
    readonly MainWindow _w; Mode _mode, _want; Point _down; int _id; bool _end, _snapX, _snapY; (Point C, double W, double H, double A) _b0; Pose _p0 = new(); double _s0;
    static readonly Pen Line = Timeline.MakePen(Timeline.B("#FFD84A"), 1.5), Dark = Timeline.MakePen(Timeline.B("#80000000"), 3.5), Guide = Timeline.MakePen(Timeline.B("#3FD0FF"));
    public PreviewEdit(MainWindow w) { _w = w; w.Doc.Changed += InvalidateVisual; w.Doc.SelectionChanged += InvalidateVisual; ToolTip = null; }

    /// <summary>Lage des Bildes in diesem Element.</summary>
    internal Rect Picture
    {
        get
        {
            var s = _w.Doc.P.Settings; double k = Math.Min(ActualWidth / s.Width, ActualHeight / s.Height), w = s.Width * k, h = s.Height * k;
            return new((ActualWidth - w) / 2, (ActualHeight - h) / 2, Math.Max(1, w), Math.Max(1, h));
        }
    }
    double Now => _w.Timeline.Cursor + _w.Doc.P.Frame / 2;
    IEnumerable<Clip> Visible() => _w.Doc.P.Tracks.Where(t => t.Kind == TrackKind.Video && !t.Mute).SelectMany(t => t.Clips.OrderByDescending(c => c.Start)).Where(c => !c.Mute && c.Start <= Now && c.End > Now);
    Clip? Target() => _w.Player.Playing ? null : _mode != Mode.None ? _w.Doc.P.Find(_id) : Visible().FirstOrDefault(c => _w.Doc.Selection.Contains(c.Id));
    bool AtEnd(Clip c) => c.MoveTo != null && Now - c.Start > c.Duration / 2;

    /// <summary>Mittelpunkt, Größe und Drehung eines Clips im Vorschaubild.</summary>
    internal (Point C, double W, double H, double A)? Box(Clip c)
    {
        var r = Picture; int w = (int)r.Width, h = (int)r.Height; if (w < 16 || h < 16) return null;
        var o = AtEnd(c) ? c.MoveTo! : c.Pose; double px = o.PosX / 100 * w, py = o.PosY / 100 * h, z = o.Zoom / 100;
        if (c.Text is { } s)
        {
            if (s.Kind == TextKind.Fill) return (new(r.X + w / 2.0 + px, r.Y + h / 2.0 + py), w * z, h * z, o.Angle);
            if (s.Kind == TextKind.Roll || s.Text.Trim() == "" || Renderer.Text == null) return null;
            var b = Renderer.Text.Bounds(s, w, h); return (new(r.X + b.X + b.W / 2 + px, r.Y + b.Y + b.H / 2 + py), b.W * z + 10, b.H * z + 6, o.Angle);
        }
        if (_w.Doc.P.MediaOf(c) is not { HasVideo: true } m) return null;
        var l = Renderer.Layout(_w.Doc.P, c, m.Width, m.Height, w, h, o); return (new(r.X + l.X + l.W / 2, r.Y + l.Y + l.H / 2), l.W, l.H, o.Angle);
    }
    static Vector Rot(Vector v, double deg) { double a = deg * Math.PI / 180; return new(v.X * Math.Cos(a) - v.Y * Math.Sin(a), v.X * Math.Sin(a) + v.Y * Math.Cos(a)); }

    Mode Hit((Point C, double W, double H, double A) b, Point p)
    {
        var v = Rot(p - b.C, -b.A); double hw = b.W / 2, hh = b.H / 2;
        if ((v - Handle(b)).Length < 10) return Mode.Rotate;
        if (Math.Abs(Math.Abs(v.X) - hw) < 10 && Math.Abs(Math.Abs(v.Y) - hh) < 10) return Mode.Scale;
        return Math.Abs(v.X) <= hw && Math.Abs(v.Y) <= hh ? Mode.Move : Mode.None;
    }
    /// <summary>Drehgriff über dem Rahmen; bei bildfüllenden Clips liegt er innen, damit er sichtbar bleibt.</summary>
    Vector Handle((Point C, double W, double H, double A) b) => new(0, b.C.Y - b.H / 2 < 30 ? -b.H / 2 + Math.Max(24, 30 - (b.C.Y - b.H / 2)) : -b.H / 2 - 24);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));
        if (Target() is not { } c || Box(c) is not { } b) return;
        var pic = Picture; dc.PushClip(new RectangleGeometry(new(0, 0, ActualWidth, ActualHeight)));
        if (_snapX) dc.DrawLine(Guide, new(pic.X + pic.Width / 2, pic.Y), new(pic.X + pic.Width / 2, pic.Bottom)); if (_snapY) dc.DrawLine(Guide, new(pic.X, pic.Y + pic.Height / 2), new(pic.Right, pic.Y + pic.Height / 2));
        dc.PushTransform(new RotateTransform(b.A, b.C.X, b.C.Y)); var r = new Rect(b.C.X - b.W / 2, b.C.Y - b.H / 2, b.W, b.H);
        dc.DrawRectangle(null, Dark, r); dc.DrawRectangle(null, Line, r); var h = b.C + Handle(b); dc.DrawLine(Line, new(b.C.X, r.Y), h); dc.DrawEllipse(Timeline.B("#FFD84A"), Dark, h, 5, 5);
        foreach (var q in new[] { r.TopLeft, r.TopRight, r.BottomLeft, r.BottomRight }) dc.DrawRectangle(Brushes.White, Timeline.MakePen(Timeline.B("#333333")), new(Math.Clamp(q.X, 5, Math.Max(5, ActualWidth - 5)) - 4.5, Math.Clamp(q.Y, 5, Math.Max(5, ActualHeight - 5)) - 4.5, 9, 9));
        dc.Pop(); dc.Pop();
    }

    internal void Down(Point p, int clicks = 1)
    {
        if (_w.Doc.IsLive || _w.Player.Playing) return;
        var c = Target(); var hit = c != null && Box(c) is { } b ? Hit(b, p) : Mode.None;
        if (hit == Mode.None)
        {
            c = Visible().FirstOrDefault(x => Box(x) is { } q && Hit(q, p) != Mode.None); if (c == null) { _w.Doc.Select(Array.Empty<int>()); return; }
            _w.Doc.Select(_w.Doc.P.WithGroups(new[] { c.Id })); hit = Mode.Move;
        }
        if (clicks == 2) { if (c!.Text != null) _w.EditText(); else _w.ShowInspector(); return; }
        _id = c!.Id; _down = p; _want = hit; _end = AtEnd(c); _b0 = Box(c)!.Value; _p0 = (_end ? c.MoveTo! : c.Pose).Clone(); _s0 = c.Text?.Size ?? 0; _mode = Mode.Press;
    }
    internal void Move(Point p)
    {
        if (_mode == Mode.None) { Cursor = Target() is { } t && Box(t) is { } q ? Hit(q, p) switch { Mode.Scale => ((p - q.C).X > 0) == ((p - q.C).Y > 0) ? Cursors.SizeNWSE : Cursors.SizeNESW, Mode.Rotate => Cursors.Hand, Mode.Move => Cursors.SizeAll, _ => Cursors.Arrow } : Cursors.Arrow; return; }
        if (_mode == Mode.Press) { if ((p - _down).Length < 4) return; _mode = _want; _w.Doc.BeginLive(); }
        var r = Picture; var o = _p0.Clone(); double size = 0;
        switch (_mode)
        {
            case Mode.Move:
                o.PosX = Math.Round(_p0.PosX + (p.X - _down.X) / r.Width * 100, 2); o.PosY = Math.Round(_p0.PosY + (p.Y - _down.Y) / r.Height * 100, 2);
                double cx = _b0.C.X + p.X - _down.X - r.X - r.Width / 2, cy = _b0.C.Y + p.Y - _down.Y - r.Y - r.Height / 2;
                // Zur Bildmitte einrasten
                if (_snapX = Math.Abs(cx) < 7) o.PosX = Math.Round(o.PosX - cx / r.Width * 100, 2); if (_snapY = Math.Abs(cy) < 7) o.PosY = Math.Round(o.PosY - cy / r.Height * 100, 2);
                break;
            case Mode.Scale:
                double f = (p - _b0.C).Length / Math.Max(4, (_down - _b0.C).Length);
                if (_w.Doc.P.Find(_id)?.Text is { Kind: TextKind.Title }) size = Math.Clamp(Math.Round(_s0 * f), 8, 600); else { o.Zoom = Math.Clamp(Math.Round(_p0.Zoom * f, 1), 5, 400); if (Math.Abs(o.Zoom - 100) < 1.5) o.Zoom = 100; }
                break;
            case Mode.Rotate:
                double a = _p0.Angle + Vector.AngleBetween(_down - _b0.C, p - _b0.C); a = Math.Round((a + 540) % 360 - 180, 1); foreach (double q in new[] { -180.0, -90, 0, 90, 180 }) if (Math.Abs(a - q) < 2.5) a = q; o.Angle = a == -180 ? 180 : a; break;
        }
        _w.Doc.Live(x => { var c = x.Find(_id); if (c == null) return; if (size > 0) c.Text!.Size = size; if (_end && c.MoveTo != null) c.MoveTo = o; else c.Pose = o; });
        InvalidateVisual();
    }
    internal void Up()
    {
        var m = _mode; _mode = Mode.None; _snapX = _snapY = false;
        if (m is not (Mode.None or Mode.Press)) _w.Doc.CommitLive(m == Mode.Move ? "Im Bild verschieben" : m == Mode.Scale ? "Größe ändern" : "Drehen");
        InvalidateVisual();
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { _w.FocusTimeline(); if (e.ClickCount == 2 && _w.IsFull) { _w.FullScreen(); return; } Down(e.GetPosition(this), e.ClickCount); if (_mode != Mode.None) CaptureMouse(); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) => Move(e.GetPosition(this));
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (IsMouseCaptured) ReleaseMouseCapture(); else Up(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) => Up();
}
