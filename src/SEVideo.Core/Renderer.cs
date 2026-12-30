namespace SEVideo.Core;

/// <summary>Setzt das Bild eines Zeitpunkts zusammen. Vorschau und Export benutzen denselben Code. Nicht threadsicher.</summary>
public sealed class Renderer : IDisposable
{
    sealed class Slot { public VideoReader? Reader; public string Path = ""; public long Used; public bool Busy; }
    readonly List<Slot> _slots = new();
    readonly HashSet<string> _broken = new();
    readonly object _lock = new();
    readonly HashSet<int> _prerolled = new();
    long _tick;
    bool _disposed;
    const int MaxReaders = 8;

    Slot? Acquire(string path, double t)
    {
        List<Slot> evict = new();
        Slot? s;
        lock (_lock)
        {
            if (_broken.Contains(path)) return null;
            // Am liebsten ein Leser, der kurz vor der gesuchten Stelle steht: der muss nicht springen.
            s = _slots.Where(x => !x.Busy && x.Path == path)
                .Select(x => (x, d: x.Reader!.IsImage ? 0 : t - x.Reader.Position))
                .OrderBy(x => x.d >= -0.001 && x.d < 1.5 ? x.d : 1000 - x.x.Used * 1e-9).Select(x => (Slot?)x.x).FirstOrDefault();
            bool near = s != null && (s.Reader!.IsImage || t - s.Reader.Position is >= -0.001 and < 1.5);
            if (!near && _slots.Count(x => x.Path == path) < 3) s = null;
            if (s == null)
            {
                s = new Slot { Path = path };
                _slots.Add(s);
                foreach (var o in _slots.Where(x => !x.Busy && x != s).OrderBy(x => x.Used).Take(_slots.Count - MaxReaders).ToList()) { _slots.Remove(o); evict.Add(o); }
            }
            s.Busy = true; s.Used = ++_tick;
        }
        foreach (var o in evict) o.Reader?.Dispose();
        if (s.Reader == null)
        {
            try { s.Reader = new VideoReader(path); }
            catch (Exception e) when (e is MediaException or IOException)
            {
                lock (_lock) { _slots.Remove(s); _broken.Add(path); }
                return null;
            }
        }
        return s;
    }

    void Release(Slot s)
    {
        bool kill;
        lock (_lock) { s.Busy = false; kill = _disposed; if (kill) _slots.Remove(s); }
        if (kill) s.Reader?.Dispose();
    }

    /// <summary>Schließt alle gerade nicht benutzten Dateien; false, wenn noch eine in Arbeit ist.</summary>
    public bool CloseFiles()
    {
        List<Slot> free; bool all;
        lock (_lock) { free = _slots.Where(s => !s.Busy).ToList(); _slots.RemoveAll(s => !s.Busy); all = _slots.Count == 0; _prerolled.Clear(); }
        foreach (var s in free) s.Reader?.Dispose();
        return all;
    }

    public void ForgetErrors() { lock (_lock) _broken.Clear(); }

    /// <summary>Quellzeit eines Clips zur Projektzeit t.</summary>
    static double SourceTime(Clip c, double t) => c.SourceAt(t);

    /// <summary>Zeichnet Text; wird von der Oberfläche gesetzt.</summary>
    public static ITextRaster? Text { get; set; }

    /// <summary>Rendert den Projekt-Frame, der bei t beginnt. w x h muss dem Projekt-Seitenverhältnis entsprechen.</summary>
    public Frame Render(Project p, double t, int w, int h)
    {
        double mid = t + p.Frame / 2;
        Frame? canvas = null;
        var tracks = p.Tracks.Where(x => x.Kind == TrackKind.Video).ToList();
        bool solo = tracks.Any(x => x.Solo);
        for (int i = tracks.Count - 1; i >= 0; i--)
        {
            var tr = tracks[i];
            if (tr.Mute || solo && !tr.Solo || tr.Opacity <= 0) continue;
            if (canvas == null && tr.Opacity >= 100) canvas = Whole(p, tr, t, mid, w, h);
            else RenderTrack(p, tr, t, mid, canvas ??= PixelOps.Black(w, h));
        }
        return canvas ?? PixelOps.Black(w, h);
    }

