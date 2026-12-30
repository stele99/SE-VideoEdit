using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SEVideo.Core;

namespace SEVideo;

/// <summary>
/// Zuschneiden, Drehen und Spiegeln mit eigener Zeitleiste. Ohne Keyframes gilt der Rahmen für den ganzen Clip, mit Keyframes
/// ändert jede Bewegung den Keyframe am Cursor. Jede Änderung geht sofort ins Projekt, damit die Vorschau im Hauptfenster sie zeigt.
/// </summary>
public sealed class CropDialog : DialogBase
{
    readonly Canvas _cv = new() { Background = Brushes.Black, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center }, _over = new() { IsHitTestVisible = false }; readonly Image _pic = new() { IsHitTestVisible = false, Stretch = Stretch.Fill };
    readonly System.Windows.Shapes.Path _shade = new() { Fill = Timeline.B("#A0000000"), IsHitTestVisible = false };
    readonly Rectangle _box = new() { Stroke = Brushes.White, StrokeThickness = 1.5 }; readonly Rectangle[] _grips = new Rectangle[8]; readonly Line[] _thirds = new Line[4];
    readonly ComboBox _aspect, _scale, _ease; readonly TextBlock _info = Txt(""), _time = Txt(""), _hint = new() { TextWrapping = TextWrapping.Wrap, Foreground = Timeline.B("#A3A3A3"), Margin = new(0, 6, 0, 0) };
    readonly Slider _tilt = new() { Minimum = -180, Maximum = 180, Width = 170, VerticalAlignment = VerticalAlignment.Center }; readonly TextBox _deg = new() { Width = 52, TextAlignment = TextAlignment.Right };
    readonly Button _play, _key, _prev, _next; readonly KeyStrip _strip; readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly MainWindow _w0; readonly Clip _c; readonly MediaInfo _m; readonly double _frame, _maxW, _maxH; readonly double[] _asp;
    double _w, _h, _t, _a; Rect _r, _base, _r0; string _grab = ""; Point _start; bool _busy, _playing; DateTime _since;
    VideoReader? _rd; Task _load = Task.CompletedTask; double _wantT = double.NaN; bool _closed;

    /// <summary>Arbeitskopie; ihr Zuschnitt, ihre Drehung und ihre Keyframes werden übernommen.</summary>
    internal Clip Work => _c; internal double Time => _t; internal double PicW => _w; internal double PicH => _h; internal Rect Frame_ => _r; internal KeyStrip Strip => _strip; internal bool Following => _playing;

