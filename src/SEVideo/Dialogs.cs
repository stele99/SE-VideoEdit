using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using SEVideo.Core;

namespace SEVideo;

/// <summary>Gemeinsames Grundgerüst der dunklen Dialoge.</summary>
public abstract class DialogBase : Window
{
    protected readonly StackPanel Buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0) };
    protected readonly DockPanel Root = new() { Margin = new(16) };
    protected Button Ok, CancelB;
    protected DialogBase(Window owner, string title, string ok)
    {
        Owner = owner.IsVisible ? owner : null; Title = title; Background = Timeline.B("#262626"); Foreground = Timeline.B("#E4E4E4"); FontSize = 12; FontFamily = new("Segoe UI");
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight; UseLayoutRounding = true;
        Ok = new() { Content = ok, IsDefault = true, MinWidth = 96, Height = 27 }; CancelB = new() { Content = "Abbrechen", IsCancel = true, MinWidth = 96, Height = 27, Margin = new(8, 0, 0, 0) };
        Ok.Click += (_, _) => Accept(); Buttons.Children.Add(Ok); Buttons.Children.Add(CancelB);
        DockPanel.SetDock(Buttons, Dock.Bottom); Root.Children.Add(Buttons); Content = Root;
    }
    protected abstract void Accept();
    protected static TextBlock Head(string t) => new() { Text = t, Foreground = Timeline.B("#7FB8F5"), FontWeight = FontWeights.SemiBold, Margin = new(0, 8, 0, 6) };
    protected static DockPanel Line(string label, params FrameworkElement[] el)
    {
        var d = new DockPanel { Margin = new(0, 3, 0, 3), LastChildFill = false };
        d.Children.Add(new TextBlock { Text = label, Width = 130, VerticalAlignment = VerticalAlignment.Center });
        foreach (var e in el) { if (e is not TextBlock) e.Height = 25; e.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(e); }
        return d;
    }
    protected static TextBlock Txt(string t) => new() { Text = t, Margin = new(7, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Timeline.B("#B5B5B5") };
}

public static class Dialogs
{
    sealed class PromptDlg : DialogBase
    {
        public readonly TextBox T = new() { Width = 300, Height = 26 };
        public PromptDlg(Window o, string title, string label, string v) : base(o, title, "OK") { T.Text = v; var s = new StackPanel(); s.Children.Add(new TextBlock { Text = label, Margin = new(0, 0, 0, 5) }); s.Children.Add(T); Root.Children.Add(s); Loaded += (_, _) => { T.Focus(); T.SelectAll(); }; }
        protected override void Accept() => DialogResult = true;
    }
    public static string? Prompt(Window o, string title, string label, string v) { var d = new PromptDlg(o, title, label, v); return d.ShowDialog() == true ? d.T.Text : null; }

    public static readonly (string Name, int Num, int Den)[] Rates = { ("23,976", 24000, 1001), ("24", 24, 1), ("25 (PAL)", 25, 1), ("29,97 (NTSC)", 30000, 1001), ("30", 30, 1), ("50", 50, 1), ("59,94", 60000, 1001), ("60", 60, 1) };
    public static readonly (string Name, int W, int H)[] Sizes = { ("4K UHD – 3840 × 2160", 3840, 2160), ("QHD – 2560 × 1440", 2560, 1440), ("Full HD – 1920 × 1080", 1920, 1080), ("HD – 1280 × 720", 1280, 720), ("PAL breit – 1024 × 576", 1024, 576), ("PAL 4:3 – 768 × 576", 768, 576), ("Hochkant – 1080 × 1920", 1080, 1920), ("Quadrat – 1080 × 1080", 1080, 1080) };

    /// <summary>Auswahl der Bildrate; unbekannte Raten bleiben als eigener Eintrag erhalten.</summary>
    public static ComboBox RateBox(int num, int den)
    {
        var l = Rates.ToList(); int i = l.FindIndex(r => (long)r.Num * den == (long)num * r.Den);
        if (i < 0) { l.Add((Fmt.Fps(num, den), num, den)); i = l.Count - 1; }
        return new() { ItemsSource = l.Select(r => r.Name + " fps").ToList(), Tag = l, SelectedIndex = i, Width = 150 };
    }
    public static (int Num, int Den) RateOf(ComboBox b) { var r = ((List<(string Name, int Num, int Den)>)b.Tag)[b.SelectedIndex]; return (r.Num, r.Den); }
}