    /// <summary>Unterste Spur: Füllt ein einzelner Clip das ganze Bild, ist sein Bild schon das Ergebnis und muss nicht kopiert werden. null = Spur ist hier leer.</summary>
    Frame? Whole(Project p, Track tr, double t, double mid, int w, int h)
    {
        var l = tr.Clips.Where(c => c.Start <= mid && c.End > mid).Take(2).ToList(); if (l.Count == 0) return null; var c = l[0];
        if (l.Count > 1 || c.Mute || c.Text != null || c.Angle != 0 || c.MoveTo != null || c.Panned && c.Zoom > 100 || c.Opacity < 100 || FadeFactor(c, mid) < 1) { var full = PixelOps.Black(w, h); RenderTrack(p, tr, t, mid, full); return full; }
        var f = ClipImage(p, c, t, w, h, c.Key.Enabled ? c.Key : tr.Key.Enabled ? tr.Key : null, out int x, out int y);
        if (f != null && f.Opaque && x == 0 && y == 0 && f.W == w && f.H == h) return f;
        var o = PixelOps.Black(w, h); if (f != null) using (f) PixelOps.Over(o, f, x, y, 1); return o;
    }

    void RenderTrack(Project p, Track tr, double t, double mid, Frame canvas)
    {
        var active = tr.Clips.Where(c => c.Start <= mid && c.End > mid).OrderBy(c => c.Start).ThenBy(c => c.Id).ToList();
        if (active.Count == 0) return;
        double op = tr.Opacity / 100;
        // Klassische Überblendung: b beginnt in a und endet nach a
        if (active.Count >= 2)
        {
            var b = active[^1]; var a = active[^2];
            if (b.Start > a.Start + 1e-4 && b.End > a.End + 1e-4)
            {
                double x = Math.Clamp((mid - b.Start) / (a.End - b.Start), 0, 1);
                using var layer = Frame.Rent(canvas.W, canvas.H, true);
                layer.Opaque = false;
                if (b.Trans == Transition.Dissolve)
                {
                    Both(p, tr, a, b, t, mid, layer, layer, 1 - x, x, true);
                }
                else if (b.Trans == Transition.Black)
                {
                    PixelOps.SetOpaque(layer);
                    Draw(p, tr, x < .5 ? a : b, t, mid, layer, Math.Abs(1 - 2 * x), false);
                }
                else
                {
                    using var fa = Frame.Rent(canvas.W, canvas.H, true); using var fb = Frame.Rent(canvas.W, canvas.H, true);
                    fa.Opaque = fb.Opaque = false;
                    Both(p, tr, a, b, t, mid, fa, fb, 1, 1, false);
                    if (b.Trans == Transition.Push) { int dx = (int)Math.Round(x * canvas.W); PixelOps.Over(layer, fa, -dx, 0, 1); PixelOps.Over(layer, fb, canvas.W - dx, 0, 1); }
                    else PixelOps.Wipe(layer, fa, fb, b.Trans, x);
                }
                PixelOps.Over(canvas, layer, 0, 0, op);
                return;
            }
        }
        foreach (var c in active) Draw(p, tr, c, t, mid, canvas, op, false);
    }

    public static double FadeFactor(Clip c, double t)
    {
        double f = 1;
        if (c.FadeIn > 0) f = Math.Min(f, Math.Clamp((t - c.Start) / c.FadeIn, 0, 1));
        if (c.FadeOut > 0) f = Math.Min(f, Math.Clamp((c.End - t) / c.FadeOut, 0, 1));
        return f;
    }

    /// <summary>Beide Clips einer Überblendung: gleichzeitig dekodieren und aufbereiten, dann der Reihe nach zeichnen.</summary>
    void Both(Project p, Track tr, Clip a, Clip b, double t, double mid, Frame ta, Frame tb, double wa, double wb, bool additive)
    {
        bool Simple(Clip c) => c.Text == null && c.Angle == 0 && c.MoveTo == null && !c.Panned && !c.Mute;
        if (!Simple(a) || !Simple(b) || wa <= 0 || wb <= 0) { Draw(p, tr, a, t, mid, ta, wa, additive); Draw(p, tr, b, t, mid, tb, wb, additive); return; }
        (Frame? F, int X, int Y) Get(Clip c, Frame target) { var f = ClipImage(p, c, t, target.W, target.H, c.Key.Enabled ? c.Key : tr.Key.Enabled ? tr.Key : null, out int x, out int y); return (f, x, y); }
        var other = Task.Run(() => Get(b, tb)); (Frame? F, int X, int Y) ia = default, ib = default;
        try { ia = Get(a, ta); } finally { try { ib = other.GetAwaiter().GetResult(); } catch when (ia.F != null) { ia.F.Dispose(); throw; } }
        using (ia.F) using (ib.F)
        {
            if (ia.F != null) Put(ta, ia.F, ia.X, ia.Y, wa * a.Opacity / 100 * FadeFactor(a, mid), additive);
            if (ib.F != null) Put(tb, ib.F, ib.X, ib.Y, wb * b.Opacity / 100 * FadeFactor(b, mid), additive);
        }
    }

