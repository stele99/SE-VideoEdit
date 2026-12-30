using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using SEVideo.Core;

namespace SEVideo;

public sealed class MainWindow : Window
{
    public Doc Doc { get; } = new();
    public ThumbService Thumbs { get; } = new();
    public PeakService PeakData { get; } = new();
    public Timeline Timeline { get; }
    internal readonly Player Player;
    readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);
    readonly TabControl _tabs = new(); readonly TabItem _tabMedia, _tabInsp; readonly ExplorerPanel _explorer; readonly MediaPanel _media; internal MediaPanel Media => _media; DockPanel? _preview; internal ExplorerPanel Explorer => _explorer;
    readonly Image _img = new() { Stretch = Stretch.Uniform, SnapsToDevicePixels = true }; readonly Grid _stage = new() { Background = Timeline.B("#262626"), ClipToBounds = true }; WriteableBitmap? _bmp;
    readonly TextBlock _infoL = Info(), _infoR = Info(), _status = new() { Foreground = Timeline.B("#C8C8C8"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, _statusR = new() { Foreground = Timeline.B("#A3A3A3"), VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox _quality = new() { ItemsSource = new[] { "Vorschau (Auto)", "Voll", "Halb", "Viertel" }, SelectedIndex = 0, Width = 128, Height = 23, Focusable = false };
    readonly Meter _meter = new(); readonly Slider _master = new() { Orientation = Orientation.Vertical, Minimum = -60, Maximum = 12, ToolTip = "Gesamtlautstärke (Doppelklick: 0 dB)" }; readonly TextBlock _masterT = new() { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11, Foreground = Timeline.B("#DDDDDD") };
    readonly DispatcherTimer _tick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(25) }, _save = new() { Interval = TimeSpan.FromSeconds(1) }, _redraw = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly List<Button> _undoB = new(), _redoB = new(), _playB = new(); readonly List<ToggleButton> _snapB = new(), _freeB = new(), _rippleB = new(), _groupB = new(), _loopB = new();
    readonly MenuItem _mUndo = new(), _mRedo = new(); bool _busy; int _autoSavedFor; int _edits; DateTime _lastEdit, _lastAuto; bool _sessionEnding; List<(TrackKind Kind, int Lane, Clip C)> _clip = new();
    readonly PreviewEdit _pe; readonly Inspector _insp; internal PreviewEdit Preview => _pe;
    readonly Recovery _recovery = new(Path.Combine(App.DataDir, "sicherung"));
    const string ProjFilter = "SEVideo-Projekt|*.sevideo";

    bool _ready; // erst wenn die Schalter stehen, dürfen sie gespeichert werden
    static TextBlock Info() => new() { Foreground = Timeline.B("#BDBDBD"), FontSize = 11, LineHeight = 14 };
    public static Button ToolButton(string icon, string tip, Action a, string? text = null)
    {
        var b = new Button { Style = (Style)Application.Current.FindResource("Tool"), ToolTip = tip, Content = icon }; System.Windows.Automation.AutomationProperties.SetName(b, tip);
        if (text != null) { var s = new StackPanel { Orientation = Orientation.Horizontal }; if (icon != "") s.Children.Add(new TextBlock { Text = icon, Margin = new(0, 1, 6, 0) }); s.Children.Add(new TextBlock { Text = text, FontFamily = new("Segoe UI"), FontSize = 12 }); b.Content = s; b.Padding = new(7, 0, 7, 0); }
        b.Click += (_, _) => a(); return b;
    }
    static ToggleButton Toggle(object content, string tip, Action<bool> a, string? text = null)
    {
        var b = new ToggleButton { ToolTip = tip, Content = text == null ? content : null }; System.Windows.Automation.AutomationProperties.SetName(b, tip);
        if (text != null) { var s = new StackPanel { Orientation = Orientation.Horizontal }; if (content is UIElement u) s.Children.Add(u); else s.Children.Add(new TextBlock { Text = (string)content, Margin = new(0, 1, 0, 0) }); s.Children.Add(new TextBlock { Text = text, FontFamily = new("Segoe UI"), FontSize = 12, Margin = new(5, 0, 0, 0) }); b.Content = s; b.Padding = new(7, 0, 7, 0); }
        b.Click += (_, _) => a(b.IsChecked == true); return b;
    }
    static UIElement Sep() => new Border { Width = 1, Height = 17, Background = Timeline.B("#444444"), Margin = new(5, 0, 5, 0) };
    static UIElement Magnet() { var p = new System.Windows.Shapes.Path { Data = Geometry.Parse("M1.5,1 L1.5,7 A5,5 0 0 0 11.5,7 L11.5,1 L8.5,1 L8.5,7 A2,2 0 0 1 4.5,7 L4.5,1 Z M1.5,3.8 L4.5,3.8 M8.5,3.8 L11.5,3.8"), StrokeThickness = 1.1, VerticalAlignment = VerticalAlignment.Center, Width = 14, Height = 14 }; p.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(ToggleButton), 1) }); return p; }

    public MainWindow()
    {
        Title = "SEVideo"; Width = 1500; Height = 900; MinWidth = 960; MinHeight = 600; Background = Timeline.B("#1F1F1F"); Foreground = Timeline.B("#E4E4E4"); FontFamily = new("Segoe UI"); FontSize = 12; UseLayoutRounding = true; WindowStartupLocation = WindowStartupLocation.CenterScreen; WindowState = WindowState.Maximized;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/SEVideo;component/app.ico")); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Renderer.Text ??= new TextRaster(); _pe = new(this);
        Player = new(Doc.P.Clone());
        Timeline = new(this); { var x = Prefs.Current; Timeline.Snap = x.Snap; Timeline.Ripple = x.Ripple; Timeline.IgnoreGroups = !x.Groups; Player.Loop = x.Loop; }
        var insp = _insp = new Inspector(this);
        var root = new DockPanel(); Content = root;
        var menu = BuildMenu(); DockPanel.SetDock(menu, Dock.Top); root.Children.Add(menu);
        var tb = BuildToolbar(); DockPanel.SetDock(tb, Dock.Top); root.Children.Add(tb);
        var sb = new DockPanel { Height = 22, Background = Timeline.B("#1B1B1B") }; DockPanel.SetDock(sb, Dock.Bottom); DockPanel.SetDock(_statusR, Dock.Right); _statusR.Margin = new(8, 0, 10, 0); _status.Margin = new(8, 0, 0, 0); sb.Children.Add(_statusR); sb.Children.Add(_status); root.Children.Add(sb);
        var tr = BuildTransport(); DockPanel.SetDock(tr, Dock.Bottom); root.Children.Add(tr);

        var main = new Grid(); main.RowDefinitions.Add(new() { Height = new(54, GridUnitType.Star), MinHeight = 200 }); main.RowDefinitions.Add(new() { Height = new(5) }); main.RowDefinitions.Add(new() { Height = new(46, GridUnitType.Star), MinHeight = 140 }); root.Children.Add(main);
        var up = new Grid(); up.ColumnDefinitions.Add(new() { Width = new(37, GridUnitType.Star), MinWidth = 260 }); up.ColumnDefinitions.Add(new() { Width = new(4) }); up.ColumnDefinitions.Add(new() { Width = new(63, GridUnitType.Star), MinWidth = 320 }); up.ColumnDefinitions.Add(new() { Width = new(98) }); main.Children.Add(up);
        _tabs.Items.Add(new TabItem { Header = "Explorer", Content = _explorer = new ExplorerPanel(this) }); _tabs.Items.Add(_tabMedia = new TabItem { Header = "Projektmedien", Content = _media = new MediaPanel(this) }); _tabs.Items.Add(_tabInsp = new TabItem { Header = "Clip && Effekte".Replace("&&", "&"), Content = insp }); up.Children.Add(_tabs);
        var s1 = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch }; Grid.SetColumn(s1, 1); up.Children.Add(s1);
        var pv = BuildPreview(); Grid.SetColumn(pv, 2); up.Children.Add(pv); var mb = BuildMaster(); Grid.SetColumn(mb, 3); up.Children.Add(mb);
        var s2 = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ResizeDirection = GridResizeDirection.Rows }; Grid.SetRow(s2, 1); main.Children.Add(s2); Grid.SetRow(Timeline, 2); main.Children.Add(Timeline);

        Doc.Changed += OnDoc; Doc.SelectionChanged += () => { Timeline.RedrawLanes(); UpdateStatus(); };
        Player.FrameReady += () => Dispatcher.BeginInvoke(DispatcherPriority.Render, ShowFrame);
        Player.StateChanged += () => Dispatcher.BeginInvoke(OnState);
        Player.Start();
        void Later() => Dispatcher.BeginInvoke(() => { if (!_redraw.IsEnabled) _redraw.Start(); }, DispatcherPriority.Background);
        Thumbs.Updated += Later; PeakData.Updated += Later; _redraw.Tick += (_, _) => { _redraw.Stop(); Timeline.RedrawLanes(); };
        _tick.Tick += (_, _) => { if (Player.Playing) { if (_peek == null) Timeline.SetCursor(Player.Position, !Timeline.Dragging); UpdateInfo(); _meter.Set(Player.LevelL, Player.LevelR); } };
        _save.Tick += (_, _) => AutoSave(); _save.Start();
        AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) => SetArea(e.OriginalSource as DependencyObject)), true); Timeline.PreviewMouseDown += (_, _) => EndPeek(); menu.PreviewMouseDown += (_, _) => EndPeek();
        PreviewKeyDown += OnKey; Closing += OnClosing_; Closed += (_, _) => { Player.Dispose(); Thumbs.Dispose(); _save.Stop(); _recovery.Dispose(); };
        UpdateToggles(); _ready = true;
        Loaded += (_, _) => { OnDoc(); };
        AllowDrop = true; Drop += (_, e) => { if (!e.Handled && e.Data.GetData(DataFormats.FileDrop) is string[] f) _ = Import(f, Timeline.Cursor, null); };
    }

    public void Startup(string[] args)
    {
        if (OfferRecovery()) return;
        var proj = args.FirstOrDefault(a => a.EndsWith(".sevideo", StringComparison.OrdinalIgnoreCase) && File.Exists(a));
        if (proj != null) { Load(proj); return; }
        var media = args.Where(File.Exists).ToArray(); if (media.Length > 0) _ = Import(media, 0, null);
    }

    /// <summary>Bietet Sicherungen abgestürzter Fenster an, neueste zuerst. true = eine wurde geladen.</summary>
    bool OfferRecovery()
    {
        foreach (var b in _recovery.FindOrphans())
        {
            string name = b.OriginalPath != null ? Path.GetFileNameWithoutExtension(b.OriginalPath) : "Ohne Titel"; int n = b.Project.AllClips.Count();
            var a = MessageBox.Show(this, $"SEVideo wurde beendet, bevor alle Änderungen gespeichert waren.\n\nProjekt:  {name}\nGesichert:  {b.Time:dd.MM.yyyy HH:mm:ss}  ({n} {(n == 1 ? "Clip" : "Clips")})\n\nDiesen Stand wiederherstellen?\n\nNein verwirft die Sicherung, Abbrechen fragt beim nächsten Start erneut.", "SEVideo – Wiederherstellung", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (_sessionEnding) return true; // Windows wird beendet, während die Frage offen ist: nichts anfassen
            if (a == MessageBoxResult.No) { Recovery.Discard(b); continue; }
            if (a != MessageBoxResult.Yes) return false;
            Open(b.Project, b.OriginalPath, true);
            if (AutoSave(true)) Recovery.Discard(b); // erst löschen, wenn der Stand unter diesem Fenster gesichert ist
            FindMissing(); return true;
        }
        return false;
    }

    // ---------------- Aufbau ----------------
    Menu BuildMenu()
    {
        var m = new Menu { Background = Brushes.White, Foreground = Brushes.Black, Padding = new(2) };
        MenuItem Top(string h, params object[] items) { var t = new MenuItem { Header = h }; foreach (var i in items) t.Items.Add(i); m.Items.Add(t); return t; }
        _mUndo.InputGestureText = "Strg+Z"; _mUndo.Click += (_, _) => Doc.Undo(); _mRedo.InputGestureText = "Strg+Y"; _mRedo.Click += (_, _) => Doc.Redo();
        Top("_Datei", Item("Neues Projekt", New, "Strg+N"), Item("Öffnen …", OpenDialog, "Strg+O"), RecentMenu(), Item("Speichern", () => Save(), "Strg+S"), Item("Speichern unter …", () => SaveAs()), new Separator(), Item("Medien importieren …", ImportDialog, "Strg+I"), Item("Automatisch schneiden (KI) …", OpenAutoCut, "Strg+K"), Item("Auto-Sound: Projekt abmischen (KI) …", OpenAutoSound, "Strg+L"), Item("Projekteinstellungen …", OpenSettings, "Alt+Eingabe"), new Separator(), Item("Untertitel importieren (SRT) …", ImportSrtDialog), Item("Untertitel exportieren (SRT) …", ExportSrt), new Separator(), Item("Rendern / Exportieren (MP4, MP3) …", OpenExport, "Strg+R"), Item("Einzelbild speichern …", Snapshot), new Separator(), Item("Beenden", Close, "Alt+F4"));
        Top("_Bearbeiten", _mUndo, _mRedo, new Separator(), Item("Ausschneiden", Cut, "Strg+X"), Item("Kopieren", Copy, "Strg+C"), Item("Einfügen am Cursor", Paste, "Strg+V"), Item("Duplizieren", Duplicate, "D"), Item("Effekte kopieren", CopyFx, "Strg+Umschalt+C"), Item("Effekte einfügen", PasteFx, "Strg+Umschalt+V"), Item("Löschen", () => Delete(null), "Entf"), Item("Löschen und Lücke schließen", () => Delete(true), "Umschalt+Entf"), new Separator(), Item("Trennen", Split, "S"), Item("Überblendung zum Nachbarclip", Crossfade, "X"), Item("Clips gruppieren (auch über Spuren)", GroupSel, "G"), Item("Gruppe lösen / Ton vom Bild trennen", Ungroup, "U"), new Separator(), Item("Alles auswählen", SelectAll, "Strg+A"));
        Top("_Ansicht", Item("Vergrößern", () => Timeline.Zoom(1.4), "+"), Item("Verkleinern", () => Timeline.Zoom(1 / 1.4), "-"), Item("Ganzes Projekt zeigen", Timeline.ZoomAll, "Strg+Pos1"), Item("Vorschau als Vollbild", FullScreen, "F11"), new Separator(), Item("Clip & Effekte", ShowInspector), Item("Projektmedien", () => _tabs.SelectedItem = _tabMedia));
        Top("_Einfügen", Item("Videospur (oben, überlagernd)", () => AddTrack(TrackKind.Video)), Item("Audiospur", () => AddTrack(TrackKind.Audio)), Item("Textspur", AddTextTrack), new Separator(), Item("Titel", () => InsertText("Titel"), "T"), Item("Untertitel", () => InsertText("Untertitel"), "Umschalt+T"), Item("Bauchbinde", () => InsertText("Bauchbinde")), Item("Abspann (laufend)", () => InsertText("Abspann")), Item("Farbfläche", () => InsertText("Farbfläche")), Item("Standbild am Cursor", Freeze), new Separator(), Item("Marker", () => AddMarker(), "M"), Item("Bereichsanfang", () => SetRange(true), "I"), Item("Bereichsende", () => SetRange(false), "O"), Item("Bereich entfernen", () => Doc.Edit("Bereich entfernen", p => p.RangeStart = p.RangeEnd = 0)));
        Top("E_ffekte", Item("Zuschneiden …", () => { if (FirstVideo() is { } c) OpenCrop(c.Id); }), Item("Chroma-Key …", () => { if (FirstVideo() is { } c) OpenChroma(null, c.Id); }), Item("Bild- und Toneffekte", ShowInspector));
        Top("_Hilfe", Item("Tastenkürzel", ShowKeys, "F1"), Item("Info", () => MessageBox.Show(this, "SEVideo 1.0\n\nEinfacher Videoeditor.\nVerwendet FFmpeg (GPL) mit x264 und LAME sowie NAudio (MIT).\nAuto-Schnitt: ONNX Runtime (MIT), YuNet (MIT), YAMNet (Apache 2.0) – alles läuft lokal.", "Info", MessageBoxButton.OK, MessageBoxImage.Information)));
        return m;
    }
    static MenuItem Item(string h, Action a, string key = "", bool on = true) { var m = new MenuItem { Header = h, InputGestureText = key, IsEnabled = on }; m.Click += (_, _) => a(); return m; }

    UIElement BuildToolbar()
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Background = Timeline.B("#262626"), Height = 29 }; void A(params UIElement[] e) { foreach (var x in e) p.Children.Add(x); }
        var u = ToolButton("\uE7A7", "Rückgängig (Strg+Z)", Doc.Undo); var r = ToolButton("\uE7A6", "Wiederholen (Strg+Y)", Doc.Redo); _undoB.Add(u); _redoB.Add(r);
        A(ToolButton("\uE7C3", "Neues Projekt (Strg+N)", New), ToolButton("\uE8B7", "Projekt öffnen (Strg+O)", OpenDialog), ToolButton("\uE74E", "Projekt speichern (Strg+S)", () => Save()), ToolButton("\uE713", "Projekteinstellungen: Größe, Bildrate", OpenSettings), Sep(), ToolButton("\uE8C6", "Ausschneiden (Strg+X)", Cut), ToolButton("\uE8C8", "Kopieren (Strg+C)", Copy), ToolButton("\uE77F", "Einfügen (Strg+V)", Paste), Sep(), u, r, Sep(),
          ToolButton("\uE8B5", "Videos, Bilder, Musik importieren (Strg+I)", ImportDialog, "Importieren"), ToolButton("\uE945", "Aus vielen Aufnahmen automatisch einen Film schneiden (Strg+K)", OpenAutoCut, "Auto-Schnitt"), ToolButton("\uE995", "Ton des ganzen Projekts abmischen: Sprache gleich laut, Musik darunter leiser (Strg+L)", OpenAutoSound, "Auto-Sound"), TextButton(), ToolButton("\uEDE1", "Als MP4 oder MP3 rendern (Strg+R)", OpenExport, "Rendern"));
        return p;
    }

    UIElement BuildTransport()
    {
        var d = new DockPanel { Background = Timeline.B("#262626"), Height = 31 }; var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(Timeline.HeaderW - 30, 0, 0, 0) };
        void A(params UIElement[] e) { foreach (var x in e) p.Children.Add(x); }
        foreach (var e in Transport()) p.Children.Add(e);
        A(Sep(), ToolButton("", "Clip am Cursor trennen (Taste S)", Split, "✂ Trennen"), ToolButton("", "Weiche Überblendung zum Nachbarclip (X)", Crossfade, "⨯ Überblenden"), ToolButton("\uE7A8", "Bildausschnitt wählen", () => { if (FirstVideo() is { } c) OpenCrop(c.Id); }, "Zuschneiden"), ToolButton("\uE74D", "Auswahl löschen (Entf)", () => Delete(null)), Sep());
        var sn = Toggle(Magnet(), "Haften: Clips rasten an Kanten, Cursor und Markierungen ein (F8). Umschalt kehrt es kurz um.", _ => SetSnap(true), "Haften"); var fr = Toggle("\uE7C2", "Lassen: Clips bleiben genau dort liegen, wo du sie loslässt (F8)", _ => SetSnap(false), "Lassen"); _snapB.Add(sn); _freeB.Add(fr);
        var rp = Toggle("\uE8AB", "Nachrücken: spätere Clips derselben Spuren wandern beim Verschieben, Trimmen und Löschen mit", v => { Timeline.Ripple = v; UpdateToggles(); }, "Nachrücken"); _rippleB.Add(rp);
        var gr = Toggle("\uE71B", "Gruppen beachten: verknüpfte Clips gemeinsam auswählen und verschieben. Alt+Klick wählt kurz nur einen einzelnen Clip.", v => { Timeline.IgnoreGroups = !v; UpdateToggles(); }, "Gruppen"); _groupB.Add(gr);
        A(sn, fr, Sep(), rp, gr, ToolButton("", "Ausgewählte Clips gruppieren, auch über mehrere Spuren (G). Mehrere wählst du mit Strg+Klick oder Rahmen.", GroupSel, "Gruppieren"), ToolButton("", "Gruppierung lösen (U)", Ungroup, "Lösen"));
        var z = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 10, 0) }; foreach (var b in new[] { ToolButton("\uE71F", "Verkleinern (-)", () => Timeline.Zoom(1 / 1.4)), ToolButton("\uE8A3", "Vergrößern (+)", () => Timeline.Zoom(1.4)), ToolButton("\uE9A6", "Ganzes Projekt zeigen (Strg+Pos1)", Timeline.ZoomAll) }) z.Children.Add(b); DockPanel.SetDock(z, Dock.Right);
        d.Children.Add(z); d.Children.Add(p); UpdateToggles(); return d;
    }
    IEnumerable<UIElement> Transport()
    {
        var lo = Toggle("\uE8EE", "Schleife: markierten Bereich wiederholen (Q)", v => { Player.Loop = v; UpdateToggles(); }); _loopB.Add(lo); yield return lo;
        yield return ToolButton("\uE892", "Zum Anfang (Pos1)", () => Jog(0)); yield return ToolButton("\uE76B", "Ein Bild zurück (←)", () => StepFrame(-1));
        var pl = ToolButton("\uE768", "Wiedergabe / Pause (Leertaste)", PlayPause); _playB.Add(pl); yield return pl;
        yield return ToolButton("\uE71A", "Stopp", () => Player.Pause()); yield return ToolButton("\uE76C", "Ein Bild vor (→)", () => StepFrame(1)); yield return ToolButton("\uE893", "Zum Ende (Ende)", () => Jog((_peek ?? Doc.P).Length));
    }

    UIElement BuildPreview()
    {
        var d = _preview = new DockPanel { Background = Timeline.B("#262626") }; var top = new StackPanel { Orientation = Orientation.Horizontal, Height = 29 }; DockPanel.SetDock(top, Dock.Top); d.Children.Add(top);
        top.Children.Add(ToolButton("\uE713", "Projekteinstellungen", OpenSettings)); top.Children.Add(_quality); top.Children.Add(ToolButton("\uE722", "Einzelbild speichern", Snapshot)); top.Children.Add(ToolButton("\uE740", "Vorschau als Vollbild (F11, zurück mit Esc)", FullScreen)); _quality.SelectionChanged += (_, _) => UpdateSize();
        var info = new Grid { Margin = new(8, 2, 8, 3) }; info.ColumnDefinitions.Add(new()); info.ColumnDefinitions.Add(new()); Grid.SetColumn(_infoR, 1); info.Children.Add(_infoL); info.Children.Add(_infoR); DockPanel.SetDock(info, Dock.Bottom); d.Children.Add(info);
        var tr = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 27 }; foreach (var e in Transport()) tr.Children.Add(e); DockPanel.SetDock(tr, Dock.Bottom); d.Children.Add(tr); var pk = BuildPeekBar(); DockPanel.SetDock(pk, Dock.Bottom); d.Children.Add(pk);
        _stage.Children.Add(_img); _stage.Children.Add(_pe); _stage.SizeChanged += (_, _) => UpdateSize(); d.Children.Add(_stage); RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.Linear); return d;
    }
    UIElement BuildMaster()
    {
        var d = new DockPanel { Background = Timeline.B("#262626"), Margin = new(3, 0, 0, 0) }; var h = new TextBlock { Text = "Master", HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 7, 0, 5) }; DockPanel.SetDock(h, Dock.Top); d.Children.Add(h);
        _masterT.Margin = new(0, 3, 0, 6); DockPanel.SetDock(_masterT, Dock.Bottom); d.Children.Add(_masterT); DockPanel.SetDock(_master, Dock.Left); _master.Margin = new(5, 0, 0, 0); d.Children.Add(_master); d.Children.Add(_meter);
        _master.ValueChanged += (_, e) => { if (!_busy) Doc.Edit("Gesamtlautstärke", p => p.MasterDb = Math.Abs(e.NewValue) < .7 ? 0 : Math.Round(e.NewValue, 1), "master"); }; _master.PreviewMouseDoubleClick += (_, e) => { _master.Value = 0; e.Handled = true; }; return d;
    }

    // ---------------- Kontextmenüs ----------------
    public ContextMenu ClipMenu()
    {
        var m = new ContextMenu(); void A(params object[] o) { foreach (var x in o) m.Items.Add(x); } bool v = FirstVideo() != null; var ids = Doc.Selection.ToHashSet();
        A(Item("Trennen am Cursor", Split, "S"), new Separator(), Item("Ausschneiden", Cut, "Strg+X"), Item("Kopieren", Copy, "Strg+C"), Item("Löschen", () => Delete(null), "Entf"), Item("Löschen und Lücke schließen", () => Delete(true), "Umschalt+Entf"), new Separator(),
          Item(Doc.Selected.Any(c => Doc.P.IsCustomGroup(c.Group)) ? "Gruppierung lösen" : "Ton vom Bild trennen", Ungroup, "U", Doc.Selected.Any(c => c.Group != 0)), Item("Gruppieren", GroupSel, "G", ids.Count > 1), new Separator(),
          Item("Duplizieren", Duplicate, "D"), Item("Standbild am Cursor einfügen", Freeze, "", v && Doc.Selected.Any(c => c.Text == null)), Item("Effekte kopieren", CopyFx, "Strg+Umschalt+C"), Item("Effekte einfügen", PasteFx, "Strg+Umschalt+V", _fx != null), Item("Lautstärkepunkte entfernen", () => Doc.Edit("Lautstärkepunkte entfernen", p => { foreach (var c in p.AllClips) if (ids.Contains(c.Id)) c.Volume.Clear(); }), "", Doc.Selected.Any(c => c.Volume.Count > 0)), new Separator(),
          Item("Überblendung zum Nachbarclip (1 s)", Crossfade, "X"), Item("Einblenden 1 s", () => Fade(1, null)), Item("Ausblenden 1 s", () => Fade(null, 1)), Item("Blenden entfernen", () => Fade(0, 0)), new Separator(),
          Item("Zuschneiden …", () => { if (FirstVideo() is { } c) OpenCrop(c.Id); }, "", v), Item("Chroma-Key …", () => { if (FirstVideo() is { } c) OpenChroma(null, c.Id); }, "", v), Item("Effekte und Einstellungen", ShowInspector),
          Item(Doc.Selected.All(c => c.Mute) ? "Stummschaltung aufheben" : "Stumm / ausblenden", () => { bool on = !Doc.Selected.All(c => c.Mute); Doc.Edit("Stumm", p => { foreach (var c in p.AllClips) if (ids.Contains(c.Id)) c.Mute = on; }); }));
        return m;
    }
    public ContextMenu EmptyMenu(double t)
    {
        var m = new ContextMenu(); foreach (var o in new object[] { Item("Hier einfügen", () => { SeekTo(t); PasteAt(t); }, "Strg+V", _clip.Count > 0), Item("Medien importieren …", ImportDialog, "Strg+I"), new Separator(), Item("Titel einfügen", () => { SeekTo(t); InsertText("Titel"); }, "T"), Item("Untertitel einfügen", () => { SeekTo(t); InsertText("Untertitel"); }, "Umschalt+T"), Item("Abspann einfügen", () => { SeekTo(t); InsertText("Abspann"); }), new Separator(), Item("Videospur hinzufügen", () => AddTrack(TrackKind.Video)), Item("Audiospur hinzufügen", () => AddTrack(TrackKind.Audio)), Item("Textspur hinzufügen", AddTextTrack) }) m.Items.Add(o); return m;
    }
    public ContextMenu TrackMenu(int? id)
    {
        var m = new ContextMenu(); void A(params object[] o) { foreach (var x in o) m.Items.Add(x); }
        if (id is { } i && Doc.P.Tracks.FirstOrDefault(t => t.Id == i) is { } tr)
        {
            var same = Doc.P.Tracks.Where(t => t.Kind == tr.Kind).ToList(); int at = same.IndexOf(tr);
            A(Item("Umbenennen …", () => { var s = Dialogs.Prompt(this, "Spur umbenennen", "Name:", tr.Name); if (!string.IsNullOrWhiteSpace(s)) Doc.Edit("Spur umbenennen", p => p.Tracks.First(t => t.Id == i).Name = s.Trim()); }));
            if (tr.Kind == TrackKind.Video) A(Item("Chroma-Key (transparente Farbe) …", () => OpenChroma(i, null)));
            void Swap(int d) => Doc.Edit("Spur verschieben", p => { int a = p.Tracks.FindIndex(t => t.Id == i), b = p.Tracks.FindIndex(t => t.Id == same[at + d].Id); (p.Tracks[a], p.Tracks[b]) = (p.Tracks[b], p.Tracks[a]); });
            A(Item("Nach oben", () => Swap(-1), "", at > 0), Item("Nach unten", () => Swap(1), "", at < same.Count - 1), Item("Alle Clips der Spur auswählen", () => Doc.Select(Doc.P.Tracks.First(t => t.Id == i).Clips.Select(c => c.Id))), new Separator(), Item("Spur löschen" + (tr.Clips.Count > 0 ? $" (mit {tr.Clips.Count} Clips)" : ""), () => Doc.Edit("Spur löschen", p => p.Tracks.RemoveAll(t => t.Id == i)), "", same.Count > 1), new Separator());
        }
        A(Item("Videospur hinzufügen", () => AddTrack(TrackKind.Video)), Item("Audiospur hinzufügen", () => AddTrack(TrackKind.Audio)), Item("Textspur hinzufügen", AddTextTrack)); return m;
    }

    // ---------------- Zustand ----------------
    void OnDoc()
    {
        _edits++; _lastEdit = DateTime.UtcNow; EndPeek(); Player.SetProject(Doc.P.Clone()); Timeline.Rebuild(); UpdateSize();
        _busy = true; _master.Value = Doc.P.MasterDb; _masterT.Text = Fmt.Db(Doc.P.MasterDb); _busy = false;
        foreach (var b in _undoB) { b.IsEnabled = Doc.UndoLabel != null; } foreach (var b in _redoB) b.IsEnabled = Doc.RedoLabel != null;
        _mUndo.Header = "Rückgängig" + (Doc.UndoLabel is { } u ? ": " + u : ""); _mUndo.IsEnabled = Doc.UndoLabel != null; _mRedo.Header = "Wiederholen" + (Doc.RedoLabel is { } r ? ": " + r : ""); _mRedo.IsEnabled = Doc.RedoLabel != null;
        Title = $"{(Doc.Path != null ? Path.GetFileNameWithoutExtension(Doc.Path) : "Ohne Titel")}{(Doc.Dirty ? " *" : "")} – SEVideo"; UpdateInfo(); UpdateStatus();
    }
    void UpdateSize()
    {
        var s = (_peek ?? Doc.P).Settings; double k = _quality.SelectedIndex switch { 1 => 1, 2 => .5, 3 => .25, _ => 0 };
        if (k == 0) { double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; k = _stage.ActualWidth < 10 ? .5 : Math.Min(1, Math.Min(_stage.ActualWidth * dpi / s.Width, _stage.ActualHeight * dpi / s.Height)); }
        int w = Math.Max(16, (int)(s.Width * k)), h = Math.Max(16, (int)Math.Round((double)w * s.Height / s.Width)); Player.SetSize(w, h); UpdateInfo(w, h);
    }
    int _pw, _ph;
    void UpdateInfo(int w = 0, int h = 0)
    {
        if (w > 0) { _pw = w; _ph = h; } var p = _peek ?? Doc.P; double at = _peek != null ? Player.Position : Timeline.Cursor; var s = p.Settings; string f = Fmt.Fps(s.FpsNum, s.FpsDen);
        _infoL.Text = $"{(_peek != null ? "Datei:       " : "Projekt:     ")}{s.Width}x{s.Height}; {f} fps\nVorschau:  {_pw}x{_ph}; {f} fps"; _infoR.Text = $"Frame:    {p.ToFrame(at):N0}\nLänge:    {Fmt.Tc(p, p.Length)}"; if (_peek != null) { _busy = true; _peekPos.Value = at; _busy = false; _peekTime.Text = $"{Fmt.Tc(p, at)[..8]} / {Fmt.Tc(p, p.Length)[..8]}"; }
    }
    void UpdateStatus()
    {
        var c = Doc.Selected.ToList();
        _statusR.Text = Player.AudioError ?? (c.Count == 0 ? $"{Doc.P.AllClips.Count()} Clips" : c.Count == 1 || c.Select(x => x.Start).Distinct().Count() == 1 && c.Select(x => x.Name).Distinct().Count() == 1 ? $"{c[0].Name}   Start {Fmt.Tc(Doc.P, c[0].Start)}   Länge {Fmt.Tc(Doc.P, c[0].Duration)}" : $"{c.Count} Clips ausgewählt");
    }
    public void Say(string s) => _status.Text = s;
    void UpdateToggles() { if (_ready) Prefs.Change(x => (x.Snap, x.Ripple, x.Groups, x.Loop) = (Timeline.Snap, Timeline.Ripple, !Timeline.IgnoreGroups, Player.Loop)); foreach (var b in _snapB) b.IsChecked = Timeline.Snap; foreach (var b in _freeB) b.IsChecked = !Timeline.Snap; foreach (var b in _rippleB) b.IsChecked = Timeline.Ripple; foreach (var b in _groupB) b.IsChecked = !Timeline.IgnoreGroups; foreach (var b in _loopB) b.IsChecked = Player.Loop; }
    public void SetSnap(bool on) { Timeline.Snap = on; UpdateToggles(); Say(on ? "Haften: Clips rasten an Kanten ein" : "Lassen: Clips bleiben frei liegen"); }
    void OnState() { foreach (var b in _playB) b.Content = Player.Playing ? "\uE769" : "\uE768"; if (Player.Playing) _tick.Start(); else { _tick.Stop(); _meter.Reset(); if (_peek == null) Timeline.SetCursor(Player.Position); UpdateInfo(); } _pe.InvalidateVisual(); UpdateStatus(); }
    void ShowFrame()
    {
        using var f = Player.TakeFrame(); if (f == null) return;
        if (_bmp == null || _bmp.PixelWidth != f.W || _bmp.PixelHeight != f.H) { _bmp = new(f.W, f.H, 96, 96, PixelFormats.Bgr32, null); _img.Source = _bmp; }
        _bmp.WritePixels(new(0, 0, f.W, f.H), f.Data, f.Stride, 0);
    }
    internal BitmapSource? CurrentImage => _bmp;
    public bool IsMissing(string p) => _missing.Contains(p);
    internal void CheckMissing() { _missing.Clear(); foreach (var m in Doc.P.Media) if (!File.Exists(m.Path)) _missing.Add(m.Path); }

    // ---------------- Datei ansehen, ohne sie einzufügen ----------------
    Project? _peek; int _peekNr; internal string? PeekPath { get; private set; }
    readonly Slider _peekPos = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 8, 0), IsMoveToPointEnabled = true }; readonly TextBlock _peekName = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 }, _peekTime = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Timeline.B("#A3A3A3") };
    readonly DockPanel _peekBar = new() { Height = 28, Margin = new(8, 0, 8, 0), Visibility = Visibility.Collapsed };
    UIElement BuildPeekBar()
    {
        var x = ToolButton("\uE711", "Zurück zum Projekt (Esc)", EndPeek); var add = ToolButton("\uE710", "Am Cursor in die Timeline einfügen", () => { if (PeekPath is { } f) _ = Import(new[] { f }, Timeline.Cursor, null); }, "Einfügen");
        foreach (var e in new UIElement[] { x, add, _peekTime }) { DockPanel.SetDock(e, Dock.Right); _peekBar.Children.Add(e); } DockPanel.SetDock(_peekName, Dock.Left); _peekBar.Children.Add(_peekName); _peekBar.Children.Add(_peekPos);
        _peekPos.ValueChanged += (_, e) => { if (!_busy && _peek != null) Player.Seek(_peek.Quant(Math.Min(e.NewValue, _peek.Length - _peek.Frame))); }; return _peekBar;
    }
    /// <summary>Zeigt eine Datei in der Vorschau. Projekt und Cursor bleiben unberührt.</summary>
    public async Task Peek(string path)
    {
        if (Doc.IsLive || PeekPath == path || _explorer.Deleting) return; int nr = ++_peekNr; MediaInfo m;
        try { m = await Task.Run(() => MediaProbe.Probe(path)); } catch (Exception e) when (e is MediaException or IOException or UnauthorizedAccessException) { if (nr == _peekNr) { EndPeek(); Say($"{Path.GetFileName(path)}: {e.Message}"); } return; }
        if (nr != _peekNr || Doc.IsLive) return;
        if (_peek == null && Player.Playing) Timeline.SetCursor(Player.Position);
        var p = Project.CreateDefault(); if (m.HasVideo) p.Settings = new() { Width = Math.Clamp(m.Width / 2 * 2, 16, 7680), Height = Math.Clamp(m.Height / 2 * 2, 16, 7680), FpsNum = m.IsImage ? 25 : m.FpsNum, FpsDen = m.IsImage ? 1 : m.FpsDen }; p.InsertMedia(m, 0, null);
        Player.Pause(); _peek = p; PeekPath = path; Player.SetProject(p); Player.Seek(0); _busy = true; _peekPos.Maximum = p.Length; _busy = false;
        _peekName.Text = m.Name; _peekName.ToolTip = path; _peekBar.Visibility = Visibility.Visible; _pe.Visibility = Visibility.Hidden; UpdateSize(); Say(m.IsImage ? "Vorschau – Doppelklick fügt das Bild ein" : "Vorschau – Leertaste spielt ab, Doppelklick fügt ein");
    }
    public void EndPeek()
    {
        _peekNr++; if (_peek == null) return;
        _peek = null; PeekPath = null; if (Active == Area.Peek) Active = Area.Timeline; Player.Pause(); Player.SetProject(Doc.P.Clone()); Player.Seek(Timeline.Cursor); _peekBar.Visibility = Visibility.Collapsed; _pe.Visibility = Visibility.Visible; UpdateSize(); UpdateStatus();
    }
    /// <summary>Springt in der Datei-Vorschau oder, wenn keine offen ist, im Projekt.</summary>
    void Jog(double t) { if (_peek is { } p) Player.Seek(Math.Clamp(p.Quant(t), 0, Math.Max(0, p.Length - p.Frame))); else SeekTo(t); if (_peek != null) UpdateInfo(); }
    double JogPos => _peek != null ? Player.Position : Timeline.Cursor;

    public void SeekTo(double t) { EndPeek(); t = Math.Max(0, Doc.P.Quant(t)); Player.Seek(t); Timeline.SetCursor(t, true); _pe.InvalidateVisual(); UpdateInfo(); }
    public void PlayPause() { if (Player.Playing) Player.Pause(); else if ((_peek ?? Doc.P).Length > 0) Player.Play(); }
    void StepFrame(int n) { if (Player.Playing) Player.Pause(); Jog(JogPos + n * (_peek ?? Doc.P).Frame); }
    public void FocusTimeline() { Focusable = true; FocusManager.SetFocusedElement(this, null); /* sonst reicht das Fenster den Fokus an das letzte Eingabefeld zurück */ Keyboard.Focus(this); if (_peek == null) Active = Area.Timeline; }

    // ---------------- Bearbeiten ----------------
    Clip? FirstVideo()
    {
        var v = Doc.P.Tracks.Where(t => t.Kind == TrackKind.Video).SelectMany(t => t.Clips).ToList(); double t = Timeline.Cursor + Doc.P.Frame / 2;
        return v.Where(c => Doc.Selection.Contains(c.Id)).OrderBy(c => c.Start).FirstOrDefault() ?? (Doc.Selection.Count == 0 ? v.FirstOrDefault(c => c.Start <= t && c.End > t) : null);
    }
    public void Split()
    { EndPeek();
        if (Doc.IsLive) return; double t = Player.Playing ? Player.Position : Timeline.Cursor; List<int> right = new(); var before = Doc.P.AllClips.Count(); var probe = Doc.P.Clone(); if (probe.Split(t, Doc.Selection).Count == 0) { Say("Unter dem Cursor liegt kein Clip zum Trennen."); return; }
        Doc.Edit("Clip trennen", p => right = p.Split(t, Doc.Selection)); Doc.Select(right); Say($"Getrennt bei {Fmt.Tc(Doc.P, t)}");
    }
    public void Crossfade()
    {
        if (Doc.IsLive) return;
        // Ausgewählter Clip und sein Nachbar; ohne Auswahl der Schnitt, der dem Cursor am nächsten liegt
        var pairs = Doc.P.Tracks.SelectMany(t => { var l = t.Clips.OrderBy(c => c.Start).ToList(); return l.Zip(l.Skip(1)).Where(z => z.Second.Start - z.First.End < Doc.P.Frame * 1.5).Select(z => (A: z.First, B: z.Second)); }).ToList();
        var sel = Doc.Selection; var c = sel.Count > 0 ? pairs.Where(p => sel.Contains(p.A.Id) || sel.Contains(p.B.Id)).OrderByDescending(p => (sel.Contains(p.A.Id) ? 1 : 0) + (sel.Contains(p.B.Id) ? 1 : 0)).ThenBy(p => Math.Abs(p.B.Start - Timeline.Cursor)).ToList() : pairs.OrderBy(p => Math.Abs(p.B.Start - Timeline.Cursor)).ToList();
        if (c.Count == 0) { Say("Für eine Überblendung müssen zwei Clips direkt aneinander liegen."); return; }
        var probe = Doc.P.Clone(); if (!probe.Crossfade(c[0].A.Id, c[0].B.Id, 1)) { Say("Diese Clips sind zu kurz für eine Überblendung."); return; }
        Doc.Edit("Überblendung", p => p.Crossfade(c[0].A.Id, c[0].B.Id, 1)); Say("Überblendung eingefügt. Die Länge änderst du durch Ziehen der Clipkanten.");
    }
    void Fade(double? i, double? o) { var ids = Doc.Selection.ToHashSet(); Doc.Edit(i == 0 ? "Blenden entfernen" : i != null ? "Einblenden" : "Ausblenden", p => { foreach (var c in p.AllClips.Where(c => ids.Contains(c.Id))) { if (i is { } a) c.FadeIn = Math.Min(a, Math.Max(0, c.Duration - (o == null ? c.FadeOut : 0))); if (o is { } b) c.FadeOut = Math.Min(b, Math.Max(0, c.Duration - c.FadeIn)); } }); }
    void Ungroup() { var ids = Doc.P.WithGroups(Doc.Selection); if (!Doc.Selected.Any(c => c.Group != 0)) { Say("Hier ist nichts verknüpft."); return; } bool own = Doc.Selected.Any(c => Doc.P.IsCustomGroup(c.Group)); Doc.Edit(own ? "Gruppierung lösen" : "Ton vom Bild trennen", p => p.Ungroup(ids)); Doc.Select(Array.Empty<int>()); Say(own ? "Gruppierung gelöst. Bild und Ton einer Aufnahme bleiben verknüpft (nochmal U trennt auch sie)." : "Bild und Ton sind getrennt und einzeln bearbeitbar."); }
    void GroupSel() { if (Doc.IsLive) return; if (Doc.Selection.Count < 2) { Say("Zum Gruppieren mindestens zwei Clips auswählen (Strg+Klick oder Rahmen aufziehen)."); return; } var ids = Doc.Selection.ToHashSet(); Doc.Edit("Gruppieren", p => p.Group(ids)); Timeline.IgnoreGroups = false; UpdateToggles(); Say($"{ids.Count} Clips gruppiert – sie lassen sich jetzt gemeinsam verschieben."); }
    void Delete(bool? ripple) { if (Doc.Selection.Count == 0 || Doc.IsLive) return; var ids = Doc.Selection.ToHashSet(); Doc.Edit("Löschen", p => p.Delete(ids, ripple ?? Timeline.Ripple)); }
    void SelectAll() => Doc.Select(Doc.P.AllClips.Select(c => c.Id).ToList());
    void Copy()
    {
        if (Doc.Selection.Count == 0) return; _clip = new();
        foreach (var k in new[] { TrackKind.Video, TrackKind.Audio }) { var l = Doc.P.Tracks.Where(t => t.Kind == k).ToList(); for (int i = 0; i < l.Count; i++) _clip.AddRange(l[i].Clips.Where(c => Doc.Selection.Contains(c.Id)).Select(c => (k, i, c.Clone()))); }
        Say($"{_clip.Count} Clips kopiert");
    }
    void Cut() { if (Doc.Selection.Count == 0) return; Copy(); Delete(null); }
    void Paste() => PasteAt(Timeline.Cursor);
    void PasteAt(double at)
    {
        if (_clip.Count == 0 || Doc.IsLive) return; double min = _clip.Min(x => x.C.Start); var ids = new List<int>();
        Doc.Edit("Einfügen", p =>
        {
            var groups = new Dictionary<int, int>();
            foreach (var (k, lane, src) in _clip)
            {
                var c = src.Clone(); c.Id = p.NewId(); c.Start = p.Quant(at + src.Start - min); if (c.Group != 0) { if (!groups.TryGetValue(c.Group, out int g)) groups[c.Group] = g = p.NewId(); c.Group = g; }
                if (c.Text == null && p.MediaOf(c) == null) { try { p.RegisterMedia(MediaProbe.Probe(c.Path)); } catch (MediaException) { continue; } }
                var l = p.Tracks.Where(t => t.Kind == k).ToList(); (l.Count > 0 ? l[Math.Min(lane, l.Count - 1)] : p.AddTrack(k)).Clips.Add(c); ids.Add(c.Id);
            }
        });
        Doc.Select(ids); SeekTo(Doc.Selected.Select(c => c.End).DefaultIfEmpty(at).Max());
    }
    // ---------------- Text, Marker, Tempo ----------------
    UIElement TextButton()
    {
        var b = ToolButton("\uE8D2", "Titel, Untertitel oder Abspann einfügen (T)", () => { }, "Text"); b.Click += (_, _) => { var m = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom }; foreach (var n in new[] { "Titel", "Untertitel", "Bauchbinde", "Abspann", "Farbfläche" }) m.Items.Add(Item(n, () => InsertText(n), n == "Titel" ? "T" : n == "Untertitel" ? "Umschalt+T" : "")); m.Items.Add(new Separator()); m.Items.Add(Item("Untertitel importieren (SRT) …", ImportSrtDialog)); m.IsOpen = true; };
        return b;
    }
    internal static (TextSpec S, double Dur, string Track) TextTemplate(string kind) => kind switch
    {
        "Untertitel" => (new() { Text = "Untertitel", Size = 52, VAlign = 2, Outline = 4 }, 3, "Untertitel"),
        "Bauchbinde" => (new() { Text = "Name\nFunktion", Size = 54, Align = 0, VAlign = 2, BoxColor = "#1E3A5F", BoxOpacity = 85, Anim = TextAnim.SlideLeft }, 5, "Text"),
        "Abspann" => (new() { Kind = TextKind.Roll, Text = "MEIN FILM\n\n\nRegie\nVorname Nachname\n\nKamera\nVorname Nachname\n\nSchnitt\nVorname Nachname\n\nMusik\nTitel – Interpret\n\n\nVielen Dank fürs Zuschauen", Size = 58, LineHeight = 1.4 }, 15, "Text"),
        "Farbfläche" => (new() { Kind = TextKind.Fill, Color = "#1E3A5F" }, 5, "Text"),
        _ => (new() { Text = "Titel", Size = 120, Bold = true, Shadow = true }, 5, "Text")
    };
    internal void InsertText(string kind)
    {
        if (Doc.IsLive) return; Player.Pause(); var (s, dur, track) = TextTemplate(kind); Clip? c = null;
        Doc.Edit(kind + " einfügen", p => { c = p.InsertText(s, kind, Timeline.Cursor, dur, track); if (kind == "Titel") c.FadeIn = c.FadeOut = p.Quant(.5); });
        Doc.Select(new[] { c!.Id }); Timeline.Reveal(c.Id); EditText(); Say(kind + " eingefügt – Text links oben eingeben, Lage im Vorschaubild ziehen.");
    }
    public void EditText() { ShowInspector(); _insp.FocusText(); }
    void AddTextTrack() => Doc.Edit("Textspur", p => { p.AddTrack(TrackKind.Video); p.Tracks.First(t => t.Kind == TrackKind.Video).Name = "Text"; });
    void ImportSrtDialog() { var d = new OpenFileDialog { Filter = "Untertitel|*.srt" }; if (d.ShowDialog(this) == true) ImportSrt(d.FileName); }
    internal void ImportSrt(string path)
    {
        List<Srt.Cue> l; try { l = Srt.Parse(Srt.ReadFile(path)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say("Untertitel nicht lesbar: " + e.Message); return; }
        if (l.Count == 0) { Say("In dieser Datei stehen keine Untertitel."); return; }
        Doc.Edit("Untertitel importieren", p => { foreach (var c in l) { var s = TextTemplate("Untertitel").S; s.Text = c.Text; double a = p.Quant(c.From); p.InsertText(s, "Untertitel", a, p.Quant(c.To) - a, "Untertitel"); } }); Say($"{l.Count} Untertitel importiert");
    }
    internal static List<Srt.Cue> Cues(Project p)
    {
        var all = p.Tracks.Where(t => t.Kind == TrackKind.Video && !t.Mute).Select(t => (t.Name, L: t.Clips.Where(c => !c.Mute && c.Text is { Kind: TextKind.Title }).ToList())).Where(x => x.L.Count > 0).ToList(); var sub = all.Where(x => x.Name.StartsWith("Untertitel")).ToList();
        return (sub.Count > 0 ? sub : all).SelectMany(x => x.L).OrderBy(c => c.Start).Select(c => new Srt.Cue(c.Start, c.End, c.Text!.Text)).ToList();
    }
    void ExportSrt()
    {
        var l = Cues(Doc.P); if (l.Count == 0) { Say("Es gibt keine Untertitel im Projekt."); return; }
        var d = new SaveFileDialog { Filter = "Untertitel|*.srt", FileName = (Doc.Path != null ? Path.GetFileNameWithoutExtension(Doc.Path) : "Mein Video") + ".srt" }; if (d.ShowDialog(this) != true) return;
        try { File.WriteAllText(d.FileName, Srt.Write(l), new System.Text.UTF8Encoding(true)); Say($"{l.Count} Untertitel gespeichert: {d.FileName}"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say("Speichern fehlgeschlagen: " + e.Message); }
    }
    public void SetSpeed(double speed)
    {
        var ids = Doc.Selected.Where(c => c.Text == null).SelectMany(c => Doc.P.Partners(c)).Select(c => c.Id).ToHashSet(); if (ids.Count == 0 || Doc.IsLive) return;
        Doc.Edit("Tempo ändern", p => p.SetSpeed(ids, speed, true)); Say($"Tempo {speed * 100:0.#} % – folgende Clips wurden passend verschoben.");
    }
    internal void Freeze()
    {
        if (Doc.IsLive) return; Player.Pause(); double t = Timeline.Cursor; Clip? Under(Project p) => p.Tracks.Where(x => x.Kind == TrackKind.Video).SelectMany(x => x.Clips).Where(c => c.Start <= t + 1e-4 && c.End > t + p.Frame / 2 && !p.IsStill(c)).OrderByDescending(c => Doc.Selection.Contains(c.Id)).FirstOrDefault();
        if (Under(Doc.P) is not { } c) { Say("Unter dem Cursor liegt kein Video."); return; } int id = c.Id; Clip? f = null; Doc.Edit("Standbild einfügen", p => f = p.InsertFreeze(id, t, 2)); if (f != null) { Doc.Select(new[] { f.Id }); Say("Standbild (2 s) eingefügt – die Länge änderst du an den Clipkanten."); }
    }
    void Duplicate() { if (Doc.Selection.Count == 0 || Doc.IsLive) return; var keep = _clip; double end = Doc.Selected.Max(c => c.End); Copy(); PasteAt(end); _clip = keep; }
    Clip? _fx;
    void CopyFx() { _fx = FirstVideo()?.Clone() ?? Doc.Selected.FirstOrDefault()?.Clone(); if (_fx == null) return; var a = Doc.P.Partners(Doc.P.Find(_fx.Id)!).Skip(1).FirstOrDefault(); if (a != null) _fx.Audio = a.Audio.Clone(); Say("Effekte kopiert"); }
    void PasteFx()
    {
        if (_fx == null || Doc.Selection.Count == 0 || Doc.IsLive) return; var ids = Doc.Selection.ToHashSet(); var f = _fx.Clone();
        Doc.Edit("Effekte einfügen", p => { foreach (var c in p.AllClips.Where(c => ids.Contains(c.Id))) { var g = f.Clone(); c.Video = g.Video; c.Audio = g.Audio; c.Key = g.Key; c.Opacity = g.Opacity; if (c.Text != null && g.Text != null && c.Text.Kind == g.Text.Kind) { g.Text.Text = c.Text.Text; g.Text.From = c.Text.From; g.Text.To = c.Text.To; c.Text = g.Text; } } });
    }
    internal void AddMarker(double? at = null) { EndPeek(); double t = Doc.P.Quant(at ?? (Player.Playing ? Player.Position : Timeline.Cursor)); if (Doc.IsLive || Doc.P.Markers.Any(m => Math.Abs(m.Time - t) < Doc.P.Frame / 2)) return; Doc.Edit("Marker setzen", p => { p.Markers.Add(new(t, (p.Markers.Count + 1).ToString())); p.Markers.Sort((a, b) => a.Time.CompareTo(b.Time)); }); }
    public void RenameMarker(Marker m) { var s = Dialogs.Prompt(this, "Marker benennen", "Name:", m.Name); if (s != null) Doc.Edit("Marker benennen", p => { int i = p.Markers.IndexOf(m); if (i >= 0) p.Markers[i] = m with { Name = s.Trim() }; }); }
    public ContextMenu MarkerMenu(Marker m) { var c = new ContextMenu(); c.Items.Add(Item("Marker benennen …", () => RenameMarker(m))); c.Items.Add(Item("Marker löschen", () => Doc.Edit("Marker löschen", p => p.Markers.Remove(m)))); c.Items.Add(Item("Alle Marker löschen", () => Doc.Edit("Alle Marker löschen", p => p.Markers.Clear()))); return c; }
    public ContextMenu RulerMenu(double t) { var c = new ContextMenu(); c.Items.Add(Item("Marker hier setzen", () => AddMarker(t), "M")); c.Items.Add(Item("Bereich entfernen", () => Doc.Edit("Bereich entfernen", p => p.RangeStart = p.RangeEnd = 0), "", Doc.P.HasRange)); return c; }
    /// <summary>Springt zum nächsten Schnitt oder Marker.</summary>
    void Jump(int dir)
    {
        double t = Timeline.Cursor, e = Doc.P.Frame / 2; var l = Doc.P.AllClips.SelectMany(c => new[] { c.Start, c.End }).Concat(Doc.P.Markers.Select(m => m.Time)).Append(0).Distinct();
        var c = dir > 0 ? l.Where(x => x > t + e).DefaultIfEmpty(t).Min() : l.Where(x => x < t - e).DefaultIfEmpty(t).Max(); SeekTo(c);
    }

    // ---------------- Vollbild ----------------
    Window? _full; public bool IsFull => _full != null;
    public void FullScreen()
    {
        if (_full != null) { _full.Close(); return; }
        var home = (Panel)_stage.Parent; home.Children.Remove(_stage); _pe.Visibility = Visibility.Collapsed; var old = _stage.Background; _stage.Background = Brushes.Black;
        _full = new Window { Owner = this, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Background = Brushes.Black, Content = _stage, Title = "SEVideo – Vollbild", Left = Left, Top = Top, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        _full.Loaded += (_, _) => { if (_full != null) _full.WindowState = WindowState.Maximized; }; _full.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) _full?.Close(); };
        _full.PreviewKeyDown += (_, e) => { if (e.Key is Key.Escape or Key.F11) _full?.Close(); else HandleKey(e.Key, Keyboard.Modifiers); e.Handled = true; };
        _full.Closing += (_, _) => { if (_full == null) return; _full.Content = null; _full = null; _stage.Background = old; home.Children.Add(_stage); _pe.Visibility = Visibility.Visible; UpdateSize(); };
        _full.Show(); _full.Focus();
    }

    // ---------------- Zuletzt geöffnet ----------------
    static string RecentFile => Path.Combine(App.DataDir, "zuletzt.txt");
    static List<string> Recent() { try { return File.Exists(RecentFile) ? File.ReadAllLines(RecentFile).Where(l => l != "").ToList() : new(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); } }
    static void Remember(string path) { try { Directory.CreateDirectory(App.DataDir); File.WriteAllLines(RecentFile, Recent().Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase)).Prepend(path).Take(10)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { App.Log(e); } }
    MenuItem RecentMenu()
    {
        var m = new MenuItem { Header = "Zuletzt geöffnet" }; m.Items.Add(new MenuItem());
        m.SubmenuOpened += (_, _) => { m.Items.Clear(); foreach (var p in Recent().Where(File.Exists)) m.Items.Add(Item(p.Replace("_", "__"), () => { if (AskSave()) Load(p); })); if (m.Items.Count == 0) m.Items.Add(new MenuItem { Header = "(noch keine)", IsEnabled = false }); }; return m;
    }

    void AddTrack(TrackKind k) => Doc.Edit(k == TrackKind.Video ? "Videospur" : "Audiospur", p => p.AddTrack(k));
    void SetRange(bool start) => Doc.Edit("Bereich setzen", p => { EndPeek(); double t = Timeline.Cursor, e = p.HasRange ? p.RangeEnd : p.Length, s = p.HasRange ? p.RangeStart : 0; if (start) { p.RangeStart = t; p.RangeEnd = e > t ? e : t + 1; } else { p.RangeEnd = t; p.RangeStart = s < t ? s : 0; } });
    public async void Normalize(List<Clip> clips)
    {
        var res = new Dictionary<int, double>();
        foreach (var c in clips) { if (Doc.P.MediaOf(c) is not { } m) continue; var pk = PeakData.Get(m); for (int i = 0; i < 600 && !pk.Done; i++) { Say("Ton wird analysiert …"); await Task.Delay(100); } double v = pk.Max(c.Offset, c.Offset + c.Duration); if (v > .002) res[c.Id] = Math.Clamp(Math.Round(-20 * Math.Log10(v) - 1, 1), -60, 24); }
        if (res.Count > 0) { Doc.Edit("Normalisieren", p => { foreach (var c in p.AllClips) if (res.TryGetValue(c.Id, out double g)) c.GainDb = g; }); Say("Lautstärke so angepasst, dass die lauteste Stelle knapp unter der Maximalgrenze liegt."); }
    }

    // ---------------- Dialoge ----------------
    public void ShowInspector() => _tabs.SelectedItem = _tabInsp;
    public void OpenCrop(int id)
    {
        var c = Doc.P.Find(id); if (c == null || Doc.P.MediaOf(c) is not { } m) return; Player.Pause();
        if (Doc.IsLive || !m.HasVideo) return; if (IsMissing(c.Path)) { Say("Das Bild kann nicht gelesen werden."); return; }
        if (Timeline.Cursor < c.Start || Timeline.Cursor > c.End - Doc.P.Frame / 2) SeekTo(c.Start); // die Vorschau soll den Clip zeigen
        var all = (FrameworkElement)Content; double left = _pe.IsVisible && _pe.IsDescendantOf(all) ? _pe.TransformToAncestor(all).Transform(_pe.Picture.TopLeft).X : all.ActualWidth / 2;
        string before = Doc.P.ToJson(); Doc.BeginLive();
        var d = new CropDialog(this, Doc.P, c, m, Math.Clamp(left - 60, 480, 960), Math.Clamp(all.ActualHeight - 330, 220, 560)); if (d.ShowDialog() == true && Doc.P.ToJson() != before) Doc.CommitLive("Zuschneiden"); else Doc.CancelLive(); SeekTo(d.Time);
    }
    public void OpenChroma(int? track, int? clip)
    {
        var tr = track != null ? Doc.P.Tracks.First(t => t.Id == track) : null; var c = clip != null ? Doc.P.Find(clip.Value) : tr!.Clips.OrderBy(k => k.Start <= Timeline.Cursor && k.End > Timeline.Cursor ? -1 : Math.Abs(k.Start - Timeline.Cursor)).FirstOrDefault(); if (tr == null && c == null) return; Player.Pause();
        var f = c == null ? null : Imaging.SourceFrame(Doc.P, c, Timeline.Cursor, 480, 420); Doc.BeginLive();
        var d = new ChromaDialog(this, tr?.Name ?? c!.Name, (tr?.Key ?? c!.Key).Clone(), f, k => Doc.Live(p => { if (track != null) p.Tracks.First(t => t.Id == track).Key = k; else p.Find(clip!.Value)!.Key = k; }));
        if (d.ShowDialog() == true) { Doc.Live(p => { if (track != null) p.Tracks.First(t => t.Id == track).Key = d.Key; else p.Find(clip!.Value)!.Key = d.Key; }); Doc.CommitLive("Chroma-Key"); } else Doc.CancelLive();
    }
    void OpenSettings() { var d = new ProjectDialog(this, Doc.P); if (d.ShowDialog() == true) { Doc.SettingsFixed = true; Doc.Edit("Projekteinstellungen", p => p.SetSettings(d.Result)); } }
    void OpenExport()
    {
        if (Doc.P.Length <= 0) { Say("Es liegt noch nichts auf der Timeline."); return; } Player.Pause(); CheckMissing();
        var lost = Doc.P.AllClips.Where(c => IsMissing(c.Path)).Select(c => Path.GetFileName(c.Path)).Distinct().ToList(); if (lost.Count > 0 && MessageBox.Show(this, "Diese Dateien fehlen und würden im Ergebnis als Schwarzbild oder Stille erscheinen:\n\n" + string.Join("\n", lost.Take(8)) + "\n\nTrotzdem fortfahren?", "SEVideo", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        string dir = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos); if (Doc.Path != null && Path.GetDirectoryName(Doc.Path) is { } pd && Directory.Exists(pd)) dir = pd; dir = Prefs.ExportFolder(dir);
        new ExportDialog(this, Doc.P.Clone(), Doc.Path != null ? Path.GetFileNameWithoutExtension(Doc.Path) : "Mein Video", dir).ShowDialog();
    }
    void Snapshot()
    {
        var d = new SaveFileDialog { Filter = "PNG-Bild|*.png", FileName = $"Bild {Doc.P.ToFrame(Timeline.Cursor)}.png" }; if (d.ShowDialog(this) != true) return;
        using var r = new Renderer(); using var f = r.Render(Doc.P, Timeline.Cursor, Doc.P.Settings.Width, Doc.P.Settings.Height); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(f.ToBitmap())); try { using var s = File.Create(d.FileName); e.Save(s); Say("Bild gespeichert: " + d.FileName); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Say("Speichern fehlgeschlagen: " + x.Message); }
    }
    void ShowKeys() => MessageBox.Show(this, "Leertaste\tWiedergabe / Pause\nS\tClip am Cursor trennen\nX\tÜberblendung zum Nachbarclip\nU / G\tBild und Ton trennen / gruppieren\nEntf\tLöschen (mit Umschalt: Lücke schließen)\nUmschalt+Klick\talle Clips vom zuletzt angeklickten bis hier auswählen\nEnter / Esc\tEingabefeld verlassen, Tasten gelten wieder für die Timeline\n← / →\tein Bild zurück / vor (mit Umschalt: 1 Sekunde)\nPos1 / Ende\tAnfang / Ende\nI / O\tBereichsanfang / Bereichsende\nQ\tSchleife an/aus\nT\tTitel einfügen (mit Umschalt: Untertitel)\nM\tMarker setzen\nD\tAuswahl duplizieren\nStrg+K\tAutomatisch schneiden\nStrg+L\tAuto-Sound: ganzes Projekt abmischen\nTasten wirken dort, wo du zuletzt geklickt hast:\nExplorer\tKlick zeigt die Datei, Doppelklick fügt ein, Entf löscht sie\nProjektmedien\tEntf nimmt unbenutzte Medien aus dem Projekt\nStrg+← / →\tzum vorigen / nächsten Schnitt oder Marker\nF11\tVorschau als Vollbild\nF8\tHaften / Lassen umschalten\nMausrad\tZoom (Umschalt: seitlich, Strg: hoch/runter)\nMittlere Maustaste\tTimeline schieben\n\nBlenden: blaue Punkte oben an den Clipecken ziehen.\nLautstärke: blaue Linie im Tonclip ziehen.\nLautstärkepunkte: Doppelklick auf die Linie setzt einen Punkt, Rechtsklick entfernt ihn.\nTempo: rechte Clipkante mit gedrückter Strg-Taste ziehen.\nÜberblenden: Clips übereinander schieben oder X drücken.\nBild und Text: ausgewählten Clip direkt in der Vorschau ziehen, an den Ecken vergrößern, am Punkt drehen.", "Tastenkürzel und Bedienung");

    // ---------------- Dateien ----------------
    public void ImportDialog()
    {
        string E(string[] l) => string.Join(";", l.Select(x => "*" + x)); var all = MediaProbe.VideoExt.Concat(MediaProbe.AudioExt).Concat(MediaProbe.ImageExt).ToArray();
        var d = new OpenFileDialog { Multiselect = true, Filter = $"Alle Medien|{E(all)}|Videos|{E(MediaProbe.VideoExt)}|Ton|{E(MediaProbe.AudioExt)}|Bilder|{E(MediaProbe.ImageExt)}|Alle Dateien|*.*" }; if (d.ShowDialog(this) == true) _ = Import(d.FileNames, Timeline.Cursor, null);
    }
    /// <summary>Importiert Dateien; mit at landen sie hintereinander ab dieser Stelle auf der Timeline.</summary>
    public async Task Import(IEnumerable<string> files, double? at, int? trackId)
    {
        var list = files.ToList(); if (list.Count == 1 && list[0].EndsWith(".sevideo", StringComparison.OrdinalIgnoreCase)) { if (AskSave()) Load(list[0]); return; }
        foreach (var s in list.Where(f => f.EndsWith(".srt", StringComparison.OrdinalIgnoreCase)).ToList()) { ImportSrt(s); list.Remove(s); } if (list.Count == 0) return;
        Say("Importiere …"); var ok = new List<MediaInfo>(); var bad = new List<string>();
        foreach (var f in list.SelectMany(f => Directory.Exists(f) ? Directory.EnumerateFiles(f).Where(MediaProbe.IsSupported).OrderBy(x => x) : new[] { f }.AsEnumerable()))
            try { ok.Add(await Task.Run(() => MediaProbe.Probe(f))); } catch (Exception e) when (e is MediaException or IOException or UnauthorizedAccessException) { bad.Add($"{Path.GetFileName(f)}: {e.Message}"); }
        if (Doc.IsLive) Timeline.CancelDrag();
        if (ok.Count > 0)
        {
            bool first = !Doc.P.AllClips.Any(c => c.Text == null); var ids = new List<int>(); string note = "";
            Doc.Edit("Importieren", p =>
            {
                if (first && !Doc.SettingsFixed && at != null && ok.FirstOrDefault(m => m.HasVideo && !m.IsImage) is { } v) { p.SetSettings(new() { Width = Math.Clamp(v.Width / 2 * 2, 16, 7680), Height = Math.Clamp(v.Height / 2 * 2, 16, 7680), FpsNum = v.FpsNum, FpsDen = v.FpsDen }); note = $" – Projekt an das Video angepasst ({p.Settings.Width}×{p.Settings.Height}, {Fmt.Fps(v.FpsNum, v.FpsDen)} fps)"; Doc.SettingsFixed = true; }
                double t = at ?? 0;
                foreach (var m in ok) if (at == null) p.RegisterMedia(m); else { var made = p.InsertMedia(m, t, p.Tracks.FirstOrDefault(x => x.Id == trackId)); ids.AddRange(made.Select(c => c.Id)); t = made.Max(c => c.End); }
            });
            foreach (var m in ok) if (m.HasAudio) PeakData.Get(m);
            CheckMissing(); if (at != null) { Doc.Select(ids); if (first) Timeline.ZoomAll(); } else _tabs.SelectedItem = _tabMedia; Say($"{ok.Count} {(ok.Count == 1 ? "Datei" : "Dateien")} importiert{note}");
        }
        if (bad.Count > 0) { Say("Import teilweise fehlgeschlagen"); MessageBox.Show(this, "Nicht importiert:\n\n" + string.Join("\n", bad.Take(12)), "SEVideo", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    /// <summary>Sind im Explorer mehrere Videos markiert, nimmt der Auto-Schnitt genau diese.</summary>
    internal void OpenAutoCut() => OpenAutoCut(_tabs.SelectedIndex == 0 && _explorer.SelectedVideos is { Count: > 1 } l ? l : null);
    internal Action<AutoCutDialog>? AutoCutShown;
    internal void OpenAutoCut(IReadOnlyList<string>? files)
    {
        EndPeek(); Player.Pause(); var d = new AutoCutDialog(this, Thumbs); if (files is { Count: > 0 }) d.Loaded += (_, _) => _ = d.Add(files); if (AutoCutShown != null) d.Loaded += (_, _) => AutoCutShown(d); d.ShowDialog(); if (d.Result is { } r) ApplyAutoCut(r, d.Options);
    }
    internal void OpenAutoSound()
    {
        if (Doc.IsLive) return; EndPeek(); Player.Pause(); if (!Doc.P.Tracks.Any(t => t.Kind == TrackKind.Audio && t.Clips.Count > 0)) { Say("Es liegt noch kein Ton auf der Timeline."); return; }
        var d = new AutoSoundDialog(this, Doc.P); d.ShowDialog(); if (d.Result is { } o) ApplyAutoSound(d.Heard, o);
    }
    internal void ApplyAutoSound(IReadOnlyDictionary<string, ClipAnalysis> heard, SoundOptions o)
    {
        SoundReport r = null!; Doc.Edit("Auto-Sound", p => r = AutoSound.Apply(p, heard, o)); string N(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        Say($"Auto-Sound: Sprache in {r.Voices} von {N(r.Clips, "Clip", "Clips")}" + (r.Music > 0 ? $", {N(r.Music, "Musikstück", "Musikstücke")} angepasst" : "") + " – Strg+Z nimmt alles zurück");
    }
    internal void ApplyAutoCut(List<CutPiece> plan, CutOptions o)
    {
        bool first = !Doc.P.AllClips.Any(c => c.Text == null); double at = Doc.P.Length; var made = new List<Clip>();
        Doc.Edit("Automatisch schneiden", p =>
        {
            // Format der Aufnahme übernehmen, von der am meisten im Film ist
            if (first && !Doc.SettingsFixed) { var v = plan.GroupBy(x => (x.Source.Media.Width, x.Source.Media.Height, x.Source.Media.FpsNum, x.Source.Media.FpsDen)).MaxBy(g => g.Sum(x => x.Length))!.Key; p.SetSettings(new() { Width = Math.Clamp(v.Width / 2 * 2, 16, 7680), Height = Math.Clamp(v.Height / 2 * 2, 16, 7680), FpsNum = v.FpsNum, FpsDen = v.FpsDen }); Doc.SettingsFixed = true; }
            made = p.InsertAutoCut(plan, o);
        });
        foreach (var m in made.Select(c => Doc.P.MediaOf(c)).OfType<MediaInfo>().DistinctBy(m => m.Path)) if (m.HasAudio) PeakData.Get(m);
        Doc.Select([]); SeekTo(at); Timeline.ZoomAll(); Say($"{plan.Count} {(plan.Count == 1 ? "Ausschnitt" : "Ausschnitte")} eingefügt – jeder Clip lässt sich normal weiterbearbeiten, Strg+Z nimmt alles zurück");
    }
    bool AskSave()
    {
        if (!Doc.Dirty) return true; return MessageBox.Show(this, "Änderungen am Projekt speichern?", "SEVideo", MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch { MessageBoxResult.Yes => Save(), MessageBoxResult.No => true, _ => false };
    }
    void New() { if (!AskSave()) return; Player.Pause(); Doc.Replace(Project.CreateDefault(), null); _recovery.Drop(); SeekTo(0); Timeline.SetScrollX(0); Say("Neues Projekt"); }
    void OpenDialog() { if (!AskSave()) return; var d = new OpenFileDialog { Filter = ProjFilter }; if (d.ShowDialog(this) == true) Load(d.FileName); }
    public void Load(string path)
    {
        Project p; try { p = Project.Load(path); } catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException) { MessageBox.Show(this, "Das Projekt kann nicht geöffnet werden:\n" + e.Message, "SEVideo", MessageBoxButton.OK, MessageBoxImage.Error); return; }
        Open(p, path, false); Remember(path); _recovery.Drop(); FindMissing();
    }
    void Open(Project p, string? path, bool recovered)
    {
        Player.Pause(); if (path != null) Relink(p, Path.GetDirectoryName(path)!); Doc.Replace(p, path); if (p.LastFolder is { } lf) _ = _explorer.Restore(lf); if (recovered) Doc.MarkDirty(); CheckMissing(); SeekTo(0); Timeline.ZoomAll(); Say(recovered ? "Gesicherter Stand wiederhergestellt – bitte speichern" : "Geöffnet: " + path);
    }
    void FindMissing()
    {
        if (_missing.Count > 0 && MessageBox.Show(this, $"{_missing.Count} Mediendatei(en) wurden nicht gefunden, z. B.\n{_missing.First()}\n\nOrdner auswählen, in dem gesucht werden soll?", "SEVideo", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
        { var d = new OpenFolderDialog(); if (d.ShowDialog(this) == true) { Doc.Edit("Medien neu verknüpfen", x => Relink(x, d.FolderName)); CheckMissing(); Timeline.Rebuild(); Say(_missing.Count == 0 ? "Alle Medien gefunden" : $"{_missing.Count} Datei(en) fehlen weiterhin"); } }
    }
    static void Relink(Project p, string dir)
    {
        foreach (var m in p.Media.Where(m => !File.Exists(m.Path)).ToList()) { var n = Path.Combine(dir, m.Name); if (!File.Exists(n)) continue; var c = new MediaInfo(); try { c = MediaProbe.Probe(n); } catch (MediaException) { continue; } foreach (var k in p.AllClips.Where(k => string.Equals(k.Path, m.Path, StringComparison.OrdinalIgnoreCase))) k.Path = n; p.Media.Remove(m); p.RegisterMedia(c); }
    }
    bool Save() => Doc.Path == null ? SaveAs() : SaveTo(Doc.Path);
    bool SaveAs() { var d = new SaveFileDialog { Filter = ProjFilter, DefaultExt = ".sevideo", FileName = Doc.Path != null ? Path.GetFileName(Doc.Path) : "Mein Video.sevideo" }; return d.ShowDialog(this) == true && SaveTo(d.FileName); }
    internal bool SaveTo(string path)
    { Doc.P.LastFolder = _explorer.Folder;
        try { Doc.P.Save(path); Doc.Saved(path); Remember(path); _recovery.Drop(); Say("Gespeichert: " + path); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(this, "Speichern fehlgeschlagen:\n" + e.Message, "SEVideo", MessageBoxButton.OK, MessageBoxImage.Error); return false; }
    }
    /// <summary>Sichert kurz nach der letzten Änderung, bei pausenlosem Arbeiten spätestens alle 10 Sekunden.</summary>
    void AutoSave()
    {
        if (!Doc.Dirty) return; var now = DateTime.UtcNow;
        if (_edits != _autoSavedFor && !Doc.IsLive && ((now - _lastEdit).TotalSeconds >= 2 || (now - _lastAuto).TotalSeconds >= 10)) AutoSave(false);
    }
    /// <summary>Sofort sichern; darf auch bei einem Fehler aus einem anderen Thread aufgerufen werden.</summary>
    internal bool AutoSave(bool force)
    {
        if (!Doc.Dirty || (!force && _edits == _autoSavedFor)) return true;
        int e = _edits; _lastAuto = DateTime.UtcNow;
        try { _recovery.Write(Doc.LiveBase ?? Doc.P, Doc.Path); _autoSavedFor = e; return true; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            App.Log(x); _lastEdit = _lastAuto.AddSeconds(8); // nächster Versuch in 10 s
            if (Dispatcher.CheckAccess()) Say("Automatische Sicherung nicht möglich: " + x.Message); return false;
        }
    }
    /// <summary>Windows wird beendet: ohne Rückfrage sichern, der Stand wird beim nächsten Start angeboten.</summary>
    internal void SessionEnding() { if (AutoSave(false)) _sessionEnding = true; }
    void OnClosing_(object? s, System.ComponentModel.CancelEventArgs e) { if (_sessionEnding) return; if (!AskSave()) { e.Cancel = true; return; } _recovery.Drop(); }

    // ---------------- Tastatur ----------------
    void OnKey(object s, KeyEventArgs e) { if (e.Key == Key.Escape && Keyboard.FocusedElement is TextBox) { FocusTimeline(); e.Handled = true; return; } if (Keyboard.FocusedElement is TextBox && !(e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) && e.Key != Key.F11 || Keyboard.FocusedElement is MenuItem) return; if (HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) e.Handled = true; }
    /// <summary>Der zuletzt angeklickte Bereich. Danach richten sich alle Tasten, nicht nach dem Tastaturfokus: der bleibt gern in einer Liste hängen.</summary>
    internal enum Area { Timeline, Files, Media, Peek }
    internal Area Active { get; private set; }
    void SetArea(DependencyObject? d)
    {
        var a = Area.Timeline; bool field = false; for (var x = d; x != null && !field; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) ?? LogicalTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x)) field = x is TextBox or Popup;
        if (!field && Keyboard.FocusedElement is TextBox) FocusTimeline(); // Klick neben ein Eingabefeld beendet die Eingabe
        for (; d != null && d != this; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ExplorerPanel) { a = Area.Files; break; } else if (d is MediaPanel) { a = Area.Media; break; } else if (d == _preview && _peek != null) { a = Area.Peek; break; }
        Active = a; if ((a is Area.Timeline or Area.Peek) && Keyboard.FocusedElement is ListBoxItem and not ComboBoxItem or TreeViewItem or ListBox or TreeView) FocusTimeline(); // ComboBoxItem ausnehmen: sonst schließt sich die Auswahlliste vor dem Auswählen
    }
    internal void FilesActive() => Active = Area.Files;

    /// <summary>Tasten, solange eine Dateiliste oder die Datei-Vorschau dran ist: Clips bleiben unberührt. null = gilt überall gleich.</summary>
    bool? HandleListKey(Key k, ModifierKeys m)
    {
        if (k is Key.Space or Key.Escape or Key.F1 or Key.F8 or Key.F11 || m == ModifierKeys.Alt) return null;
        if (m == ModifierKeys.Control && (k is Key.Z or Key.Y or Key.S or Key.O or Key.N or Key.I or Key.R or Key.K or Key.L)) return null;
        if (Active == Area.Peek) return (k is Key.Left or Key.Right or Key.Home or Key.End) && (m is ModifierKeys.None or ModifierKeys.Shift) ? null : false;
        if (k == Key.Delete && (m is ModifierKeys.None or ModifierKeys.Shift)) { if (Active == Area.Media) _media.RemoveSelected(); else if (_explorer.HasFocus) _ = _explorer.DeleteSelected(); return true; }
        if (k == Key.C && m == ModifierKeys.Control) { var f = Active == Area.Media ? _media.Files().ToList() : _explorer.SelectedFiles; if (f.Count > 0) { var l = new System.Collections.Specialized.StringCollection(); l.AddRange(f.ToArray()); try { Clipboard.SetFileDropList(l); Say(f.Count == 1 ? "Datei kopiert" : $"{f.Count} Dateien kopiert"); } catch (System.Runtime.InteropServices.ExternalException) { Say("Die Zwischenablage ist gerade belegt."); } } return true; }
        return false; // Strg+A, Pfeile, Pos1/Ende und Anfangsbuchstaben erledigt die Liste selbst
    }

    internal bool HandleKey(Key k, ModifierKeys m)
    {
        if (Active != Area.Timeline && HandleListKey(k, m) is { } done) return done;
        if (m == ModifierKeys.Control)
            switch (k)
            {
                case Key.Z: Doc.Undo(); return true; case Key.Y: Doc.Redo(); return true; case Key.S: Save(); return true; case Key.O: OpenDialog(); return true; case Key.N: New(); return true; case Key.I: ImportDialog(); return true; case Key.R: OpenExport(); return true; case Key.K: OpenAutoCut(); return true; case Key.L: OpenAutoSound(); return true;
                case Key.C: Copy(); return true; case Key.X: Cut(); return true; case Key.V: Paste(); return true; case Key.A: SelectAll(); return true; case Key.Home: Timeline.ZoomAll(); return true; case Key.Left: Jump(-1); return true; case Key.Right: Jump(1); return true;
            }
        if (m == (ModifierKeys.Control | ModifierKeys.Shift)) switch (k) { case Key.Z: Doc.Redo(); return true; case Key.C: CopyFx(); return true; case Key.V: PasteFx(); return true; }
        if (m == ModifierKeys.Alt && k == Key.Enter) { OpenSettings(); return true; }
        if (m == ModifierKeys.Shift) switch (k) { case Key.T: InsertText("Untertitel"); return true; case Key.Delete: Delete(true); return true; case Key.Left: Jog(JogPos - 1); return true; case Key.Right: Jog(JogPos + 1); return true; }
        if (m is not (ModifierKeys.None or ModifierKeys.Shift)) return false;
        switch (k)
        {
            case Key.Space: PlayPause(); return true; case Key.S: Split(); return true; case Key.X: Crossfade(); return true; case Key.U: Ungroup(); return true; case Key.G: GroupSel(); return true; case Key.Delete: Delete(null); return true;
            case Key.Left: StepFrame(-1); return true; case Key.Right: StepFrame(1); return true; case Key.Home: Jog(0); return true; case Key.End: Jog((_peek ?? Doc.P).Length); return true;
            case Key.I: SetRange(true); return true; case Key.O: SetRange(false); return true; case Key.Q: Player.Loop = !Player.Loop; UpdateToggles(); return true; case Key.F8: SetSnap(!Timeline.Snap); return true; case Key.F1: ShowKeys(); return true; case Key.F11: FullScreen(); return true; case Key.T: InsertText("Titel"); return true; case Key.M: AddMarker(); return true; case Key.D: Duplicate(); return true;
            case Key.Add or Key.OemPlus: Timeline.Zoom(1.4); return true; case Key.Subtract or Key.OemMinus: Timeline.Zoom(1 / 1.4); return true; case Key.Escape when Timeline.Dragging: Timeline.CancelDrag(); return true; case Key.Escape when _peek != null: EndPeek(); return true;
        }
        return false;
    }
}
