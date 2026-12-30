using System.Text.Json;
using System.Text.Json.Nodes;

namespace SEVideo.Core;

/// <summary>
/// Automatische Sicherung für den Absturzfall. Jedes Programmfenster hat eine eigene Sicherung und hält dazu eine
/// Sperrdatei offen. Nach einem Absturz gibt Windows die Sperre frei – daran sind verwaiste Sicherungen erkennbar,
/// ohne die eines noch laufenden Fensters anzufassen.
/// </summary>
public sealed class Recovery : IDisposable
{
    public sealed record Backup(string File, Project Project, string? OriginalPath, DateTime Time);

    readonly string _dir, _id = Guid.NewGuid().ToString("N");
    readonly object _gate = new();
    FileStream? _lock;

    public Recovery(string dir) => _dir = dir;
    public string FilePath => Path.Combine(_dir, _id + ".sicherung");
    static string LockOf(string file) => Path.ChangeExtension(file, ".sperre");

    static FileStream? TryLock(string file)
    {
        try { return new FileStream(LockOf(file), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Write(Project p, string? originalPath)
    {
        var json = new JsonObject { ["OriginalPath"] = originalPath, ["Time"] = DateTime.Now, ["Project"] = JsonNode.Parse(p.ToJson()) }.ToJsonString();
        lock (_gate)
        {
            Directory.CreateDirectory(_dir);
            _lock ??= TryLock(FilePath) ?? throw new IOException("Sperrdatei der Sicherung kann nicht angelegt werden");
            // erst vollständig auf den Datenträger, dann umbenennen: die vorige Sicherung bleibt bis zuletzt gültig
            var tmp = FilePath + ".tmp";
            using (var s = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) { s.Write(System.Text.Encoding.UTF8.GetBytes(json)); s.Flush(true); }
            File.Move(tmp, FilePath, true);
        }
    }

    /// <summary>Eigene Sicherung entfernen (gespeichert oder bewusst verworfen).</summary>
    public void Drop() { lock (_gate) TryDelete(FilePath); }

    /// <summary>Sicherungen abgestürzter Fenster, neueste zuerst. Unlesbare werden als .defekt beiseitegelegt.</summary>
    public List<Backup> FindOrphans()
    {
        var found = new List<Backup>();
        if (!Directory.Exists(_dir)) return found;
        foreach (var f in Directory.GetFiles(_dir, "*.sicherung"))
        {
            using var l = TryLock(f);
            if (l == null) continue; // gehört einem laufenden Fenster
            try
            {
                var n = JsonNode.Parse(File.ReadAllText(f)) ?? throw new InvalidDataException("Leere Sicherung");
                var p = n["Project"] ?? throw new InvalidDataException("Sicherung ohne Projekt");
                found.Add(new(f, Project.FromJson(p.ToJsonString()), (string?)n["OriginalPath"], (DateTime)n["Time"]!));
            }
            catch (Exception e) when (e is JsonException or InvalidDataException or InvalidOperationException or FormatException or ArgumentNullException)
            {
                try { File.Move(f, Path.ChangeExtension(f, ".defekt"), true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found.OrderByDescending(b => b.Time).ToList();
    }

    public static void Discard(Backup b) => TryDelete(b.File);
    static void TryDelete(string f) { try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    /// <summary>Gibt nur die Sperre frei; eine noch vorhandene Sicherung wird beim nächsten Start angeboten.</summary>
    public void Dispose() { lock (_gate) { _lock?.Dispose(); _lock = null; } }
}