    public CropDialog(MainWindow o, Project p, Clip c, MediaInfo m, double maxW, double maxH) : base(o, "Zuschneiden – " + c.Name, "OK")
    {
        _w0 = o; _c = c.Clone(); _m = m; _frame = p.Frame; _maxW = maxW; _maxH = maxH; _t = Math.Clamp(o.Timeline.Cursor, c.Start, Math.Max(c.Start, c.End - _frame));
        _cv.Children.Add(_pic); _cv.Children.Add(_shade); _cv.Children.Add(_over);
        for (int i = 0; i < 4; i++) _over.Children.Add(_thirds[i] = new() { Stroke = Timeline.B("#70FFFFFF"), StrokeThickness = .7 });
        _over.Children.Add(_box); for (int i = 0; i < 8; i++) _over.Children.Add(_grips[i] = new() { Width = 9, Height = 9, Fill = Timeline.B("#FFD84A"), Stroke = Brushes.Black, StrokeThickness = .7 });
        _asp = new[] { 0, (double)p.Settings.Width / p.Settings.Height, 0, 16 / 9.0, 4 / 3.0, 1, 9 / 16.0 };
        _aspect = new() { ItemsSource = new[] { "Frei", "Wie Projekt", "Wie Original", "16:9", "4:3", "1:1", "9:16" }, SelectedIndex = 0, Width = 105 };
        _scale = new() { ItemsSource = new[] { "Ganz sichtbar (Ränder)", "Bild füllen", "Verzerren" }, SelectedIndex = (int)c.Scale, Width = 155 };
        _ease = new() { ItemsSource = new[] { "Weich", "Gleichmäßig" }, SelectedIndex = c.KeysLinear ? 1 : 0, Width = 105 };
        Button B(string t, string tip, Action a) { var b = new Button { Content = t, ToolTip = tip, Padding = new(8, 1, 8, 2), Focusable = false }; b.Click += (_, _) => a(); return b; }
        WrapPanel Row(params FrameworkElement[] el) { var w = new WrapPanel { MaxWidth = Math.Max(500, maxW) }; foreach (var e in el) { if (e is not TextBlock) { e.Height = 25; e.Margin = new(0, 0, 6, 6); } else { e.Margin = new(4, 4, 6, 6); e.VerticalAlignment = VerticalAlignment.Top; } w.Children.Add(e); } return w; }
        var s = new StackPanel(); Root.Children.Add(s);
        s.Children.Add(Row(B("↺ 90°", "Nach links drehen", () => Turn(270)), B("↻ 90°", "Nach rechts drehen", () => Turn(90)), B("⇋ Spiegeln", "Links und rechts vertauschen", () => Flip(true)), B("⇅ Spiegeln", "Oben und unten vertauschen", () => Flip(false)), Txt("Neigung"), _tilt, _deg, Txt("°")));
        s.Children.Add(_cv); _strip = new KeyStrip(this) { Height = 30, Margin = new(0, 8, 0, 6) }; s.Children.Add(_strip);
        s.Children.Add(Row(_play = B("▶ Abspielen", "Clip in der Vorschau abspielen (Leertaste)", PlayPause), _prev = B("◀", "Voriger Keyframe", () => Jump(-1)), _key = B("", "Keyframe am Cursor setzen oder entfernen (K)", ToggleKey), _next = B("▶", "Nächster Keyframe", () => Jump(1)), Txt("Verlauf"), _ease, _time));
        s.Children.Add(Row(Txt("Seitenverhältnis"), _aspect, Txt("Einpassung"), _scale, B("Ganzes Bild", "Zuschnitt und Neigung hier zurücksetzen", () => { _aspect.SelectedIndex = 0; Change(new(0, 0, _w, _h), 0); }), _info)); s.Children.Add(_hint); _hint.MaxWidth = Math.Max(500, maxW); _hint.HorizontalAlignment = HorizontalAlignment.Left;

        _aspect.SelectionChanged += (_, _) => { if (!_busy) FitAspect(); };
        _scale.SelectionChanged += (_, _) => { _c.Scale = (ScaleMode)_scale.SelectedIndex; Push(); }; _ease.SelectionChanged += (_, _) => { _c.KeysLinear = _ease.SelectedIndex == 1; Push(); ShowAt(); };
        _tilt.ValueChanged += (_, e) => { if (!_busy) Change(_base, Math.Round(e.NewValue, 1)); }; _tilt.MouseDoubleClick += (_, _) => Change(_base, 0);
        void Deg() { if (double.TryParse(_deg.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && Math.Abs(x - _a) > .04) Change(_base, Math.Clamp(Math.Round(x, 1), -180, 180)); else Labels(); }
        _deg.LostKeyboardFocus += (_, _) => { if (!_closed) Deg(); }; _deg.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { Deg(); Focus(); e.Handled = true; } };
        _cv.MouseLeftButtonDown += (_, e) => { Pause(); Focus(); Grab(e.GetPosition(_cv)); _cv.CaptureMouse(); };
        _cv.MouseMove += (_, e) => { var q = e.GetPosition(_cv); if (!_cv.IsMouseCaptured) _cv.Cursor = Zone(q) switch { "l" or "r" => Cursors.SizeWE, "t" or "b" => Cursors.SizeNS, "lt" or "rb" => Cursors.SizeNWSE, "rt" or "lb" => Cursors.SizeNESW, "m" => Cursors.SizeAll, _ => Cursors.Arrow }; else DragTo(q); };
        _cv.MouseLeftButtonUp += (_, _) => { _grab = ""; _cv.ReleaseMouseCapture(); };
        _tick.Tick += (_, _) => Follow(); Focusable = true;
        PreviewKeyDown += (_, e) => { if (Keyboard.FocusedElement is TextBox or ComboBox or ComboBoxItem) return; if (HandleKey(e.Key)) e.Handled = true; };
        Closed += (_, _) => { _closed = true; _tick.Stop(); if (_playing) o.Player.Pause(); _load.ContinueWith(_ => { _rd?.Dispose(); _rd = null; }); };
        Loaded += (_, _) => { Dock_(); Focus(); }; SizeCanvas(); ShowAt(); LoadPicture();
    }

