using SEVideo.Core;

namespace SEVideo.Tests;

public class EditTests
{
    static readonly MediaInfo Av = new() { Path = @"C:\x\av.mp4", Duration = 10, HasVideo = true, HasAudio = true, Width = 640, Height = 360 };
    static readonly MediaInfo Song = new() { Path = @"C:\x\song.mp3", Duration = 60, HasAudio = true };

    static (Project p, Clip v, Clip a) One(double at = 0)
    {
        var p = Project.CreateDefault();
        var l = p.InsertMedia(Av, at, null);
        return (p, l[0], l[1]);
    }

    [Fact]
    public void Import_verknuepft_Bild_und_Ton_auf_getrennten_Spuren()
    {
        var (p, v, a) = One();
        Assert.Equal(v.Group, a.Group); Assert.NotEqual(0, v.Group);
        Assert.Equal("Video", p.TrackOf(v.Id)!.Name); Assert.Equal("Ton", p.TrackOf(a.Id)!.Name);
        p.InsertMedia(Song, 0, null);
        Assert.Equal(3, p.AllClips.Count());
    }

    static (Project p, Clip v1, Clip a1, Clip v2, Clip a2) Grouped()
    {
        var (p, v1, a1) = One(); var top = p.AddTrack(TrackKind.Video);
        var l = p.InsertMedia(new() { Path = @"C:\x\zwei.mp4", Duration = 10, HasVideo = true, HasAudio = true, Width = 640, Height = 360 }, 3, top);
        p.Group(new() { v1.Id, a1.Id, l[0].Id, l[1].Id });
        return (p, v1, a1, l[0], l[1]);
    }

    [Fact]
    public void Gruppe_ueber_Spuren_wandert_gemeinsam_und_legt_fehlende_Spur_an()
    {
        var (p, v1, a1, v2, a2) = Grouped(); var ids = p.WithGroups(new[] { a1.Id }); Assert.Equal(4, ids.Count);
        var t2 = p.TrackOf(v2.Id); var under = p.Tracks[1]; p.Tracks.Remove(under); var t1 = p.TrackOf(v1.Id); var ta = p.TrackOf(a1.Id);
        p.Move(ids, 2, -1, TrackKind.Video, false); Assert.Same(t1, p.TrackOf(v1.Id)); // ohne addTracks: Block bleibt stehen
        p.Move(ids, 0, -1, TrackKind.Video, false, true);
        Assert.Same(t2, p.TrackOf(v1.Id)); Assert.Same(p.Tracks[0], p.TrackOf(v2.Id)); Assert.NotSame(t2, p.Tracks[0]); Assert.Same(ta, p.TrackOf(a1.Id));
        Assert.Equal(2, v1.Start, 6); Assert.Equal(2, a1.Start, 6); Assert.Equal(5, v2.Start, 6); Assert.Equal(5, a2.Start, 6);
        int n = p.Tracks.Count; p.Move(new() { a2.Id }, 0, 1, TrackKind.Audio, false, true); Assert.Equal(n + 1, p.Tracks.Count); Assert.Same(p.Tracks[^1], p.TrackOf(a2.Id));
    }

    [Fact]
    public void Loesen_erhaelt_Bild_Ton_Paare_erst_zweites_Loesen_trennt_sie()
    {
        var (p, v1, a1, v2, a2) = Grouped(); Assert.True(p.IsCustomGroup(v1.Group)); Assert.Equal(new[] { v1, a1 }, p.Partners(v1));
        p.Ungroup(p.WithGroups(new[] { v1.Id }));
        Assert.Equal(v1.Group, a1.Group); Assert.Equal(v2.Group, a2.Group); Assert.NotEqual(v1.Group, v2.Group); Assert.False(p.IsCustomGroup(v1.Group));
        p.Ungroup(p.WithGroups(new[] { v1.Id })); Assert.Equal(0, v1.Group); Assert.Equal(0, a1.Group); Assert.NotEqual(0, v2.Group);
    }

    [Fact]
    public void Trennen_und_Ueberblenden_innerhalb_einer_Gruppe()
    {
        var (p, v1, a1, v2, a2) = Grouped();
        var right = p.Split(2, new[] { v1.Id, a1.Id, v2.Id, a2.Id }); // v2/a2 beginnen erst bei 3
        Assert.Equal(p.Find(right[0])!.Group, v2.Group); Assert.NotEqual(v1.Group, v2.Group);
        p.Group(p.AllClips.Select(c => c.Id).ToHashSet());
        Assert.True(p.Crossfade(v1.Id, right.First(i => p.TrackOf(i)!.Kind == TrackKind.Video), 1));
        Assert.Single(Project.Crossfades(p.TrackOf(v1.Id)!)); Assert.Single(Project.Crossfades(p.TrackOf(a1.Id)!));
    }

    [Fact]
    public void S_trennt_Bild_und_Ton_und_bildet_neue_Gruppen()
    {
        var (p, v, a) = One(2); v.FadeIn = 1; v.FadeOut = 1;
        var right = p.Split(5.013, Array.Empty<int>());
        Assert.Equal(2, right.Count);
        var r = p.Find(right[0])!;
        Assert.Equal(5, r.Start, 6); Assert.Equal(3, r.Offset, 6); Assert.Equal(12, r.End, 6);
        Assert.Equal(3, v.Duration, 6); Assert.Equal(0, v.FadeOut); Assert.Equal(1, v.FadeIn); Assert.Equal(0, r.FadeIn); Assert.Equal(1, r.FadeOut);
        Assert.NotEqual(v.Group, r.Group); Assert.Equal(r.Group, p.Find(right[1])!.Group);
        Assert.Empty(p.Split(5, Array.Empty<int>())); // an einer Kante gibt es nichts zu trennen
    }

