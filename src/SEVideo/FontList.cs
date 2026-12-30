using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace SEVideo;

/// <summary>Schriftauswahl: jeder Name steht in seiner eigenen Schrift. Symbolschriften ohne Buchstaben bleiben lesbar.</summary>
public sealed class FontList : IValueConverter
{
    static readonly FontFamily Plain = new("Segoe UI");
    static readonly Dictionary<string, FontFamily> Cache = new();

    public static FontFamily Face(string name)
    {
        if (Cache.TryGetValue(name, out var f)) return f;
        f = Plain;
        try
        {
            var own = new FontFamily(name);
            if (new Typeface(own, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var g) && !g.Symbol && name.All(c => c == ' ' || g.CharacterToGlyphMap.ContainsKey(c))) f = own;
        }
        catch (Exception) { } // beschädigte Schriftdatei: Name in der normalen Schrift zeigen
        return Cache[name] = f;
    }

    public static ComboBox Create()
    {
        var t = new FrameworkElementFactory(typeof(TextBlock));
        t.SetBinding(TextBlock.TextProperty, new Binding()); t.SetBinding(TextBlock.FontFamilyProperty, new Binding { Converter = new FontList() });
        t.SetValue(TextBlock.FontSizeProperty, 15.0); t.SetValue(FrameworkElement.HeightProperty, 21.0); t.SetValue(UIElement.ClipToBoundsProperty, true);
        t.SetValue(TextBlock.LineHeightProperty, 20.0); t.SetValue(TextBlock.LineStackingStrategyProperty, LineStackingStrategy.BlockLineHeight);
        var cb = new ComboBox { ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(f => f).ToList(), Height = 27, Focusable = false, ItemTemplate = new DataTemplate { VisualTree = t } };
        // nur sichtbare Zeilen aufbauen, sonst lädt das Öffnen alle Schriften auf einmal
        cb.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        return cb;
    }

    public object Convert(object value, Type type, object parameter, CultureInfo culture) => value is string s ? Face(s) : Plain;
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => Binding.DoNothing;
}