    internal bool HandleKey(Key k)
    {
        switch (k)
        {
            case Key.Space: PlayPause(); return true; case Key.K: ToggleKey(); return true; case Key.Delete: if (KeyAt() >= 0) ToggleKey(); return true;
            case Key.Left: Seek(_t - _frame); return true; case Key.Right: Seek(_t + _frame); return true; case Key.Home: Seek(_c.Start); return true; case Key.End: Seek(_c.End); return true;
        }
        return false;
    }

    /// <summary>Links neben das Vorschaubild setzen, damit es sichtbar bleibt.</summary>
    void Dock_()
    {
        if (Owner == null || PresentationSource.FromVisual(_w0) is not { CompositionTarget: { } ct } || PresentationSource.FromVisual(_w0.Preview) == null) return;
        Point P(Visual v, Point q) => ct.TransformFromDevice.Transform(v.PointToScreen(q)); var main = (FrameworkElement)_w0.Content; Point o = P(main, new()), e = P(main, new(main.ActualWidth, main.ActualHeight)), v = P(_w0.Preview, _w0.Preview.Picture.TopLeft);
        Left = Math.Max(o.X + 2, Math.Min(v.X - ActualWidth - 8, o.X + 40)); Top = Math.Max(o.Y, o.Y + (e.Y - o.Y - ActualHeight) / 2);
    }

    // ---------------- Bild ----------------
    void SizeCanvas()
    {
        bool swap = _c.Video.Rotation is 90 or 270; double mw = swap ? _m.Height : _m.Width, mh = swap ? _m.Width : _m.Height, k = Math.Min(Math.Min(_maxW / mw, _maxH / mh), Math.Max(1, 320 / Math.Max(mw, mh)));
        _w = Math.Max(24, Math.Round(mw * k)); _h = Math.Max(24, Math.Round(mh * k)); _cv.Width = _over.Width = _pic.Width = _w; _cv.Height = _over.Height = _pic.Height = _h; _asp[2] = mw / mh;
    }
    /// <summary>Lädt das Bild am Cursor im Hintergrund; bei schneller Bewegung zählt nur die letzte Stelle.</summary>
    void LoadPicture()
    {
        _wantT = _c.SourceAt(Math.Min(_t, Math.Max(_c.Start, _c.End - _frame))); if (_load.IsCompleted) _load = Loading();
    }
    async Task Loading()
    {
        while (!double.IsNaN(_wantT) && !_closed)
        {
            double st = _wantT; _wantT = double.NaN; var v = _c.Video.Clone(); bool swap = v.Rotation is 90 or 270; int w = (int)(swap ? _h : _w), h = (int)(swap ? _w : _h);
            var img = await Task.Run(() =>
            {
                try
                {
                    _rd ??= new VideoReader(_c.Path); var f = _rd.GetFrame(st, 0, 0, 1, 1, w, h, v.Deinterlace); if (f == null) return null;
                    if (v.Rotation != 0) { var r = PixelOps.Rotate(f, v.Rotation); f.Dispose(); f = r; } if (v.FlipH || v.FlipV) PixelOps.Flip(f, v.FlipH, v.FlipV);
                    PixelOps.Premultiply(f); using (f) { var b = f.ToBitmap(); if (b.CanFreeze) b.Freeze(); return b; }
                }
                catch (Exception e) when (e is MediaException or IOException) { return null; }
            });
            if (img != null && !_closed && v.Rotation == _c.Video.Rotation) _pic.Source = img;
        }
    }
    internal bool HasPicture => _pic.Source != null && _load.IsCompleted;

    // ---------------- Ändern ----------------
    void Push() => _w0.Doc.Live(p => Copy(p.Find(_c.Id)));
    void Copy(Clip? k) { if (k == null) return; k.Crop = _c.Crop.Clone(); k.Tilt = _c.Tilt; k.Keys = _c.Keys.ToList(); k.KeysLinear = _c.KeysLinear; k.Scale = _c.Scale; (k.Video.Rotation, k.Video.FlipH, k.Video.FlipV) = (_c.Video.Rotation, _c.Video.FlipH, _c.Video.FlipV); }