/// <summary>Bildgröße als Vorlage oder frei eingegeben.</summary>
sealed class SizePicker
{
    public readonly ComboBox Box = new() { Width = 220 }; public readonly TextBox W = new() { Width = 62 }, H = new() { Width = 62 };
    readonly List<(string N, int W, int H)> _l; bool _busy;
    public event Action? Changed;
    public SizePicker(int w, int h, params (string, int, int)[] extra)
    {
        _l = extra.Concat(Dialogs.Sizes).ToList(); Box.ItemsSource = _l.Select(x => x.N).Append("Benutzerdefiniert").ToList();
        Box.SelectionChanged += (_, _) => { if (_busy) return; _busy = true; int i = Box.SelectedIndex; if (i < _l.Count) { W.Text = _l[i].W.ToString(); H.Text = _l[i].H.ToString(); } _busy = false; Changed?.Invoke(); };
        void T() { if (_busy) return; _busy = true; int i = _l.FindIndex(x => x.W.ToString() == W.Text && x.H.ToString() == H.Text); Box.SelectedIndex = i < 0 ? _l.Count : i; _busy = false; Changed?.Invoke(); }
        W.TextChanged += (_, _) => T(); H.TextChanged += (_, _) => T(); Set(w, h);
    }
    public void Set(int w, int h) { _busy = true; W.Text = w.ToString(); H.Text = h.ToString(); int i = _l.FindIndex(x => x.W == w && x.H == h); Box.SelectedIndex = i < 0 ? _l.Count : i; _busy = false; Changed?.Invoke(); }
    public bool Get(out int w, out int h, out string err)
    {
        h = 0; err = "";
        if (!int.TryParse(W.Text, out w) || !int.TryParse(H.Text, out h) || w < 16 || h < 16 || w > 7680 || h > 7680) err = "Breite und Höhe müssen zwischen 16 und 7680 liegen.";
        else if (w % 2 != 0 || h % 2 != 0) err = "Breite und Höhe müssen gerade Zahlen sein.";
        return err == "";
    }
}

public sealed class ProjectDialog : DialogBase
{
    readonly SizePicker _size; readonly ComboBox _rate; readonly TextBlock _err = new() { Foreground = Timeline.B("#FF8A7A"), Margin = new(0, 6, 0, 0) };
    public ProjectSettings Result { get; private set; }
    public ProjectDialog(Window o, Project p) : base(o, "Projekteinstellungen (Video)", "OK")
    {
        Result = p.Settings.Clone(); _size = new(p.Settings.Width, p.Settings.Height); _rate = Dialogs.RateBox(p.Settings.FpsNum, p.Settings.FpsDen);
        var s = new StackPanel { Width = 460 };
        s.Children.Add(Line("Vorlage", _size.Box)); s.Children.Add(Line("Bildgröße", _size.W, Txt("×"), _size.H, Txt("Pixel"))); s.Children.Add(Line("Bildrate", _rate)); s.Children.Add(Line("Ton", Txt("48.000 Hz, Stereo")));
        var med = p.Media.Where(m => m.HasVideo).ToList();
        if (med.Count > 0)
        {
            var cb = new ComboBox { ItemsSource = med.Select(m => $"{m.Name}  ({m.Width}×{m.Height}{(m.IsImage ? "" : ", " + Fmt.Fps(m.FpsNum, m.FpsDen) + " fps")})").ToList(), Width = 220, SelectedIndex = 0 };
            var b = new Button { Content = "Übernehmen", Margin = new(8, 0, 0, 0) };
            b.Click += (_, _) =>
            {
                var m = med[cb.SelectedIndex]; _size.Set(m.Width / 2 * 2, m.Height / 2 * 2);
                if (m.IsImage) return;
                var l = ((List<(string Name, int Num, int Den)>)_rate.Tag).ToList(); int i = l.FindIndex(r => (long)r.Num * m.FpsDen == (long)m.FpsNum * r.Den);
                if (i < 0) { l.Add((Fmt.Fps(m.FpsNum, m.FpsDen), m.FpsNum, m.FpsDen)); i = l.Count - 1; _rate.Tag = l; _rate.ItemsSource = l.Select(r => r.Name + " fps").ToList(); }
                _rate.SelectedIndex = i;
            };
            s.Children.Add(Line("Wie Videodatei", cb, b));
        }
        s.Children.Add(_err); Root.Children.Add(s);
    }
    protected override void Accept()
    {
        if (!_size.Get(out int w, out int h, out string e)) { _err.Text = e; return; }
        var (n, d) = Dialogs.RateOf(_rate); Result = new() { Width = w, Height = h, FpsNum = n, FpsDen = d }; DialogResult = true;
    }
}

