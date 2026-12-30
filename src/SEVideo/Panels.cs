using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SEVideo.Core;

namespace SEVideo;

/// <summary>Startet das Ziehen von Dateien aus einer Liste in die Timeline.</summary>
static class FileDrag
{
    public static void Attach(ListBox list, Func<IEnumerable<string>> files)
    {
        Point? from = null;
        // Mehrfachauswahl erst beim Loslassen auflösen, sonst ließe sie sich nicht ziehen
        ListBoxItem? hold = null;
        list.PreviewMouseLeftButtonDown += (_, e) => { hold = null; if (e.ClickCount < 2 && Keyboard.Modifiers == 0 && list.SelectedItems.Count > 1 && e.OriginalSource is DependencyObject o && ItemsControl.ContainerFromElement(list, o) is ListBoxItem { IsSelected: true } it) { hold = it; from = e.GetPosition(list); it.Focus(); e.Handled = true; } };
        list.PreviewMouseLeftButtonUp += (_, _) => { if (hold is { } it && from != null) { list.SelectedItems.Clear(); it.IsSelected = true; } hold = null; };
        list.PreviewMouseLeftButtonDown += (_, e) => from = e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(list, d) is ListBoxItem ? e.GetPosition(list) : null;
        list.PreviewMouseLeftButtonUp += (_, _) => from = null;
        list.PreviewMouseMove += (_, e) =>
        {
            if (from is not { } f || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(list); if (Math.Abs(p.X - f.X) < 6 && Math.Abs(p.Y - f.Y) < 6) return;
            from = null; var l = files().ToArray(); if (l.Length > 0) DragDrop.DoDragDrop(list, new DataObject(DataFormats.FileDrop, l), DragDropEffects.Copy);
        };
    }
}

/// <summary>Zeigt die zuletzt angeklickte oder mit den Pfeiltasten erreichte Datei in der Vorschau, auch innerhalb einer Mehrfachauswahl; der Doppelklick (Einfügen) bleibt davon unberührt.</summary>
static class PeekClick
{
    public static void Attach(ListBox list, MainWindow w, Func<object, string?> file)
    {
        bool dbl = false; list.PreviewMouseLeftButtonDown += (_, e) => dbl = e.ClickCount > 1;
        list.PreviewMouseLeftButtonUp += (_, e) => { if (!dbl && e.OriginalSource is DependencyObject d) Show(ItemsControl.ContainerFromElement(list, d)); };
        list.SelectionChanged += (_, _) => { if (list.IsKeyboardFocusWithin && Mouse.LeftButton != MouseButtonState.Pressed) list.Dispatcher.BeginInvoke(() => { if (list.IsKeyboardFocusWithin) Show(Keyboard.FocusedElement as DependencyObject); }, System.Windows.Threading.DispatcherPriority.Input); }; // Pfeiltasten
        void Show(DependencyObject? row) { if (row is ListBoxItem { IsSelected: true } i && list.ItemContainerGenerator.ItemFromContainer(i) is { } item && file(item) is { } f) _ = w.Peek(f); }
    }
}

public sealed class ExplorerPanel : DockPanel
{
    sealed record Item(string Path, string Name, string Art, string Datum, string Groesse, string Symbol) { public bool IsFile => Art != "Ordner"; }
    readonly MainWindow _w; readonly TextBox _path = new() { Height = 24, Padding = new(4, 0, 4, 0) }; readonly TreeView _tree = new(); readonly ListView _list = new() { SelectionMode = SelectionMode.Extended }; string _dir = ""; ObservableCollection<Item> _items = new();
    public ExplorerPanel(MainWindow w)
    {
        _w = w; Ask = Confirm; var bar = new DockPanel { Margin = new(3) }; SetDock(bar, Dock.Top);
        var up = MainWindow.ToolButton("\uE74A", "Übergeordneter Ordner", () => { var d = Path.GetDirectoryName(_dir.TrimEnd('\\')); if (d != null) Go(d); }); bar.Children.Add(up);
        var re = MainWindow.ToolButton("\uE72C", "Aktualisieren", () => Go(_dir)); SetDock(re, Dock.Right); bar.Children.Add(re); bar.Children.Add(_path); Children.Add(bar);
        _path.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(_path.Text.Trim('"', ' ')); };
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = new(175) }); g.ColumnDefinitions.Add(new() { Width = new(4) }); g.ColumnDefinitions.Add(new());
        var sp = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch }; Grid.SetColumn(sp, 1); Grid.SetColumn(_list, 2); g.Children.Add(_tree); g.Children.Add(sp); g.Children.Add(_list); Children.Add(g);
        var gv = new GridView(); void Col(string h, string b, double wd) => gv.Columns.Add(new() { Header = h, Width = wd, DisplayMemberBinding = new System.Windows.Data.Binding(b) });
        var f = new FrameworkElementFactory(typeof(TextBlock)); f.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Symbol")); f.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")); f.SetValue(TextBlock.ForegroundProperty, Timeline.B("#C9A0E8"));
        gv.Columns.Add(new() { Width = 28, CellTemplate = new DataTemplate { VisualTree = f } }); Col("Name", "Name", 210); Col("Dateityp", "Art", 62); Col("Datum", "Datum", 105); Col("Größe", "Groesse", 65); _list.View = gv;
        _list.MouseDoubleClick += (_, _) => { if (_list.SelectedItem is Item i) { if (Directory.Exists(i.Path)) Go(i.Path); else _ = _w.Import(new[] { i.Path }, _w.Timeline.Cursor, null); } };
        PeekClick.Attach(_list, w, x => x is Item { IsFile: true } i ? i.Path : null);
        _list.ContextMenuOpening += (_, e) => { if (_list.SelectedItems.Count == 0) { e.Handled = true; return; } _list.ContextMenu = Menu_(); }; _list.ContextMenu = new();
        FileDrag.Attach(_list, () => _list.SelectedItems.Cast<Item>().Where(i => File.Exists(i.Path)).Select(i => i.Path));
        void Root(string name, string p) { if (Directory.Exists(p)) _tree.Items.Add(Node(name, p)); }
        string U(Environment.SpecialFolder s) => Environment.GetFolderPath(s);
        Root("Videos", U(Environment.SpecialFolder.MyVideos)); Root("Musik", U(Environment.SpecialFolder.MyMusic)); Root("Bilder", U(Environment.SpecialFolder.MyPictures)); Root("Downloads", Path.Combine(U(Environment.SpecialFolder.UserProfile), "Downloads")); Root("Dokumente", U(Environment.SpecialFolder.MyDocuments)); Root("Desktop", U(Environment.SpecialFolder.DesktopDirectory));
        foreach (var d in DriveInfo.GetDrives()) if (d.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network) _tree.Items.Add(Node(d.Name.TrimEnd('\\'), d.Name));
        _tree.SelectedItemChanged += (_, e) => { if (e.NewValue is TreeViewItem { Tag: string p }) Go(p); };
        Go(U(Environment.SpecialFolder.MyVideos)); try { if (File.Exists(FolderFile)) _ = Restore(File.ReadAllText(FolderFile).Trim()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    static TreeViewItem Node(string name, string path)
    {
        var h = new StackPanel { Orientation = Orientation.Horizontal }; h.Children.Add(new TextBlock { Text = "\uE8B7", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = Timeline.B("#F2B33D"), Margin = new(0, 2, 6, 0) }); h.Children.Add(new TextBlock { Text = name });
        var n = new TreeViewItem { Header = h, Tag = path }; n.Items.Add(null!); // Platzhalter, bis aufgeklappt wird
        n.Expanded += (_, e) => { e.Handled = true; if (n.Items.Count != 1 || n.Items[0] != null) return; n.Items.Clear(); foreach (var d in Dirs(path)) n.Items.Add(Node(d.Name, d.FullName)); };
        return n;
    }
    static readonly EnumerationOptions Opt = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
    static IEnumerable<DirectoryInfo> Dirs(string p) { try { return new DirectoryInfo(p).EnumerateDirectories("*", Opt).OrderBy(d => d.Name).ToList(); } catch (IOException) { return Array.Empty<DirectoryInfo>(); } }
    static string FolderFile => Path.Combine(App.DataDir, "ordner.txt");
    internal string Folder => _dir;
    /// <summary>Öffnet einen gemerkten Ordner. Ein nicht erreichbares Netzlaufwerk hält das Programm dabei nicht auf.</summary>
    int _restore, _nav;
    internal async Task Restore(string dir)
    {
        int nr = ++_restore, nav = _nav; if (dir == "" || !await Task.Run(() => Directory.Exists(dir))) return;
        if (nr == _restore && nav == _nav && _dir != dir) { Go(dir); _nav--; } // inzwischen selbst weitergeklickt? Dann nicht stören
    }
    public async void Go(string dir)
    {
        if (!Directory.Exists(dir)) { _path.Text = _dir; return; }
        _nav++; bool start = _dir == ""; _dir = _path.Text = dir;
        if (!start) try { Directory.CreateDirectory(App.DataDir); File.WriteAllText(FolderFile, dir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var items = await Task.Run(() =>
        {
            var l = Dirs(dir).Select(d => new Item(d.FullName, d.Name, "Ordner", $"{d.LastWriteTime:dd.MM.yyyy HH:mm}", "", "\uE8B7")).ToList();
            try { l.AddRange(new DirectoryInfo(dir).EnumerateFiles("*", Opt).Where(f => MediaProbe.IsSupported(f.Name)).OrderBy(f => f.Name).Select(f => { var e = f.Extension.ToLowerInvariant(); return new Item(f.FullName, f.Name, e.TrimStart('.').ToUpperInvariant(), $"{f.LastWriteTime:dd.MM.yyyy HH:mm}", Fmt.Size(f.Length), MediaProbe.AudioExt.Contains(e) ? "\uE8D6" : MediaProbe.ImageExt.Contains(e) ? "\uEB9F" : "\uE8B2"); })); } catch (IOException) { }
            return l;
        });
        if (_dir == dir) _list.ItemsSource = _items = new(items);
    }

    // ---------------- Dateien löschen ----------------
    internal bool HasFocus => _list.IsKeyboardFocusWithin;
    internal ListView List => _list;
    internal List<string> SelectedFiles => _list.SelectedItems.Cast<Item>().Where(i => i.IsFile).Select(i => i.Path).ToList();
    internal List<string> SelectedVideos => _items.Where(i => i.IsFile && MediaProbe.VideoExt.Contains(Path.GetExtension(i.Name).ToLowerInvariant()) && _list.SelectedItems.Contains(i)).Select(i => i.Path).ToList();
    internal ContextMenu OpenMenu() => Menu_();
    /// <summary>Rückfrage: Text und ob endgültig gelöscht wird. Austauschbar für Tests.</summary>
    internal Func<string, bool, bool> Ask;
    internal Func<string, bool> HasBin = FileTrash.HasBin;
    bool Confirm(string text, bool forever) => MessageBox.Show(_w, text, forever ? "Endgültig löschen" : "Datei löschen", MessageBoxButton.YesNo, forever ? MessageBoxImage.Warning : MessageBoxImage.Question, forever ? MessageBoxResult.No : MessageBoxResult.Yes) == MessageBoxResult.Yes;

    ContextMenu Menu_()
    {
        var m = new ContextMenu(); var sel = _list.SelectedItems.Cast<Item>().ToList(); var files = sel.Where(i => i.IsFile).Select(i => i.Path).ToList();
        void A(string h, string key, bool on, Action a) { var i = new MenuItem { Header = h, InputGestureText = key, IsEnabled = on }; i.Click += (_, _) => a(); m.Items.Add(i); }
        A("Am Cursor in die Timeline einfügen", "Doppelklick", files.Count > 0, () => _ = _w.Import(files, _w.Timeline.Cursor, null)); A("Zu den Projektmedien", "", files.Count > 0, () => _ = _w.Import(files, null, null));
        var auto = SelectedVideos.Concat(sel.Where(i => !i.IsFile).Select(i => i.Path)).ToList(); A(auto.Count > 1 ? $"Auto-Schnitt aus diesen {auto.Count} …" : "Auto-Schnitt daraus …", "Strg+K", auto.Count > 0, () => _w.OpenAutoCut(auto));
        A("Im Windows-Explorer zeigen", "", true, () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{sel[0].Path}\"")); m.Items.Add(new Separator());
        A(files.Count > 1 ? $"{files.Count} Dateien löschen …" : "Löschen …", "Entf", files.Count > 0, () => _ = DeleteSelected()); return m;
    }

    bool _deleting;
    /// <summary>Solange gelöscht wird, darf die Vorschau keine Datei wieder öffnen.</summary>
    internal bool Deleting => _deleting;
    internal async Task DeleteSelected()
    {
        var sel = _list.SelectedItems.Cast<Item>().Where(i => i.IsFile).ToList(); if (_deleting) return;
        if (sel.Count == 0) { if (_list.SelectedItems.Count > 0) _w.Say("Ordner lassen sich hier nicht löschen."); return; }
        bool forever = !HasBin(sel[0].Path); var paths = sel.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase); int used = _w.Doc.P.AllClips.Where(c => paths.Contains(c.Path)).Select(c => c.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        string what = sel.Count == 1 ? $"„{sel[0].Name}“ ({sel[0].Groesse})" : $"{sel.Count} Dateien", list = sel.Count == 1 ? "" : "\n\n" + string.Join("\n", sel.Take(8).Select(i => i.Name)) + (sel.Count > 8 ? $"\n… und {sel.Count - 8} weitere" : "");
        string text = (forever ? $"{what} endgültig löschen?{list}\n\nAuf diesem Laufwerk gibt es keinen Papierkorb. Das lässt sich nicht rückgängig machen." : $"{what} in den Papierkorb verschieben?{list}")
            + (used == 0 ? "" : used == 1 && sel.Count == 1 ? "\n\nAchtung: Die Datei liegt in deinem Projekt auf der Timeline und fehlt dort dann." : $"\n\nAchtung: {used} davon {(used == 1 ? "liegt" : "liegen")} in deinem Projekt auf der Timeline und {(used == 1 ? "fehlt" : "fehlen")} dort dann.");
        if (!Ask(text, forever)) return;
        _deleting = true; int at = _items.IndexOf(sel[0]); var bad = new List<string>(); var h = new System.Windows.Interop.WindowInteropHelper(_w).Handle;
        try
        {
            _w.EndPeek(); _w.Say("Lösche …");
            await Task.Run(() =>
            {
                _w.Player.CloseFiles(); _w.Thumbs.CloseFiles(paths);
                foreach (var i in sel) if (FileTrash.Delete(i.Path, forever, h) is { } err) lock (bad) bad.Add($"{i.Name}: {err}");
            });
        }
        finally { _deleting = false; }
        var gone = sel.Where(i => !File.Exists(i.Path)).ToList(); foreach (var i in gone) _items.Remove(i);
        var dead = gone.Select(i => i.Path).Where(p => _w.Doc.P.Media.Any(m => Same(m.Path, p)) && !_w.Doc.P.AllClips.Any(c => Same(c.Path, p))).ToList(); if (dead.Count > 0) _w.Doc.Edit("Gelöschte Medien entfernen", p => p.Media.RemoveAll(m => dead.Any(d => Same(d, m.Path))));
        if (used > 0) _w.CheckMissing();
        // Gleich zur nächsten Datei, damit man zügig aussortieren kann
        if (gone.Count > 0 && _items.Count > 0) { var next = _items[Math.Clamp(at, 0, _items.Count - 1)]; _list.SelectedItem = next; _list.ScrollIntoView(next); _list.UpdateLayout(); (_list.ItemContainerGenerator.ContainerFromItem(next) as ListViewItem)?.Focus(); _w.FilesActive(); if (next.IsFile) _ = _w.Peek(next.Path); }
        _w.Say(gone.Count == 0 ? "Nichts gelöscht" : (gone.Count == 1 ? $"{gone[0].Name} " : $"{gone.Count} Dateien ") + (forever ? "endgültig gelöscht" : "in den Papierkorb verschoben"));
        if (bad.Count > 0) MessageBox.Show(_w, "Nicht gelöscht:\n\n" + string.Join("\n", bad.Take(10)), "SEVideo", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

public sealed class MediaPanel : DockPanel
{
    readonly MainWindow _w; readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended }; readonly TextBlock _empty = new() { Text = "Noch keine Medien.\nDateien importieren oder hierher ziehen.", Foreground = Timeline.B("#8C8C8C"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, IsHitTestVisible = false }; string _sig = "";
    public MediaPanel(MainWindow w)
    {
        _w = w; Background = Timeline.B("#262626"); AllowDrop = true; var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(3) }; SetDock(bar, Dock.Top); Children.Add(bar);
        bar.Children.Add(MainWindow.ToolButton("\uE8B5", "Medien importieren (Strg+I)", w.ImportDialog)); bar.Children.Add(MainWindow.ToolButton("\uE710", "Auswahl an der Cursorposition einfügen", Insert)); bar.Children.Add(MainWindow.ToolButton("\uE74D", "Unbenutzte Medien aus dem Projekt entfernen", () => w.Doc.Edit("Unbenutzte Medien entfernen", p => p.Media.RemoveAll(m => !p.AllClips.Any(c => c.Path == m.Path)))));
        var g = new Grid(); g.Children.Add(_list); g.Children.Add(_empty); Children.Add(g);
        _list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel))); ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.MouseDoubleClick += (_, _) => Insert(); FileDrag.Attach(_list, Files); PeekClick.Attach(_list, w, x => ((x as ListBoxItem)?.Tag as MediaInfo)?.Path);
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) _ = w.Import(f, null, null); };
        w.Doc.Changed += () => Refresh(); w.Thumbs.Updated += () => Dispatcher.BeginInvoke(() => { if (_list.Items.OfType<ListBoxItem>().Any(i => i.Tag is MediaInfo && ((Image)((StackPanel)i.Content).Children.OfType<Border>().First().Child).Source == null)) Refresh(true); }, System.Windows.Threading.DispatcherPriority.Background);
    }
    /// <summary>Nimmt die markierten Medien aus dem Projekt; die Dateien selbst bleiben, benutzte Medien auch.</summary>
    internal void RemoveSelected()
    {
        var sel = Files().ToList(); if (sel.Count == 0) return; var free = sel.Where(f => !_w.Doc.P.AllClips.Any(c => c.Path == f)).ToHashSet();
        if (free.Count > 0) _w.Doc.Edit("Medien aus dem Projekt entfernen", p => p.Media.RemoveAll(m => free.Contains(m.Path)));
        _w.Say(free.Count == sel.Count ? "Aus dem Projekt entfernt, die Datei selbst bleibt erhalten" : "Was auf der Timeline liegt, bleibt in den Projektmedien");
    }
    internal ListBox List => _list;
    internal IEnumerable<string> Files() => _list.SelectedItems.Cast<ListBoxItem>().Select(i => ((MediaInfo)i.Tag).Path).ToList();
    void Insert() { var f = Files().ToList(); if (f.Count > 0) _ = _w.Import(f, _w.Timeline.Cursor, null); }
    void Refresh(bool force = false)
    {
        var media = _w.Doc.P.Media; string sig = string.Join("|", media.Select(m => m.Path)); if (sig == _sig && !force) return; _sig = sig;
        var sel = Files().ToHashSet(); _list.Items.Clear(); _empty.Visibility = media.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var m in media)
        {
            var im = new Image { Stretch = Stretch.Uniform, Source = m.HasVideo ? _w.Thumbs.Get(m, m.IsImage ? 0 : Math.Min(2, m.Duration / 3)) : null }; var s = new StackPanel { Width = 128 };
            var box = new Border { Width = 128, Height = 72, Background = Brushes.Black, Child = im }; s.Children.Add(box); if (!m.HasVideo) { box.Background = Timeline.B("#C78793"); s.Children.Add(new TextBlock { Text = "\uE8D6", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 30, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, -52, 0, 22) }); }
            s.Children.Add(new TextBlock { Text = m.Name, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 3, 0, 0) });
            s.Children.Add(new TextBlock { Text = m.IsImage ? $"{m.Width}×{m.Height}" : TimeSpan.FromSeconds(m.Duration).ToString(@"h\:mm\:ss") + (m.HasVideo ? $"  {m.Width}×{m.Height}" : ""), Foreground = Timeline.B("#A3A3A3"), FontSize = 11 });
            _list.Items.Add(new ListBoxItem { Content = s, Tag = m, IsSelected = sel.Contains(m.Path), ToolTip = $"{m.Path}\n{(m.HasVideo ? $"Bild: {m.VideoCodec}, {m.Width}×{m.Height}{(m.IsImage ? "" : $", {Fmt.Fps(m.FpsNum, m.FpsDen)} fps")}\n" : "")}{(m.HasAudio ? $"Ton: {m.AudioCodec}, {m.AudioRate} Hz, {m.AudioChannels} Kanäle" : "Kein Ton")}" });
        }
    }
}