    [Fact]
    public void Trennen_nur_der_Auswahl()
    {
        var (p, v, a) = One(); var s = p.InsertMedia(Song, 0, null)[0];
        Assert.Single(p.Split(4, new[] { s.Id })); Assert.Equal(10, v.Duration, 6);
    }

    [Fact]
    public void Ungroup_loest_Ton_vom_Bild()
    {
        var (p, v, a) = One(); p.Ungroup(p.WithGroups(new[] { v.Id }));
        p.Move(p.WithGroups(new[] { a.Id }), 3, 0, TrackKind.Audio, false);
        Assert.Equal(0, v.Start); Assert.Equal(3, a.Start, 6);
    }

    [Fact]
    public void Verschieben_begrenzt_auf_Null_und_wechselt_nur_passende_Spuren()
    {
        var (p, v, a) = One(1);
        p.Move(p.WithGroups(new[] { v.Id }), -5, -1, TrackKind.Video, false);
        Assert.Equal(0, v.Start); Assert.Equal(0, a.Start); Assert.Equal("Überlagerung", p.TrackOf(v.Id)!.Name); Assert.Equal("Ton", p.TrackOf(a.Id)!.Name);
        p.Move(new() { v.Id }, 0, -9, TrackKind.Video, false); Assert.Equal("Überlagerung", p.TrackOf(v.Id)!.Name);
    }

    [Fact]
    public void Nachruecken_beim_Verschieben_Kuerzen_und_Loeschen()
    {
        var (p, v, a) = One(); p.Split(3, Array.Empty<int>()); p.Split(6, Array.Empty<int>());
        var vs = p.TrackOf(v.Id)!.Clips.OrderBy(c => c.Start).ToList();
        p.Move(p.WithGroups(new[] { vs[1].Id }), 2, 0, TrackKind.Video, true);
        Assert.Equal(new[] { 0.0, 5, 8 }, vs.Select(c => Math.Round(c.Start, 4)));
        p.TrimEnd(vs[1].Id, p.WithGroups(new[] { vs[1].Id }), 7, true);
        Assert.Equal(7, vs[2].Start, 6); Assert.Equal(2, vs[1].Duration, 6);
        p.Delete(p.WithGroups(new[] { vs[1].Id }), true);
        Assert.Equal(5, vs[2].Start, 6); Assert.Equal(4, p.AllClips.Count());
        Assert.All(p.Tracks[2].Clips.OrderBy(c => c.Start).Zip(p.Tracks[1].Clips.OrderBy(c => c.Start)), z => Assert.Equal(z.First.Start, z.Second.Start, 6));
    }

    [Fact]
    public void Trimmen_bleibt_im_Quellmaterial()
    {
        var (p, v, a) = One(5); var ids = p.WithGroups(new[] { v.Id });
        p.TrimEnd(v.Id, ids, 30, false); Assert.Equal(15, v.End, 6);
        p.TrimStart(v.Id, ids, 7); Assert.Equal(2, v.Offset, 6); Assert.Equal(7, a.Start, 6); Assert.Equal(15, a.End, 6);
        p.TrimStart(v.Id, ids, 0); Assert.Equal(5, v.Start, 6); Assert.Equal(0, v.Offset, 6);
        p.TrimEnd(v.Id, ids, -3, false); Assert.Equal(p.Frame, v.Duration, 6);
    }

    [Fact]
    public void Ueberblendung_nutzt_Reserven_ohne_Verschieben()
    {
        var (p, v, a) = One(); p.Split(5, Array.Empty<int>());
        var r = p.TrackOf(v.Id)!.Clips.Single(c => c != v);
        Assert.True(p.Crossfade(v.Id, r.Id, 1));
        var x = Project.Crossfades(p.TrackOf(v.Id)!).Single();
        Assert.Equal(1, x.To - x.From, 6); Assert.Equal(10, r.End, 6);
        Assert.Single(Project.Crossfades(p.TrackOf(a.Id)!));
        Assert.Equal(r.Start, r.Offset, 6); // Quelle bleibt zeitlich ausgerichtet
    }

    [Fact]
    public void Ueberblendung_ohne_Reserven_rueckt_nach_vorn()
    {
        var (p, v, a) = One(); var l = p.InsertMedia(new() { Path = @"C:\x\b.mp4", Duration = 8, HasVideo = true, HasAudio = true, Width = 640, Height = 360 }, 10, null);
        Assert.True(p.Crossfade(v.Id, l[0].Id, 1));
        Assert.Equal(9, l[0].Start, 6); Assert.Equal(9, l[1].Start, 6); Assert.Equal(17, l[0].End, 6);
    }

    [Fact]
    public void Ntsc_bleibt_auf_dem_Frameraster_und_Json_ist_verlustfrei()
    {
        var (p, v, a) = One(); p.SetSettings(new() { Width = 1280, Height = 720, FpsNum = 30000, FpsDen = 1001 });
        for (int i = 1; i < 9; i++) p.Split(i * 1.0371, Array.Empty<int>());
        Assert.All(p.AllClips, c => { Assert.Equal(p.Quant(c.Start), c.Start, 9); Assert.Equal(p.Quant(c.End), c.End, 9); });
        var l = p.TrackOf(v.Id)!.Clips.OrderBy(c => c.Start).ToList();
        for (int i = 1; i < l.Count; i++) Assert.Equal(l[i - 1].End, l[i].Start, 9);
        v.Key.Enabled = true; v.Video.Blur = 7;
        Assert.Equal(p.ToJson(), Project.FromJson(p.ToJson()).ToJson());
    }
}
