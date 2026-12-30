using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SEVideo.Core;

namespace SEVideo;

/// <summary>Farbfeld mit aufklappender Palette und Eingabe als #RRGGBB.</summary>
public sealed class ColorBox : Button
{
    static readonly string[] Pal = { "#FFFFFF", "#D9D9D9", "#A6A6A6", "#595959", "#262626", "#000000", "#FFE94A", "#FFC000", "#FF8A1F", "#E8412F", "#B00020", "#FF6FA8", "#C9A0E8", "#7A3FC4", "#1E3A5F", "#1E7FE0", "#3FD0FF", "#1FA39A", "#00C853", "#7CB342", "#2E6B34", "#6B4A2B", "#F3E3C3", "#00B140" };
    readonly Border _sw = new() { Width = 34, Height = 15, BorderBrush = Timeline.B("#888888"), BorderThickness = new(1) }; string _v = "";
    public event Action<string>? Picked;
    public string Value { get => _v; set { if (_v == value) return; _v = value; var (r, g, b) = PixelOps.ParseColor(value); _sw.Background = new SolidColorBrush(Color.FromRgb(r, g, b)); } }
    public ColorBox(string tip)
    {
        Content = _sw; Padding = new(4, 2, 4, 2); ToolTip = tip; Focusable = false; Height = 23; System.Windows.Automation.AutomationProperties.SetName(this, tip);
        var hex = new TextBox { Width = 84, Height = 22, Margin = new(3, 5, 3, 3) }; var grid = new UniformGrid { Columns = 6 }; var st = new StackPanel(); st.Children.Add(grid); st.Children.Add(hex);
        var pop = new Popup { PlacementTarget = this, StaysOpen = false, AllowsTransparency = true, Child = new Border { Background = Timeline.B("#2B2B2B"), BorderBrush = Timeline.B("#666666"), BorderThickness = new(1), Padding = new(5), Child = st } };
        void Take(string c) { Value = c; Picked?.Invoke(c); }
        foreach (var c in Pal) { var b = new Border { Width = 24, Height = 20, Margin = new(2), Background = Timeline.B(c), BorderBrush = Timeline.B("#777777"), BorderThickness = new(1), Cursor = Cursors.Hand }; b.MouseLeftButtonDown += (_, e) => { Take(c); pop.IsOpen = false; e.Handled = true; }; grid.Children.Add(b); }
        hex.TextChanged += (_, _) => { if (hex.IsKeyboardFocused && System.Text.RegularExpressions.Regex.IsMatch(hex.Text, "^#?[0-9A-Fa-f]{6}$")) Take("#" + hex.Text.TrimStart('#').ToUpperInvariant()); };
        hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) pop.IsOpen = false; };
        Click += (_, _) => { hex.Text = _v; pop.IsOpen = true; };
    }
}