/// <summary>Pegelanzeige mit Skala.</summary>
public sealed class Meter : FrameworkElement
{
    double _l, _r, _pl, _pr; public string Peak { get; private set; } = "";
    public void Set(double l, double r) { _l = Math.Max(l, _l * .82); _r = Math.Max(r, _r * .82); _pl = Math.Max(_pl * .995, l); _pr = Math.Max(_pr * .995, r); InvalidateVisual(); }
    public void Reset() { _l = _r = _pl = _pr = 0; InvalidateVisual(); }
    static double Y(double db, double h) => h * Math.Clamp(-db / 60, 0, 1);
    protected override void OnRender(DrawingContext dc)
    {
        double h = ActualHeight - 8, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; if (h < 20) return; dc.PushTransform(new TranslateTransform(0, 4));
        double bw = 9, gap = 24, x1 = (ActualWidth - 2 * bw - gap) / 2, x2 = x1 + bw + gap;
        void Bar(double x, double v, double p)
        {
            dc.DrawRectangle(Timeline.B("#111111"), null, new(x, 0, bw, h)); double top = Y(20 * Math.Log10(Math.Max(v, 1e-6)), h);
            foreach (var (from, to, c) in new[] { (0.0, 3.0, "#E8412F"), (3, 12, "#E8C22F"), (12, 60, "#3FBF55") }) { double a = Math.Max(top, Y(-from, h)), b = Y(-to, h); if (b > a) dc.DrawRectangle(Timeline.B(c), null, new(x, a, bw, b - a)); }
            if (p > .001) dc.DrawRectangle(Brushes.White, null, new(x, Y(20 * Math.Log10(p), h), bw, 1.5));
        }
        Bar(x1, _l, _pl); Bar(x2, _r, _pr);
        for (int d = 3; d < 60; d += h > 330 ? 3 : 6) { var t = new FormattedText(d.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new("Segoe UI"), 9.5, Timeline.B("#A8A8A8"), dpi); dc.DrawText(t, new(x1 + bw + (gap - t.Width) / 2, Y(-d, h) - 7)); }
        dc.Pop();
    }
}