    void Draw(Project p, Track tr, Clip c, double t, double mid, Frame target, double weight, bool additive)
    {
        if (c.Mute) return;
        double alpha = weight * c.Opacity / 100 * FadeFactor(c, mid);
        if (alpha <= 0) return;
        var key = c.Key.Enabled ? c.Key : tr.Key.Enabled ? tr.Key : null;
        if (c.Text != null) { DrawText(p, c, mid, target, alpha, additive); return; }
        if (c.Angle != 0 || c.MoveTo != null || c.Panned && c.Zoom > 100) { DrawPosed(p, c, t, mid, target, alpha, additive, key); return; }
        using var img = ClipImage(p, c, t, target.W, target.H, key, out int x, out int y);
        if (img == null) return;
        if (additive) PixelOps.Add(target, img, x, y, alpha); else PixelOps.Over(target, img, x, y, alpha);
    }

    static void Put(Frame target, Frame img, int x, int y, double alpha, bool additive) { if (additive) PixelOps.Add(target, img, x, y, alpha); else PixelOps.Over(target, img, x, y, alpha); }

    void DrawText(Project p, Clip c, double mid, Frame target, double alpha, bool additive)
    {
        var s = c.Text!; int w = target.W, h = target.H; var pose = c.PoseAt(mid);
        double px = pose.PosX / 100 * w, py = pose.PosY / 100 * h;
        if (s.Kind == TextKind.Fill)
        {
            using var f = PixelOps.Solid(w, h, s.Color);
            if (pose.Zoom == 100 && pose.Angle == 0) { Put(target, f, (int)Math.Round(px), (int)Math.Round(py), alpha, additive); return; }
            using var a = PixelOps.Place(f, w, h, w / 2.0 + px, h / 2.0 + py, pose.Zoom / 100, pose.Angle); Put(target, a, 0, 0, alpha, additive); return;
        }
        var r = Text; if (r == null || s.Text.Trim() == "") return;
        double el = mid - c.Start;
        if (s.Kind == TextKind.Roll)
        {
            // Von unterhalb des Bildes bis ganz nach oben hinaus, verteilt auf die Cliplänge
            double total = r.Bounds(s, w, h).H, run = s.From + (s.To - s.From) * el / c.Duration, top = h - run * (h + total) + py;
            for (int i = Math.Max(0, (int)Math.Floor(-top / h)); top + i * (double)h < h && i * (double)h < total + 1; i++)
                if (r.Tile(s, w, h, i, -1) is { } tile) Put(target, tile, (int)Math.Round(px), (int)Math.Round(top + i * (double)h), alpha, additive);
            return;
        }
        int chars = -1;
        if (s.Anim == TextAnim.Typewriter) { int n = s.Text.Length; chars = (int)(n * Math.Clamp(el / Math.Min(c.Duration * .7, n / 14.0), 0, 1)); if (chars >= n) chars = -1; if (chars == 0) return; }
        else if (s.Anim != TextAnim.None)
        {
            double e = Math.Pow(1 - Math.Clamp(el / Math.Min(.7, c.Duration / 2), 0, 1), 3); alpha *= 1 - e;
            if (s.Anim == TextAnim.SlideUp) py += e * h * .12; else px -= e * w * .15;
        }
        if (alpha <= 0) return;
        if (pose.Zoom == 100 && pose.Angle == 0) { if (r.Tile(s, w, h, 0, chars) is { } img) Put(target, img, (int)Math.Round(px), (int)Math.Round(py), alpha, additive); return; }
        double big = Math.Clamp(Math.Max(c.Zoom, c.MoveTo?.Zoom ?? 0) / 100, 1, 3);
        if (r.Tile(s, (int)(w * big), (int)(h * big), 0, chars) is not { } src) return;
        // Vergrößern und Drehen um die Mitte des Textes, nicht des Bildes
        var b = r.Bounds(s, w, h); double mx = b.X + b.W / 2, my = b.Y + b.H / 2, z = pose.Zoom / 100, an = pose.Angle * Math.PI / 180, vx = (w / 2.0 - mx) * z, vy = (h / 2.0 - my) * z;
        using var o = PixelOps.Place(src, w, h, mx + px + vx * Math.Cos(an) - vy * Math.Sin(an), my + py + vx * Math.Sin(an) + vy * Math.Cos(an), z / big, pose.Angle); Put(target, o, 0, 0, alpha, additive);
    }

