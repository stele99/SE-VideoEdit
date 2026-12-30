using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SEVideo.Core;

namespace SEVideo;

/// <summary>Filmstreifen einer Aufnahme mit Highlights (blau) und eigenen Fokus-Punkten (gelb).</summary>
sealed class FocusStrip : FrameworkElement
{
    const double Film = 50, Curve = 20, Pad = 9; // Pad: Platz für die Griffe über dem Film
    readonly AutoCutDialog _d; double _from, _len; double? _drag; bool _moved; Point _down; double _hover = -1;
    public CutSource S { get; }
    public List<CutPiece> Pieces { get; set; } = new();

    public FocusStrip(AutoCutDialog d, CutSource s) { _d = d; S = s; _len = s.Media.Duration; Height = Film + Curve + Pad + 3; ClipToBounds = true; Focusable = false; Cursor = Cursors.Hand; }

    double X(double t) => (t - _from) / _len * ActualWidth;
    double T(double x) => Math.Clamp(_from + x / Math.Max(1, ActualWidth) * _len, 0, S.Media.Duration);
    public double XOf(double t) => X(t);
    double? Near(double x, IEnumerable<double> l) { var c = l.Where(t => Math.Abs(X(t) - x) < 8).ToList(); return c.Count == 0 ? null : c.MinBy(t => Math.Abs(X(t) - x)); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth; if (w < 4) return;
        dc.DrawRectangle(Timeline.B("#181818"), null, new(0, 0, w, ActualHeight));
        if (!S.Use) dc.PushOpacity(.3);
        double tw = Math.Max(24, Film * S.Media.Width / Math.Max(1, S.Media.Height));
        if (_d.InView(this))
            for (double x = 0; x < w; x += tw)
            {
                double step = Math.Max(.5, Math.Round(_len / w * tw * 2) / 2), t = Math.Min(Math.Round(T(x + tw / 2) / step) * step, Math.Max(0, S.Media.Duration - .2));
                if (_d.Thumbs.Get(S.Media, t) is { } b) dc.DrawImage(b, new(x, Pad, tw, Film));
            }
        double y0 = Pad + Film;
        if (S.A is { Count: > 0 } a)
        {
            // Was nicht im Film landet, wird abgedunkelt
            var dim = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)); double at = 0;
            foreach (var p in Pieces.OrderBy(p => p.From)) { double l = Math.Clamp(X(p.From), 0, w), r = Math.Clamp(X(p.To), 0, w); if (l > at) dc.DrawRectangle(dim, null, new(at, Pad, l - at, Film)); if (r > l) dc.DrawRectangle(null, new(Timeline.B("#5DB0FF"), 2), new(l + 1, Pad + 1, Math.Max(1, r - l - 2), Film - 2)); at = Math.Max(at, r); }
            if (at < w) dc.DrawRectangle(dim, null, new(at, Pad, w - at, Film));
            var g = new StreamGeometry(); int max = Math.Max(1, (int)a.Score.Max());
            using (var c = g.Open())
            {
                c.BeginFigure(new(0, y0 + Curve), true, true);
                for (double x = 0; x <= w; x += 2) { int i0 = a.At(T(x)), i1 = Math.Max(i0, a.At(T(x + 2))), v = 0; for (int i = i0; i <= i1; i++) v = Math.Max(v, a.Score[i]); c.LineTo(new(x, y0 + Curve - (Curve - 2) * v / max), true, false); }
                c.LineTo(new(w, y0 + Curve), true, false);
            }
            dc.DrawGeometry(Timeline.B("#2F6E9E"), null, g);
            var sc = new Pen(Timeline.B("#888888"), 1); foreach (int s in a.Scenes.Skip(1)) { double x = Math.Round(X(s * ClipAnalysis.Step)) + .5; if (x > 0 && x < w) dc.DrawLine(sc, new(x, y0), new(x, y0 + Curve)); }
            foreach (var t in S.Auto) Mark(dc, X(t), Timeline.B("#5DB0FF"), 4);
        }
        foreach (var t in S.User) Mark(dc, X(t), Timeline.B("#FFD23F"), 6);
        if (_hover >= 0) dc.DrawLine(new(Brushes.White, 1), new(_hover, Pad), new(_hover, y0 + Curve));
        if (!S.Use) dc.Pop();
    }
    void Mark(DrawingContext dc, double x, Brush b, double r)
    {
        if (x < -r || x > ActualWidth + r) return; x = Math.Clamp(x, r, ActualWidth - r);
        dc.DrawLine(new(b, r > 5 ? 2 : 1), new(x, Pad), new(x, Pad + Film));
        var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new(x, Pad + r - 1), true, true); c.LineTo(new(x - r, Pad - 1), true, false); c.LineTo(new(x, Pad - r - 1), true, false); c.LineTo(new(x + r, Pad - 1), true, false); }
        dc.DrawGeometry(b, new(Brushes.Black, .7), g);
    }

    internal void Down(Point p, bool right)
    {
        if (S.A == null || !S.Use) return;
        double? u = Near(p.X, S.User), a = Near(p.X, S.Auto);
        if (right) { if (u is { } x) S.User.Remove(x); else if (a is { } y) S.Removed.Add(y); else return; Changed(); return; }
        _down = p; _moved = false;
        if (u is { } q) { _drag = q; return; }
        // Ein erkanntes Highlight wird beim Anfassen zum eigenen Punkt
        double t = a ?? T(p.X); if (a is { } z) S.Removed.Add(z);
        S.User.Add(t); _drag = t; Changed();
    }
    internal void Move(Point p)
    {
        _hover = Math.Clamp(p.X, 0, ActualWidth);
        if (_drag is { } d)
        {
            if (!_moved && Math.Abs(p.X - _down.X) < 3) return; _moved = true;
            double t = T(p.X); S.User.Remove(d); S.User.Add(t); _drag = t; Changed(false);
        }
        _d.ShowFrame(S.Media, _drag ?? T(p.X)); InvalidateVisual();
    }
    internal void Up() { if (_drag == null) return; _drag = null; Changed(); }
    void Changed(bool save = true) { S.User.Sort(); if (save) S.SaveMarks(); InvalidateVisual(); _d.Replan(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); Down(e.GetPosition(this), false); _d.ShowFrame(S.Media, _drag ?? T(e.GetPosition(this).X)); e.Handled = true; }
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) { Down(e.GetPosition(this), true); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) => Move(e.GetPosition(this));
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { Up(); ReleaseMouseCapture(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) => Up();
    protected override void OnMouseLeave(MouseEventArgs e) { _hover = -1; InvalidateVisual(); }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control) Zoom(e.GetPosition(this).X, e.Delta > 0 ? 1 / 1.5 : 1.5);
        else if (Keyboard.Modifiers == ModifierKeys.Shift) { _from = Math.Clamp(_from - Math.Sign(e.Delta) * _len / 6, 0, S.Media.Duration - _len); InvalidateVisual(); }
        else return;
        e.Handled = true;
    }
    internal void Zoom(double x, double k) { double t = T(x), n = Math.Clamp(_len * k, Math.Min(4, S.Media.Duration), S.Media.Duration); _from = Math.Clamp(t - x / Math.Max(1, ActualWidth) * n, 0, S.Media.Duration - n); _len = n; InvalidateVisual(); }
}

