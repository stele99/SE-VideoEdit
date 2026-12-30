using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SEVideo.Core;

namespace SEVideo;

/// <summary>Spurkopf links: Name, Stumm/Solo, Pegel, Panorama, Chroma-Key.</summary>
sealed class TrackHeader : Border
{
    readonly Timeline _t; public int TrackId { get; } readonly TrackKind _kind;
    readonly TextBlock _name = new() { Foreground = Brushes.White, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _lvl = Val(), _pan = Val();
    readonly Slider _s, _p;
    readonly ToggleButton _m, _so, _key; bool _busy;
    static TextBlock Val() => new() { Foreground = Timeline.B("#DDDDDD"), FontSize = 11, Width = 50, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

    public TrackHeader(Timeline t, int id, TrackKind kind, int number)
    {
        _t = t; TrackId = id; _kind = kind; bool video = kind == TrackKind.Video;
        Background = Timeline.B("#2B2B2B"); BorderBrush = Timeline.B("#111111"); BorderThickness = new(0, 0, 0, 1); ClipToBounds = true;
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = new(20) }); g.ColumnDefinitions.Add(new());
        var strip = new Border { Background = Timeline.B(video ? "#6C63A0" : "#C08290"), Child = new TextBlock { Text = number.ToString(), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        g.Children.Add(strip);
        var st = new StackPanel { Margin = new(6, 3, 6, 0) }; Grid.SetColumn(st, 1); g.Children.Add(st);

        ToggleButton Tog(string c, string tip, Action<Track, bool> set)
        {
            var b = new ToggleButton { Content = c, ToolTip = tip, FontFamily = new("Segoe UI"), FontSize = 12, FontWeight = FontWeights.SemiBold, Height = 19, MinWidth = 21 };
            b.Click += (_, _) => { bool on = b.IsChecked == true; t.Doc.Edit(tip, p => set(p.Tracks.First(x => x.Id == id), on)); };
            return b;
        }
        _m = Tog("M", "Spur stumm/ausblenden", (x, on) => x.Mute = on); _so = Tog("S", "Solo: nur diese Spur", (x, on) => x.Solo = on);
        _key = new() { Content = "Key", ToolTip = "Chroma-Key: eine Farbe dieser Spur transparent machen", FontFamily = new("Segoe UI"), FontSize = 11, Height = 19, Padding = new(5, 0, 5, 0), Visibility = video ? Visibility.Visible : Visibility.Collapsed };
        _key.Click += (_, _) => { Refresh(); t.Win.OpenChroma(id, null); };
        var top = new DockPanel { Height = 21 };
        foreach (var b in new[] { _so, _m, _key }) { DockPanel.SetDock(b, Dock.Right); top.Children.Add(b); }
        top.Children.Add(_name); st.Children.Add(top);
        _name.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Rename(); };
        _name.ToolTip = "Doppelklick: umbenennen";

        (Slider, DockPanel) Row(string label, TextBlock val, double min, double max, double def, string undo, Action<Track, double> set)
        {
            var s = new Slider { Minimum = min, Maximum = max, ToolTip = "Doppelklick: zurücksetzen" };
            s.ValueChanged += (_, e) => { if (!_busy) t.Doc.Edit(undo, p => set(p.Tracks.First(x => x.Id == id), e.NewValue), undo + id); };
            s.PreviewMouseDoubleClick += (_, e) => { s.Value = def; e.Handled = true; };
            var d = new DockPanel { Height = 19 };
            d.Children.Add(new TextBlock { Text = label, Foreground = Timeline.B("#BBBBBB"), FontSize = 11, Width = 55, VerticalAlignment = VerticalAlignment.Center });
            d.Children.Add(val); d.Children.Add(s); s.Margin = new(4, 0, 0, 0);
            return (s, d);
        }
        DockPanel r1, r2;
        if (video) { (_s, r1) = Row("Pegel:", _lvl, 0, 100, 100, "Spurdeckkraft", (x, v) => x.Opacity = Math.Round(v)); (_p, r2) = (new Slider(), new DockPanel()); }
        else
        {
            (_s, r1) = Row("Lautst.:", _lvl, -60, 12, 0, "Spurlautstärke", (x, v) => x.VolumeDb = Math.Abs(v) < .7 ? 0 : Math.Round(v, 1));
            (_p, r2) = Row("Panorama:", _pan, -100, 100, 0, "Spurpanorama", (x, v) => x.Pan = Math.Abs(v) < 6 ? 0 : Math.Round(v));
        }
        st.Children.Add(r1); st.Children.Add(r2);

        var grip = new Thumb { Height = 5, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNS, Opacity = 0 }; Grid.SetColumnSpan(grip, 2);
        grip.DragDelta += (_, e) => { var tr = t.P.Tracks.First(x => x.Id == id); t.SetHeight(tr, t.HeightOf(tr) + e.VerticalChange); };
        g.Children.Add(grip); Child = g;
        ContextMenu = new(); ContextMenuOpening += (_, _) => ContextMenu = t.Win.TrackMenu(id);
        PreviewMouseRightButtonDown += (_, _) => ContextMenu = t.Win.TrackMenu(id);
    }

    public void Rename()
    {
        var tr = _t.P.Tracks.First(x => x.Id == TrackId);
        var s = Dialogs.Prompt(_t.Win, "Spur umbenennen", "Name:", tr.Name);
        if (!string.IsNullOrWhiteSpace(s)) _t.Doc.Edit("Spur umbenennen", p => p.Tracks.First(x => x.Id == TrackId).Name = s.Trim());
    }

    public void Refresh()
    {
        var x = _t.P.Tracks.FirstOrDefault(x => x.Id == TrackId); if (x == null) return;
        _busy = true;
        Height = _t.HeightOf(x); _name.Text = x.Name; _m.IsChecked = x.Mute; _so.IsChecked = x.Solo; _key.IsChecked = x.Key.Enabled;
        if (_kind == TrackKind.Video) { _s.Value = x.Opacity; _lvl.Text = $"{x.Opacity:0} %"; }
        else { _s.Value = x.VolumeDb; _lvl.Text = Fmt.Db(x.VolumeDb); _p.Value = x.Pan; _pan.Text = x.Pan == 0 ? "Mitte" : x.Pan < 0 ? $"{-x.Pan:0} % L" : $"{x.Pan:0} % R"; }
        _busy = false;
    }
}
