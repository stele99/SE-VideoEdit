using System.IO;
using System.Windows;
using System.Windows.Controls;
using SEVideo.Core;

namespace SEVideo;

/// <summary>Auto-Sound: hört das ganze Projekt durch und stellt danach alle Lautstärken ein.</summary>
public sealed class AutoSoundDialog : DialogBase
{
    static ComboBox Box(int i, params string[] s) => new() { Width = 210, ItemsSource = s, SelectedIndex = i };
    readonly ComboBox _music = Box(1, "dezent", "normal", "kräftig"), _duck = Box(0, "kaum leiser (gleichmäßig)", "leicht leiser", "deutlich leiser", "stark leiser"), _lift = Box(2, "nicht anheben", "leicht anheben", "deutlich anheben"), _amb = Box(0, "leiser als die Musik", "unverändert", "stumm");
    readonly CheckBox _level = new() { Content = "Lautstärke der Clips angleichen", IsChecked = true, Margin = new(130, 3, 0, 3) }, _fit = new() { Content = "Musik bis zum Filmende fortsetzen und ausblenden", IsChecked = true, Margin = new(130, 3, 0, 3) };
    readonly ProgressBar _bar = new() { Height = 6, Margin = new(0, 12, 0, 0) }; readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 7, 0, 0), Foreground = Timeline.B("#B5B5B5") };
    readonly StackPanel _files = new(); readonly CancellationTokenSource _quit = new();
    readonly Dictionary<string, ComboBox> _roles = new();

    internal Dictionary<string, ClipAnalysis> Heard { get; } = new();
    internal Dictionary<string, ComboBox> Roles => _roles;
    internal bool Ready { get; private set; }
    internal string Info => _text.Text;
    public SoundOptions? Result { get; private set; }

    public AutoSoundDialog(Window o, Project p) : base(o, "Auto-Sound", "Anwenden")
    {
        var s = new StackPanel { Width = 470 }; Root.Children.Add(s); foreach (var c in new[] { _level, _fit }) c.Foreground = Foreground;
        s.Children.Add(Head("MUSIK UND TONDATEIEN")); s.Children.Add(_files);
        s.Children.Add(Head("ABMISCHUNG")); s.Children.Add(Line("Musik", _music)); s.Children.Add(Line("Musik bei Sprache", _duck)); s.Children.Add(Line("Sprache", _lift)); s.Children.Add(Line("Clips ohne Sprache", _amb)); s.Children.Add(_level); s.Children.Add(_fit);
        s.Children.Add(_bar); s.Children.Add(_text); Ok.IsEnabled = false;
        var src = AutoSound.Sources(p); Closed += (_, _) => _quit.Cancel(); Loaded += async (_, _) => await Listen(src);
    }

    async Task Listen(List<MediaInfo> src)
    {
        var files = src.Where(m => !m.HasVideo).ToList(); int done = 0; var bad = new List<string>(); var ct = _quit.Token;
        foreach (var m in files)
        {
            var b = Box(0, "Hintergrundmusik", "Sprecher", "nicht verändern"); b.IsEnabled = false; _roles[m.Path] = b; var l = Line(m.Name, b); ((TextBlock)l.Children[0]).TextTrimming = TextTrimming.CharacterEllipsis; l.Children[0].SetValue(WidthProperty, 250.0); l.ToolTip = m.Path; _files.Children.Add(l);
        }
        if (files.Count == 0) _files.Children.Add(new TextBlock { Text = "Noch keine Musik auf der Timeline. Es werden nur die Clips angeglichen.", Foreground = Timeline.B("#B5B5B5"), TextWrapping = TextWrapping.Wrap });
        if (src.Count == 0) { _bar.Visibility = Visibility.Collapsed; _text.Text = "Im Projekt gibt es noch keinen Ton."; return; }
        _bar.Maximum = src.Count; _text.Text = "Höre den Ton an …";
        Analyzer? ai = null;
        try
        {
            ai = await Task.Run(() => new Analyzer(), ct); using var slots = new SemaphoreSlim(2);
            await Task.WhenAll(src.Select(async m =>
            {
                await slots.WaitAsync(ct);
                try
                {
                    var a = await Task.Run(() => ai.Listen(m, ct), ct); Heard[m.Path] = a;
                    if (_roles.TryGetValue(m.Path, out var b)) { b.SelectedIndex = (int)AutoSound.Guess(m, a); b.IsEnabled = true; }
                }
                catch (Exception e) when (e is MediaException or IOException or UnauthorizedAccessException) { bad.Add(m.Name); }
                finally { slots.Release(); }
                _bar.Value = ++done; _text.Text = $"Höre den Ton an … {done} von {src.Count}";
            }));
            _text.Text = "Fertig angehört. Nach dem Anwenden kannst du jeden Clip weiter von Hand einstellen, Strg+Z nimmt alles zurück." + (bad.Count > 0 ? $"\nNicht lesbar, bleibt unverändert: {string.Join(", ", bad.Take(3))}{(bad.Count > 3 ? " …" : "")}" : "");
            _bar.Visibility = Visibility.Collapsed; Ok.IsEnabled = Ready = Heard.Count > 0;
        }
        catch (OperationCanceledException) { }
        catch (MediaException e) { _text.Text = e.Message; _bar.Visibility = Visibility.Collapsed; }
        finally { ai?.Dispose(); }
    }

    protected override void Accept()
    {
        if (!Ready) return;
        var o = new SoundOptions { MusicDb = new[] { -27.0, -23, -19 }[_music.SelectedIndex], DuckDb = new[] { -4.0, -6, -10, -18 }[_duck.SelectedIndex], LiftDb = new[] { 0.0, 3, 5 }[_lift.SelectedIndex], Ambient = (AmbientSound)_amb.SelectedIndex, Level = _level.IsChecked == true, Fit = _fit.IsChecked == true };
        foreach (var (f, b) in _roles) if (Heard.ContainsKey(f)) o.Roles[f] = (SoundRole)b.SelectedIndex;
        Result = o; if (System.Windows.Interop.ComponentDispatcher.IsThreadModal) DialogResult = true; else Close();
    }
    internal void Confirm() => Accept();
}
