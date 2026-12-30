using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SEVideo.Core;

namespace SEVideo;

/// <summary>Eigenschaften und Effekte der ausgewählten Clips.</summary>
public sealed class Inspector : DockPanel
{
    readonly MainWindow _w; readonly List<Action> _refresh = new(); bool _busy;
    string _shape = "?";
    // Je Abschnitt eine Seite, ausgewählt über die Reiter am linken Rand
    readonly StackPanel _root = new() { Margin = new(10, 6, 10, 12) }, _tabs = new() { Margin = new(0, 6, 0, 0) }; StackPanel _page = new(); readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }; readonly Border _side = new() { Width = 104, Background = Timeline.B("#1F1F1F") };
    readonly List<(string Name, System.Windows.Controls.Primitives.ToggleButton Tab, StackPanel Page)> _pages = new(); string _want = Prefs.Current.Tab;
    internal IEnumerable<string> Tabs => _pages.Select(x => x.Name); internal string Open => _pages.FirstOrDefault(x => x.Page.Visibility == Visibility.Visible).Name ?? "";

    static readonly (string, Action<Clip>)[] VideoPresets =
    {
        ("Schwarzweiß", c => c.Video.Saturation = -100),
        ("Sepia", c => c.Video.Sepia = 100),
        ("Warm", c => { c.Video.Temperature = 35; c.Video.Saturation = 10; }),
        ("Kalt", c => { c.Video.Temperature = -35; c.Video.Contrast = 5; }),
        ("Kräftig", c => { c.Video.Contrast = 18; c.Video.Saturation = 35; c.Video.Sharpen = 20; }),
        ("Vintage", c => { c.Video.Sepia = 45; c.Video.Contrast = -12; c.Video.Vignette = 60; c.Video.Saturation = -20; }),
        ("Dunkles aufhellen", c => { c.Video.Gamma = 1.45; c.Video.Contrast = 8; }),
        ("Weichgezeichnet", c => c.Video.Blur = 25),
    };
    static readonly (string, Action<AudioFx>)[] AudioPresets =
    {
        ("Stimme klarer", a => { a.LowCut = 90; a.Mid = 3; a.Treble = 3; }),
        ("Wind/Rumpeln mindern", a => { a.LowCut = 160; a.Bass = -4; }),
        ("Rauschen mindern", a => { a.HighCut = 7500; a.Treble = -3; }),
        ("Mehr Bass", a => a.Bass = 7),
        ("Telefon", a => { a.LowCut = 400; a.HighCut = 3200; a.Mid = 5; }),
    };

    public Inspector(MainWindow w)
    {
        _w = w; Background = Timeline.B("#262626"); _side.Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _tabs }; SetDock(_side, Dock.Left); Children.Add(_side); _scroll.Content = _root; Children.Add(_scroll);
        w.Doc.SelectionChanged += Rebuild; w.Doc.Changed += Rebuild;
        Rebuild();
    }

    List<Clip> Of(TrackKind k) => _w.Doc.P.Tracks.Where(t => t.Kind == k).SelectMany(t => t.Clips).Where(c => _w.Doc.Selection.Contains(c.Id)).OrderBy(c => c.Start).ToList();
    void Apply(TrackKind kind, string label, Action<Clip> set, string key = "")
    {
        var ids = Of(kind).Select(c => c.Id).ToHashSet();
        _w.Doc.Edit(label, p => { foreach (var c in p.AllClips) if (ids.Contains(c.Id)) set(c); }, key);
    }

    void Rebuild()
    {
        var v = Of(TrackKind.Video); var a = Of(TrackKind.Audio);
        string shape = $"{(v.Count > 0 && v.All(c => c.Text != null) ? "t" + (v.Select(c => c.Text!.Kind).Distinct().Count() == 1 ? v[0].Text!.Kind : "m") : "")}{(v.Count > 0 ? 1 : 0)}{(a.Count > 0 ? 1 : 0)}{(v.Count > 1 || a.Count > 1 ? "m" : "")}";
        if (shape != _shape) { _shape = shape; Build(v.Count, a.Count); }
        _busy = true; foreach (var r in _refresh) r(); _busy = false;
    }

    void Build(int v, int a)
    {
        _root.Children.Clear(); _refresh.Clear(); _tabs.Children.Clear(); _pages.Clear(); _side.Visibility = v + a == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (v + a == 0)
        {
            _root.Children.Add(new TextBlock { Text = "Kein Clip ausgewählt.\n\nKlicke in der Timeline auf einen Clip, um Bild, Ton, Blenden und Effekte einzustellen.", TextWrapping = TextWrapping.Wrap, Foreground = Timeline.B("#A3A3A3"), Margin = new(4, 10, 4, 0) });
            return;
        }
        var title = new TextBlock { FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 0, 0, 2) };
        _refresh.Add(() => { var c = Of(TrackKind.Video).Concat(Of(TrackKind.Audio)).ToList(); if (c.Count > 0) title.Text = c.Select(x => x.Name).Distinct().Count() == 1 ? c[0].Name : $"{c.Count} Clips ausgewählt"; });
        _root.Children.Add(title);
        var vs = Of(TrackKind.Video); if (v > 0 && vs.All(c => c.Text != null)) BuildText(vs[0].Text!.Kind); else if (v > 0) BuildVideo();
        if (a > 0) BuildAudio();
        Show(_pages.Any(x => x.Name == _want) ? _want : _pages[0].Name, false);
    }

    /// <summary>Zeigt einen Abschnitt; eigene Wahl bleibt auch für die nächsten Clips und den nächsten Start gemerkt.</summary>
    internal void Show(string name, bool remember = true)
    {
        if (_pages.All(x => x.Name != name)) return; if (remember) { _want = name; Prefs.Change(x => x.Tab = name); }
        foreach (var (n, tab, page) in _pages) { tab.IsChecked = n == name; page.Visibility = n == name ? Visibility.Visible : Visibility.Collapsed; } _scroll.ScrollToTop();
    }
    static string Short(string head) => head switch { "LAGE UND BLENDEN" => "Lage", "FARBFLÄCHE" => "Fläche", "CHROMA-KEY" => "Chroma-Key", _ => char.ToUpper(head[0]) + head[1..].ToLower() };

    void Head(string t, string? buttonText = null, Action? click = null)
    {
        string name = Short(t); _page = new(); _root.Children.Add(_page);
        var tab = new System.Windows.Controls.Primitives.ToggleButton { Content = new TextBlock { Text = name, Width = 80 }, FontFamily = new("Segoe UI"), FontSize = 12, Height = 28, Margin = new(4, 0, 4, 3), Padding = new(8, 0, 4, 0), Focusable = false }; tab.Click += (_, _) => Show(name); _tabs.Children.Add(tab); _pages.Add((name, tab, _page));
        var d = new DockPanel { Margin = new(0, 8, 0, 6) };
        if (buttonText != null) { var b = new Button { Content = buttonText, Padding = new(8, 1, 8, 2), FontSize = 11, Focusable = false }; b.Click += (_, _) => click!(); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
        d.Children.Add(new TextBlock { Text = t, Foreground = Timeline.B("#7FB8F5"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        _page.Children.Add(d);
    }

    void Num(TrackKind kind, string label, double min, double max, double def, string fmt, string unit, Func<Clip, double> get, Action<Clip, double> set, Func<Clip, double>? dynMax = null)
    {
        var d = new DockPanel { Height = 24 };
        var l = new TextBlock { Text = label, Width = 104, Foreground = Timeline.B("#D5D5D5"), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Doppelklick auf den Namen setzt den Wert zurück", Cursor = Cursors.Hand };
        var box = new TextBox { Width = 58, TextAlignment = TextAlignment.Right, Height = 20, Padding = new(2, 0, 3, 0) };
        var un = new TextBlock { Text = unit, Width = 24, Foreground = Timeline.B("#9A9A9A"), VerticalAlignment = VerticalAlignment.Center, Margin = new(4, 0, 0, 0) };
        var s = new Slider { Minimum = min, Maximum = max, Margin = new(4, 0, 6, 0) };
        DockPanel.SetDock(un, Dock.Right); DockPanel.SetDock(box, Dock.Right);
        d.Children.Add(l); d.Children.Add(un); d.Children.Add(box); d.Children.Add(s); _page.Children.Add(d);
        int dec = fmt.Contains('.') ? fmt.Length - fmt.IndexOf('.') - 1 : 0;
        void Write(double x) { x = Math.Clamp(Math.Round(x, dec), min, max); Apply(kind, label, c => set(c, x), "insp" + kind + label); }
        s.ValueChanged += (_, e) => { if (!_busy) Write(e.NewValue); };
        void Commit() { if (_busy) return; if (double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) Write(x); Rebuild(); }
        bool typed = false; box.TextChanged += (_, _) => typed |= box.IsKeyboardFocused; box.GotKeyboardFocus += (_, _) => typed = false;
        box.LostKeyboardFocus += (_, _) => { if (typed) { typed = false; Commit(); } else Rebuild(); }; // nur ansehen ist keine Änderung
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { typed = false; Commit(); _w.FocusTimeline(); e.Handled = true; } }; // danach gelten wieder Leertaste, S, Entf …
        l.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Write(def); };
        _refresh.Add(() =>
        {
            var c = Of(kind).FirstOrDefault(); if (c == null) return;
            if (dynMax != null) s.Maximum = Math.Min(max, Math.Max(min + .04, dynMax(c)));
            s.Value = get(c); if (!box.IsKeyboardFocused) box.Text = get(c).ToString(fmt, CultureInfo.CurrentCulture);
        });
    }

    void Check(TrackKind kind, string label, Func<Clip, bool> get, Action<Clip, bool> set, Panel? into = null)
    {
        var b = new CheckBox { Content = label, Margin = new(0, 3, 14, 3), Focusable = false };
        b.Click += (_, _) => { bool on = b.IsChecked == true; Apply(kind, label, c => set(c, on)); };
        (into ?? _page).Children.Add(b);
        _refresh.Add(() => { var c = Of(kind).FirstOrDefault(); if (c != null) b.IsChecked = get(c); });
    }

    void Choice(TrackKind kind, string label, string[] names, Func<Clip, int> get, Action<Clip, int> set)
    {
        var d = new DockPanel { Height = 27 };
        d.Children.Add(new TextBlock { Text = label, Width = 108, Foreground = Timeline.B("#D5D5D5"), VerticalAlignment = VerticalAlignment.Center });
        var cb = new ComboBox { ItemsSource = names, Height = 23, Focusable = false }; d.Children.Add(cb); _page.Children.Add(d);
        cb.SelectionChanged += (_, _) => { if (!_busy && cb.SelectedIndex >= 0) { int i = cb.SelectedIndex; Apply(kind, label, c => set(c, i)); } };
        _refresh.Add(() => { var c = Of(kind).FirstOrDefault(); if (c != null) cb.SelectedIndex = get(c); });
    }

    void Presets(IEnumerable<(string Name, Action Run)> items)
    {
        var w = new WrapPanel { Margin = new(0, 0, 0, 4) };
        foreach (var (n, run) in items) { var b = new Button { Content = n, Padding = new(8, 2, 8, 3), Margin = new(0, 0, 4, 4), FontSize = 11, Focusable = false }; b.Click += (_, _) => run(); w.Children.Add(b); }
        _page.Children.Add(w);
    }

    TextBox? _text;
    /// <summary>Textfeld anspringen, z. B. nach Doppelklick auf den Text.</summary>
    public void FocusText() { Show(Tabs.FirstOrDefault(x => x is "Text" or "Abspann") ?? "", false); Dispatcher.BeginInvoke(() => { if (_text is { IsVisible: true }) { _text.Focus(); _text.SelectAll(); } }, System.Windows.Threading.DispatcherPriority.Input); }

    void Colour(string label, Func<TextSpec, string> get, Action<TextSpec, string> set, params UIElement[] more)
    {
        var d = new DockPanel { Height = 27, LastChildFill = false }; d.Children.Add(new TextBlock { Text = label, Width = 108, Foreground = Timeline.B("#D5D5D5"), VerticalAlignment = VerticalAlignment.Center });
        var b = new ColorBox(label); b.Picked += v => Apply(TrackKind.Video, label, c => { if (c.Text != null) set(c.Text, v); }, "insp" + label); d.Children.Add(b); foreach (var m in more) d.Children.Add(m); _page.Children.Add(d);
        _refresh.Add(() => { if (Of(TrackKind.Video).FirstOrDefault()?.Text is { } s) b.Value = get(s); });
    }
    void BuildText(TextKind kind)
    {
        const TrackKind V = TrackKind.Video; bool title = kind == TextKind.Title; TextSpec? First() => Of(V).FirstOrDefault()?.Text;
        void N(string label, double min, double max, double def, string unit, Func<TextSpec, double> get, Action<TextSpec, double> set, string fmt = "0") => Num(V, label, min, max, def, fmt, unit, c => c.Text is { } s ? get(s) : def, (c, x) => { if (c.Text != null) set(c.Text, x); });
        if (kind == TextKind.Fill) { Head("FARBFLÄCHE"); Colour("Farbe", s => s.Color, (s, v) => s.Color = v); }
        else
        {
            Head(title ? "TEXT" : "ABSPANN");
            _text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = title ? 58 : 150, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 14, Padding = new(5), Margin = new(0, 0, 0, 6), VerticalContentAlignment = VerticalAlignment.Top }; var box = _text;
            box.TextChanged += (_, _) => { if (!_busy) { var t = box.Text.Replace("\r", ""); Apply(V, "Text ändern", c => { if (c.Text != null) c.Text.Text = t; }, "text"); } };
            _refresh.Add(() => { if (First() is { } s && box.Text.Replace("\r", "") != s.Text) box.Text = s.Text; }); _page.Children.Add(box);
            var d = new DockPanel { Height = 31 }; d.Children.Add(new TextBlock { Text = "Schrift", Width = 108, Foreground = Timeline.B("#D5D5D5"), VerticalAlignment = VerticalAlignment.Center });
            foreach (var (n, tip, get, set) in new (string, string, Func<TextSpec, bool>, Action<TextSpec, bool>)[] { ("K", "Kursiv", s => s.Italic, (s, b) => s.Italic = b), ("F", "Fett", s => s.Bold, (s, b) => s.Bold = b) })
            {
                var b = new System.Windows.Controls.Primitives.ToggleButton { Content = n, ToolTip = tip, FontFamily = new("Segoe UI"), Width = 25, Height = 23, Margin = new(3, 0, 0, 0), FontWeight = n == "F" ? FontWeights.Bold : FontWeights.Normal, FontStyle = n == "K" ? FontStyles.Italic : FontStyles.Normal }; DockPanel.SetDock(b, Dock.Right); d.Children.Add(b);
                b.Click += (_, _) => { bool on = b.IsChecked == true; Apply(V, tip, c => { if (c.Text != null) set(c.Text, on); }); }; _refresh.Add(() => { if (First() is { } s) b.IsChecked = get(s); });
            }
            var cb = FontList.Create(); d.Children.Add(cb); _page.Children.Add(d);
            cb.SelectionChanged += (_, _) => { if (!_busy && cb.SelectedItem is string f) Apply(V, "Schrift", c => { if (c.Text != null) c.Text.Font = f; }); }; _refresh.Add(() => { if (First() is { } s) cb.SelectedItem = s.Font; });
            N("Schriftgröße", 10, 400, 90, "", s => s.Size, (s, x) => s.Size = x); Colour("Textfarbe", s => s.Color, (s, v) => s.Color = v);
            Choice(V, "Ausrichtung", new[] { "Links", "Mitte", "Rechts" }, c => c.Text?.Align ?? 1, (c, i) => { if (c.Text != null) c.Text.Align = i; });
            if (title) Choice(V, "Höhe im Bild", new[] { "Oben", "Mitte", "Unten" }, c => c.Text?.VAlign ?? 1, (c, i) => { if (c.Text != null) c.Text.VAlign = i; });
            if (title) Choice(V, "Animation", new[] { "Keine", "Von unten einschweben", "Von rechts einschweben", "Schreibmaschine" }, c => (int)(c.Text?.Anim ?? 0), (c, i) => { if (c.Text != null) c.Text.Anim = (TextAnim)i; });
            N("Zeilenabstand", .8, 3, 1.25, "", s => s.LineHeight, (s, x) => s.LineHeight = x, "0.00"); Check(V, "Schatten", c => c.Text?.Shadow == true, (c, b) => { if (c.Text != null) c.Text.Shadow = b; });
            N("Umriss", 0, 20, 0, "", s => s.Outline, (s, x) => s.Outline = x); Colour("Umrissfarbe", s => s.OutlineColor, (s, v) => s.OutlineColor = v);
            if (title) { N("Hintergrund", 0, 100, 0, "%", s => s.BoxOpacity, (s, x) => s.BoxOpacity = x); Colour("Hintergrundfarbe", s => s.BoxColor, (s, v) => s.BoxColor = v); }
            if (!title) _page.Children.Add(new TextBlock { Text = "Den Clip in der Timeline länger ziehen: der Abspann läuft langsamer.", TextWrapping = TextWrapping.Wrap, Foreground = Timeline.B("#A3A3A3"), Margin = new(0, 4, 0, 0) });
        }
        Head("LAGE UND BLENDEN"); Fades(V); if (kind != TextKind.Roll) Placement(kind == TextKind.Fill); TransitionRow();
    }
    void Fades(TrackKind V)
    {
        Num(V, "Deckkraft", 0, 100, 100, "0", "%", c => c.Opacity, (c, x) => c.Opacity = x);
        Num(V, "Einblenden", 0, 10, 0, "0.00", "s", c => c.FadeIn, (c, x) => c.FadeIn = Math.Min(x, c.Duration - c.FadeOut), c => c.Duration);
        Num(V, "Ausblenden", 0, 10, 0, "0.00", "s", c => c.FadeOut, (c, x) => c.FadeOut = Math.Min(x, c.Duration - c.FadeIn), c => c.Duration);
    }
    void Placement(bool size)
    {
        const TrackKind V = TrackKind.Video;
        if (size) Num(V, "Größe", 5, 400, 100, "0", "%", c => c.Zoom, (c, x) => c.Zoom = x);
        Num(V, "Position X", -100, 100, 0, "0.0", "%", c => c.PosX, (c, x) => c.PosX = x);
        Num(V, "Position Y", -100, 100, 0, "0.0", "%", c => c.PosY, (c, x) => c.PosY = x);
        Num(V, "Drehwinkel", -180, 180, 0, "0.0", "°", c => c.Angle, (c, x) => c.Angle = x);
    }
    void TransitionRow() => Choice(TrackKind.Video, "Übergang hinein", new[] { "Weich (klassisch)", "Über Schwarz", "Wischen nach rechts", "Wischen nach unten", "Schieben", "Kreisblende" }, c => (int)c.Trans, (c, i) => c.Trans = (Transition)i);

    void BuildSpeed()
    {
        Head("TEMPO"); var d = new DockPanel { Height = 26 }; d.Children.Add(new TextBlock { Text = "Geschwindigkeit", Width = 104, Foreground = Timeline.B("#D5D5D5"), VerticalAlignment = VerticalAlignment.Center });
        var box = new TextBox { Width = 58, Height = 20, TextAlignment = TextAlignment.Right, Padding = new(2, 0, 3, 0) }; d.Children.Add(box); d.Children.Add(new TextBlock { Text = " %", Foreground = Timeline.B("#9A9A9A"), VerticalAlignment = VerticalAlignment.Center }); _page.Children.Add(d);
        Clip? One() => Of(TrackKind.Video).Concat(Of(TrackKind.Audio)).FirstOrDefault(c => c.Text == null);
        void Set() { if (!_busy && double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && One() is { } c && Math.Abs(x - c.Speed * 100) > .05) _w.SetSpeed(x / 100); Rebuild(); }
        box.LostKeyboardFocus += (_, _) => Set(); box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Set(); _w.FocusTimeline(); e.Handled = true; } }; _refresh.Add(() => { if (!box.IsKeyboardFocused && One() is { } c) box.Text = (c.Speed * 100).ToString("0.#"); });
        Presets(new[] { 25, 50, 75, 100, 150, 200, 400 }.Select(p => ($"{p} %", (Action)(() => _w.SetSpeed(p / 100.0)))));
    }
    void BuildMotion()
    {
        const TrackKind V = TrackKind.Video; Head("KAMERAFAHRT");
        void P(string n, Pose a, Pose? b) => _motion.Add((n, () => Apply(V, "Kamerafahrt", c => { if (b != null || c.MoveTo != null) c.Pose = a.Clone(); c.MoveTo = b?.Clone(); })));
        _motion.Clear(); P("Keine", new(), null); P("Heranfahren", new(), new() { Zoom = 125 }); P("Wegfahren", new() { Zoom = 125 }, new()); P("Schwenk nach rechts", new() { Zoom = 120, PosX = 10 }, new() { Zoom = 120, PosX = -10 }); P("Schwenk nach links", new() { Zoom = 120, PosX = -10 }, new() { Zoom = 120, PosX = 10 }); Presets(_motion);
        var t = new TextBlock { Text = "Anfang und Ende stellst du im Vorschaubild ein: Cursor in die erste bzw. zweite Hälfte des Clips setzen und den Rahmen ziehen.", TextWrapping = TextWrapping.Wrap, Foreground = Timeline.B("#A3A3A3") }; _page.Children.Add(t); _refresh.Add(() => t.Visibility = Of(V).Any(c => c.MoveTo != null) ? Visibility.Visible : Visibility.Collapsed);
    }
    readonly List<(string, Action)> _motion = new();

    void BuildVideo()
    {
        const TrackKind V = TrackKind.Video;
        Head("BILD", "Zuschneiden …", () => { var c = Of(V).FirstOrDefault(); if (c != null) _w.OpenCrop(c.Id); });
        Fades(V); TransitionRow();
        Choice(V, "Einpassung", new[] { "Ganz sichtbar (Ränder)", "Bild füllen (beschneiden)", "Verzerren" }, c => (int)c.Scale, (c, i) => c.Scale = (ScaleMode)i);
        Placement(true);
        Choice(V, "Drehung", new[] { "0°", "90° rechts", "180°", "90° links" }, c => c.Video.Rotation / 90, (c, i) => c.Video.Rotation = i * 90);
        var w = new WrapPanel(); _page.Children.Add(w);
        Check(V, "Horizontal spiegeln", c => c.Video.FlipH, (c, b) => c.Video.FlipH = b, w);
        Check(V, "Vertikal spiegeln", c => c.Video.FlipV, (c, b) => c.Video.FlipV = b, w);
        Check(V, "Zeilenflimmern entfernen (altes Videomaterial)", c => c.Video.Deinterlace, (c, b) => c.Video.Deinterlace = b, w);
        Check(V, "Clip ausblenden", c => c.Mute, (c, b) => c.Mute = b, w);

        BuildSpeed(); BuildMotion();
        Head("CHROMA-KEY", "Farbe wählen …", () => { var c = Of(V).FirstOrDefault(); if (c != null) _w.OpenChroma(null, c.Id); });
        Check(V, "Farbe in diesem Clip transparent machen", c => c.Key.Enabled, (c, b) => c.Key.Enabled = b);

        Head("BILDEFFEKTE", "Zurücksetzen", () => Apply(V, "Bildeffekte zurücksetzen", ResetLook));
        Presets(VideoPresets.Select(p => (p.Item1, (Action)(() => Apply(V, p.Item1, c => { ResetLook(c); p.Item2(c); })))));
        Num(V, "Helligkeit", -100, 100, 0, "0", "", c => c.Video.Brightness, (c, x) => c.Video.Brightness = x);
        Num(V, "Kontrast", -100, 100, 0, "0", "", c => c.Video.Contrast, (c, x) => c.Video.Contrast = x);
        Num(V, "Sättigung", -100, 100, 0, "0", "", c => c.Video.Saturation, (c, x) => c.Video.Saturation = x);
        Num(V, "Gamma", .3, 3, 1, "0.00", "", c => c.Video.Gamma, (c, x) => c.Video.Gamma = x);
        Num(V, "Farbtemperatur", -100, 100, 0, "0", "", c => c.Video.Temperature, (c, x) => c.Video.Temperature = x);
        Num(V, "Sepia", 0, 100, 0, "0", "%", c => c.Video.Sepia, (c, x) => c.Video.Sepia = x);
        Num(V, "Schärfen", 0, 100, 0, "0", "%", c => c.Video.Sharpen, (c, x) => c.Video.Sharpen = x);
        Num(V, "Weichzeichnen", 0, 100, 0, "0", "%", c => c.Video.Blur, (c, x) => c.Video.Blur = x);
        Num(V, "Vignette", 0, 100, 0, "0", "%", c => c.Video.Vignette, (c, x) => c.Video.Vignette = x);
    }

    // Drehung, Spiegelung und Entflimmern sind Lage-, keine Look-Einstellungen und bleiben erhalten
    static void ResetLook(Clip c) => c.Video = new VideoFx { FlipH = c.Video.FlipH, FlipV = c.Video.FlipV, Rotation = c.Video.Rotation, Deinterlace = c.Video.Deinterlace };

    void BuildAudio()
    {
        const TrackKind A = TrackKind.Audio;
        Head("TON", "Normalisieren", () => _w.Normalize(Of(A)));
        Num(A, "Lautstärke", -60, 24, 0, "0.0", "dB", c => c.GainDb, (c, x) => c.GainDb = x);
        Num(A, "Einblenden ", 0, 10, 0, "0.00", "s", c => c.FadeIn, (c, x) => c.FadeIn = Math.Min(x, c.Duration - c.FadeOut), c => c.Duration);
        Num(A, "Ausblenden ", 0, 10, 0, "0.00", "s", c => c.FadeOut, (c, x) => c.FadeOut = Math.Min(x, c.Duration - c.FadeIn), c => c.Duration);
        Num(A, "Panorama", -100, 100, 0, "0", "", c => c.Audio.Pan, (c, x) => c.Audio.Pan = x);
        Check(A, "Clip stumm", c => c.Mute, (c, b) => c.Mute = b);
        if (Of(TrackKind.Video).Count == 0) BuildSpeed();
        Head("TONEFFEKTE", "Zurücksetzen", () => Apply(A, "Toneffekte zurücksetzen", c => c.Audio = new() { Pan = c.Audio.Pan }));
        Presets(AudioPresets.Select(p => (p.Item1, (Action)(() => Apply(A, p.Item1, c => { c.Audio = new() { Pan = c.Audio.Pan }; p.Item2(c.Audio); })))));
        Num(A, "Bässe", -15, 15, 0, "0.0", "dB", c => c.Audio.Bass, (c, x) => c.Audio.Bass = x);
        Num(A, "Mitten", -15, 15, 0, "0.0", "dB", c => c.Audio.Mid, (c, x) => c.Audio.Mid = x);
        Num(A, "Höhen", -15, 15, 0, "0.0", "dB", c => c.Audio.Treble, (c, x) => c.Audio.Treble = x);
        Num(A, "Tiefen abschn.", 0, 500, 0, "0", "Hz", c => c.Audio.LowCut, (c, x) => c.Audio.LowCut = x);
        Num(A, "Höhen abschn.", 0, 16000, 0, "0", "Hz", c => c.Audio.HighCut, (c, x) => c.Audio.HighCut = x is > 0 and < 500 ? 500 : x);
    }
}