    internal void Turn(int cw)
    {
        // Gedreht wird das, was man sieht: Eine Drehung nach der Spiegelung vertauscht deren Achsen
        var v = _c.Video; v.Rotation = (v.Rotation + cw) % 360; (v.FlipH, v.FlipV) = (v.FlipV, v.FlipH); _busy = true; _aspect.SelectedIndex = 0; _busy = false;
        _pic.Source = null; SizeCanvas(); ShowAt(); Push(); LoadPicture();
    }
    internal void Flip(bool horizontal)
    {
        if (horizontal) _c.Video.FlipH = !_c.Video.FlipH; else _c.Video.FlipV = !_c.Video.FlipV;
        _c.Tilt = -_c.Tilt; _c.Keys = _c.Keys.Select(k => k with { Tilt = -k.Tilt }).ToList(); ShowAt(); Push(); LoadPicture();
    }
    void FitAspect()
    {
        double a = _asp[_aspect.SelectedIndex]; if (a <= 0) return; double w = _w, h = w / a; if (h > _h) { h = _h; w = h * a; }
        var ce = new Point(_r.X + _r.Width / 2, _r.Y + _r.Height / 2); Change(new(Math.Clamp(ce.X - w / 2, 0, _w - w), Math.Clamp(ce.Y - h / 2, 0, _h - h), w, h), _a);
    }

    /// <summary>Verkleinert den Rahmen so weit, dass auch geneigt keine Ecke über das Bild hinausragt (sonst gäbe es schwarze Ecken).</summary>
    Rect Inside(Rect r, double deg)
    {
        double a = deg * Math.PI / 180, co = Math.Abs(Math.Cos(a)), si = Math.Abs(Math.Sin(a)), ex = r.Width * co + r.Height * si, ey = r.Width * si + r.Height * co, k = Math.Min(1, Math.Min(_w / ex, _h / ey));
        ex *= k / 2; ey *= k / 2; double x = Math.Clamp(r.X + r.Width / 2, Math.Min(ex, _w / 2), Math.Max(_w - ex, _w / 2)), y = Math.Clamp(r.Y + r.Height / 2, Math.Min(ey, _h / 2), Math.Max(_h - ey, _h / 2)); return new(x - r.Width * k / 2, y - r.Height * k / 2, r.Width * k, r.Height * k);
    }
    /// <summary>Neuer Rahmen vom Benutzer: gilt für den Keyframe am Cursor oder ohne Keyframes für den ganzen Clip.</summary>
    void Change(Rect r, double tilt)
    {
        Pause(); _base = r; _a = tilt; _r = Inside(r, tilt); var crop = Current().Source(_c.Video);
        if (_c.Keys.Count > 0) SetKey(new(_c.KeyTime(_t), crop, tilt)); else { _c.Crop = crop; _c.Tilt = tilt; }
        Draw(); Push();
    }
    void SetKey(CropKey k)
    {
        int i = KeyAt(); var l = _c.Keys.ToList(); if (i >= 0) l[i] = k with { At = l[i].At }; else l.Add(k); Keep(l);
    }
    void Keep(List<CropKey> l) { l.Sort((a, b) => a.At.CompareTo(b.At)); _c.Keys = l; if (l.Count > 0) { _c.Crop = l[0].Crop.Clone(); _c.Tilt = l[0].Tilt; } }
    int KeyAt() => _c.Keys.FindIndex(k => Math.Abs(_c.TimeOfKey(k.At) - _t) < _frame * .6);
    internal void ToggleKey()
    {
        Pause(); int i = KeyAt(); var (crop, tilt) = _c.CropAt(_t);
        if (i < 0) SetKey(new(_c.KeyTime(_t), crop.Clone(), tilt));
        else if (_c.Keys.Count == 1) _c.FixCrop(_t);
        else { var l = _c.Keys.ToList(); l.RemoveAt(i); Keep(l); }
        ShowAt(); Push();
    }
    internal void ClearKeys() { Pause(); _c.FixCrop(_t); ShowAt(); Push(); }
    internal void RemoveKey(int i) { double t = _t; _t = _c.TimeOfKey(_c.Keys[i].At); ToggleKey(); _t = t; ShowAt(); }
    internal void MoveKey(int i, double t)
    {
        // Keyframes überholen einander nicht
        double lo = Math.Max(_c.Start, i > 0 ? _c.TimeOfKey(_c.Keys[i - 1].At) + _frame : 0), hi = Math.Min(_c.End - _frame, i < _c.Keys.Count - 1 ? _c.TimeOfKey(_c.Keys[i + 1].At) - _frame : double.MaxValue); if (hi < lo) return;
        t = Math.Clamp(Quant(t), lo, hi); var l = _c.Keys.ToList(); l[i] = l[i] with { At = _c.KeyTime(t) }; Keep(l); Seek(t); Push();
    }

