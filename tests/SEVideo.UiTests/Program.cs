// Bedient das echte Hauptfenster im Prozess (Maus- und Tastenlogik) und legt Bildschirmfotos ab.
// Aufruf: SEVideo.UiTests <Ausgabeordner>
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SEVideo;
using SEVideo.Core;

static class Program
{
    static string Out = "", Suite = "basis"; static int _fail, _ok;
    static void Check(bool b, string what) { if (b) _ok++; else _fail++; Console.WriteLine((b ? "ok      " : "FEHLER  ") + what); }

    [STAThread]
    static int Main(string[] a)
    {
        Out = a.Length > 0 ? a[0] : "ui-out"; Suite = a.Length > 1 ? a[1] : "basis"; Directory.CreateDirectory(Out);
        Environment.SetEnvironmentVariable("SEVIDEO_DATEN", Directory.CreateTempSubdirectory("sevideo-daten-").FullName); // nie die Daten des Nutzers anfassen
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        new Thread(() => { Thread.Sleep(75000); Console.WriteLine("ZEITLIMIT"); Environment.Exit(99); }) { IsBackground = true }.Start();
        var app = new Application(); // nur das Theme, ohne das normale Startfenster der App
        app.Resources = new() { Source = new("pack://application:,,,/SEVideo;component/Theme.xaml") }; app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        app.DispatcherUnhandledException += (_, e) => { Console.WriteLine("AUSNAHME " + e.Exception); _fail++; e.Handled = true; };
        app.Dispatcher.BeginInvoke(async () => { try { await (Suite == "neu" ? RunNew() : Suite == "4k" ? Run4K() : Suite == "auto" ? RunAuto() : Suite == "viele" ? RunMany() : Suite == "explorer" ? RunExplorer() : Suite == "ton" ? RunSound() : Run()); } catch (Exception e) { Console.WriteLine("ABBRUCH " + e); _fail++; } Console.WriteLine($"{_ok} ok, {_fail} Fehler"); Console.Out.Flush(); Environment.Exit(_fail); });
        app.Run();
        return _fail;
    }

