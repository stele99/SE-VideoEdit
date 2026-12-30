using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SEVideo.Core;

public enum TextKind { Title, Roll, Fill }
public enum TextAnim { None, SlideUp, SlideLeft, Typewriter }

/// <summary>Erzeugter Inhalt eines Clips: Titel/Untertitel, laufender Abspann oder Farbfläche. Maße gelten für 1080 Zeilen.</summary>
public sealed class TextSpec
{
    public TextKind Kind { get; set; }
    public string Text { get; set; } = "";
    public string Font { get; set; } = "Segoe UI";
    public double Size { get; set; } = 90;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public string Color { get; set; } = "#FFFFFF";
    public double Outline { get; set; }
    public string OutlineColor { get; set; } = "#000000";
    public bool Shadow { get; set; }
    public string BoxColor { get; set; } = "#000000";
    public double BoxOpacity { get; set; }          // 0..100
    public int Align { get; set; } = 1;             // links, Mitte, rechts
    public int VAlign { get; set; } = 1;            // oben, Mitte, unten
    public double LineHeight { get; set; } = 1.25;
    public TextAnim Anim { get; set; }
    /// <summary>Abschnitt des Durchlaufs (Abspann), damit ein getrennter Clip nahtlos weiterläuft.</summary>
    public double From { get; set; }
    public double To { get; set; } = 1;
    public TextSpec Clone() => (TextSpec)MemberwiseClone();
}

/// <summary>Zeichnet Text; die Oberfläche stellt die Umsetzung bereit. Gelieferte Bilder gehören dem Zwischenspeicher.</summary>
public interface ITextRaster
{
    /// <summary>Kachel Nr. tile (je w x h) des gesetzten Textes, vormultipliziert; chars begrenzt die Zeichenzahl (-1 = alle).</summary>
    Frame? Tile(TextSpec s, int w, int h, int tile, int chars);
    /// <summary>Umriss des Textes in einem Bild der Größe w x h.</summary>
    (double X, double Y, double W, double H) Bounds(TextSpec s, int w, int h);
}

/// <summary>Untertiteldateien im SubRip-Format (.srt).</summary>
public static class Srt
{
    public sealed record Cue(double From, double To, string Text);
    static readonly Regex Time = new(@"(\d+):(\d\d):(\d\d)[,.](\d{1,3})\s*-->\s*(\d+):(\d\d):(\d\d)[,.](\d{1,3})");

    public static List<Cue> Parse(string s)
    {
        var res = new List<Cue>(); var lines = s.Replace("\r", "").Split('\n');
        static double T(Match m, int g) => int.Parse(m.Groups[g].Value) * 3600 + int.Parse(m.Groups[g + 1].Value) * 60 + int.Parse(m.Groups[g + 2].Value) + int.Parse(m.Groups[g + 3].Value.PadRight(3, '0')) / 1000.0;
        for (int i = 0; i < lines.Length; i++)
        {
            var m = Time.Match(lines[i]); if (!m.Success) continue;
            var t = new List<string>();
            while (++i < lines.Length && lines[i].Trim() != "") t.Add(Regex.Replace(lines[i], @"</?[a-zA-Z][^>]*>|\{\\[^}]*\}", "").Trim());
            double a = T(m, 1), b = T(m, 5); if (b > a && t.Count > 0) res.Add(new(a, b, string.Join("\n", t)));
        }
        return res;
    }

    public static string Write(IEnumerable<Cue> cues)
    {
        static string F(double t) { long ms = (long)Math.Round(t * 1000); return $"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00},{ms % 1000:000}"; }
        var sb = new StringBuilder(); int n = 1;
        foreach (var c in cues.OrderBy(c => c.From)) sb.Append(CultureInfo.InvariantCulture, $"{n++}\r\n{F(c.From)} --> {F(c.To)}\r\n{string.Join("\r\n", c.Text.Replace("\r", "").Split('\n').Where(l => l.Trim() != ""))}\r\n\r\n");
        return sb.ToString();
    }

    /// <summary>Liest auch ältere Dateien in Windows-Zeichenkodierung.</summary>
    public static string ReadFile(string path)
    {
        var b = File.ReadAllBytes(path);
        if (b is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(b).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(b); }
    }
}
