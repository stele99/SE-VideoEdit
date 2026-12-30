using SEVideo.Core;

namespace SEVideo.Tests;

public sealed class RecoveryTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("sevideo-rec-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);
    static Project P(double at = 0) { var p = Project.CreateDefault(); p.InsertMedia(new() { Path = @"C:\x\ä v.mp4", Duration = 10, HasVideo = true, HasAudio = true, Width = 640, Height = 360 }, at, null); return p; }

    [Fact]
    public void Verwaiste_Sicherung_kommt_identisch_zurueck()
    {
        var p = P(3);
        using (var r = new Recovery(_dir)) { r.Write(P(), null); r.Write(p, @"D:\Filme\Urlaub.sevideo"); }
        var b = Assert.Single(new Recovery(_dir).FindOrphans());
        Assert.Equal(p.ToJson(), b.Project.ToJson()); Assert.Equal(@"D:\Filme\Urlaub.sevideo", b.OriginalPath);
        Assert.True((DateTime.Now - b.Time).Duration() < TimeSpan.FromMinutes(1));
        Recovery.Discard(b); Assert.Empty(new Recovery(_dir).FindOrphans());
    }

    [Fact]
    public void Laufendes_zweites_Fenster_bleibt_unberuehrt()
    {
        using var a = new Recovery(_dir); a.Write(P(), null);
        using var b = new Recovery(_dir); Assert.Empty(b.FindOrphans());
        b.Write(P(5), null); b.Drop(); Assert.True(File.Exists(a.FilePath));
    }

    [Fact]
    public void Nach_Speichern_wird_nichts_angeboten()
    {
        using (var r = new Recovery(_dir)) { r.Write(P(), null); r.Drop(); }
        Assert.Empty(new Recovery(_dir).FindOrphans()); Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Defekte_Sicherung_stoert_die_gute_nicht()
    {
        foreach (var (n, s) in new[] { ("a", ""), ("b", "{\"Project\":"), ("c", "{}"), ("d", "[1]"), ("e", "\0\0\0") }) File.WriteAllText(Path.Combine(_dir, n + ".sicherung"), s);
        using (var r = new Recovery(_dir)) r.Write(P(), null);
        Assert.Single(new Recovery(_dir).FindOrphans()); Assert.Equal(5, Directory.GetFiles(_dir, "*.defekt").Length);
    }
}