/// <summary>„Automatisch schneiden“: Aufnahmen auswerten, Fokus setzen, fertigen Schnitt auf die Timeline legen.</summary>
public sealed class AutoCutDialog : DialogBase
{
    sealed class Row { public required CutSource S; public required FocusStrip Strip; public required FrameworkElement El; public required TextBlock Info; public string? Error; public double Done; }
    readonly List<Row> _rows = new(); readonly StackPanel _list = new(); readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly TextBox _len = new() { Width = 62, Text = "2:00" }; readonly ComboBox _pace = Box(130, 1, "Ruhig", "Normal", "Schnell"), _join = Box(150, 0, "Überblendungen", "Harte Schnitte"), _order = Box(170, 0, "Nach Aufnahmezeit", "Wie in der Liste"), _sound = Box(250, 0, "Sprache hervorheben, Rest leise", "Voll", "Aus");
    readonly CheckBox _level = new() { Content = "Lautstärke der Clips angleichen", IsChecked = true };
    readonly TextBlock _music = Txt("keine"), _plan = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold }, _time = Txt("Mit der Maus über einen Filmstreifen fahren"), _empty = new() { Text = "Videos hierher ziehen oder oben „Videos …“ oder „Ordner …“ wählen", Margin = new(0, 120, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Foreground = Timeline.B("#A3A3A3"), FontSize = 14 };
    readonly Image _img = new() { Stretch = Stretch.Uniform }; readonly ProgressBar _bar = new() { Maximum = 1, Height = 6, Margin = new(0, 8, 0, 0), Visibility = Visibility.Hidden }; readonly Button _noMusic, _likeMusic;
    readonly CancellationTokenSource _quit = new(); readonly SemaphoreSlim _slots = new(2); Lazy<Analyzer> _ai = new(() => new Analyzer()); int _busy; bool _closed;
    readonly CutOptions _o = new(); internal ThumbService Thumbs { get; }
    MediaInfo? _want; double _wantT; bool _showing;

    /// <summary>Fertiger Schnitt, sobald der Nutzer zugestimmt hat.</summary>
    public List<CutPiece>? Result { get; private set; }
    public CutOptions Options => _o;
    internal bool Busy => _busy > 0; internal IEnumerable<FocusStrip> Strips => _rows.Select(r => r.Strip); internal string PlanText => _plan.Text; internal TextBox LengthBox => _len; internal ComboBox Pace => _pace; internal List<CutPiece> Planned { get; private set; } = new();

    static ComboBox Box(double w, int i, params string[] s) => new() { Width = w, ItemsSource = s, SelectedIndex = i };

    public AutoCutDialog(Window o, ThumbService thumbs) : base(o, "Automatisch schneiden", "Auf die Timeline")
    {
        Thumbs = thumbs; SizeToContent = SizeToContent.Manual; ResizeMode = ResizeMode.CanResize; Width = 1180; Height = 760; MinWidth = 900; MinHeight = 520; AllowDrop = true; Ok.IsDefault = false; Ok.MinWidth = 130;
        Button B(string t, Action a, string tip = "") { var b = new Button { Content = t, Padding = new(10, 2, 10, 2), Margin = new(0, 0, 6, 0), Height = 27, ToolTip = tip == "" ? null : tip }; b.Click += (_, _) => a(); return b; }
        var bar = new DockPanel { Margin = new(0, 0, 0, 8), LastChildFill = false };
        bar.Children.Add(B("Videos …", PickFiles)); bar.Children.Add(B("Ordner …", PickFolder, "Alle Videos eines Ordners samt Unterordnern"));
        bar.Children.Add(new TextBlock { Text = "Klick setzt einen Fokus · Ziehen verschiebt · Rechtsklick entfernt · Strg+Mausrad zoomt", Foreground = Timeline.B("#A3A3A3"), VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 0, 0) });
        DockPanel.SetDock(bar, Dock.Top); Root.Children.Add(bar);

        var side = new StackPanel { Width = 392, Margin = new(14, 0, 0, 0) }; DockPanel.SetDock(side, Dock.Right); Root.Children.Add(side);
        side.Children.Add(new Border { Height = 220, Background = Brushes.Black, Child = _img }); side.Children.Add(new Border { Child = _time, Margin = new(0, 5, 0, 0) });
        side.Children.Add(Head("FILM")); _noMusic = B("Entfernen", () => SetMusic(null)); _likeMusic = B("wie Musik", () => { if (_o.Music is { } m) _len.Text = Show(m.Duration); }, "Film so lang wie die Musik"); _noMusic.Visibility = _likeMusic.Visibility = Visibility.Collapsed; _likeMusic.Margin = new(6, 0, 0, 0);
        side.Children.Add(Line("Länge (min:s)", _len, _likeMusic)); side.Children.Add(Line("Schnitttempo", _pace)); side.Children.Add(Line("Übergänge", _join)); side.Children.Add(Line("Reihenfolge", _order));
        side.Children.Add(Head("TON")); side.Children.Add(Line("Musik", B("Wählen …", PickMusic, "Die Schnitte legen sich auf den Takt"), _noMusic)); _music.TextTrimming = TextTrimming.CharacterEllipsis; _music.Margin = new(130, 0, 0, 4); side.Children.Add(_music); side.Children.Add(Line("Originalton", _sound)); _level.Foreground = Foreground; side.Children.Add(Line("", _level)); _level.Click += (_, _) => Replan();
        side.Children.Add(Head("ERGEBNIS")); side.Children.Add(_plan); side.Children.Add(_bar);

        var g = new Grid(); g.Children.Add(_empty); g.Children.Add(_scroll); _scroll.Content = _list; Root.Children.Add(g);
        _scroll.ScrollChanged += (_, _) => Redraw(); Thumbs.Updated += OnThumb;
        foreach (var c in new[] { _pace, _join, _order, _sound }) c.SelectionChanged += (_, _) => Replan(); _len.TextChanged += (_, _) => Replan();
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) _ = Add(f); e.Handled = true; };
        Closed += (_, _) => { _closed = true; _quit.Cancel(); Thumbs.Updated -= OnThumb; if (_busy == 0) FreeAi(); };
        Replan();
    }

    void FreeAi() { if (_ai.IsValueCreated) try { _ai.Value.Dispose(); } catch (MediaException) { } }
    bool _due; void OnThumb() { if (_due) return; _due = true; Dispatcher.BeginInvoke(async () => { await Task.Delay(120); _due = false; Redraw(); }); }
    void Redraw() { foreach (var r in _rows) if (InView(r.Strip)) r.Strip.InvalidateVisual(); }
    internal bool InView(FrameworkElement e)
    {
        if (!e.IsDescendantOf(_scroll)) return false; double y = e.TransformToAncestor(_scroll).Transform(new()).Y; return y < _scroll.ActualHeight + 60 && y + e.ActualHeight > -60;
    }
    static string Show(double t) => $"{(int)(t + .5) / 60}:{(int)(t + .5) % 60:00}";
    static double ParseLength(string s)
    {
        var p = s.Trim().Split(':'); if (p.Length > 3) return 0; double v = 0;
        foreach (var x in p) { if (!double.TryParse(x.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)) return 0; v = v * 60 + d; }
        return v is >= 2 and <= 36000 ? v : 0;
    }

    void PickFiles() { var d = new OpenFileDialog { Multiselect = true, Filter = "Videos|" + string.Join(";", MediaProbe.VideoExt.Select(x => "*" + x)) }; if (d.ShowDialog(this) == true) _ = Add(d.FileNames); }
    void PickFolder() { var d = new OpenFolderDialog { Multiselect = true }; if (d.ShowDialog(this) == true) _ = Add(d.FolderNames); }
    void PickMusic() { var d = new OpenFileDialog { Filter = "Musik|" + string.Join(";", MediaProbe.AudioExt.Select(x => "*" + x)) }; if (d.ShowDialog(this) == true) _ = LoadMusic(d.FileName); }
    void SetMusic(MediaInfo? m) { _o.Music = m; _o.Beats = new(); _music.Text = m == null ? "keine" : $"{m.Name} ({Show(m.Duration)})"; _music.ToolTip = m?.Path; _noMusic.Visibility = _likeMusic.Visibility = m == null ? Visibility.Collapsed : Visibility.Visible; Replan(); }
    internal async Task LoadMusic(string f)
    {
        try
        {
            var m = await Task.Run(() => MediaProbe.Probe(f)); if (!m.HasAudio) throw new MediaException("Die Datei enthält keinen Ton."); SetMusic(m); var b = await Task.Run(() => Beats.Find(f, m.Duration, _quit.Token)); if (_o.Music != m) return; _o.Beats = b;
            _music.Text = $"{m.Name} ({Show(m.Duration)}{(b.Count > 1 ? $", etwa {60 * (b.Count - 1) / (b[^1] - b[0]):0} Schläge/min" : ", kein Takt erkannt")})"; Replan();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is MediaException or IOException or UnauthorizedAccessException) { SetMusic(null); _music.Text = "nicht lesbar: " + e.Message; }
    }

    internal async Task Add(IEnumerable<string> paths)
    {
        var walk = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        var files = await Task.Run(() => paths.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p, "*", walk).Order() : new[] { p }.AsEnumerable()).Where(f => MediaProbe.VideoExt.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList());
        var jobs = new List<Task>(); int bad = 0; _busy++;
        try
        {
            foreach (var f in files)
            {
                if (_closed) return; if (!_known.Add(f)) continue;
                MediaInfo m; try { m = await Task.Run(() => MediaProbe.Probe(f)); } catch (Exception e) when (e is MediaException or IOException or UnauthorizedAccessException) { bad++; continue; }
                if (!m.HasVideo) { bad++; continue; }
                var r = AddRow(m); jobs.Add(Analyze(r));
            }
            await Task.WhenAll(jobs);
        }
        finally { _busy--; if (_closed && _busy == 0) FreeAi(); else Replan(); }
        if (bad > 0 && !_closed) MessageBox.Show(this, bad == 1 ? "Eine Datei konnte nicht gelesen werden und wurde ausgelassen." : $"{bad} Dateien konnten nicht gelesen werden und wurden ausgelassen.", "SEVideo", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    Row AddRow(MediaInfo m)
    {
        var s = new CutSource { Media = m }; s.LoadMarks(); var strip = new FocusStrip(this, s); var info = new TextBlock { Foreground = Timeline.B("#A3A3A3"), Text = "wartet …", HorizontalAlignment = HorizontalAlignment.Right };
        var use = new CheckBox { IsChecked = true, Content = $"{m.Name}   {Show(m.Duration)}", Foreground = Foreground }; use.Click += (_, _) => { s.Use = use.IsChecked == true; strip.InvalidateVisual(); Replan(); };
        var top = new DockPanel { Margin = new(0, 0, 0, 3) }; DockPanel.SetDock(use, Dock.Left); top.Children.Add(use); top.Children.Add(info);
        var el = new StackPanel { Margin = new(0, 0, 8, 12) }; el.Children.Add(top); el.Children.Add(strip); _list.Children.Add(el); _empty.Visibility = Visibility.Collapsed;
        var r = new Row { S = s, Strip = strip, El = el, Info = info }; _rows.Add(r); return r;
    }

    async Task Analyze(Row r)
    {
        try
        {
            await _slots.WaitAsync(_quit.Token);
            try
            {
                long next = 0;
                r.S.A = await Task.Run(() => _ai.Value.Run(r.S.Media, x => { long now = Environment.TickCount64; if (now < next) return; next = now + 200; Dispatcher.BeginInvoke(() => { if (r.S.A != null) return; r.Done = x; r.Info.Text = $"wird ausgewertet … {x * 100:0} %"; Progress(); }); }, _quit.Token));
            }
            finally { _slots.Release(); }
            r.Done = 1; r.Info.Text = "";
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { App.Log(e); r.Done = 1; r.S.Use = false; r.Info.Text = r.Error = "nicht auswertbar: " + e.Message; r.Info.Foreground = Timeline.B("#FF8A7A"); }
        if (!_closed) { Progress(); ReplanSoon(); }
    }
    /// <summary>Beim Auswerten vieler Dateien höchstens zweimal pro Sekunde neu planen.</summary>
    async void ReplanSoon() { if (_soon) return; _soon = true; await Task.Delay(500); _soon = false; if (!_closed) Replan(); }
    bool _soon; readonly HashSet<string> _known = new(StringComparer.OrdinalIgnoreCase);
    void Progress() { double all = _rows.Sum(r => r.S.Media.Duration); _bar.Value = all > 0 ? _rows.Sum(r => r.Done * r.S.Media.Duration) / all : 0; _bar.Visibility = _busy > 0 ? Visibility.Visible : Visibility.Hidden; }

    internal void Replan()
    {
        if (_plan == null) return; Progress(); double want = ParseLength(_len.Text);
        _o.Target = want; _o.Shot = _pace.SelectedIndex switch { 0 => 7, 2 => 2.4, _ => 4 }; _o.Fade = _join.SelectedIndex == 0 ? Math.Min(.6, _o.Shot * .15) : 0; _o.ByDate = _order.SelectedIndex == 0; _o.Sound = (CutSound)_sound.SelectedIndex; _o.Level = _level.IsChecked == true; _level.IsEnabled = _o.Sound != CutSound.Off;
        Planned = want > 0 ? AutoCut.Plan(_rows.Select(r => r.S).ToList(), _o) : new();
        var by = Planned.ToLookup(p => p.Source); foreach (var r in _rows) { r.Strip.Pieces = by[r.S].ToList(); if (InView(r.Strip)) r.Strip.InvalidateVisual(); if (r.S.A != null && r.Error == null) r.Info.Text = !r.S.Use ? "ausgelassen" : r.Strip.Pieces.Count == 0 ? "kommt nicht vor" : $"{r.Strip.Pieces.Count} {(r.Strip.Pieces.Count == 1 ? "Ausschnitt" : "Ausschnitte")}, {r.Strip.Pieces.Sum(p => p.Length):0} s"; }
        double len = Planned.Sum(p => p.Length); Ok.IsEnabled = Planned.Count > 0;
        _plan.Text = want <= 0 ? "Bitte eine Länge ab 0:02 angeben, zum Beispiel 3:00." : _rows.Count == 0 ? "Noch keine Videos gewählt." : Planned.Count == 0 ? (_busy > 0 ? "Videos werden ausgewertet …" : "Keine brauchbaren Stellen gefunden. Setze selbst einen Fokus.")
            : $"{Show(len)} aus {Planned.Count} {(Planned.Count == 1 ? "Ausschnitt" : "Ausschnitten")}" + (_busy > 0 ? "\nWeitere Videos werden noch ausgewertet …" : len < want * .9 ? "\nMehr gute Stellen gibt es nicht. Mit eigenen Punkten wird der Film länger." : len > want * 1.1 ? "\nDeine Fokus-Punkte brauchen mehr als die Wunschlänge." : "");
    }

    /// <summary>Zeigt das Bild unter der Maus; es zählt immer nur die letzte Stelle.</summary>
    internal async void ShowFrame(MediaInfo m, double t)
    {
        _want = m; _wantT = t; _time.Text = $"{m.Name} – {(int)t / 60}:{t % 60:00.0}"; if (_showing) return; _showing = true;
        VideoReader? r = null;
        try
        {
            while (_want is { } w && !_closed)
            {
                double at = Math.Min(_wantT, Math.Max(0, w.Duration - .1)); _want = null; if (r?.Path != w.Path) { r?.Dispose(); r = null; }
                double k = Math.Min(392.0 / w.Width, 220.0 / w.Height); int iw = Math.Max(2, (int)(w.Width * k)), ih = Math.Max(2, (int)(w.Height * k)); var old = r;
                (r, var b) = await Task.Run(() => { var x = old ?? new VideoReader(w.Path); using var f = x.GetFrame(at, 0, 0, 1, 1, iw, ih); return (x, f?.ToBitmap()); }); if (b != null) _img.Source = b;
            }
        }
        catch (Exception e) when (e is MediaException or IOException) { }
        finally { r?.Dispose(); _showing = false; }
    }

    protected override void Accept() { if (Planned.Count == 0) return; Result = Planned; Close(); }
}
