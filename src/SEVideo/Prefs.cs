using System.IO;
using System.Text.Json;

namespace SEVideo;

/// <summary>Was SEVideo sich über das Beenden hinaus merkt: Schalter unter der Timeline und Export-Ordner.</summary>
public sealed class Prefs
{
    public bool Snap { get; set; } = true;
    public bool Ripple { get; set; }
    public bool Groups { get; set; } = true;
    public bool Loop { get; set; }
    public string? ExportDir { get; set; }
    /// <summary>Zuletzt gewählter Reiter in „Clip und Effekte“.</summary>
    public string Tab { get; set; } = "";

    static string File_ => Path.Combine(App.DataDir, "einstellungen.json");
    public static Prefs Current { get; private set; } = Read();
    internal static Prefs Read()
    {
        try { return JsonSerializer.Deserialize<Prefs>(File.ReadAllText(File_)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    internal static void Reload() => Current = Read();

    public static void Change(Action<Prefs> set)
    {
        string before = JsonSerializer.Serialize(Current); set(Current); string now = JsonSerializer.Serialize(Current); if (now == before) return;
        try { Directory.CreateDirectory(App.DataDir); File.WriteAllText(File_, now); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Gemerkter Export-Ordner, solange es ihn noch gibt. Ein abgeschaltetes Netzlaufwerk darf den Dialog nicht aufhalten.</summary>
    public static string ExportFolder(string fallback)
    {
        if (Current.ExportDir is not { Length: > 0 } d) return fallback;
        var t = Task.Run(() => Directory.Exists(d)); return t.Wait(1500) && t.Result ? d : fallback;
    }
}
