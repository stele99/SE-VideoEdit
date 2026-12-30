using System.Text.Json;
using System.Text.Json.Serialization;

namespace SEVideo.Core;

public enum TrackKind { Video, Audio }
public enum ScaleMode { Fit, Fill, Stretch }

public sealed class ProjectSettings
{
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public int FpsNum { get; set; } = 25;
    public int FpsDen { get; set; } = 1;
    [JsonIgnore] public double Fps => (double)FpsNum / FpsDen;
    public ProjectSettings Clone() => (ProjectSettings)MemberwiseClone();
}

public sealed class MediaInfo
{
    public string Path { get; set; } = "";
    public double Duration { get; set; }
    public bool HasVideo { get; set; }
    public bool HasAudio { get; set; }
    public bool IsImage { get; set; }
    /// <summary>Anzeigegröße (nach Drehung und Pixelseitenverhältnis).</summary>
    public int Width { get; set; }
    public int Height { get; set; }
    public int FpsNum { get; set; }
    public int FpsDen { get; set; } = 1;
    public string VideoCodec { get; set; } = "";
    public string AudioCodec { get; set; } = "";
    public int AudioRate { get; set; }
    public int AudioChannels { get; set; }
    /// <summary>Aufnahmezeit laut Datei, sonst Änderungsdatum.</summary>
    [JsonIgnore] public DateTime Taken { get; set; }
    [JsonIgnore] public string Name => System.IO.Path.GetFileName(Path);
    [JsonIgnore] public double Fps => FpsDen > 0 ? (double)FpsNum / FpsDen : 0;
}

/// <summary>Zuschnitt als Anteil (0..1), der an jeder Seite entfernt wird.</summary>
public sealed class CropRect
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Right { get; set; }
    public double Bottom { get; set; }
    [JsonIgnore] public double W => Math.Max(0.01, 1 - Left - Right);
    [JsonIgnore] public double H => Math.Max(0.01, 1 - Top - Bottom);
    [JsonIgnore] public bool IsEmpty => Left <= 0 && Top <= 0 && Right <= 0 && Bottom <= 0;
    public CropRect Clone() => (CropRect)MemberwiseClone();
    /// <summary>Ausschnitt im fertig gedrehten und gespiegelten Bild (erst drehen, dann spiegeln).</summary>
    public CropRect Oriented(VideoFx v) => Turn(v.Rotation).Mirror(v.FlipH, v.FlipV);
    /// <summary>Umkehrung von Oriented: zurück auf das Originalbild.</summary>
    public CropRect Source(VideoFx v) => Mirror(v.FlipH, v.FlipV).Turn(360 - v.Rotation);
    CropRect Turn(int cw) => (cw % 360) switch
    {
        90 => new() { Left = Bottom, Top = Left, Right = Top, Bottom = Right },
        180 => new() { Left = Right, Top = Bottom, Right = Left, Bottom = Top },
        270 => new() { Left = Top, Top = Right, Right = Bottom, Bottom = Left },
        _ => Clone()
    };
    CropRect Mirror(bool h, bool v) => new() { Left = h ? Right : Left, Right = h ? Left : Right, Top = v ? Bottom : Top, Bottom = v ? Top : Bottom };
    public static CropRect Lerp(CropRect a, CropRect b, double f) => new() { Left = a.Left + (b.Left - a.Left) * f, Top = a.Top + (b.Top - a.Top) * f, Right = a.Right + (b.Right - a.Right) * f, Bottom = a.Bottom + (b.Bottom - a.Bottom) * f };
}

public sealed class ChromaKey
{
    public bool Enabled { get; set; }
    public byte R { get; set; } = 0;
    public byte G { get; set; } = 200;
    public byte B { get; set; } = 0;
    /// <summary>0..100: wie weit eine Farbe abweichen darf und noch ganz transparent wird.</summary>
    public double Tolerance { get; set; } = 30;
    /// <summary>0..100: Breite des weichen Übergangs.</summary>
    public double Softness { get; set; } = 18;
    /// <summary>0..100: Entfernen des Farbsaums.</summary>
    public double Spill { get; set; } = 85;
    public ChromaKey Clone() => (ChromaKey)MemberwiseClone();
}