    static void Shot(FrameworkElement w, string n)
    {
        w.UpdateLayout(); var c = w is Window x ? (FrameworkElement)x.Content : w; var b = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual(); using (var dc = dv.RenderOpen()) { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x26, 0x26, 0x26)), null, new(0, 0, c.ActualWidth, c.ActualHeight)); dc.DrawRectangle(new VisualBrush(c) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new(0, 0, c.ActualWidth, c.ActualHeight)); }
        b.Render(dv); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using var s = File.Create(Path.Combine(Out, n + ".png")); e.Save(s);
    }
    static async Task Wait(Func<bool> f, int ms = 8000) { for (int i = 0; i < ms / 20 && !f(); i++) await Task.Delay(20); }

    static void Bmp(string path, int w, int h, Func<double, double, (double, double, double)> f)
    {
        var d = new byte[w * h * 3]; Parallel.For(0, h, y => { for (int x = 0; x < w; x++) { var (r, g, b) = f((double)x / w, (double)y / h); int o = (y * w + x) * 3; d[o] = (byte)b; d[o + 1] = (byte)g; d[o + 2] = (byte)r; } });
        var e = new BmpBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, d, w * 3))); using var s = File.Create(path); e.Save(s);
    }
    static void Wav(string path, double sec, Func<double, double> f)
    {
        int n = (int)(sec * 48000); using var w = new BinaryWriter(File.Create(path)); w.Write("RIFF"u8); w.Write(36 + n * 4); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(48000); w.Write(192000); w.Write((short)4); w.Write((short)16); w.Write("data"u8); w.Write(n * 4);
        for (int i = 0; i < n; i++) { short v = (short)(f(i / 48000.0) * 32767); w.Write(v); w.Write(v); }
    }
    static string Movie(string dir, string name, int sec, Func<double, double, double, (double, double, double)> px, Func<double, double> tone)
    {
        var p = new Project { Settings = new() { Width = 1280, Height = 720 } }; var v = p.AddTrack(TrackKind.Video, "v"); var a = p.AddTrack(TrackKind.Audio, "a");
        for (int i = 0; i < sec * 5; i++) { int k = i; var f = Path.Combine(dir, $"{name}{i}.bmp"); Bmp(f, 640, 360, (x, y) => px(x, y, k / (sec * 5.0))); p.InsertMedia(MediaProbe.Probe(f), i / 5.0, v)[0].Duration = .2; }
        var w = Path.Combine(dir, name + ".wav"); Wav(w, sec, tone); p.InsertMedia(MediaProbe.Probe(w), 0, a);
        var o = Path.Combine(dir, name + ".mp4"); Exporter.Run(p, new() { Path = o, Width = 1280, Height = 720, To = sec, Preset = "ultrafast" }); return o;
    }

    static MainWindow Show() { var w = new MainWindow { WindowState = WindowState.Normal, Width = 1920, Height = 1040, Left = -4000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false }; w.Show(); return w; }
    static IEnumerable<T> Down<T>(DependencyObject o) where T : DependencyObject { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T t) yield return t; foreach (var x in Down<T>(c)) yield return x; } }

    // 300 Aufnahmen: bleibt das Fenster beim Auswerten bedienbar?
    static async Task RunMany()
    {
        var dir = Directory.CreateTempSubdirectory("sevideo-ui-").FullName; var f = await Task.Run(() => Movie(dir, "Kurz", 2, (x, y, t) => (120 + 60 * Math.Sin(x * 40), 90 + 60 * Math.Sin(y * 30 + t), 80), t => .2 * Math.Sin(2 * Math.PI * 300 * t)));
        var all = Path.Combine(dir, "alle"); Directory.CreateDirectory(all); for (int i = 0; i < 300; i++) File.Copy(f, Path.Combine(all, $"2012-{1 + i % 12:00}-{1 + i % 28:00}, 10.{i % 60:00}.00 - {i}.mp4"));
        var w = Show(); await Task.Delay(500); var a = new AutoCutDialog(w, w.Thumbs) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, ShowActivated = false }; a.Show();
        double worst = 0; var last = System.Diagnostics.Stopwatch.StartNew(); var tick = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) }; tick.Tick += (_, _) => { worst = Math.Max(worst, last.Elapsed.TotalMilliseconds); last.Restart(); }; tick.Start();
        var sw = System.Diagnostics.Stopwatch.StartNew(); await a.Add(new[] { all }); await Task.Delay(600); tick.Stop(); Console.WriteLine($"        300 Videos in {sw.Elapsed.TotalSeconds:0} s, längste Pause der Oberfläche {worst:0} ms");
        Check(a.Strips.Count() == 300 && a.Strips.All(s => s.S.A != null) && a.Planned.Count > 20, "300 Aufnahmen ausgewertet und geplant"); Check(worst < 400, "Oberfläche bleibt flüssig");
    }

    // Explorer: Einzelklick zeigt, Mehrfachauswahl für den Auto-Schnitt, Löschen. Nur mit eigenen Testdateien.
    static async Task RunExplorer()
    {
        var src = Directory.CreateTempSubdirectory("sevideo-ui-").FullName; var dir = Path.Combine(src, "liste"); Directory.CreateDirectory(dir);
        var f = await Task.Run(() => Movie(src, "Kurz", 6, (x, y, t) => (40 + 200 * t, 90 + 60 * Math.Sin(y * 30), 80), t => .2 * Math.Sin(2 * Math.PI * 300 * t)));
        foreach (var n in "ABCDE") File.Copy(f, Path.Combine(dir, n + ".mp4")); Wav(Path.Combine(dir, "Ton.wav"), 2, t => .1 * Math.Sin(2000 * t));
        var w = Show(); await Task.Delay(400); var d = w.Doc; var ex = w.Explorer; var list = ex.List; string P(string n) => Path.Combine(dir, n + ".mp4"); bool Has(string n) => File.Exists(P(n));
        ListViewItem Row(int i) { list.UpdateLayout(); return (ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(i); }
        void Mouse_(UIElement e, params RoutedEvent[] evs) { foreach (var ev in evs) e.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = ev, Source = e }); }
        void Click(ListViewItem e) { Mouse_(e, Mouse.PreviewMouseDownEvent); list.SelectedItems.Clear(); e.IsSelected = true; Mouse_(e, Mouse.PreviewMouseUpEvent); } // das Auswählen selbst macht WPF; hier würde es der wirklichen Mausposition folgen
        ex.Go(dir); await Wait(() => list.Items.Count == 6); Check(list.Items.Count == 6, "Dateiliste zeigt die Testdateien");
        await w.Import(new[] { P("E") }, 0, null); w.SeekTo(2); await Task.Delay(300); string before = d.P.ToJson(); double cur = w.Timeline.Cursor;

        await w.Peek(Path.Combine(dir, "Ton.wav")); Check(w.PeekPath?.EndsWith("Ton.wav") == true, "auch reine Tondateien lassen sich anhören"); w.HandleKey(Key.Space, 0); await Wait(() => w.Player.Position > .3); Check(w.Player.Position > .3, "Ton läuft"); w.EndPeek(); await Task.Delay(300); Check(d.P.ToJson() == before && w.Timeline.Cursor == cur, "danach ist das Projekt wieder da");
        Click(Row(0)); await Wait(() => w.PeekPath != null); await Task.Delay(500); Check(w.PeekPath == P("A"), "Einzelklick zeigt die Datei in der Vorschau"); Check(d.P.ToJson() == before && w.Timeline.Cursor == cur, "Timeline und Cursor bleiben unverändert"); Shot(w, "40-explorer-vorschau");
        var bar = Down<Slider>(w).First(s => s.IsVisible && Math.Abs(s.Maximum - 6) < .2); bar.Value = 4; await Task.Delay(400); Check(Math.Abs(w.Player.Position - 4) < .1, "Balken springt im angehaltenen Video");
        bar.Value = 0; await Task.Delay(200); w.HandleKey(Key.Space, 0); await Wait(() => w.Player.Position > .4); bar.Value = 3; await Task.Delay(700); double pos = w.Player.Position; Check(w.Player.Playing && pos is > 3.2 and < 4.5, $"Balken springt während der Wiedergabe ({pos:0.0} s)"); Check(Math.Abs(bar.Value - pos) < .4, "Balken läuft mit"); Check(w.Timeline.Cursor == cur, "Cursor der Timeline bleibt dabei stehen");
        w.HandleKey(Key.Space, 0); await Wait(() => !w.Player.Playing); w.HandleKey(Key.Escape, 0); await Task.Delay(400); Check(w.PeekPath == null && !w.Player.Playing && Math.Abs(w.Player.Position - cur) < .05 && !bar.IsVisible, "Esc führt zurück zum Projekt an dieselbe Stelle");

        // Mehrfachauswahl: die zuletzt angeklickte Datei ist zu sehen, die Auswahl bleibt
        async Task Add(int i) { Mouse_(Row(i), Mouse.PreviewMouseDownEvent); Row(i).IsSelected = true; Mouse_(Row(i), Mouse.PreviewMouseUpEvent); await Task.Delay(400); }
        w.Activate(); Click(Row(0)); await Wait(() => w.PeekPath == P("A")); list.SelectedItems.Add(list.Items[1]); await Add(2); Check(w.PeekPath == P("C") && list.SelectedItems.Count == 3, "Umschalt-Auswahl zeigt die zuletzt angeklickte Datei"); await Add(3); Check(w.PeekPath == P("D") && list.SelectedItems.Count == 4, "weitere Datei dazu: Vorschau folgt");
        Row(1).IsSelected = false; Mouse_(Row(1), Mouse.PreviewMouseDownEvent); Mouse_(Row(1), Mouse.PreviewMouseUpEvent); await Task.Delay(200); Check(w.PeekPath == P("D"), "Abwählen mit Strg lässt die Vorschau stehen"); Row(4).Focus(); list.SelectedItems.Add(list.Items[4]); await Task.Delay(500); Check(w.PeekPath == P("E"), "auch mit Umschalt+Pfeiltaste"); w.EndPeek(); await Task.Delay(200);
        list.SelectedItems.Clear(); foreach (int i in new[] { 0, 1, 2, 5 }) list.SelectedItems.Add(list.Items[i]); Check(ex.SelectedVideos.SequenceEqual(new[] { P("A"), P("B"), P("C") }), "Mehrfachauswahl liefert nur die markierten Videos");
        Mouse_(Row(1), Mouse.PreviewMouseDownEvent); Check(list.SelectedItems.Count == 4, "Mehrfachauswahl bleibt beim Anfassen erhalten"); Mouse_(Row(1), Mouse.PreviewMouseUpEvent); Check(list.SelectedItems.Count == 1, "Loslassen ohne Ziehen wählt nur diese Datei");
        list.SelectedItems.Clear(); foreach (int i in new[] { 0, 2 }) list.SelectedItems.Add(list.Items[i]);
        var mi = ex.OpenMenu().Items.OfType<MenuItem>().ToList(); Check(mi.Any(m => m.Header is string h && h.Contains("Auto-Schnitt aus diesen 2")) && mi.Any(m => m.Header is string h && h.StartsWith("2 Dateien löschen")), "Rechtsklick-Menü bietet beides an");
        List<string>? used = null; w.AutoCutShown = async a => { a.Left = -4000; await Wait(() => a.Strips.Count() >= 2 && a.Strips.All(s => s.S.A != null), 20000); used = a.Strips.Select(s => s.S.Media.Path).ToList(); a.Close(); };
        w.OpenAutoCut(); Check(used != null && used.SequenceEqual(new[] { P("A"), P("C") }), "Auto-Schnitt nimmt nur die markierten Dateien: " + string.Join(", ", (used ?? new()).Select(Path.GetFileName)));

        // Löschen; die Rückfrage beantwortet der Test
        string asked = ""; bool forever = false, answer = false; ex.Ask = (t, e) => { asked = t; forever = e; return answer; };
        list.SelectedItems.Clear(); list.SelectedIndex = 0; await ex.DeleteSelected(); Check(Has("A") && asked.Contains("A.mp4") && asked.Contains("Papierkorb"), "Nein lässt die Datei stehen");
        Click(Row(0)); await Wait(() => w.PeekPath == P("A")); w.HandleKey(Key.Space, 0); await Wait(() => w.Player.Position > .3); answer = true; ex.HasBin = _ => false; await ex.DeleteSelected(); Check(!Has("A") && forever && asked.Contains("endgültig"), "Datei wird gelöscht, auch während sie gerade läuft");
        await Wait(() => w.PeekPath == P("B")); Check(list.SelectedItem != null && list.Items.Count == 5 && w.PeekPath == P("B"), "danach ist gleich die nächste Datei dran");
        ex.HasBin = FileTrash.HasBin; await ex.DeleteSelected(); Check(!Has("B") && !forever && Has("C"), "auf der Festplatte geht es in den Papierkorb");
        list.SelectedItems.Clear(); list.SelectedItems.Add(list.Items[0]); list.SelectedItems.Add(list.Items[1]); ex.HasBin = _ => false; await ex.DeleteSelected(); Check(!Has("C") && !Has("D") && Has("E"), "mehrere auf einmal");
        list.SelectedItems.Clear(); list.SelectedIndex = 0; answer = false; await ex.DeleteSelected(); Check(asked.Contains("auf der Timeline") && Has("E"), "Warnung, wenn die Datei im Projekt benutzt wird"); Console.WriteLine("        " + asked.Replace("\n", " | "));
        // Entf gehört immer dem Bereich, in den zuletzt geklickt wurde. Dafür braucht das Fenster echten Tastaturfokus.
        w.Activate(); answer = false; list.SelectedItems.Clear(); list.SelectedIndex = 0; void InList() { Mouse_(Row(0), Mouse.PreviewMouseDownEvent, Mouse.PreviewMouseUpEvent); Row(0).Focus(); }
        InList(); await Task.Delay(100); Check(ex.HasFocus, "Vorbedingung: Dateiliste hat den Fokus"); asked = ""; w.HandleKey(Key.Delete, 0); Check(asked != "", "Entf in der Dateiliste fragt nach der Datei");
        foreach (var (name, el) in new (string, UIElement)[] { ("Timeline", w.Timeline), ("Vorschau", Down<PreviewEdit>(w).First()), ("Werkzeugleiste", Down<Button>(w).First(b => b.IsVisible)) })
        {
            InList(); await Wait(() => w.PeekPath != null); await Task.Delay(100); int clips = d.P.AllClips.Count();
            if (el is PreviewEdit) { d.Select(d.P.AllClips.Select(c => c.Id)); Mouse_(el, Mouse.PreviewMouseDownEvent); asked = ""; w.HandleKey(Key.Delete, 0); Check(asked == "" && d.P.AllClips.Count() == clips && Has("E"), "in der Datei-Vorschau löscht Entf gar nichts"); w.EndPeek(); }
            d.Select(d.P.AllClips.Select(c => c.Id)); Mouse_(el, Mouse.PreviewMouseDownEvent, Mouse.PreviewMouseUpEvent); asked = ""; w.HandleKey(Key.Delete, 0);
            Check(asked == "" && Has("E") && d.P.AllClips.Count() < clips, $"nach Klick auf {name}: Entf löscht den Clip, nicht die Datei"); if (d.P.AllClips.Count() < clips) d.Undo();
        }
        w.EndPeek(); InList(); await Task.Delay(100); d.Select(d.P.AllClips.Select(c => c.Id)); w.SeekTo(2); string js = d.P.ToJson(); double cu = w.Timeline.Cursor;
        foreach (var (k, m) in new (Key, ModifierKeys)[] { (Key.S, ModifierKeys.None), (Key.X, 0), (Key.U, 0), (Key.G, 0), (Key.D, 0), (Key.M, 0), (Key.T, 0), (Key.I, 0), (Key.O, 0), (Key.Left, 0), (Key.Right, 0), (Key.Home, 0), (Key.End, 0), (Key.X, ModifierKeys.Control), (Key.V, ModifierKeys.Control), (Key.A, ModifierKeys.Control) }) w.HandleKey(k, m);
        Check(d.P.ToJson() == js && w.Timeline.Cursor == cu, "in der Dateiliste verändert keine Taste die Timeline");
        Mouse_(w.Timeline, Mouse.PreviewMouseDownEvent, Mouse.PreviewMouseUpEvent); int all = d.P.AllClips.Count(); w.HandleKey(Key.S, 0); Check(d.P.AllClips.Count() > all, "nach Klick auf die Timeline trennt S wieder"); d.Undo(); w.HandleKey(Key.Right, 0); Check(w.Timeline.Cursor > cu, "und die Pfeiltasten bewegen den Cursor");
        Row(0).Focus(); await Task.Delay(100); asked = ""; w.HandleKey(Key.Delete, 0); Check(asked == "" && Has("E"), "Fokus allein (etwa nach Fensterwechsel) löscht keine Datei"); if (!d.P.AllClips.Any()) d.Undo();
        // Projektmedien: Entf entfernt nur aus dem Projekt
        await w.Import(new[] { Path.Combine(dir, "Ton.wav") }, null, null); Down<TabControl>(w).First().SelectedIndex = 1; await Task.Delay(300); int cl = d.P.AllClips.Count(); w.Media.List.SelectAll(); Mouse_(w.Media.List, Mouse.PreviewMouseDownEvent); w.HandleKey(Key.Delete, 0);
        Check(d.P.Media.Count == 1 && d.P.AllClips.Count() == cl && File.Exists(Path.Combine(dir, "Ton.wav")) && Has("E"), "Projektmedien: Entf entfernt nur Unbenutztes aus dem Projekt, keine Datei");
        // Letzter Ordner: im Projekt und über den Programmstart hinweg
        ex.Go(dir); d.MarkDirty(); string pf = Path.Combine(src, "P.sevideo"); w.GetType().GetMethod("SaveTo", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(w, new object[] { pf }); Check(Project.Load(pf).LastFolder == dir, "Projekt speichert den letzten Ordner");
        ex.Go(src); Check(!d.Dirty, "Ordnerwechsel allein gilt nicht als Änderung"); w.Load(pf); await Wait(() => ex.Folder == dir); Check(ex.Folder == dir && !d.Dirty, "beim Öffnen steht der Explorer wieder dort");
        ex.Go(src); var w2 = Show(); await Wait(() => w2.Explorer.Folder == src); Check(w2.Explorer.Folder == src, "neues Fenster beginnt im zuletzt benutzten Ordner"); await w2.Explorer.Restore(Path.Combine(src, "gibtsnicht")); Check(w2.Explorer.Folder == src, "fehlender Ordner wird übergangen"); w2.Close();
        var w3 = Show(); w3.Load(pf); await Task.Delay(800); Check(w3.Explorer.Folder == dir, "Start mit Projekt: dessen Ordner hat Vorrang"); w3.Close();
        Check(!FileTrash.HasBin(@"\\server\x\a.mp4") && FileTrash.HasBin(@"C:\a.mp4"), "Netzpfad ohne, Festplatte mit Papierkorb"); foreach (var x in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Network)) Check(!FileTrash.HasBin(x.Name + "a.mp4"), $"Laufwerk {x.Name} gilt als ohne Papierkorb");
    }

    // Auto-Sound: Fenster, Rollen, Ergebnis auf der Timeline
    static async Task RunSound()
    {
        var dir = Directory.CreateTempSubdirectory("sevideo-ui-").FullName; var f = await Task.Run(() => Movie(dir, "Film", 12, (x, y, t) => (40 + 200 * t, 90, 80), t => .05 * Math.Sin(2 * Math.PI * 300 * t)));
        var talk = Path.Combine(dir, "Rede.wav"); dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!; dynamic file = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream")!)!; file.Open(talk, 3); voice.AudioOutputStream = file; voice.Speak("Herzlich willkommen zu unserem Fest. Wir freuen uns sehr, dass ihr alle gekommen seid. Der Kuchen steht schon auf dem Tisch."); file.Close();
        var song = Path.Combine(dir, "Lied.wav"); double[] notes = { 261.6, 329.6, 392, 523.3, 392, 329.6 }; Wav(song, 10, t => .5 * Math.Sin(2 * Math.PI * notes[(int)(t / .3) % 6] * t) * Math.Exp(-(t % .3) * 5) + .15 * Math.Sin(2 * Math.PI * 130.8 * t));
        var w = Show(); await Task.Delay(400); var d = w.Doc; int T(string n) => d.P.Tracks.First(t => t.Name == n).Id;
        await w.Import(new[] { f }, 0, null); await w.Import(new[] { f }, 12, null); await w.Import(new[] { song }, 0, T("Musik")); d.Edit("Spur", p => p.AddTrack(TrackKind.Audio, "Sprecher")); await w.Import(new[] { talk }, 8, T("Sprecher")); string before = d.P.ToJson();
        var a = new AutoSoundDialog(w, d.P) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, ShowActivated = false }; a.Show(); await Wait(() => a.Ready, 20000); a.UpdateLayout(); await Task.Delay(200); Shot(a, "50-autosound");
        Check(a.Ready && a.Heard.Count == 3, "alles angehört"); Check(a.Roles[song].SelectedIndex == 0 && a.Roles[talk].SelectedIndex == 1, "Musik und Sprecher richtig erkannt"); Check(d.P.ToJson() == before, "vor dem Anwenden ändert sich nichts");
        a.Confirm(); Check(a.Result != null, "Anwenden liefert die Einstellungen"); w.ApplyAutoSound(a.Heard, a.Result!); var m = d.P.Tracks.First(t => t.Name == "Musik").Clips.OrderBy(c => c.Start).ToList();
        Check(m.Count >= 2 && Math.Abs(m[^1].End - 24) < .05, "Musik läuft bis zum Filmende"); var c10 = m.First(c => c.Start <= 11 && c.End > 11); Check(Math.Abs(c10.VolumeAt(c10.SourceAt(11)) + 4) < .1 && m[0].VolumeAt(3) == 0, "Musik ist nur unter der Sprache leiser");
        w.Timeline.ZoomAll(); await Task.Delay(1200); Shot(w, "51-autosound-timeline"); w.SeekTo(9); w.PlayPause(); await Task.Delay(1500); Check(w.Player.Playing && w.Player.LevelL > .02, "Wiedergabe mit neuem Ton läuft"); w.PlayPause();
        d.Undo(); Check(d.P.ToJson() == before, "ein Rückgängig nimmt Auto-Sound zurück");
    }

    // Automatisch schneiden: Fenster, Fokus-Punkte, Ergebnis auf der Timeline
    static async Task RunAuto()
    {
        var dir = Directory.CreateTempSubdirectory("sevideo-ui-").FullName;
        (double, double, double) Px(double x, double y, double t, int k) { double n = Math.Sin(x * 40 + k) * Math.Sin(y * 31 + t * 3) * 40, s = Math.Exp(-(Math.Pow(x - .2 - .6 * t, 2) + Math.Pow(y - .5, 2)) * 60) * 120; return k == 0 ? (120 + n + s, 90 + n, 50) : k == 1 ? (40, 110 + n + s, 80 + n) : (70 + n, 70 + n, 150 + n + s); }
        var f = await Task.Run(() => Enumerable.Range(0, 3).AsParallel().Select(k => Movie(dir, "Clip" + k, 12, (x, y, t) => Px(x, y, t, k), t => .3 * Math.Sin(2 * Math.PI * (300 + 80 * k) * t))).ToArray()); Array.Sort(f);
        var song = Path.Combine(dir, "Lied.wav"); Wav(song, 30, t => { double q = t % .5; return .6 * Math.Sin(2 * Math.PI * 70 * q) * Math.Exp(-q * 14); });
        var w = Show(); await Task.Delay(500); var d = w.Doc;
        var a = new AutoCutDialog(w, w.Thumbs) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, ShowActivated = false }; a.Show(); a.LengthBox.Text = "0:20";
        var sw = System.Diagnostics.Stopwatch.StartNew(); await a.Add(new[] { dir }); Console.WriteLine($"        36 s Video ausgewertet in {sw.Elapsed.TotalSeconds:0.0} s"); await a.LoadMusic(song); await Task.Delay(1500);
        var st = a.Strips.ToList(); Check(st.Count == 3 && st.All(s => s.S.A != null && s.S.Auto.Any()), "drei Aufnahmen ausgewertet, jede mit Highlights");
        Check(Math.Abs(a.Planned.Sum(p => p.Length) - 20) < 2 && a.Planned.Select(p => p.Source).Distinct().Count() == 3, "Plan trifft 20 s und nutzt alle Aufnahmen: " + a.PlanText.Replace("\n", " ")); Shot(a, "30-autoschnitt");
        var s0 = st[0]; double X(double t) => s0.XOf(t); s0.Down(new(X(11), 30), false); s0.Up(); Check(s0.S.User.Count == 1 && a.Planned.Any(p => p.Source == s0.S && p.From <= 11.05 && p.To >= 10.95), "Klick setzt einen Fokus, der im Film ist");
        double u = s0.S.User[0]; s0.Down(new(X(u), 30), false); for (int i = 1; i <= 10; i++) s0.Move(new(X(u - i * .5), 30)); s0.Up(); Check(s0.S.User.Count == 1 && Math.Abs(s0.S.User[0] - 6) < .1 && a.Planned.Any(p => p.Source == s0.S && p.From <= 6 && p.To >= 6), "Fokus lässt sich verschieben");
        var au = st[1].S.Auto.First(); int before = st[1].S.Auto.Count(); st[1].Down(new(st[1].XOf(au), 30), true); Check(st[1].S.Auto.Count() == before - 1, "Rechtsklick entfernt ein Highlight");
        s0.Zoom(X(6), 1 / 3.0); await Task.Delay(700); Check(Math.Abs(s0.XOf(6) - (6 / 12.0) * s0.ActualWidth) < 30, "Zoom hält die Stelle unter der Maus"); a.Width = 1180; await Task.Delay(400); Shot(a, "31-autoschnitt-fokus");
        a.LengthBox.Text = "abc"; Check(a.Planned.Count == 0 && a.PlanText.Contains("Länge"), "falsche Länge wird erklärt"); a.LengthBox.Text = "0:20"; int n = a.Planned.Count; var marks = new CutSource { Media = s0.S.Media }; marks.LoadMarks(); Check(marks.User.Count == 1, "Fokus-Punkte bleiben gespeichert");
        a.GetType().GetMethod("Accept", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(a, null); Check(a.Result?.Count == n, "Übernehmen liefert den Plan"); w.ApplyAutoCut(a.Result!, a.Options); await Task.Delay(1800); Shot(w, "32-autoschnitt-timeline");
        Check(d.P.Settings.Width == 1280 && d.P.Tracks.First(x => x.Name == "Video").Clips.Count == n && d.P.Tracks.First(x => x.Name == "Musik").Clips.Count == 1, "Ausschnitte und Musik liegen auf der Timeline");
        var o = Path.Combine(dir, "Film.mp4"); await Task.Run(() => Exporter.Run(d.P.Clone(), new() { Path = o, Width = 640, Height = 360, To = d.P.Length, Preset = "ultrafast" })); Check(Math.Abs(MediaProbe.Probe(o).Duration - d.P.Length) < .15, "fertiger Film lässt sich rendern");
        d.Undo(); Check(!d.P.AllClips.Any(), "ein Rückgängig nimmt den ganzen Schnitt zurück"); d.Redo();
        // Reiter und Auswahllisten wirklich anklicken, nicht nur per Programm umschalten
        void Click(UIElement e) { foreach (var ev in new[] { UIElement.PreviewMouseLeftButtonDownEvent, UIElement.MouseLeftButtonDownEvent, UIElement.PreviewMouseLeftButtonUpEvent, UIElement.MouseLeftButtonUpEvent }) e.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = ev, Source = e }); }
        d.Select(new[] { d.P.AllClips.First().Id }); await Task.Delay(300); var tabs = Down<TabControl>(w).First(); int hits = 0;
        foreach (int i in new[] { 2, 0, 1, 2, 1, 0 }) { var ti = (TabItem)tabs.Items[i]!; Click(ti); await Task.Delay(120); if (tabs.SelectedIndex == i && ((FrameworkElement)ti.Content).IsVisible) hits++; else Console.WriteLine($"        Reiter {i} reagiert nicht"); }
        Check(hits == 6, "alle drei Reiter reagieren auf Klick"); d.Select(new[] { d.P.AllClips.Last().Id }); await Task.Delay(150); Check(tabs.SelectedIndex == 0, "Reiter bleibt, wenn ein anderer Clip gewählt wird");
        // Weg über den Effekte-Knopf am Clip: öffnet die Effekte, danach muss man zurückkommen
        var tl = w.Timeline; tl.ZoomAll(); tl.UpdateLayout(); int row = d.P.Tracks.FindIndex(x => x.Name == "Video"); var fc = d.P.Tracks[row].Clips.OrderBy(c => c.Start).Last(); Point fx = default;
        var rw = tl.Rows().ElementAt(row); fx = new(tl.XOf(fc.End) - 31, rw.Y + rw.H - 11); tabs.SelectedIndex = 0; tl.Down(fx, 0); tl.Up(fx);
        Check(tabs.SelectedIndex == 2, "Effekte-Knopf am Clip öffnet die Effekte"); Click((TabItem)tabs.Items[1]!); await Task.Delay(120); Check(tabs.SelectedIndex == 1, "von den Effekten zurück zu Projektmedien"); Click((TabItem)tabs.Items[0]!); Check(tabs.SelectedIndex == 0, "und weiter zum Explorer");
        double c0 = w.Timeline.Cursor; w.HandleKey(Key.Right, 0); Check(w.Timeline.Cursor > c0, "Pfeiltasten bewegen danach weiter den Cursor");
        Click((TabItem)tabs.Items[2]!); d.Select(new[] { d.P.Tracks.First(x => x.Name == "Video").Clips[0].Id }); await Task.Delay(300); int good = 0; var boxes = Down<ComboBox>(w).Where(x => x.IsVisible && x.IsEnabled && x.Items.Count > 1).ToList();
        for (int k = 0; k < boxes.Count; k++)
        {
            var cb = Down<ComboBox>(w).Where(x => x.IsVisible && x.IsEnabled && x.Items.Count > 1).ElementAt(k); int want = cb.SelectedIndex == 1 ? 0 : 1; cb.IsDropDownOpen = true; await Task.Delay(150);
            if (cb.ItemContainerGenerator.ContainerFromIndex(want) is ComboBoxItem it) { Click(it); await Task.Delay(150); if (cb.SelectedIndex == want || !cb.IsVisible) good++; else Console.WriteLine($"        Liste {k} ({cb.Items[want]}) reagiert nicht"); } cb.IsDropDownOpen = false;
        }
        Check(boxes.Count > 1 && good == boxes.Count, $"{good} von {boxes.Count} Auswahllisten reagieren auf Klick");
    }

    // Neue Funktionen: Text, Vorschaubild, Tempo, Lautstärkepunkte, Übergänge, Marker
    static async Task RunNew()
    {
        var dir = Directory.CreateTempSubdirectory("sevideo-ui-").FullName;
        var sun = await Task.Run(() => Movie(dir, "Abend", 10, (x, y, t) => { double h = .62 + .08 * Math.Sin(x * 9) + .04 * Math.Sin(x * 23); if (y > h) return (30, 24, 44); return (250 - 120 * y * t, 130 - 60 * t + 40 * y, 70 + 80 * y); }, t => .5 * Math.Sin(2 * Math.PI * 330 * t) * Math.Abs(Math.Cos(t * 2.3))));
        var w = Show(); await Task.Delay(500); var d = w.Doc; var t = w.Timeline; var pe = w.Preview;
        double Y(int track) => t.Rows().ElementAt(track).Y; int Row(Clip c) => d.P.Tracks.FindIndex(x => x.Clips.Any(y => y.Id == c.Id));
        void Drag(Point from, Point to, ModifierKeys m = 0) { t.Down(from, m); for (int i = 1; i <= 8; i++) t.Move(from + (to - from) * i / 8); t.Up(to); }
        void PDrag(Point from, Point to) { pe.Down(from); for (int i = 1; i <= 8; i++) pe.Move(from + (to - from) * i / 8); pe.Up(); }
        (int B, int G, int R) Pix(double x, double y) { var im = w.CurrentImage!; var b = new byte[4]; im.CopyPixels(new((int)(x * im.PixelWidth), (int)(y * im.PixelHeight), 1, 1), b, 4, 0); return (b[0], b[1], b[2]); }

        w.InsertText("Titel"); await w.Import(new[] { sun }, 0, null); Check(d.P.Settings.Width == 1280, "Projekt übernimmt Videoformat, auch wenn schon ein Titel da ist");
        t.ZoomAll(); var ti = d.P.AllClips.First(c => c.Text != null); int tid = ti.Id; Clip T() => d.P.Find(tid)!; Check(d.P.Tracks[Row(ti)].Name == "Text", "Titel liegt auf der Textspur");
        t.Down(new(t.XOf(2), Y(Row(ti)) + 50)); t.Up(new(t.XOf(2), Y(Row(ti)) + 50)); w.EditText(); await Task.Delay(400);
        var box = Down<TextBox>(w).First(b => b.AcceptsReturn); box.Text = "Unser Urlaub\nam Meer"; Check(T().Text!.Text == "Unser Urlaub\nam Meer", "Text im Feld ändert den Clip"); await Task.Delay(600); Shot(w, "20-titel");
        var fl = Down<ComboBox>(w).First(c => c.Items.Contains("Segoe UI") && c.Items.Contains("Arial")); var sw = System.Diagnostics.Stopwatch.StartNew(); fl.IsDropDownOpen = true; await Task.Delay(1); await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle); long open = sw.ElapsedMilliseconds;
        int built = Enumerable.Range(0, fl.Items.Count).Count(i => fl.ItemContainerGenerator.ContainerFromIndex(i) != null); Check(built > 5 && built < 60, $"Schriftliste baut nur sichtbare Zeilen auf ({built} von {fl.Items.Count}, {open} ms)");
        var pop = (FrameworkElement)((System.Windows.Controls.Primitives.Popup)fl.Template.FindName("PART_Popup", fl)).Child; Shot(pop, "20a-schriften"); var sv = Down<ScrollViewer>(pop).First();
        for (int k = 1; k <= 5; k++) { sv.ScrollToVerticalOffset(sv.ScrollableHeight * k / 5); await Task.Delay(150); Shot(pop, "20a-schriften" + k); }
        int gi = fl.Items.IndexOf("Georgia"); sv.ScrollToVerticalOffset(gi); await Task.Delay(200); var gc = (ComboBoxItem)fl.ItemContainerGenerator.ContainerFromIndex(gi); Check(Down<TextBlock>(gc).First().FontFamily.Source == "Georgia", "Georgia steht in der eigenen Schrift");
        void Click(UIElement e) { foreach (var ev in new[] { UIElement.PreviewMouseLeftButtonDownEvent, UIElement.MouseLeftButtonDownEvent, UIElement.PreviewMouseLeftButtonUpEvent, UIElement.MouseLeftButtonUpEvent }) e.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = ev, Source = e }); }
        gc.Focus(); await Task.Delay(50); Console.WriteLine($"        Fokus vorher: {Keyboard.FocusedElement?.GetType().Name}, offen: {fl.IsDropDownOpen}");
        // vollständige Klickfolge wie von der Maus: erst das allgemeine Ereignis, das auch das Hauptfenster sieht
        gc.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = gc }); await Task.Delay(50);
        Console.WriteLine($"        Fokus nachher: {Keyboard.FocusedElement?.GetType().Name}, offen: {fl.IsDropDownOpen}"); Check(fl.IsDropDownOpen, "Schriftliste bleibt beim Drücken der Maustaste offen");
        if (fl.IsDropDownOpen) Click(gc); await Task.Delay(300); Check(T().Text!.Font == "Georgia" && !fl.IsDropDownOpen, "Klick übernimmt die Schrift"); Shot(w, "20b-georgia"); d.Undo(); Check(T().Text!.Font == "Segoe UI", "Rückgängig stellt die Schrift zurück");
        Check(FontList.Face("Wingdings").Source == "Segoe UI", "Name der Symbolschrift bleibt lesbar");
        int white = 0; for (int i = 0; i < 200; i++) if (Pix(.2 + .6 * i / 200, .46) is { B: > 240, G: > 240, R: > 240 }) white++; Check(white > 15, $"Titel ist in der Vorschau sichtbar ({white})");

        // Direkt im Vorschaubild
        var b0 = pe.Box(T())!.Value; PDrag(b0.C, b0.C + new Vector(pe.Picture.Width * .2, -pe.Picture.Height * .25)); Check(Math.Abs(T().PosX - 20) < 1.5 && Math.Abs(T().PosY + 25) < 1.5, $"Text im Bild verschoben ({T().PosX}/{T().PosY})");
        var b1 = pe.Box(T())!.Value; double s0 = T().Text!.Size; var cor = b1.C + new Vector(b1.W / 2, b1.H / 2); PDrag(cor, b1.C + new Vector(b1.W * .7, b1.H * .7)); Check(T().Text!.Size > s0 * 1.3, $"Ecke ziehen vergrößert ({s0} auf {T().Text!.Size})");
        var b2 = pe.Box(T())!.Value; var hd = b2.C + new Vector(0, -b2.H / 2 - 24); if (b2.C.Y - b2.H / 2 < 30) hd = b2.C + new Vector(0, -b2.H / 2 + Math.Max(24, 30 - (b2.C.Y - b2.H / 2))); PDrag(hd, b2.C + new Vector(80, -80)); Check(Math.Abs(T().Angle - 45) < 4, $"Drehgriff ({T().Angle}°)"); await Task.Delay(400); Shot(w, "21-text-gedreht"); d.Undo();
        PDrag(b2.C, new(pe.Picture.X + pe.Picture.Width / 2 + 4, pe.Picture.Y + pe.Picture.Height / 2 + 3)); var b3 = pe.Box(T())!.Value; Check((b3.C - new Point(pe.Picture.X + pe.Picture.Width / 2, pe.Picture.Y + pe.Picture.Height / 2)).Length < 1.5, "Rastet in der Bildmitte ein");

        // Weitere Texte
        w.SeekTo(5); foreach (var k in new[] { "Bauchbinde", "Untertitel" }) w.InsertText(k); w.SeekTo(6.2); await Task.Delay(500); Shot(w, "22-bauchbinde-untertitel"); Check(d.P.Tracks.Count(x => x.Name == "Untertitel") == 1, "Untertitelspur angelegt");
        var srt = Path.Combine(dir, "u.srt"); File.WriteAllText(srt, "1\n00:00:01,000 --> 00:00:02,000\nEins\n\n2\n00:00:03,000 --> 00:00:04,000\nZwei\n"); await w.Import(new[] { srt }, 0, null); var cues = MainWindow.Cues(d.P); Check(cues.Count == 3 && cues[0].Text == "Eins" && cues[1].From == 3, "SRT importiert und lesbar exportiert");
        w.SeekTo(10); w.InsertText("Abspann"); w.SeekTo(17); await Task.Delay(500); Shot(w, "23-abspann"); var roll = d.Selected.First();

        // Tempo mit Strg+Ziehen, Lautstärkepunkte
        int vid = d.P.Tracks.First(x => x.Name == "Video").Clips[0].Id, aid = d.P.Tracks.First(x => x.Name == "Ton").Clips[0].Id; w.SetSnap(false); d.Select(Array.Empty<int>()); t.ZoomAll();
        var ed = new Point(t.XOf(10) - 2, Y(Row(d.P.Find(vid)!)) + 40); Drag(ed, new(t.XOf(20), ed.Y), ModifierKeys.Control); Check(Math.Abs(d.P.Find(vid)!.Speed - .5) < .02 && d.P.Find(aid)!.Speed == d.P.Find(vid)!.Speed && Math.Abs(d.P.Find(aid)!.Duration - d.P.Find(vid)!.Duration) < 1e-6, $"Strg+Kante ziehen = Zeitlupe ({d.P.Find(vid)!.Speed * 100:0} %), Ton geht mit");
        w.SetSpeed(1); Check(Math.Abs(d.P.Find(vid)!.Duration - 10) < .05, "Zurück auf 100 %");
        double top = Y(Row(d.P.Find(aid)!)) + 1 + Timeline.TitleH, bh = t.HeightOf(d.P.TrackOf(aid)!) - 3 - Timeline.TitleH, ln = top + bh * .25; foreach (double s in new[] { 3.0, 4, 6, 7 }) { t.Down(new(t.XOf(s), ln), 0, 2); t.Up(new(t.XOf(s), ln)); }
        Check(d.P.Find(aid)!.Volume.Count == 4, "Doppelklick setzt Lautstärkepunkte"); foreach (double s in new[] { 4.0, 6 }) Drag(new(t.XOf(s), ln), new(t.XOf(s), top + bh * .7)); Check(d.P.Find(aid)!.Volume[1].Db < -15 && d.P.Find(aid)!.Volume[0].Db == 0, "Punkte einzeln gezogen"); w.SetSnap(true);

        // Übergang, Kamerafahrt, Standbild, Marker, Effekte kopieren
        d.Select(new[] { vid }); w.SeekTo(5); w.HandleKey(Key.S, 0); w.HandleKey(Key.X, 0); var second = d.P.Tracks.First(x => x.Name == "Video").Clips.OrderBy(c => c.Start).ElementAt(1).Id; d.Edit("t", p => { p.Find(second)!.Trans = Transition.Circle; p.Find(second)!.MoveTo = new() { Zoom = 150 }; }); w.SeekTo(5); await Task.Delay(400); Shot(w, "24-uebergang");
        w.HandleKey(Key.M, 0); w.SeekTo(8); w.HandleKey(Key.M, 0); w.SeekTo(0); d.Edit("t", p => p.Markers[0] = p.Markers[0] with { Name = "Strand" }); w.SeekTo(4.9); w.HandleKey(Key.Right, ModifierKeys.Control); Check(Math.Abs(t.Cursor - 5) < .001 && d.P.Markers.Count == 2, $"Marker und Springen ({t.Cursor})");
        d.Select(d.P.Partners(d.P.Find(vid)!).Select(c => c.Id)); d.Edit("t", p => p.Find(vid)!.Video.Sepia = 80); w.HandleKey(Key.C, ModifierKeys.Control | ModifierKeys.Shift); d.Select(new[] { second }); w.HandleKey(Key.V, ModifierKeys.Control | ModifierKeys.Shift); Check(d.P.Find(second)!.Video.Sepia == 80, "Effekte übertragen");
        int n = d.P.AllClips.Count(); d.Select(new[] { roll.Id }); w.HandleKey(Key.D, 0); Check(d.P.AllClips.Count() == n + 1, "Duplizieren"); d.Undo();
        d.Select(new[] { second }); w.SeekTo(8); double len = d.P.Find(aid)!.Duration, vl = d.P.Tracks.First(x => x.Name == "Video").Clips.Max(c => c.End); w.Freeze(); Check(d.P.AllClips.Any(c => c.Freeze && c.Start == 8) && Math.Abs(d.P.Tracks.First(x => x.Name == "Video").Clips.Max(c => c.End) - vl - 2) < 1e-6, "Standbild am Cursor eingefügt"); d.Undo();
        w.HandleKey(Key.F11, 0); await Task.Delay(900); var full = w.OwnedWindows.Cast<Window>().FirstOrDefault(); bool big = w.IsFull && full is { WindowState: WindowState.Maximized } && ((FrameworkElement)full.Content).ActualWidth > 1000 && w.CurrentImage!.PixelWidth > 900; w.HandleKey(Key.F11, 0); await Task.Delay(400); Check(big && !w.IsFull && w.OwnedWindows.Count == 0 && pe.IsVisible, "Vollbild an und wieder aus");
        {   // Zuschneiden-Fenster: drehen, spiegeln, neigen, Keyframes; die Vorschau im Hauptfenster zeigt es sofort
            string keep = d.P.ToJson(); var vc = d.P.Tracks.First(x => x.Name == "Video").Clips.Where(c => c.Text == null && !c.Freeze).OrderByDescending(c => c.Duration).First(); int id = vc.Id; w.SeekTo(vc.Start); await Task.Delay(300); Clip Now() => d.P.Find(id)!;
            byte[] Pic() { var b = w.CurrentImage!; var px = new byte[b.PixelWidth * b.PixelHeight * 4]; b.CopyPixels(px, b.PixelWidth * 4, 0); return px; } double Diff(byte[] a, byte[] b) => a.Length != b.Length ? 999 : a.Zip(b, (x, y) => Math.Abs(x - y)).Average();
            async Task Crop(Func<CropDialog, Task> act, bool ok) { var op = w.Dispatcher.BeginInvoke(() => w.OpenCrop(id)); await Wait(() => w.OwnedWindows.OfType<CropDialog>().Any()); var k = w.OwnedWindows.OfType<CropDialog>().First(); await Wait(() => k.HasPicture); try { await act(k); } finally { k.DialogResult = ok; } await op; }
            await Crop(async k =>
            {
                k.Seek(vc.Start + 2); await Task.Delay(400); var p0 = Pic(); k.Flip(true); await Task.Delay(500); Check(Now().Video.FlipH && Diff(p0, Pic()) > 1, "Spiegeln: Vorschau im Hintergrund zeigt es sofort"); k.Turn(90); await Wait(() => k.HasPicture); Check(Now().Video.Rotation == 90 && Now().Video.FlipV && !Now().Video.FlipH && k.PicW < k.PicH, "Drehen dreht das sichtbare Bild"); k.Turn(270); k.Flip(true); Check(Now().Video is { Rotation: 0, FlipH: false, FlipV: false }, "zurückgedreht wie am Anfang");
                k.Seek(vc.Start); k.ToggleKey(); k.Seek(vc.Start + vc.Duration * .6); k.Grab(new(k.PicW - 1, k.PicH - 1)); k.DragTo(new(k.PicW * .5, k.PicH * .5)); Check(k.Work.Keys.Count == 2 && Now().Keys.Count == 2 && Math.Abs(Now().Keys[1].Crop.Right - .5) < .02, $"Rahmen ändern setzt am Cursor einen Keyframe ({Now().Keys.Count})");
                await Wait(() => k.HasPicture); await Task.Delay(300); Shot(k, "26-zuschneiden-keyframes"); Shot(w, "27-vorschau-dahinter"); var full = Pic(); k.Seek(vc.Start); await Task.Delay(400); Check(Diff(full, Pic()) > 1, "Cursor auf der Zeitleiste bewegt die Vorschau mit");
                k.Seek(vc.Start + vc.Duration * .3); Check(k.Current().Right is > .1 and < .4, $"dazwischen läuft der Zoom ({k.Current().Right:0.00})");
                var st = k.Strip; double x1 = st.X(Now().TimeOfKey(Now().Keys[1].At)); st.Down(new(x1, 10)); st.Move(new(st.X(vc.Start + vc.Duration * .8), 10)); st.Up(); Check(Math.Abs(Now().TimeOfKey(Now().Keys[1].At) - vc.Start - vc.Duration * .8) < .1, "Keyframe verschoben");
                k.Seek(vc.Start); k.PlayPause(); await Task.Delay(1500); double mid = k.Time; Check(k.Following && mid > vc.Start + .3, $"Abspielen im Fenster läuft mit ({mid - vc.Start:0.0} s)"); k.PlayPause(); await Task.Delay(200); Check(!w.Player.Playing, "und hält wieder an");
                k.ClearKeys(); var sl = Down<Slider>(k).First(); sl.Value = 20; await Task.Delay(400); var cr = k.Current(); Check(Now().Tilt == 20 && Now().Keys.Count == 0 && cr.W < .95, $"Neigung verkleinert den Rahmen, keine schwarzen Ecken ({cr.W:0.00})"); var im = w.CurrentImage!; var c4 = new byte[4]; im.CopyPixels(new(im.PixelWidth / 2, 2, 1, 1), c4, 4, 0); Check(c4.Take(3).Sum(z => z) > 40, "Ecke ist gefüllt"); Shot(k, "28-zuschneiden-neigung");
                sl.Value = 0; Check(Math.Abs(k.Current().W - .5) < .55, "Neigung zurück"); k.Seek(vc.Start); k.ToggleKey();
            }, false);
            Check(d.P.ToJson() == keep && !d.IsLive, "Abbrechen lässt alles, wie es war");
            await Crop(k => { k.Turn(90); return Task.CompletedTask; }, true); Check(Now().Video.Rotation == 90 && d.UndoLabel == "Zuschneiden", "OK übernimmt"); d.Undo(); Check(d.P.ToJson() == keep, "ein Schritt zurück genügt");
            // Reiter in Clip & Effekte
            t.Win.ShowInspector(); d.Select(d.P.Partners(Now()).Select(c => c.Id)); await Task.Delay(200); var insp = Down<Inspector>(w).First(); Console.WriteLine("        " + string.Join(", ", insp.Tabs)); Check(insp.Tabs.First() == "Bild" && insp.Tabs.Contains("Bildeffekte"), "jeder Abschnitt hat einen Reiter");
            foreach (var rn in insp.Tabs.ToList()) { insp.Show(rn); await Task.Delay(60); Check(insp.Open == rn && Down<TextBlock>(insp).Count(b => b.IsVisible && b.Text == rn.ToUpper()) == 1, "Reiter " + rn); } insp.Show("Tempo"); Shot(w, "29-reiter"); d.Select(Array.Empty<int>()); d.Select(new[] { id }); Check(insp.Open == "Tempo", "gewählter Reiter bleibt beim nächsten Clip"); insp.Show("Bild");
            // Gemerkte Schalter und Export-Ordner
            t.Ripple = true; t.IgnoreGroups = true; w.SetSnap(false); Prefs.Reload(); Check(Prefs.Current is { Snap: false, Ripple: true, Groups: false }, "Schalter gespeichert"); var w2 = new MainWindow(); Check(!w2.Timeline.Snap && w2.Timeline.Ripple && w2.Timeline.IgnoreGroups, "neues Fenster beginnt mit diesen Schaltern"); w2.Player.Dispose(); t.Ripple = false; t.IgnoreGroups = false; w.SetSnap(true);
            var ed0 = Directory.CreateTempSubdirectory("sevideo-ziel-").FullName; Prefs.Change(x => x.ExportDir = ed0); Prefs.Reload(); Check(Prefs.ExportFolder("C:\\") == ed0, "Export-Ordner gemerkt"); Directory.Delete(ed0); Check(Prefs.ExportFolder("C:\\") == "C:\\", "gelöschter Ordner: wieder Standard"); Prefs.Change(x => x.ExportDir = null);
        }
        {   // Eingabefeld gibt die Tasten wieder her; Umschalt+Klick wählt von Start bis Ende
            string keep = d.P.ToJson(); var vt = d.P.Tracks.First(x => x.Name == "Video"); int vr = d.P.Tracks.IndexOf(vt); d.Edit("t", p => { var tr = p.Tracks[vr]; var one = tr.Clips.First(c => c.Text == null); tr.Clips.Clear(); for (int q = 0; q < 5; q++) tr.Clips.Add(new() { Id = p.NewId(), Path = one.Path, Name = "K" + q, Start = 30 + q * 2, Duration = 2 }); });
            t.ZoomAll(); await Task.Delay(100); var cl = d.P.Tracks[vr].Clips.OrderBy(c => c.Start).ToList(); Point On(int q) => new(t.XOf(cl[q].Start + 1), Y(vr) + 40); void Tap(Point pt, ModifierKeys mk = 0) { t.Down(pt, mk); t.Up(pt); }
            string Sel() => string.Join(",", cl.Select((c, q) => (c, q)).Where(x => d.Selection.Contains(x.c.Id)).Select(x => x.q));
            Tap(On(1)); Tap(On(3), ModifierKeys.Shift); Check(Sel() == "1,2,3", $"Umschalt+Klick wählt von Start bis Ende ({Sel()})"); Tap(On(0), ModifierKeys.Shift); Check(Sel() == "0,1", $"auch rückwärts vom selben Anfang ({Sel()})");
            Tap(On(2)); Check(Sel() == "2", "normaler Klick wählt wieder einen"); Tap(On(4), ModifierKeys.Control); Check(Sel() == "2,4", "Strg+Klick wie bisher"); Tap(On(0)); double was = cl[2].Start; t.Down(On(2), ModifierKeys.Shift); t.Move(On(2) + new Vector(30, 0)); t.Up(On(2) + new Vector(30, 0)); Check(Sel() == "2", $"Umschalt+Ziehen verschiebt nur den Clip ({Sel()})");
            Tap(On(0)); w.Activate(); await Task.Delay(300); Down<TabControl>(w).First().SelectedIndex = 2; await Task.Delay(200);
            var nb = Down<TextBox>(w).First(b => b.IsVisible && !b.AcceptsReturn && b.Width == 58); var ps = PresentationSource.FromVisual(w)!; void Press(UIElement el, Key k) => el.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, ps, 0, k) { RoutedEvent = Keyboard.KeyDownEvent });
            nb.Focus(); bool had = nb.IsKeyboardFocused; Press(nb, Key.Enter); Check(had && Keyboard.FocusedElement is not TextBox, "Enter im Zahlenfeld gibt den Fokus an die Timeline"); w.HandleKey(Key.Space, ModifierKeys.None); await Task.Delay(300); Check(w.Player.Playing, "Leertaste spielt danach ab"); w.HandleKey(Key.Space, ModifierKeys.None);
            nb.Focus(); had = nb.IsKeyboardFocused; t.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = t }); Check(had && Keyboard.FocusedElement is not TextBox, "Klick in die Timeline beendet die Eingabe");
            nb.Focus(); had = nb.IsKeyboardFocused; nb.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, ps, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); Check(had && Keyboard.FocusedElement is not TextBox, "Esc ebenso");
            string same = d.P.ToJson(); string? lab = d.UndoLabel; nb.Focus(); w.FocusTimeline(); Check(d.P.ToJson() == same && d.UndoLabel == lab, "nur hineinklicken ändert nichts");
            for (int q = 0; q < 6 && d.P.ToJson() != keep; q++) d.Undo(); Check(d.P.ToJson() == keep, "Rückgängig stellt alles wieder her");
        }
        d.Select(new[] { second }); w.ShowInspector(); w.SeekTo(8); await Task.Delay(500); Shot(w, "25-inspector-video"); Check(d.P.ToJson() == Project.FromJson(d.P.ToJson()).ToJson(), "Projektdatei vollständig");
        var o = Path.Combine(Out, "neu.mp4"); await Task.Run(() => { try { Exporter.Run(d.P.Clone(), new() { Path = o, Width = 1280, Height = 720, To = 12, Preset = "ultrafast" }); } catch (Exception e) { Console.WriteLine(e); } }); Check(File.Exists(o) && Math.Abs(MediaProbe.Probe(o).Duration - 12) < .1, "Export mit Text und neuen Funktionen");
        using (var a = new Renderer()) using (var f = a.Render(d.P, 2, 1280, 720)) using (var r = new VideoReader(o)) using (var g = r.GetFrame(2, 0, 0, 1, 1, 1280, 720)!) { double diff = 0; for (int i = 0; i < 1280 * 720 * 4; i++) if (i % 4 != 3) diff += Math.Abs(f.Data[i] - g.Data[i]); diff /= 1280 * 720 * 3; Check(diff < 4, $"Export entspricht der Vorschau (mittlere Abweichung {diff:0.0})"); }
        w.Player.Dispose(); GC.Collect(); GC.WaitForPendingFinalizers(); try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    // Messung mit 4K-Material: Wiedergabe in der Vorschaugröße des Fensters
    static async Task Run4K()
    {
        var dir = Directory.CreateTempSubdirectory("sevideo-ui-").FullName; var o = Path.Combine(dir, "4k.mp4");
        await Task.Run(() => { var small = Movie(dir, "k", 6, (x, y, t) => (127 + 120 * Math.Sin(x * 30 + t * 20), 127 + 120 * Math.Sin(y * 25 - t * 9), 90 + 60 * Math.Sin((x + y) * 60)), t => .2 * Math.Sin(2000 * t)); var p = Project.CreateDefault(); p.Settings = new() { Width = 3840, Height = 2160, FpsNum = 30 }; p.InsertMedia(MediaProbe.Probe(small), 0, null); Exporter.Run(p, new() { Path = o, Width = 3840, Height = 2160, FpsNum = 30, To = 6, VideoKbps = 60000, Preset = "ultrafast" }); });
        var w = Show(); await w.Import(new[] { o }, 0, null); await Task.Delay(3000);
        foreach (var step in new[] { "ein Clip", "mit Titel und Farbkorrektur" })
        {
            if (step != "ein Clip") { w.SeekTo(0); w.InsertText("Titel"); w.Doc.Edit("t", p => { foreach (var c in p.AllClips) c.Video.Contrast = 20; }); }
            w.SeekTo(0); await Task.Delay(700); int d0 = w.Player.Dropped; w.PlayPause(); await Wait(() => w.Player.Position > 5.8, 9000); int drop = w.Player.Dropped - d0; w.Player.Pause(); await Task.Delay(300); Check(drop < 18, $"4K, 30 Bilder/s, {step}: {drop} von 174 Bildern ausgelassen");
        }
        w.Player.Dispose(); GC.Collect(); GC.WaitForPendingFinalizers(); try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    static async Task Run()
    {
        var dir = Directory.CreateTempSubdirectory("sevideo-ui-").FullName;
        (string sea, string sun, string green, string song) = await Task.Run(() =>
        {
            var t1 = Task.Run(() => Movie(dir, "Meer", 12, (x, y, t) => { bool s = Math.Pow((x - .2 - .6 * t) * 1.78, 2) + Math.Pow(y - .3, 2) < .012; if (s) return (255, 236, 150); if (y < .55) return (90 + 80 * y, 150 + 90 * y, 235); double w = Math.Sin(x * 40 + y * 90 + t * 60) * 14; return (20 + w, 90 + w + 40 * (y - .5), 150 + w); }, t => .45 * Math.Sin(2 * Math.PI * 220 * t) * (.35 + .65 * Math.Abs(Math.Sin(t * 1.7)))));
            var t2 = Task.Run(() => Movie(dir, "Abend", 10, (x, y, t) => { double h = .62 + .08 * Math.Sin(x * 9) + .04 * Math.Sin(x * 23); if (y > h) return (30, 24, 44); return (250 - 120 * y * t, 130 - 60 * t + 40 * y, 70 + 80 * y); }, t => .5 * Math.Sin(2 * Math.PI * 330 * t) * Math.Abs(Math.Cos(t * 2.3))));
            var t3 = Task.Run(() => Movie(dir, "Greenscreen", 6, (x, y, t) => { double d = Math.Pow((x - .5) * 1.78, 2) + Math.Pow(y - .42 - .05 * Math.Sin(t * 20), 2); if (d < .02) return (235, 185, 150); if (y > .6 && Math.Abs(x - .5) < .16 + (y - .6) * .2) return (190, 40, 50); return (16, 190 - 20 * x, 40); }, t => .3 * Math.Sin(2 * Math.PI * 440 * t)));
            Task.WaitAll(t1, t2, t3); var so = Path.Combine(dir, "Musik.wav"); Wav(so, 30, t => .4 * Math.Sin(2 * Math.PI * (t % 2 < 1 ? 262 : 392) * t) * Math.Exp(-3 * (t % .5))); return (t1.Result, t2.Result, t3.Result, so);
        });
        var w = new MainWindow { WindowState = WindowState.Normal, Width = 1920, Height = 1040, Left = -4000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
        w.Show(); await Task.Delay(700); Shot(w, "01-leer");
        var d = w.Doc; var t = w.Timeline;
        double Y(int track) => t.Rows().ElementAt(track).Y; Point At(double sec, int track, double dy = 50) => new(t.XOf(sec), Y(track) + dy);
        void Drag(Point from, Point to, ModifierKeys m = 0) { t.Down(from, m); for (int i = 1; i <= 8; i++) t.Move(from + (to - from) * i / 8); t.Up(to); }
        List<Clip> Cl(int track) => d.P.Tracks[track].Clips.OrderBy(c => c.Start).ToList();

        await w.Import(new[] { sea, sun }, 0, null);
        Check(d.P.Settings.Width == 1280 && d.P.Settings.Fps == 25, "Projekt übernimmt Format des ersten Videos");
        Check(Cl(1).Count == 2 && Cl(2).Count == 2 && Cl(1)[1].Start == 12, "Zwei Videos liegen hintereinander, Ton darunter");
        await w.Import(new[] { song }, 0, d.P.Tracks[3].Id); Check(Cl(3).Count == 1, "Musik auf eigener Spur");
        t.ZoomAll(); await Task.Delay(1500); Shot(w, "02-importiert");

        t.Down(At(5, 1)); t.Up(At(5, 1)); Check(Math.Abs(t.Cursor - 5) < .1 && d.Selection.Count == 2, "Klick setzt Cursor und wählt Bild+Ton");
        w.HandleKey(Key.S, 0); Check(Cl(1).Count == 3 && Cl(2).Count == 3 && Cl(3).Count == 1, "Taste S trennt nur den gewählten Clip samt Ton");
        w.HandleKey(Key.Z, ModifierKeys.Control); Check(Cl(1).Count == 2, "Rückgängig"); w.HandleKey(Key.Y, ModifierKeys.Control); Check(Cl(1).Count == 3, "Wiederholen");

        // Haften / Lassen: Clip "Abend" nach rechts, dann knapp an die Kante zurück
        double px = 1 / t.Pps; w.SetSnap(true); Drag(At(17, 1), At(20, 1)); Check(Cl(1)[2].Start > 14.5, "Clip verschoben"); double st = Cl(1)[2].Start;
        Drag(At(18, 1), At(18 - (st - 12) + 6 * px, 1)); Check(Math.Abs(Cl(1)[2].Start - 12) < 1e-6 && Math.Abs(Cl(2)[2].Start - 12) < 1e-6, "Haften: rastet an der Kante ein, Ton geht mit");
        w.SetSnap(false); Drag(At(17, 1), At(17 + 6 * px, 1)); Check(Cl(1)[2].Start > 12.01 && Cl(1)[2].Start < 12.5, "Lassen: bleibt frei liegen"); d.Undo(); w.SetSnap(true);

        // Überlappen = Überblendung
        w.SetSnap(false); Drag(At(17, 1), At(15.5, 1)); Check(Project.Crossfades(d.P.Tracks[1]).Count() == 1 && Project.Crossfades(d.P.Tracks[2]).Count() == 1, "Übereinanderschieben erzeugt Überblendung in Bild und Ton");
        d.Undo(); w.HandleKey(Key.X, 0); Check(Project.Crossfades(d.P.Tracks[1]).Any(), "Taste X fügt Überblendung ein"); w.SetSnap(true);

        // Blenden und Lautstärke mit der Maus
        var c0 = Cl(1)[0]; Drag(new(t.XOf(0) + 4, Y(1) + 6), new(t.XOf(1.5), Y(1) + 6)); Check(Math.Abs(Cl(1)[0].FadeIn - 1.5) < .1 && Math.Abs(Cl(2)[0].FadeIn - 1.5) < .1, $"Einblenden per Griff ({Cl(1)[0].FadeIn:0.00}s)");
        double h = t.HeightOf(d.P.Tracks[3]), top = Y(3) + 1 + Timeline.TitleH, bh = h - 3 - Timeline.TitleH; Drag(new(t.XOf(10), top + bh * .25), new(t.XOf(10), top + bh * .5)); Check(Math.Abs(Cl(3)[0].GainDb + 12) < .6, $"Lautstärkelinie gezogen ({Cl(3)[0].GainDb} dB)");
        Drag(new(t.XOf(30) - 2, Y(3) + 40), new(t.XOf(24) - 2, Y(3) + 40)); Check(Cl(3)[0].End < 24.6 && Cl(3)[0].End > 23.4, "Kante trimmen");
        // Bild und Ton trennen
        t.Down(At(8, 1)); t.Up(At(8, 1)); w.HandleKey(Key.U, 0); Check(d.P.Find(Cl(1)[1].Id)!.Group == 0, "Taste U trennt Ton vom Bild"); d.Undo();
        // Escape bricht Ziehen ab
        double s0 = Cl(3)[0].Start; t.Down(At(10, 3, 30)); t.Move(At(12, 3, 30)); t.Move(At(13, 3, 30)); bool moved = Cl(3)[0].Start != s0; w.HandleKey(Key.Escape, 0); Check(moved && Cl(3)[0].Start == s0 && !d.IsLive, "Escape bricht Ziehen ab");

        // Overlay mit Chroma-Key auf der Spur
        await w.Import(new[] { green }, 2, d.P.Tracks[0].Id); Check(Cl(0).Count == 1 && Cl(3).Count >= 1, "Overlay eingefügt"); w.SeekTo(4); await Task.Delay(500); Shot(w, "03-overlay-ohne-key");
        var dlgT = w.Dispatcher.BeginInvoke(() => w.OpenChroma(d.P.Tracks[0].Id, null)); await Wait(() => w.OwnedWindows.Count > 0); await Task.Delay(500);
        if (w.OwnedWindows.Count > 0) { var cd = (ChromaDialog)w.OwnedWindows[0]; Shot(cd, "04-chroma-dialog"); Check(cd.Key.G > 150 && cd.Key.R < 60, "Schlüsselfarbe automatisch erkannt"); cd.DialogResult = true; }
        await dlgT; Check(d.P.Tracks[0].Key.Enabled && !d.IsLive, "Chroma-Key auf Spur aktiv"); await Task.Delay(500);
        var im = w.CurrentImage!; var px1 = new byte[4]; im.CopyPixels(new(im.PixelWidth / 12, im.PixelHeight / 5, 1, 1), px1, 4, 0); Check(px1[0] > 180 && px1[1] < 210, $"Vorschau zeigt Himmel durch den Greenscreen (BGR {px1[0]},{px1[1]},{px1[2]})");
        t.Down(At(4, 0)); t.Up(At(4, 0)); w.ShowInspector(); w.SeekTo(4); await Task.Delay(900); Shot(w, "05-key-und-inspector");

        // Zuschneiden
        int vid = Cl(1)[0].Id; var cr = w.Dispatcher.BeginInvoke(() => w.OpenCrop(vid)); await Wait(() => w.OwnedWindows.Count > 0); await Task.Delay(400);
        if (w.OwnedWindows.Count > 0) { var k = (CropDialog)w.OwnedWindows[0]; k.Grab(new(0, 0)); k.DragTo(new(200, 100)); Shot(k, "06-crop"); var r = k.Current(); Check(r.Left > .15 && r.Top > .1, $"Rahmen gezogen ({r.Left:0.00}/{r.Top:0.00})"); k.DialogResult = false; }
        await cr;

        // Wiedergabe: Takt, Ton, Bildaussetzer
        w.SeekTo(0); await Task.Delay(300); int drop0 = w.Player.Dropped; w.HandleKey(Key.Space, 0); await Wait(() => w.Player.Playing); await Wait(() => w.Player.Position > .2); var sw = System.Diagnostics.Stopwatch.StartNew(); double p0 = w.Player.Position; float lv = 0; for (int i = 0; i < 100; i++) { await Task.Delay(50); lv = Math.Max(lv, w.Player.LevelL); if (i == 60) { Shot(w, "07-wiedergabe"); } }
        double el = sw.Elapsed.TotalSeconds, adv = w.Player.Position - p0; Console.WriteLine($"        Wiedergabe: {adv:0.00}s in {el:0.00}s, ausgelassen {w.Player.Dropped - drop0}, Pegel {lv:0.00}, Ton: {w.Player.AudioError ?? "ok"}"); Check(Math.Abs(adv - el) < .15, "Wiedergabe läuft in Echtzeit"); Check(w.Player.Dropped - drop0 < 15, "Kaum ausgelassene Bilder"); Check(lv > .1, "Pegelanzeige bekommt Ton");
        w.HandleKey(Key.Space, 0); await Wait(() => !w.Player.Playing); Check(!w.Player.Playing, "Pause");
        // Ende der Timeline
        w.SeekTo(d.P.Length - .4); w.PlayPause(); await Task.Delay(1500); Check(!w.Player.Playing && Math.Abs(t.Cursor - d.P.Length) < .1, "Stoppt am Ende");

        // Gruppe über Spuren hinweg: Overlay (Spur 0) + erster Clip (Spur 1) samt Ton
        {
            var before = d.P.ToJson(); w.SetSnap(false); t.ZoomAll();
            var o = Cl(0)[0]; var b0 = Cl(1)[0]; double os = o.Start, bs = b0.Start; int n = d.P.Tracks.Count;
            t.Down(At(4, 0)); t.Up(At(4, 0)); t.Down(At(1, 1), ModifierKeys.Control); t.Up(At(1, 1)); w.HandleKey(Key.G, 0);
            Check(d.P.Find(o.Id)!.Group == d.P.Find(b0.Id)!.Group && d.P.IsCustomGroup(d.P.Find(o.Id)!.Group), "G gruppiert Clips verschiedener Spuren");
            d.Select(Array.Empty<int>()); Drag(At(4, 0), At(7, 0)); double m1 = d.P.Find(o.Id)!.Start - os, m2 = d.P.Find(b0.Id)!.Start - bs; Check(m1 > 2.5 && Math.Abs(m1 - m2) < 1e-6, $"Gruppe wandert gemeinsam ({m1:0.00}s / {m2:0.00}s)");
            Drag(At(4, 1), At(4, 0)); Check(d.P.Tracks.Count == n + 1 && d.P.Tracks[0].Clips.Any(c => c.Id == o.Id) && d.P.Tracks[1].Clips.Any(c => c.Id == b0.Id), "Gruppe eine Spur höher, fehlende Spur entsteht"); await Task.Delay(500); Shot(w, "13-gruppe");
            d.Undo(); Check(d.P.Tracks.Count == n, "Rückgängig entfernt auch die neue Spur");
            double s1 = d.P.Find(b0.Id)!.Start, s2 = d.P.Find(o.Id)!.Start; var g1 = At(s2 + 1, 0); t.Down(g1, ModifierKeys.Alt); t.Move(g1 + new Vector(30, 0)); t.Move(g1 + new Vector(60, 0)); t.Up(g1 + new Vector(60, 0)); Check(d.P.Find(o.Id)!.Start > s2 && d.P.Find(b0.Id)!.Start == s1, "Alt+Ziehen bewegt nur den einzelnen Clip"); d.Undo();
            t.Down(At(s2 + 1, 0)); t.Up(At(s2 + 1, 0)); w.HandleKey(Key.U, 0); Check(d.P.Find(o.Id)!.Group != d.P.Find(b0.Id)!.Group && d.P.Find(b0.Id)!.Group != 0, "U löst die Gruppe, Bild+Ton bleiben zusammen");
            d.Select(Array.Empty<int>()); Drag(At(s2 + 1, 0), At(s2 + 1, 0, -60)); Check(d.P.Tracks.Count == n + 1 && d.P.Tracks[0].Clips.Any(c => c.Id == o.Id), "Nach oben hinausziehen legt Videospur an"); d.Undo();
            while (d.P.ToJson() != before && d.UndoLabel != null) d.Undo(); Check(d.P.ToJson() == before, "Alles rückgängig"); w.SetSnap(true);
        }

        // Speichern und Laden
        var pf = Path.Combine(dir, "Test.sevideo"); d.P.LastFolder = w.Explorer.Folder; string js = d.P.ToJson(); d.P.LastFolder = null; /* den Ordner trägt erst das Speichern ein */ Check(w.SaveTo(pf) && !d.Dirty, "Gespeichert"); w.Load(pf); Check(d.P.ToJson() == js, "Geladenes Projekt ist identisch");

        // Export über den Dialog
        var ed = new ExportDialog(w, d.P.Clone(), "Ergebnis", dir); ed.Left = -4000; ed.WindowStartupLocation = WindowStartupLocation.Manual; ed.Show(); await Task.Delay(2500); Shot(ed, "08-export");
        string e1 = ed.Estimate; int kb = int.Parse(ed.KbpsBox.Text); ed.KbpsBox.Text = (kb * 2).ToString(); string e2 = ed.Estimate; ed.WidthBox.Text = "640"; ed.HeightBox.Text = "360"; Check(e1.StartsWith("etwa ") && e2 != e1 && ed.KbpsBox.Text == (kb * 2).ToString(), $"Dateigröße folgt der Bitrate, eigene Bitrate bleibt ({kb} kBit/s: {e1}, doppelt: {e2})");
        ed.ModeBox.SelectedIndex = 1; Check(ed.Estimate.Contains("erst beim Rendern"), "Konstante Qualität: Größe offen"); Shot(ed, "08b-export-qualitaet"); ed.ModeBox.SelectedIndex = 0; ed.KbpsBox.Text = "abc"; Check(ed.Estimate == "–", "Ungültige Bitrate zeigt keine Größe"); ed.KbpsBox.Text = kb.ToString();
        ed.GetType().GetMethod("Accept", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(ed, null); await Task.Delay(700); Shot(ed, "09-export-laeuft"); await ed.Running!; Shot(ed, "10-export-fertig"); var mp4 = Path.Combine(dir, "Ergebnis.mp4"); Console.WriteLine("        " + ed.Message); Check(File.Exists(mp4) && Math.Abs(MediaProbe.Probe(mp4).Duration - d.P.Length) < .15, "MP4 exportiert, Länge stimmt"); File.Copy(mp4, Path.Combine(Out, "Ergebnis.mp4"), true);
        ed.Mp3.IsChecked = true; ed.GetType().GetMethod("Accept", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(ed, null); await ed.Running!; Check(File.Exists(Path.Combine(dir, "Ergebnis.mp3")), "MP3 exportiert"); ed.Close();
        var pd = new ProjectDialog(w, d.P) { Left = -4000, WindowStartupLocation = WindowStartupLocation.Manual }; pd.Show(); await Task.Delay(300); Shot(pd, "11-projekt"); pd.Close();
        w.SeekTo(4); t.Down(At(20, 3, 30)); t.Up(At(20, 3, 30)); await Task.Delay(400); Shot(w, "12-ton-inspector");
        await Task.Run(() => { w.Player.Dispose(); }); GC.Collect(); GC.WaitForPendingFinalizers(); try { Directory.Delete(dir, true); } catch (IOException) { }
    }
}