    /// <summary>Gedrehte oder bewegte Clips: Bild einmal in fester Größe aufbereiten und dann teilpixelgenau platzieren (kein Zittern).</summary>
    void DrawPosed(Project p, Clip c, double t, double mid, Frame target, double alpha, bool additive, ChromaKey? key)
    {
        var m = p.MediaOf(c); if (m is not { HasVideo: true }) return;
        int w = target.W, h = target.H; var pose = c.PoseAt(mid);
        var (_, _, bw, bh) = Layout(p, c, m.Width, m.Height, w, h, new Pose(), c.CropAt(mid).Crop);
        double z = Math.Max(c.Zoom, c.MoveTo?.Zoom ?? 0) / 100, cap = Math.Min(2.5 * w / bw, 2.5 * h / bh); z = Math.Max(.05, Math.Min(z, cap));
        int iw = Math.Max(2, (int)Math.Round(bw * z)), ih = Math.Max(2, (int)Math.Round(bh * z));
        bool swap = c.Video.Rotation is 90 or 270; var fx = c.Video; double st = SourceTime(c, t); Frame? f;
        if (c.Panned) { f = Pan(c, m, t, mid, iw, ih, iw, ih, key, h); if (f == null) return; goto place; }
        var slot = Acquire(c.Path, st); if (slot == null) return;
        try { f = slot.Reader!.GetFrame(st, c.Crop.Left, c.Crop.Top, c.Crop.W, c.Crop.H, swap ? ih : iw, swap ? iw : ih, fx.Deinterlace); }
        finally { Release(slot); }
        if (f == null) return;
        f = Finish(f, c, key, h, 0, 0, iw, ih);
    place:
        using (f)
        using (var o = PixelOps.Place(f, w, h, w / 2.0 + pose.PosX / 100 * w, h / 2.0 + pose.PosY / 100 * h, bw * pose.Zoom / 100 / iw, pose.Angle))
            Put(target, o, 0, 0, alpha, additive);
    }

    /// <summary>Zielrechteck des ganzen (zugeschnittenen, gedrehten) Bildes auf der Leinwand.</summary>
    public static (double X, double Y, double W, double H) Layout(Project p, Clip c, double mediaW, double mediaH, int w, int h, Pose? pose = null, CropRect? crop = null)
    {
        pose ??= c.Pose; crop ??= c.Crop;
        double sw = mediaW * crop.W, sh = mediaH * crop.H;
        if (c.Video.Rotation is 90 or 270) (sw, sh) = (sh, sw);
        double dw = w, dh = h;
        if (c.Scale != ScaleMode.Stretch)
        {
            double k = c.Scale == ScaleMode.Fit ? Math.Min(w / sw, h / sh) : Math.Max(w / sw, h / sh);
            dw = sw * k; dh = sh * k;
            // Rundungsränder von unter einem halben Pixel vermeiden
            if (Math.Abs(dw - w) < 1) dw = w;
            if (Math.Abs(dh - h) < 1) dh = h;
        }
        dw *= pose.Zoom / 100; dh *= pose.Zoom / 100;
        return ((w - dw) / 2 + pose.PosX / 100 * w, (h - dh) / 2 + pose.PosY / 100 * h, dw, dh);
    }