public sealed class VideoFx
{
    public double Brightness { get; set; }      // -100..100
    public double Contrast { get; set; }        // -100..100
    public double Saturation { get; set; }      // -100..100
    public double Gamma { get; set; } = 1;      // 0.3..3
    public double Temperature { get; set; }     // -100..100
    public double Sepia { get; set; }           // 0..100
    public double Sharpen { get; set; }         // 0..100
    public double Blur { get; set; }            // 0..100
    public double Vignette { get; set; }        // 0..100
    public bool FlipH { get; set; }
    public bool FlipV { get; set; }
    public int Rotation { get; set; }           // 0, 90, 180, 270 im Uhrzeigersinn
    public bool Deinterlace { get; set; }
    public VideoFx Clone() => (VideoFx)MemberwiseClone();
    [JsonIgnore]
    public bool HasAny => Brightness != 0 || Contrast != 0 || Saturation != 0 || Gamma != 1 || Temperature != 0 || Sepia != 0
        || Sharpen != 0 || Blur != 0 || Vignette != 0 || FlipH || FlipV || Rotation != 0 || Deinterlace;
}

public sealed class AudioFx
{
    public double Bass { get; set; }            // dB
    public double Mid { get; set; }             // dB
    public double Treble { get; set; }          // dB
    public double LowCut { get; set; }          // Hz, 0 = aus
    public double HighCut { get; set; }         // Hz, 0 = aus
    public double Pan { get; set; }             // -100..100
    public AudioFx Clone() => (AudioFx)MemberwiseClone();
    [JsonIgnore] public bool HasEq => Bass != 0 || Mid != 0 || Treble != 0 || LowCut > 0 || HighCut > 0;
    [JsonIgnore] public bool HasAny => HasEq || Pan != 0;
}

/// <summary>Lage am Clipende für eine Kamerafahrt; der Anfang steht im Clip selbst.</summary>
public sealed class Pose
{
    public double Zoom { get; set; } = 100;
    public double PosX { get; set; }
    public double PosY { get; set; }
    public double Angle { get; set; }
    public Pose Clone() => (Pose)MemberwiseClone();
    public static Pose Lerp(Pose a, Pose b, double f) => new() { Zoom = a.Zoom + (b.Zoom - a.Zoom) * f, PosX = a.PosX + (b.PosX - a.PosX) * f, PosY = a.PosY + (b.PosY - a.PosY) * f, Angle = a.Angle + (b.Angle - a.Angle) * f };
}

/// <summary>Keyframe des Zuschnitts: Quellzeit (bleibt so beim Trimmen am Bild), Ausschnitt im Originalbild und Neigung in Grad. Wird nie verändert, nur ersetzt.</summary>
public sealed record CropKey(double At, CropRect Crop, double Tilt);

/// <summary>Lautstärkepunkt: Quellzeit in Sekunden (bleibt so beim Trimmen am Ton) und Pegel relativ zum Clip.</summary>
public sealed record VolPoint(double At, double Db);
public sealed record Marker(double Time, string Name);
public enum Transition { Dissolve, Black, WipeRight, WipeDown, Push, Circle }