    // ---------------- Zeit ----------------
    double Quant(double t) => Math.Round(t / _frame) * _frame;
    internal void Seek(double t) { Pause(); _t = Math.Clamp(Quant(t), _c.Start, Math.Max(_c.Start, _c.End - _frame)); _w0.SeekTo(_t); ShowAt(); LoadPicture(); }
    void Jump(int d) { var l = _c.Keys.Select(k => _c.TimeOfKey(k.At)).Where(x => x >= _c.Start - 1e-4 && x < _c.End); var q = d > 0 ? l.Where(x => x > _t + _frame * .6).ToList() : l.Where(x => x < _t - _frame * .6).Reverse().ToList(); if (q.Count > 0) Seek(q[0]); }
    internal void PlayPause()
    {
        if (_playing) { Pause(); return; }
        if (_t >= _c.End - _frame * 1.5) Seek(_c.Start); else _w0.SeekTo(_t);
        _playing = true; _since = DateTime.UtcNow; _play.Content = "❚❚ Anhalten"; _w0.Player.Play(); _tick.Start();
    }
    void Pause() { if (!_playing) return; _playing = false; _tick.Stop(); _play.Content = "▶ Abspielen"; _w0.Player.Pause(); _t = Math.Clamp(Quant(_t), _c.Start, Math.Max(_c.Start, _c.End - _frame)); _w0.SeekTo(_t); ShowAt(); LoadPicture(); }
    void Follow()
    {
        double t = _w0.Player.Position; if (t >= _c.End - _frame || !_w0.Player.Playing && DateTime.UtcNow - _since > TimeSpan.FromSeconds(2)) { _t = Math.Min(t, _c.End - _frame); Pause(); return; }
        _t = Math.Max(_c.Start, t); ShowAt(); LoadPicture();
    }
    void ShowAt()
    {
        var (crop, tilt) = _c.CropAt(_t); var k = crop.Oriented(_c.Video); _r = _base = new(k.Left * _w, k.Top * _h, k.W * _w, k.H * _h); _a = tilt; Draw();
    }