    Frame? ClipImage(Project p, Clip c, double t, int w, int h, ChromaKey? key, out int outX, out int outY)
    {
        outX = outY = 0;
        var m = p.MediaOf(c);
        if (m == null || !m.HasVideo) return null;
        double mid = t + p.Frame / 2; var (rx, ry, rw, rh) = Layout(p, c, m.Width, m.Height, w, h, null, c.Panned ? c.CropAt(mid).Crop : null);
        if (c.Panned) { outX = (int)Math.Round(rx); outY = (int)Math.Round(ry); return Pan(c, m, t, mid, rw, rh, Math.Max(1, (int)Math.Round(rw)), Math.Max(1, (int)Math.Round(rh)), key, h); }
        // Nur den sichtbaren Teil dekodieren
        int x0 = Math.Max(0, (int)Math.Round(rx)), y0 = Math.Max(0, (int)Math.Round(ry));
        int x1 = Math.Min(w, (int)Math.Round(rx + rw)), y1 = Math.Min(h, (int)Math.Round(ry + rh));
        if (x1 <= x0 || y1 <= y0) return null;
        double u0 = Math.Clamp((x0 - rx) / rw, 0, 1), u1 = Math.Clamp((x1 - rx) / rw, 0, 1), v0 = Math.Clamp((y0 - ry) / rh, 0, 1), v1 = Math.Clamp((y1 - ry) / rh, 0, 1);
        var fx = c.Video;
        // Sichtbaren Teil durch Spiegelung und Drehung in den Zuschnitt zurückrechnen
        if (fx.FlipH) (u0, u1) = (1 - u1, 1 - u0);
        if (fx.FlipV) (v0, v1) = (1 - v1, 1 - v0);
        (double a0, double b0, double a1, double b1) = fx.Rotation switch
        {
            90 => (v0, 1 - u1, v1, 1 - u0),
            180 => (1 - u1, 1 - v1, 1 - u0, 1 - v0),
            270 => (1 - v1, u0, 1 - v0, u1),
            _ => (u0, v0, u1, v1)
        };
        int iw = x1 - x0, ih = y1 - y0;
        bool swap = fx.Rotation is 90 or 270;
        double st = SourceTime(c, t);
        var slot = Acquire(c.Path, st);
        if (slot == null) return null;
        Frame? f;
        try
        {
            f = slot.Reader!.GetFrame(st, c.Crop.Left + a0 * c.Crop.W, c.Crop.Top + b0 * c.Crop.H, (a1 - a0) * c.Crop.W, (b1 - b0) * c.Crop.H,
                swap ? ih : iw, swap ? iw : ih, fx.Deinterlace);
        }
        finally { Release(slot); }
        if (f == null) return null;
        outX = x0; outY = y0;
        return Finish(f, c, key, h, x0 - rx, y0 - ry, rw, rh);
    }

    /// <summary>
    /// Bewegter oder geneigter Ausschnitt in der Größe iw x ih. Dekodiert wird das ganze Bild in gleichbleibender Größe und daraus
    /// teilpixelgenau gelesen; würde der Ausschnitt je Frame neu skaliert, zitterte die Fahrt.
    /// </summary>
    Frame? Pan(Clip c, MediaInfo m, double t, double mid, double rw, double rh, int iw, int ih, ChromaKey? key, int h)
    {
        var fx = c.Video; var (crop, tilt) = c.CropAt(mid); var o = crop.Oriented(fx); bool swap = fx.Rotation is 90 or 270;
        double ow = swap ? m.Height : m.Width, oh = swap ? m.Width : m.Height, fw = rw / o.W, fh = rh / o.H; // ganzes Bild im Maßstab der Ausgabe
        double tight = c.Keys.Select(k => k.Crop.Oriented(fx).W).Append(o.W).Min(), ratio = c.Scale == ScaleMode.Stretch ? fh / fw : oh / ow;
        double dw = Math.Min(Math.Min(ow, rw / tight), Math.Min(4096, 4096 / ratio)); while (dw / 2 >= fw) dw /= 2; // stark verkleinert würde bilinear flimmern
        int pw = Math.Max(2, (int)Math.Round(dw)), ph = Math.Max(2, (int)Math.Round(dw * ratio)); double st = SourceTime(c, t);
        var slot = Acquire(c.Path, st); if (slot == null) return null; Frame? f;
        try { f = slot.Reader!.GetFrame(st, 0, 0, 1, 1, swap ? ph : pw, swap ? pw : ph, fx.Deinterlace); } finally { Release(slot); }
        if (f == null) return null;
        if (fx.Rotation != 0) { var r = PixelOps.Rotate(f, fx.Rotation); f.Dispose(); f = r; }
        if (fx.FlipH || fx.FlipV) PixelOps.Flip(f, fx.FlipH, fx.FlipV);
        if (key != null) PixelOps.Chroma(f, key);
        PixelOps.Color(f, fx); PixelOps.Premultiply(f);
        double a = tilt * Math.PI / 180, vx = (.5 - o.Left - o.W / 2) * fw, vy = (.5 - o.Top - o.H / 2) * fh; Frame d;
        using (f) d = PixelOps.Place(f, iw, ih, iw / 2.0 + vx * Math.Cos(a) - vy * Math.Sin(a), ih / 2.0 + vx * Math.Sin(a) + vy * Math.Cos(a), fw / pw, tilt);
        if (fx.Sharpen > 0) PixelOps.Sharpen(d, fx.Sharpen, (int)Math.Round(h / 1080.0));
        if (fx.Vignette > 0) PixelOps.Vignette(d, fx.Vignette, 0, 0, iw, ih);
        if (fx.Blur > 0) PixelOps.Blur(d, fx.Blur / 100 * h * 0.03);
        return d;
    }