public sealed class Clip
{
    public int Id { get; set; }
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public double Start { get; set; }
    public double Duration { get; set; }
    /// <summary>Einstiegspunkt in der Quelldatei in Sekunden.</summary>
    public double Offset { get; set; }
    /// <summary>Gleiche Gruppe (ungleich 0) = Bild und Ton gehören zusammen.</summary>
    public int Group { get; set; }
    public double FadeIn { get; set; }
    public double FadeOut { get; set; }
    public bool Mute { get; set; }
    public double GainDb { get; set; }
    public double Opacity { get; set; } = 100;
    public ScaleMode Scale { get; set; } = ScaleMode.Fit;
    public double Zoom { get; set; } = 100;
    public double PosX { get; set; }            // Prozent der Projektbreite
    public double PosY { get; set; }
    public CropRect Crop { get; set; } = new();
    /// <summary>Freie Drehung des Bildes hinter dem Ausschnitt, Grad im Uhrzeigersinn.</summary>
    public double Tilt { get; set; }
    /// <summary>Keyframes für Ausschnitt und Neigung, nach Zeit sortiert; leer = Crop und Tilt gelten durchgehend.</summary>
    public List<CropKey> Keys { get; set; } = new();
    /// <summary>Zwischen Keyframes gleichmäßig statt weich an- und auslaufend.</summary>
    public bool KeysLinear { get; set; }
    public VideoFx Video { get; set; } = new();
    public AudioFx Audio { get; set; } = new();
    public ChromaKey Key { get; set; } = new();
    /// <summary>Gesetzt bei Text, Abspann und Farbfläche; Path ist dann leer.</summary>
    public TextSpec? Text { get; set; }
    public double Speed { get; set; } = 1;
    /// <summary>Standbild: zeigt durchgehend das Bild bei Offset.</summary>
    public bool Freeze { get; set; }
    public double Angle { get; set; }           // Grad im Uhrzeigersinn
    public Pose? MoveTo { get; set; }
    /// <summary>Art der Überblendung in diesen Clip hinein.</summary>
    public Transition Trans { get; set; }
    public List<VolPoint> Volume { get; set; } = new();
    [JsonIgnore] public double End => Start + Duration;
    /// <summary>Quellzeit zur Projektzeit t.</summary>
    public double SourceAt(double t) => Freeze ? Offset : Offset + (t - Start) * Speed;
    public double TimeOfSource(double s) => Start + (s - Offset) / Speed;
    /// <summary>Zeit für Keyframes: wie die Quellzeit, läuft aber auch bei Standbildern weiter.</summary>
    public double KeyTime(double t) => Offset + (t - Start) * Speed;
    public double TimeOfKey(double at) => Start + (at - Offset) / Speed;
    [JsonIgnore] public bool Panned => Keys.Count > 0 || Tilt != 0;
    public (CropRect Crop, double Tilt) CropAt(double t)
    {
        if (Keys.Count == 0) return (Crop, Tilt);
        double s = KeyTime(t); int i = Keys.FindIndex(k => k.At > s);
        if (i == 0) return (Keys[0].Crop, Keys[0].Tilt); if (i < 0) return (Keys[^1].Crop, Keys[^1].Tilt);
        var (a, b) = (Keys[i - 1], Keys[i]); double f = (s - a.At) / Math.Max(b.At - a.At, 1e-9); if (!KeysLinear) f = f * f * (3 - 2 * f);
        return (CropRect.Lerp(a.Crop, b.Crop, f), a.Tilt + (b.Tilt - a.Tilt) * f);
    }
    /// <summary>Hält den Ausschnitt fest, der bei t zu sehen ist.</summary>
    public void FixCrop(double t) { (Crop, Tilt) = CropAt(t); Crop = Crop.Clone(); Keys = new(); }
    /// <summary>Verschiebt die Keyframes; nötig bei Bildern und Standbildern, deren Einstiegspunkt beim Schneiden stehen bleibt.</summary>
    public void ShiftKeys(double d) { if (Keys.Count > 0) Keys = Keys.Select(k => k with { At = k.At + d }).ToList(); }
    [JsonIgnore] public Pose Pose { get => new() { Zoom = Zoom, PosX = PosX, PosY = PosY, Angle = Angle }; set { Zoom = value.Zoom; PosX = value.PosX; PosY = value.PosY; Angle = value.Angle; } }
    public Pose PoseAt(double t) => MoveTo == null ? Pose : Pose.Lerp(Pose, MoveTo, Math.Clamp((t - Start) / Math.Max(Duration, 1e-6), 0, 1));

    /// <summary>Pegel der Lautstärkepunkte (dB) zur Quellzeit s; ohne Punkte 0.</summary>
    public double VolumeAt(double s)
    {
        if (Volume.Count == 0) return 0;
        if (s <= Volume[0].At) return Volume[0].Db;
        for (int i = 1; i < Volume.Count; i++)
            if (s <= Volume[i].At) { var (a, b) = (Volume[i - 1], Volume[i]); return b.At - a.At < 1e-6 ? b.Db : a.Db + (b.Db - a.Db) * (s - a.At) / (b.At - a.At); }
        return Volume[^1].Db;
    }

    public Clip Clone()
    {
        var c = (Clip)MemberwiseClone();
        c.Crop = Crop.Clone(); c.Video = Video.Clone(); c.Audio = Audio.Clone(); c.Key = Key.Clone();
        c.Text = Text?.Clone(); c.MoveTo = MoveTo?.Clone(); c.Volume = Volume.ToList(); c.Keys = Keys.ToList();
        return c;
    }
}