/// <summary>Chroma-Key: Farbe mit der Pipette aufnehmen und Wirkung sofort sehen.</summary>
public sealed class ChromaDialog : DialogBase
{
    public ChromaKey Key { get; } readonly Frame? _src; readonly Image _res = new() { Stretch = Stretch.None }; readonly Border _sw = new() { Width = 46, Height = 25, BorderBrush = Brushes.White, BorderThickness = new(1) };
    readonly TextBox _hex = new() { Width = 72, Margin = new(6, 0, 0, 0) }; readonly Action<ChromaKey> _live; bool _busy;
    public ChromaDialog(Window o, string name, ChromaKey key, Frame? src, Action<ChromaKey> live) : base(o, "Chroma-Key – " + name, "Übernehmen")
    {
        Key = key.Clone(); Key.Enabled = true; _src = src; _live = live;
        var s = new StackPanel();
        if (src != null)
        {
            PixelOps.Premultiply(src);
            var g = new Grid(); g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = new(12) }); g.ColumnDefinitions.Add(new());
            var orig = new Image { Source = src.ToBitmap(), Stretch = Stretch.None, Cursor = Cursors.Cross };
            orig.MouseLeftButtonDown += (_, e) => Pick(e.GetPosition(orig)); orig.MouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) Pick(e.GetPosition(orig)); };
            var left = new StackPanel(); left.Children.Add(new TextBlock { Text = "Original – auf die Hintergrundfarbe klicken", Margin = new(0, 0, 0, 5) }); left.Children.Add(orig);
            var check = new DrawingBrush { TileMode = TileMode.Tile, Viewport = new(0, 0, 20, 20), ViewportUnits = BrushMappingMode.Absolute, Drawing = new DrawingGroup { Children = { new GeometryDrawing(Timeline.B("#707070"), null, new RectangleGeometry(new(0, 0, 20, 20))), new GeometryDrawing(Timeline.B("#9A9A9A"), null, new GeometryGroup { Children = { new RectangleGeometry(new(0, 0, 10, 10)), new RectangleGeometry(new(10, 10, 10, 10)) } }) } } };
            var right = new StackPanel(); right.Children.Add(new TextBlock { Text = "Ergebnis – Karomuster ist durchsichtig", Margin = new(0, 0, 0, 5) }); right.Children.Add(new Border { Background = check, Child = _res });
            Grid.SetColumn(right, 2); g.Children.Add(left); g.Children.Add(right); s.Children.Add(g);
        }
        else s.Children.Add(new TextBlock { Text = "Auf dieser Spur liegt noch kein Clip. Du kannst die Farbe trotzdem vorgeben.", Margin = new(0, 0, 0, 6), Width = 440, TextWrapping = TextWrapping.Wrap });
        Button Q(string t, Action a) { var b = new Button { Content = t, Margin = new(6, 0, 0, 0), Padding = new(9, 2, 9, 2) }; b.Click += (_, _) => { a(); Update(); }; return b; }
        var line = Line("Transparente Farbe", _sw, _hex, Q("Grün", () => Set(0, 200, 0)), Q("Blau", () => Set(0, 60, 220)), Q("Automatisch (Bildecken)", Auto)); line.Margin = new(0, 12, 0, 3); s.Children.Add(line);
        void Sl(string l, string tip, Func<double> get, Action<double> set) { var v = new TextBlock { Width = 34, TextAlignment = TextAlignment.Right }; var x = new Slider { Minimum = 0, Maximum = 100, Width = 300, Value = get(), ToolTip = tip }; v.Text = $"{get():0}"; x.ValueChanged += (_, e) => { set(Math.Round(e.NewValue)); v.Text = $"{e.NewValue:0}"; Update(); }; s.Children.Add(Line(l, x, v)); }
        Sl("Toleranz", "Höher = mehr ähnliche Farbtöne werden transparent", () => Key.Tolerance, v => Key.Tolerance = v); Sl("Weiche Kante", "Breite des Übergangs", () => Key.Softness, v => Key.Softness = v); Sl("Farbsaum entfernen", "Nimmt den Farbstich an Rändern heraus", () => Key.Spill, v => Key.Spill = v);
        _hex.TextChanged += (_, _) => { if (_busy) return; var t = _hex.Text.TrimStart('#'); if (t.Length == 6 && int.TryParse(t, NumberStyles.HexNumber, null, out int c)) { Set((byte)(c >> 16), (byte)(c >> 8), (byte)c); Update(false); } };
        var off = new Button { Content = "Chroma-Key ausschalten", Height = 27, Margin = new(0, 0, 8, 0) }; off.Click += (_, _) => { Key.Enabled = false; DialogResult = true; }; Buttons.Children.Insert(0, off);
        Root.Children.Add(s);
        if (!key.Enabled && src != null) Auto();
        Loaded += (_, _) => Update(); Closed += (_, _) => _src?.Dispose();
    }
    void Set(byte r, byte g, byte b) { Key.R = r; Key.G = g; Key.B = b; }
    void Auto()
    {
        if (_src == null) return;
        // Median mehrerer Randpunkte: unempfindlich gegen einzelne Ausreißer
        var pts = new List<(byte B, byte G, byte R, byte A)>(); for (int i = 1; i < 12; i++) { pts.Add(_src.At(_src.W * i / 12, _src.H / 40)); pts.Add(_src.At(_src.W / 60, _src.H * i / 24)); pts.Add(_src.At(_src.W - 1 - _src.W / 60, _src.H * i / 24)); }
        byte M(IEnumerable<byte> v) { var l = v.Order().ToList(); return l[l.Count / 2]; }
        Set(M(pts.Select(p => p.R)), M(pts.Select(p => p.G)), M(pts.Select(p => p.B)));
    }
    internal void Pick(Point p)
    {
        if (_src == null) return; int r = 0, g = 0, b = 0, n = 0;
        for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++) { int X = (int)p.X + x, Y = (int)p.Y + y; if (X < 0 || Y < 0 || X >= _src.W || Y >= _src.H) continue; var c = _src.At(X, Y); r += c.R; g += c.G; b += c.B; n++; }
        if (n > 0) { Set((byte)(r / n), (byte)(g / n), (byte)(b / n)); Update(); }
    }
    void Update(bool hex = true)
    {
        _sw.Background = new SolidColorBrush(Color.FromRgb(Key.R, Key.G, Key.B)); if (hex) { _busy = true; _hex.Text = $"#{Key.R:X2}{Key.G:X2}{Key.B:X2}"; _busy = false; }
        if (_src != null) { using var f = _src.Copy(); PixelOps.Chroma(f, Key); PixelOps.Premultiply(f); _res.Source = f.ToBitmap(); }
        _live(Key.Clone());
    }
    protected override void Accept() => DialogResult = true;
}

