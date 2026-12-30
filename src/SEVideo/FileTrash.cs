using System.IO;
using System.Runtime.InteropServices;

namespace SEVideo;

/// <summary>Löscht Dateien über den Papierkorb oder, wo es keinen gibt, endgültig.</summary>
static class FileTrash
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Op { public nint Hwnd; public uint Func; public string From; public string? To; public ushort Flags; public int Aborted; public nint Map; public string? Title; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref Op op);

    /// <summary>Nur fest eingebaute Laufwerke haben verlässlich einen Papierkorb, Netzlaufwerke und USB-Sticks nicht.</summary>
    public static bool HasBin(string path)
    {
        try { var r = Path.GetPathRoot(Path.GetFullPath(path)); return r != null && !r.StartsWith(@"\\") && new DriveInfo(r).DriveType == DriveType.Fixed; }
        catch (Exception e) when (e is ArgumentException or IOException) { return false; }
    }

    /// <summary>null bei Erfolg, sonst der Grund.</summary>
    public static string? Delete(string path, bool forever, nint owner)
    {
        string? err = null;
        for (int i = 0; i < 6 && File.Exists(path); i++)
        {
            if (i > 0) Thread.Sleep(250); // vielleicht liest gerade noch jemand
            if (forever)
                try { File.Delete(path); err = null; }
                catch (IOException) { err = "wird gerade von einem anderen Programm benutzt"; }
                catch (UnauthorizedAccessException) { return "keine Berechtigung oder schreibgeschützt"; }
            else
            {
                // Löschen, über den Papierkorb, still; fragt nur nach, falls es doch endgültig wäre
                var op = new Op { Hwnd = owner, Func = 3, From = path + "\0", Flags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000 };
                int r = SHFileOperation(ref op); if (op.Aborted != 0 && File.Exists(path)) return "abgebrochen"; err = r == 0 ? null : r is 32 or 0x20 ? "wird gerade von einem anderen Programm benutzt" : $"Windows meldet Fehler {r}";
            }
        }
        return File.Exists(path) ? err ?? "ließ sich nicht löschen" : null;
    }
}