public sealed class Track
{
    public int Id { get; set; }
    public TrackKind Kind { get; set; }
    public string Name { get; set; } = "";
    public bool Mute { get; set; }
    public bool Solo { get; set; }
    public double Opacity { get; set; } = 100;  // Videospur
    public double VolumeDb { get; set; }        // Audiospur
    public double Pan { get; set; }             // Audiospur
    public ChromaKey Key { get; set; } = new(); // Videospur
    public List<Clip> Clips { get; set; } = new();
    public Track Clone()
    {
        var t = (Track)MemberwiseClone();
        t.Key = Key.Clone();
        t.Clips = Clips.Select(c => c.Clone()).ToList();
        return t;
    }
}

/// <summary>Das Projekt. Zeiten sind Sekunden und liegen immer auf ganzen Projekt-Frames.</summary>
public sealed partial class Project
{
    public int Version { get; set; } = 1;
    public ProjectSettings Settings { get; set; } = new();
    public List<MediaInfo> Media { get; set; } = new();
    /// <summary>Reihenfolge von oben nach unten; obere Videospuren überlagern untere.</summary>
    public List<Track> Tracks { get; set; } = new();
    public double MasterDb { get; set; }
    public double RangeStart { get; set; }
    public double RangeEnd { get; set; }
    public int NextId { get; set; } = 1;
    public List<Marker> Markers { get; set; } = new();
    /// <summary>Zuletzt im Explorer geöffneter Ordner; wird beim Speichern gesetzt.</summary>
    public string? LastFolder { get; set; }

    [JsonIgnore] public bool HasRange => RangeEnd > RangeStart;
    [JsonIgnore] public double Frame => (double)Settings.FpsDen / Settings.FpsNum;
    [JsonIgnore] public double Length => Tracks.SelectMany(t => t.Clips).Select(c => c.End).DefaultIfEmpty(0).Max();
    [JsonIgnore] public IEnumerable<Clip> AllClips => Tracks.SelectMany(t => t.Clips);

    public static Project CreateDefault()
    {
        var p = new Project();
        p.AddTrack(TrackKind.Video, "Überlagerung");
        p.AddTrack(TrackKind.Video, "Video");
        p.AddTrack(TrackKind.Audio, "Ton");
        p.AddTrack(TrackKind.Audio, "Musik");
        return p;
    }

    public int NewId() => NextId++;
    public long ToFrame(double t) => (long)Math.Round(t * Settings.FpsNum / Settings.FpsDen);
    public double FromFrame(long f) => (double)f * Settings.FpsDen / Settings.FpsNum;
    public double Quant(double t) => FromFrame(ToFrame(t));
    public Clip? Find(int id) => AllClips.FirstOrDefault(c => c.Id == id);
    public Track? TrackOf(int clipId) => Tracks.FirstOrDefault(t => t.Clips.Any(c => c.Id == clipId));
    public MediaInfo? MediaOf(Clip c) => Media.FirstOrDefault(m => string.Equals(m.Path, c.Path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Ohne eigenen Zeitverlauf, also beliebig verlängerbar: Bild, Standbild, Text.</summary>
    public bool IsStill(Clip c) => c.Text != null || c.Freeze || MediaOf(c) is { IsImage: true };

    public Project Clone() => new()
    {
        Version = Version, Settings = Settings.Clone(), Media = Media.ToList(), Tracks = Tracks.Select(t => t.Clone()).ToList(),
        MasterDb = MasterDb, RangeStart = RangeStart, RangeEnd = RangeEnd, NextId = NextId, Markers = Markers.ToList()
    };

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static Project FromJson(string s)
    {
        var p = JsonSerializer.Deserialize<Project>(s, Json) ?? throw new InvalidDataException("Leere Projektdatei");
        if (p.Settings.FpsNum <= 0 || p.Settings.FpsDen <= 0 || p.Settings.Width < 16 || p.Settings.Height < 16)
            throw new InvalidDataException("Ungültige Projekteinstellungen");
        return p;
    }
    public void Save(string path)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, ToJson());
        File.Move(tmp, path, true);
    }
    public static Project Load(string path) => FromJson(File.ReadAllText(path));
}