    /// <summary>Drehung, Chroma-Key und Effekte; Ergebnis ist vormultipliziert.</summary>
    static Frame Finish(Frame f, Clip c, ChromaKey? key, int h, double ox, double oy, double fullW, double fullH)
    {
        var fx = c.Video;
        if (fx.Rotation != 0) { var r = PixelOps.Rotate(f, fx.Rotation); f.Dispose(); f = r; }
        if (fx.FlipH || fx.FlipV) PixelOps.Flip(f, fx.FlipH, fx.FlipV);
        // Schlüsselfarbe gilt für das Originalbild, deshalb vor der Farbkorrektur
        if (key != null) PixelOps.Chroma(f, key);
        PixelOps.Color(f, fx);
        if (fx.Sharpen > 0) PixelOps.Sharpen(f, fx.Sharpen, (int)Math.Round(h / 1080.0));
        if (fx.Vignette > 0) PixelOps.Vignette(f, fx.Vignette, ox, oy, fullW, fullH);
        PixelOps.Premultiply(f);
        if (fx.Blur > 0) PixelOps.Blur(f, fx.Blur / 100 * h * 0.03);
        return f;
    }

    /// <summary>Öffnet Clips, die gleich beginnen, im Hintergrund, damit Schnitte ruckelfrei laufen.</summary>
    public void Preroll(Project p, double t, double ahead = 1.2)
    {
        foreach (var tr in p.Tracks.Where(x => x.Kind == TrackKind.Video && !x.Mute))
            foreach (var c in tr.Clips.Where(c => c.Text == null && c.Start > t && c.Start <= t + ahead && !_prerolled.Contains(c.Id)).ToList())
            {
                _prerolled.Add(c.Id);
                // Nahtlos fortgesetzter Schnitt: der laufende Leser übernimmt
                if (tr.Clips.Any(o => o.Id != c.Id && o.Path == c.Path && Math.Abs(o.End - c.Start) < 1e-3 && Math.Abs(o.Offset + o.Duration * o.Speed - c.Offset) < 0.05)) continue;
                Task.Run(() =>
                {
                    Slot s;
                    lock (_lock)
                    {
                        if (_disposed || _broken.Contains(c.Path) || _slots.Count >= MaxReaders + 2) return;
                        s = new Slot { Path = c.Path, Busy = true, Used = ++_tick };
                        _slots.Add(s);
                    }
                    try { s.Reader = new VideoReader(c.Path); s.Reader.Position_(c.Offset); Release(s); }
                    catch (Exception e) when (e is MediaException or IOException) { lock (_lock) _slots.Remove(s); }
                });
            }
    }
    public void ResetPreroll() => _prerolled.Clear();

    public void Dispose()
    {
        List<Slot> l;
        lock (_lock) { _disposed = true; l = _slots.Where(s => !s.Busy).ToList(); _slots.RemoveAll(l.Contains); }
        foreach (var s in l) s.Reader?.Dispose();
    }
}