    // ---------------- Rahmen ----------------
    Point Centre => new(_r.X + _r.Width / 2, _r.Y + _r.Height / 2);
    // Das Bild neigt sich im Ergebnis nach rechts, also liegt der Rahmen hier nach links geneigt auf dem Bild
    static Point Turn_(Point p, Point c, double deg) { double a = deg * Math.PI / 180, x = p.X - c.X, y = p.Y - c.Y; return new(c.X + x * Math.Cos(a) - y * Math.Sin(a), c.Y + x * Math.Sin(a) + y * Math.Cos(a)); }
    internal string Zone(Point q)
    {
        const double g = 9; string s = ""; q = Turn_(q, Centre, _a);
        if (q.X < _r.X - g || q.X > _r.Right + g || q.Y < _r.Y - g || q.Y > _r.Bottom + g) return "";
        if (Math.Abs(q.X - _r.X) < g) s = "l"; else if (Math.Abs(q.X - _r.Right) < g) s = "r";
        if (Math.Abs(q.Y - _r.Y) < g) s += "t"; else if (Math.Abs(q.Y - _r.Bottom) < g) s += "b";
        return s == "" ? "m" : s;
    }
    internal void Grab(Point q) { _start = q; _r0 = _r; _grab = Zone(q); }
    internal void DragTo(Point q)
    {
        if (_grab == "") return; var r = _r0; var c0 = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        if (_grab == "m") { Change(new(Math.Clamp(r.X + q.X - _start.X, 0, _w - r.Width), Math.Clamp(r.Y + q.Y - _start.Y, 0, _h - r.Height), r.Width, r.Height), _a); return; }
        // Geneigter Rahmen: in seinen eigenen Achsen rechnen, die Bildgrenzen prüft danach Inside
        Point a0 = Turn_(_start, c0, _a), a1 = Turn_(q, c0, _a); double dx = a1.X - a0.X, dy = a1.Y - a0.Y, x0 = _a == 0 ? 0 : -_w, y0 = _a == 0 ? 0 : -_h, x1 = _a == 0 ? _w : 2 * _w, y1 = _a == 0 ? _h : 2 * _h;
        double min = Math.Max(12, Math.Min(_w, _h) * .03), l = r.X, t = r.Y, ri = r.Right, b = r.Bottom;
        if (_grab.Contains('l')) l = Math.Clamp(l + dx, x0, Math.Max(x0, ri - min)); if (_grab.Contains('r')) ri = Math.Clamp(ri + dx, Math.Min(x1, l + min), x1);
        if (_grab.Contains('t')) t = Math.Clamp(t + dy, y0, Math.Max(y0, b - min)); if (_grab.Contains('b')) b = Math.Clamp(b + dy, Math.Min(y1, t + min), y1);
        double a = _asp[_aspect.SelectedIndex];
        if (a > 0)
        {
            // Festes Seitenverhältnis: gegenüberliegende Seite bleibt stehen, Größe auf das Bild begrenzt
            bool fromLeft = _grab.Contains('l'), fromTop = _grab.Contains('t');
            double maxW = Math.Min(fromLeft ? ri - x0 : x1 - l, (fromTop ? b - y0 : y1 - t) * a), w = Math.Min(Math.Max(_grab is "t" or "b" ? (b - t) * a : ri - l, min), maxW), h = w / a;
            if (fromLeft) l = ri - w; else ri = l + w;
            if (fromTop) t = b - h; else b = t + h;
        }
        var m = Turn_(new((l + ri) / 2, (t + b) / 2), c0, -_a); Change(new(m.X - (ri - l) / 2, m.Y - (b - t) / 2, ri - l, b - t), _a);
    }
    void Draw()
    {
        var r = _r; var turn = new RotateTransform(-_a, Centre.X, Centre.Y); _over.RenderTransform = turn;
        Canvas.SetLeft(_box, r.X); Canvas.SetTop(_box, r.Y); _box.Width = r.Width; _box.Height = r.Height;
        _shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new(0, 0, _w, _h)), new RectangleGeometry(r) { Transform = turn });
        double[] xs = { r.X, r.X + r.Width / 2, r.Right }, ys = { r.Y, r.Y + r.Height / 2, r.Bottom }; int n = 0; bool flat = _a == 0;
        for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++) if (x != 1 || y != 1) { double gx = xs[x] - 4.5, gy = ys[y] - 4.5; Canvas.SetLeft(_grips[n], flat ? Math.Clamp(gx, 0, _w - 9) : gx); Canvas.SetTop(_grips[n++], flat ? Math.Clamp(gy, 0, _h - 9) : gy); }
        for (int i = 0; i < 2; i++)
        {
            double x = r.X + r.Width * (i + 1) / 3, y = r.Y + r.Height * (i + 1) / 3;
            (_thirds[i].X1, _thirds[i].X2, _thirds[i].Y1, _thirds[i].Y2) = (x, x, r.Y, r.Bottom); (_thirds[i + 2].X1, _thirds[i + 2].X2, _thirds[i + 2].Y1, _thirds[i + 2].Y2) = (r.X, r.Right, y, y);
        }
        Labels();
    }
    void Labels()
    {
        bool swap = _c.Video.Rotation is 90 or 270; _info.Text = $"{_r.Width / _w * (swap ? _m.Height : _m.Width):0} × {_r.Height / _h * (swap ? _m.Width : _m.Height):0} Pixel";
        _busy = true; _tilt.Value = _a; if (!_deg.IsKeyboardFocused || _playing) _deg.Text = _a.ToString("0.#", CultureInfo.CurrentCulture); _busy = false;
        int n = _c.Keys.Count; _key.Content = KeyAt() >= 0 ? "◆ Keyframe entfernen" : "◇ Keyframe setzen"; _prev.IsEnabled = _next.IsEnabled = n > 0; _ease.IsEnabled = n > 1; _time.Text = $"{_t - _c.Start:0.00} s von {_c.Duration:0.00} s"; _strip.InvalidateVisual();
        _hint.Text = n == 0 ? "Der Rahmen gilt für den ganzen Clip. Für einen Zoom im Clip: Keyframe setzen, Cursor auf der Zeitleiste weiterziehen, Rahmen ändern."
            : "Eine Änderung am Rahmen setzt am Cursor einen Keyframe, dazwischen läuft die Bewegung von selbst. Rauten lassen sich ziehen, Rechtsklick entfernt sie.";
    }
    /// <summary>Rahmen im sichtbaren (gedrehten, gespiegelten) Bild.</summary>
    internal CropRect Current() { double Z(double v) => v < .0008 ? 0 : v; return new() { Left = Z(_r.X / _w), Top = Z(_r.Y / _h), Right = Z(1 - _r.Right / _w), Bottom = Z(1 - _r.Bottom / _h) }; }
    protected override void Accept() { Pause(); DialogResult = true; }

    /// <summary>Zeitleiste des Clips mit Cursor und Keyframes.</summary>
    internal sealed class KeyStrip : FrameworkElement
    {
        const double Pad = 9; readonly CropDialog _d; int _key = -1; bool _down;
        public KeyStrip(CropDialog d) { _d = d; Cursor = Cursors.Hand; ToolTip = null; }
        Clip C => _d._c;
        internal double X(double t) => Pad + (t - C.Start) / Math.Max(1e-6, C.Duration) * Math.Max(1, ActualWidth - 2 * Pad);
        double T(double x) => C.Start + (x - Pad) / Math.Max(1, ActualWidth - 2 * Pad) * C.Duration;
        int Hit(Point p) { int b = -1; double best = 8; for (int i = 0; i < C.Keys.Count; i++) { double q = Math.Abs(X(C.TimeOfKey(C.Keys[i].At)) - p.X); if (q < best) { best = q; b = i; } } return b; }
        internal void Down(Point p) { _down = true; _key = Hit(p); if (_key >= 0) _d.Seek(C.TimeOfKey(C.Keys[_key].At)); else _d.Seek(T(p.X)); }
        internal void Move(Point p) { if (!_down) return; if (_key >= 0) _d.MoveKey(_key, T(p.X)); else _d.Seek(T(p.X)); }
        internal void Up() { _down = false; _key = -1; }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { _d.Focus(); CaptureMouse(); Down(e.GetPosition(this)); }
        protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Move(e.GetPosition(this)); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { Up(); ReleaseMouseCapture(); }
        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            int i = Hit(e.GetPosition(this)); var m = new ContextMenu();
            var one = new MenuItem { Header = "Keyframe entfernen", IsEnabled = i >= 0 }; one.Click += (_, _) => { if (i < C.Keys.Count) _d.RemoveKey(i); }; var all = new MenuItem { Header = "Alle Keyframes entfernen", IsEnabled = C.Keys.Count > 0 }; all.Click += (_, _) => _d.ClearKeys();
            m.Items.Add(one); m.Items.Add(all); m.PlacementTarget = this; m.IsOpen = true; e.Handled = true;
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, y = h / 2; dc.DrawRectangle(Timeline.B("#1B1B1B"), null, new(0, 0, w, h)); dc.DrawRectangle(Timeline.B("#3A3A3A"), null, new(Pad, y - 2, Math.Max(1, w - 2 * Pad), 4));
            double step = new[] { .1, .5, 1, 5, 10, 60, 300, 1800 }.FirstOrDefault(s => s / Math.Max(.01, C.Duration) * w > 40, 7200); for (double s = 0; s <= C.Duration + 1e-6; s += step) dc.DrawRectangle(Timeline.B("#5A5A5A"), null, new(X(C.Start + s), h - 6, 1, 6));
            var ks = C.Keys.Select(k => C.TimeOfKey(k.At)).ToList(); if (ks.Count > 1) { double a = Math.Clamp(X(ks[0]), Pad, w - Pad), b = Math.Clamp(X(ks[^1]), Pad, w - Pad); dc.DrawRectangle(Timeline.B("#1E7FE0"), null, new(a, y - 2, Math.Max(0, b - a), 4)); }
            double cx = X(_d._t); dc.DrawRectangle(Timeline.B("#FF6A3D"), null, new(cx - .75, 0, 1.5, h));
            foreach (var k in ks) { if (k < C.Start - 1e-4 || k > C.End) continue; double x = X(k); var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new(x, y - 7), true, true); c.LineTo(new(x + 7, y), true, false); c.LineTo(new(x, y + 7), true, false); c.LineTo(new(x - 7, y), true, false); } dc.DrawGeometry(Math.Abs(k - _d._t) < _d._frame * .6 ? Timeline.B("#FFD84A") : Brushes.White, new Pen(Brushes.Black, .7), g); }
        }
    }
}