public sealed class ExportDialog : DialogBase
{
    readonly Project _p; readonly RadioButton _mp4, _mp3; readonly SizePicker _size; readonly ComboBox _rate, _enc, _preset, _mode, _kbps; readonly Slider _q = new() { Minimum = 14, Maximum = 32, Value = 20, Width = 170 };
    readonly TextBox _path = new() { Width = 285 }, _vk = new() { Width = 62 }; readonly CheckBox _audio = new() { Content = "Ton einschließen", IsChecked = true }, _range = new() { Content = "Nur markierten Bereich rendern" };
    readonly TextBlock _msg = new() { TextWrapping = TextWrapping.Wrap, Width = 520, Margin = new(0, 8, 0, 0) }, _qt = Txt(""), _len = Txt(""), _est = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }; readonly StackPanel _form = new() { Width = 540 }, _video = new();
    readonly ProgressBar _bar = new() { Width = 520, Maximum = 1, Visibility = Visibility.Collapsed, Margin = new(0, 10, 0, 0) }; readonly Image _img = new() { Height = 150, Margin = new(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    readonly List<string> _encIds = new() { "libx264" }; readonly StackPanel _after = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, Margin = new(0, 8, 0, 0) };
    CancellationTokenSource? _ct; bool _vkTouched, _pathTouched, _running, _closeAfter; static List<(string Id, string Name)>? _hw;
    static readonly string[] Presets = { "ultrafast", "veryfast", "medium", "slow" }; static readonly int[] Kbps = { 96, 128, 160, 192, 256, 320 };
    internal Task? Running { get; private set; } internal string Message => _msg.Text; internal TextBox PathBox => _path; internal RadioButton Mp3 => _mp3; internal CheckBox RangeBox => _range; internal TextBox KbpsBox => _vk; internal ComboBox ModeBox => _mode; internal ComboBox SoundBox => _kbps; internal string Estimate => _est.Text; internal TextBox WidthBox => _size.W; internal TextBox HeightBox => _size.H;

    public ExportDialog(Window o, Project p, string baseName, string dir) : base(o, "Rendern / Exportieren", "Rendern")
    {
        _p = p; var st = p.Settings;
        _mp4 = new() { Content = "Video (MP4, H.264 + AAC)", IsChecked = true, Foreground = Foreground, Margin = new(0, 0, 20, 0), VerticalContentAlignment = VerticalAlignment.Center }; _mp3 = new() { Content = "Nur Ton (MP3)", Foreground = Foreground, VerticalContentAlignment = VerticalAlignment.Center };
        _size = new(st.Width, st.Height, ($"Wie Projekt – {st.Width} × {st.Height}", st.Width, st.Height)); _rate = Dialogs.RateBox(st.FpsNum, st.FpsDen);
        _enc = new() { Width = 220, ItemsSource = new[] { "Prozessor (x264, beste Qualität)" }, SelectedIndex = 0 }; _preset = new() { Width = 220, ItemsSource = new[] { "Sehr schnell (größere Datei)", "Schnell", "Ausgewogen", "Gründlich (kleinere Datei)" }, SelectedIndex = 2 };
        _mode = new() { Width = 285, ItemsSource = new[] { "Durchschnittliche Bitrate (Dateigröße planbar)", "Konstante Qualität (Dateigröße offen)" }, SelectedIndex = 0 }; _kbps = new() { Width = 110, ItemsSource = Kbps.Select(k => k + " kBit/s").ToList(), SelectedIndex = 3 };
        var browse = new Button { Content = "Durchsuchen …", Margin = new(6, 0, 0, 0), Padding = new(8, 2, 8, 2) }; browse.Click += (_, _) => Browse();
        _form.Children.Add(Head("AUSGABE")); _form.Children.Add(Line("Format", _mp4, _mp3)); _form.Children.Add(Line("Datei", _path, browse));
        _range.IsEnabled = p.HasRange; _range.IsChecked = p.HasRange; _form.Children.Add(Line("Umfang", _range, _len));
        _video.Children.Add(Head("VIDEO")); _video.Children.Add(Line("Bildgröße", _size.Box, Txt(""), _size.W, Txt("×"), _size.H)); _video.Children.Add(Line("Bildrate", _rate));
        var qLine = Line("Qualität", _q, _qt); var auto = new Button { Content = "Empfohlen", ToolTip = "Passende Bitrate für Bildgröße und Bildrate einsetzen", Margin = new(8, 0, 0, 0), Padding = new(8, 1, 8, 1) }; var kLine = Line("Bitrate", _vk, Txt("kBit/s im Durchschnitt"), auto); var pLine = Line("Tempo", _preset); qLine.Visibility = Visibility.Collapsed;
        _video.Children.Add(Line("Encoder", _enc)); _video.Children.Add(pLine); _video.Children.Add(Line("Ratensteuerung", _mode)); _video.Children.Add(qLine); _video.Children.Add(kLine); _form.Children.Add(_video);
        _form.Children.Add(Head("TON")); var aLine = Line("", _audio); _form.Children.Add(aLine); _form.Children.Add(Line("Tonqualität", _kbps)); _form.Children.Add(Head("DATEIGRÖSSE")); _form.Children.Add(Line("Voraussichtlich", _est));
        var s = new StackPanel(); s.Children.Add(_form); s.Children.Add(_img); s.Children.Add(_bar); s.Children.Add(_msg); s.Children.Add(_after); Root.Children.Add(s);
        Button A(string t, Action a) { var b = new Button { Content = t, Margin = new(0, 0, 8, 0), Height = 26 }; b.Click += (_, _) => a(); return b; }
        _after.Children.Add(A("Datei abspielen", () => Open(_path.Text))); _after.Children.Add(A("Im Ordner zeigen", () => Process.Start("explorer.exe", $"/select,\"{_path.Text}\"")));
        string Name(string ext) { var f = System.IO.Path.Combine(dir, baseName + ext); for (int i = 2; File.Exists(f); i++) f = System.IO.Path.Combine(dir, $"{baseName} ({i}){ext}"); return f; }
        void Fmt_() { bool v = _mp4.IsChecked == true; _video.Visibility = aLine.Visibility = v ? Visibility.Visible : Visibility.Collapsed; _path.Text = _pathTouched ? System.IO.Path.ChangeExtension(_path.Text, v ? ".mp4" : ".mp3") : Name(v ? ".mp4" : ".mp3"); }
        _mp4.Checked += (_, _) => Fmt_(); _mp3.Checked += (_, _) => Fmt_(); Fmt_(); _path.PreviewTextInput += (_, _) => _pathTouched = true;
        _mode.SelectionChanged += (_, _) => { bool c = _mode.SelectedIndex == 1; qLine.Visibility = c ? Visibility.Visible : Visibility.Collapsed; kLine.Visibility = c ? Visibility.Collapsed : Visibility.Visible; };
        _enc.SelectionChanged += (_, _) => pLine.Visibility = _enc.SelectedIndex <= 0 ? Visibility.Visible : Visibility.Collapsed;
        void Q() { int v = (int)Math.Round(_q.Value); _qt.Text = $"CRF {v} – " + (v <= 17 ? "sehr hoch, große Datei" : v <= 21 ? "hoch" : v <= 25 ? "mittel" : "klein"); } _q.ValueChanged += (_, _) => Q(); Q();
        void L() => _len.Text = "Länge " + Fmt.Tc(p, _range.IsChecked == true ? p.RangeEnd - p.RangeStart : p.Length); _range.Click += (_, _) => L(); L();
        bool filling = false;
        void Suggest() { if (_vkTouched || !_size.Get(out int w, out int h, out _)) return; var (n, d) = Dialogs.RateOf(_rate); filling = true; _vk.Text = ExportSettings.SuggestKbps(w, h, (double)n / d).ToString(); filling = false; }
        void E()
        {
            bool v = _mp4.IsChecked == true, r = _range.IsChecked == true; int vk = 0;
            if (v && _mode.SelectedIndex == 1) { _est.Text = "ergibt sich erst beim Rendern"; return; }
            if (v && !Kb(out vk)) { _est.Text = "–"; return; }
            var (n, d) = Dialogs.RateOf(_rate); long b = new ExportSettings { Format = v ? ExportFormat.Mp4 : ExportFormat.Mp3, VideoKbps = vk, FpsNum = n, FpsDen = d, IncludeAudio = _audio.IsChecked == true, AudioKbps = Kbps[Math.Max(0, _kbps.SelectedIndex)], From = r ? _p.RangeStart : 0, To = r ? _p.RangeEnd : _p.Length }.EstimatedBytes();
            _est.Text = b == 0 ? "–" : "etwa " + Fmt.Size(b);
        }
        _vk.TextChanged += (_, _) => { if (!filling) _vkTouched = true; E(); }; auto.Click += (_, _) => { _vkTouched = false; Suggest(); E(); };
        foreach (var b in new[] { _size.W, _size.H }) b.TextChanged += (_, _) => { Suggest(); E(); };
        _rate.SelectionChanged += (_, _) => { Suggest(); E(); }; _kbps.SelectionChanged += (_, _) => E(); _mode.SelectionChanged += (_, _) => E();
        _audio.Click += (_, _) => E(); _range.Click += (_, _) => E(); _mp4.Checked += (_, _) => E(); _mp3.Checked += (_, _) => E(); Suggest(); E();
        CancelB.IsCancel = false; CancelB.Content = "Schließen"; CancelB.Click += (_, _) => { if (_running) _ct?.Cancel(); else Close(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !_running) Close(); };
        Closing += (_, e) => { if (_running) { e.Cancel = true; _closeAfter = true; _ct?.Cancel(); } };
        Loaded += async (_, _) => { _hw ??= await Task.Run(() => Exporter.Hardware.Where(h => Exporter.Works(h.Id)).ToList()); if (_running) return; int i = _enc.SelectedIndex; _encIds.AddRange(_hw.Select(h => h.Id)); _enc.ItemsSource = new[] { "Prozessor (x264, beste Qualität)" }.Concat(_hw.Select(h => "Grafikkarte: " + h.Name + " – schnell")).ToList(); _enc.SelectedIndex = i; };
    }
    bool Kb(out int k) => int.TryParse(_vk.Text.Trim(), out k) && k is >= 100 and <= 200000;
    static void Open(string p) { try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception e) { App.Log(e); } }
    void Browse()
    {
        bool v = _mp4.IsChecked == true; var d = new SaveFileDialog { Filter = v ? "MP4-Video|*.mp4" : "MP3-Ton|*.mp3", DefaultExt = v ? ".mp4" : ".mp3", FileName = System.IO.Path.GetFileName(_path.Text), InitialDirectory = System.IO.Path.GetDirectoryName(_path.Text), OverwritePrompt = false };
        if (d.ShowDialog(this) == true) { _path.Text = d.FileName; _pathTouched = true; }
    }
    void Fail(string t) { _msg.Foreground = Timeline.B("#FF8A7A"); _msg.Text = t; }
    protected override void Accept() { if (!_running) Running = Start(); }
    async Task Start()
    {
        bool v = _mp4.IsChecked == true, r = _range.IsChecked == true; _after.Visibility = Visibility.Collapsed;
        if (!_size.Get(out int w, out int h, out string err) && v) { Fail(err); return; }
        int vk = 0; if (v && _mode.SelectedIndex == 0 && !Kb(out vk)) { Fail("Die Bitrate muss zwischen 100 und 200000 kBit/s liegen."); return; }
        string path = _path.Text.Trim(); string? dir = null; try { dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { }
        if (dir == null || !Directory.Exists(dir)) { Fail("Der Zielordner existiert nicht."); return; } Prefs.Change(x => x.ExportDir = dir);
        if (File.Exists(path) && MessageBox.Show(this, $"„{System.IO.Path.GetFileName(path)}“ ist schon vorhanden. Ersetzen?", "SEVideo", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var (n, d) = Dialogs.RateOf(_rate);
        var s = new ExportSettings { Path = path, Format = v ? ExportFormat.Mp4 : ExportFormat.Mp3, Width = w, Height = h, FpsNum = n, FpsDen = d, Encoder = _encIds[Math.Max(0, _enc.SelectedIndex)], Preset = Presets[_preset.SelectedIndex], Quality = (int)Math.Round(_q.Value), VideoKbps = vk, IncludeAudio = _audio.IsChecked == true, AudioKbps = Kbps[_kbps.SelectedIndex], From = r ? _p.RangeStart : 0, To = r ? _p.RangeEnd : _p.Length };
        _running = true; _ct = new(); _form.IsEnabled = false; Ok.IsEnabled = false; CancelB.Content = "Abbrechen"; _bar.Visibility = Visibility.Visible; _bar.Value = 0; _img.Visibility = v ? Visibility.Visible : Visibility.Collapsed; _msg.Foreground = Foreground;
        var sw = Stopwatch.StartNew(); long next = 0;
        try
        {
            await Task.Run(() => Exporter.Run(_p, s, (x, f) =>
            {
                if (sw.ElapsedMilliseconds < next && x < 1) return; next = sw.ElapsedMilliseconds + 150; var b = f?.ToBitmap();
                Dispatcher.BeginInvoke(() => { if (!_running) return; _bar.Value = x; if (b != null) _img.Source = b; var rest = x > .01 ? TimeSpan.FromSeconds(sw.Elapsed.TotalSeconds * (1 - x) / x) : TimeSpan.Zero; _msg.Text = $"{x * 100:0} % – vergangen {sw.Elapsed:mm\\:ss}, noch etwa {rest:mm\\:ss}"; });
            }, _ct.Token));
            _running = false; _bar.Value = 1; _msg.Foreground = Timeline.B("#8CE29A"); _msg.Text = $"Fertig in {sw.Elapsed:mm\\:ss} – {System.IO.Path.GetFileName(path)}, {Fmt.Size(new FileInfo(path).Length)}"; _after.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) { Fail("Abgebrochen. Es wurde keine Datei geschrieben."); }
        catch (Exception e) { App.Log(e); Fail("Export fehlgeschlagen: " + e.Message); }
        finally { _running = false; _form.IsEnabled = true; Ok.IsEnabled = true; CancelB.Content = "Schließen"; _img.Visibility = Visibility.Collapsed; if (_after.Visibility != Visibility.Visible) _bar.Visibility = Visibility.Collapsed; }
        if (_closeAfter) Close();
    }
}
