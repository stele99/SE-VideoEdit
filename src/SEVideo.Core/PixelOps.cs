using System.Runtime.Intrinsics;

namespace SEVideo.Core;

/// <summary>Bildoperationen auf BGRA. Nach Premultiply gilt überall vormultipliziertes Alpha.</summary>
public static unsafe class PixelOps
{
    /// <summary>max klein halten, wo nur Speicher bewegt wird: das Aufteilen kostet sonst mehr Rechenzeit, als es bringt.</summary>
    static void Rows(int h, Action<int, int> body, int max = 8)
    {
        int parts = Math.Clamp(h / 32, 1, Math.Min(max, Environment.ProcessorCount));
        if (parts == 1) { body(0, h); return; }
        Parallel.For(0, parts, i => body(h * i / parts, h * (i + 1) / parts));
    }

    static byte B(double v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v + 0.5);
    static byte B(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);

    public static void SetOpaque(Frame f)
    {
        int w = f.W; Rows(f.H, (y0, y1) =>
        {
            fixed (byte* p = f.Data)
            {
                uint* u = (uint*)p; long i = (long)y0 * w, n = (long)y1 * w; var a = Vector256.Create(0xFF000000u);
                for (; i + 8 <= n; i += 8) (Vector256.Load(u + i) | a).Store(u + i);
                for (; i < n; i++) u[i] |= 0xFF000000;
            }
        }, 1);
        f.Opaque = true;
    }

    /// <summary>Schwarze, deckende Fläche.</summary>
    public static Frame Black(int w, int h)
    {
        var f = Frame.Rent(w, h); Rows(h, (y0, y1) => System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(f.Data.AsSpan(y0 * w * 4, (y1 - y0) * w * 4)).Fill(0xFF000000), 1);
        f.Opaque = true; return f;
    }

    public static Frame Rotate(Frame s, int cw)
    {
        bool swap = cw is 90 or 270;
        var d = Frame.Rent(swap ? s.H : s.W, swap ? s.W : s.H);
        d.Opaque = s.Opaque;
        int w = s.W, h = s.H, dw = d.W;
        Rows(h, (y0, y1) =>
        {
            fixed (byte* sp = s.Data, dp = d.Data)
            {
                uint* a = (uint*)sp, b = (uint*)dp;
                for (int y = y0; y < y1; y++)
                    for (int x = 0; x < w; x++)
                    {
                        long i = cw switch
                        {
                            90 => (long)x * dw + (h - 1 - y),
                            180 => (long)(h - 1 - y) * dw + (w - 1 - x),
                            270 => (long)(w - 1 - x) * dw + y,
                            _ => (long)y * dw + x
                        };
                        b[i] = a[(long)y * w + x];
                    }
            }
        });
        return d;
    }

    public static void Flip(Frame f, bool horizontal, bool vertical)
    {
        fixed (byte* p = f.Data)
        {
            if (horizontal) for (int y = 0; y < f.H; y++) new Span<uint>((uint*)p + (long)y * f.W, f.W).Reverse();
            if (vertical)
            {
                var tmp = new uint[f.W];
                for (int y = 0; y < f.H / 2; y++)
                {
                    var a = new Span<uint>((uint*)p + (long)y * f.W, f.W); var b = new Span<uint>((uint*)p + (long)(f.H - 1 - y) * f.W, f.W);
                    a.CopyTo(tmp); b.CopyTo(a); tmp.CopyTo(b);
                }
            }
        }
    }

    public static void Color(Frame f, VideoFx fx)
    {
        bool tone = fx.Brightness != 0 || fx.Contrast != 0 || fx.Gamma != 1 || fx.Temperature != 0;
        bool matrix = fx.Saturation != 0 || fx.Sepia != 0;
        if (!tone && !matrix) return;
        var lr = new byte[256]; var lg = new byte[256]; var lb = new byte[256];
        double k = fx.Contrast >= 0 ? 1 + fx.Contrast / 100 * 2 : 1 + fx.Contrast / 100;
        double g = 1 / Math.Clamp(fx.Gamma, 0.1, 10), tr = 1 + fx.Temperature / 100 * 0.3, tb = 1 - fx.Temperature / 100 * 0.3;
        for (int i = 0; i < 256; i++)
        {
            double v = (i / 255.0 - 0.5) * k + 0.5 + fx.Brightness / 200;
            v = Math.Pow(Math.Clamp(v, 0, 1), g) * 255;
            lr[i] = B(v * tr); lg[i] = B(v); lb[i] = B(v * tb);
        }
        // Sättigung (Rec. 709), danach Sepia-Anteil; Festkomma 12 Bit
        double s = 1 + fx.Saturation / 100, sp = fx.Sepia / 100;
        double[,] sat = { { .2126 + .7874 * s, .7152 - .7152 * s, .0722 - .0722 * s }, { .2126 - .2126 * s, .7152 + .2848 * s, .0722 - .0722 * s }, { .2126 - .2126 * s, .7152 - .7152 * s, .0722 + .9278 * s } };
        double[,] sep = { { .393, .769, .189 }, { .349, .686, .168 }, { .272, .534, .131 } };
        var m = new int[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
            {
                double id = r == c ? 1 : 0, sum = 0;
                for (int q = 0; q < 3; q++) sum += ((r == q ? 1 - sp : 0) + sep[r, q] * sp) * sat[q, c];
                m[r * 3 + c] = (int)Math.Round((matrix ? sum : id) * 4096);
            }
        int w = f.W;
        Rows(f.H, (y0, y1) =>
        {
            fixed (byte* d = f.Data, LR = lr, LG = lg, LB = lb)
            fixed (int* M = m)
                for (byte* p = d + (long)y0 * w * 4, e = d + (long)y1 * w * 4; p < e; p += 4)
                {
                    int b = LB[p[0]], gg = LG[p[1]], r = LR[p[2]];
                    if (matrix)
                    {
                        p[2] = B(M[0] * r + M[1] * gg + M[2] * b + 2048 >> 12);
                        p[1] = B(M[3] * r + M[4] * gg + M[5] * b + 2048 >> 12);
                        p[0] = B(M[6] * r + M[7] * gg + M[8] * b + 2048 >> 12);
                    }
                    else { p[0] = (byte)b; p[1] = (byte)gg; p[2] = (byte)r; }
                }
        });
    }

    /// <summary>Unscharf maskieren mit 4er-Nachbarschaft; step hält die Wirkung bei jeder Vorschaugröße ähnlich.</summary>
    public static void Sharpen(Frame f, double amount, int step)
    {
        using var src = f.Copy();
        int k = (int)(amount / 100 * 2 * 256), w = f.W, h = f.H;
        step = Math.Max(1, step);
        Rows(h, (y0, y1) =>
        {
            fixed (byte* s = src.Data, d = f.Data)
                for (int y = y0; y < y1; y++)
                {
                    byte* c = s + (long)y * w * 4, u = s + (long)Math.Max(0, y - step) * w * 4, l = s + (long)Math.Min(h - 1, y + step) * w * 4, o = d + (long)y * w * 4;
                    for (int x = 0; x < w; x++)
                    {
                        int x4 = x * 4, xl = Math.Max(0, x - step) * 4, xr = Math.Min(w - 1, x + step) * 4;
                        for (int i = 0; i < 3; i++)
                        {
                            int v = c[x4 + i], avg = u[x4 + i] + l[x4 + i] + c[xl + i] + c[xr + i];
                            o[x4 + i] = B(v + ((v * 4 - avg) * k >> 10));
                        }
                    }
                }
        });
    }

    /// <summary>Weichzeichner: dreifacher Box-Filter, nähert Gauß an. Erwartet vormultipliziertes Alpha.</summary>
    public static void Blur(Frame f, double radius)
    {
        int r = (int)Math.Round(radius);
        if (r < 1) return;
        r = Math.Min(r, Math.Min(f.W, f.H) / 2 - 1);
        if (r < 1) return;
        using var tmp = Frame.Rent(f.W, f.H);
        for (int i = 0; i < 3; i++) { BoxH(f, tmp, r); BoxV(tmp, f, r); }
    }
    static void BoxH(Frame a, Frame b, int r)
    {
        int w = a.W, n = 2 * r + 1, mul = (1 << 20) / n;
        Rows(a.H, (y0, y1) =>
        {
            fixed (byte* sp = a.Data, dp = b.Data)
                for (int y = y0; y < y1; y++)
                    for (int c = 0; c < 4; c++)
                    {
                        byte* s = sp + (long)y * w * 4 + c, d = dp + (long)y * w * 4 + c;
                        int sum = s[0] * (r + 1);
                        for (int i = 1; i <= r; i++) sum += s[Math.Min(i, w - 1) * 4];
                        for (int x = 0; x < w; x++)
                        {
                            d[x * 4] = (byte)((long)sum * mul + (1 << 19) >> 20);
                            sum += s[Math.Min(x + r + 1, w - 1) * 4] - s[Math.Max(x - r, 0) * 4];
                        }
                    }
        });
    }
    static void BoxV(Frame a, Frame b, int r)
    {
        int w = a.W, h = a.H, n = 2 * r + 1, mul = (1 << 20) / n;
        Rows(w, (x0, x1) =>
        {
            int cnt = (x1 - x0) * 4;
            var sum = new int[cnt];
            fixed (byte* sp = a.Data, dp = b.Data)
            fixed (int* S = sum)
            {
                byte* s = sp + x0 * 4, d = dp + x0 * 4; long st = w * 4;
                for (int i = 0; i < cnt; i++) S[i] = s[i] * (r + 1);
                for (int k = 1; k <= r; k++) { byte* q = s + Math.Min(k, h - 1) * st; for (int i = 0; i < cnt; i++) S[i] += q[i]; }
                for (int y = 0; y < h; y++)
                {
                    byte* o = d + y * st, add = s + Math.Min(y + r + 1, h - 1) * st, sub = s + Math.Max(y - r, 0) * st;
                    for (int i = 0; i < cnt; i++) { o[i] = (byte)((long)S[i] * mul + (1 << 19) >> 20); S[i] += add[i] - sub[i]; }
                }
            }
        });
    }

    /// <summary>Randabdunklung bezogen auf das ganze Zielrechteck; ox/oy = Lage des sichtbaren Teils darin.</summary>
    public static void Vignette(Frame f, double amount, double ox, double oy, double fullW, double fullH)
    {
        double a = amount / 100; int w = f.W;
        Rows(f.H, (y0, y1) =>
        {
            fixed (byte* d = f.Data)
                for (int y = y0; y < y1; y++)
                {
                    double ny = (oy + y + .5) / fullH * 2 - 1; byte* p = d + (long)y * w * 4;
                    for (int x = 0; x < w; x++, p += 4)
                    {
                        double nx = (ox + x + .5) / fullW * 2 - 1, r2 = (nx * nx + ny * ny) * 0.5;
                        int k = (int)(Math.Max(0, 1 - a * r2 * r2 * 1.6 - a * r2 * 0.4) * 256);
                        p[0] = (byte)(p[0] * k >> 8); p[1] = (byte)(p[1] * k >> 8); p[2] = (byte)(p[2] * k >> 8);
                    }
                }
        });
    }

    /// <summary>Macht die Schlüsselfarbe transparent (Abstand in der Farbebene, daher robust gegen Schatten).</summary>
    public static void Chroma(Frame f, ChromaKey key)
    {
        double kr = key.R, kg = key.G, kb = key.B;
        float kcb = (float)(-0.168736 * kr - 0.331264 * kg + 0.5 * kb), kcr = (float)(0.5 * kr - 0.418688 * kg - 0.081312 * kb);
        float ky = (float)(.299 * kr + .587 * kg + .114 * kb);
        // Bei grauen/schwarzen/weißen Schlüsselfarben zählt zusätzlich die Helligkeit.
        float klen = MathF.Sqrt(kcb * kcb + kcr * kcr);
        float yw = Math.Clamp(1 - klen / 40, 0.05f, 1);
        float lo = (float)(key.Tolerance * 1.3), soft = (float)(key.Softness * 1.3) + 0.5f;
        float spill = (float)(key.Spill / 100);
        int dom = kg >= kr && kg >= kb ? 1 : kb >= kr ? 0 : 2; // Index in BGRA
        int o1 = dom == 0 ? 1 : 0, o2 = dom == 2 ? 1 : 2;
        bool doSpill = spill > 0 && klen > 20;
        int w = f.W;
        Rows(f.H, (y0, y1) =>
        {
            fixed (byte* d = f.Data)
                for (byte* p = d + (long)y0 * w * 4, e = d + (long)y1 * w * 4; p < e; p += 4)
                {
                    float b = p[0], g = p[1], r = p[2];
                    float dcb = -0.168736f * r - 0.331264f * g + 0.5f * b - kcb, dcr = 0.5f * r - 0.418688f * g - 0.081312f * b - kcr;
                    float dy = (.299f * r + .587f * g + .114f * b - ky) * yw;
                    float dist = MathF.Sqrt(dcb * dcb + dcr * dcr + dy * dy);
                    float a = (dist - lo) / soft;
                    if (a <= 0) { p[3] = 0; continue; }
                    if (a < 1) p[3] = (byte)(p[3] * a);
                    if (doSpill)
                    {
                        int lim = Math.Max(p[o1], p[o2]);
                        if (p[dom] > lim) p[dom] = (byte)(p[dom] - (p[dom] - lim) * spill);
                    }
                }
        });
        f.Opaque = false;
    }

    public static void Premultiply(Frame f)
    {
        if (f.Opaque) return;
        int w = f.W;
        Rows(f.H, (y0, y1) =>
        {
            fixed (byte* d = f.Data)
                for (byte* p = d + (long)y0 * w * 4, e = d + (long)y1 * w * 4; p < e; p += 4)
                {
                    int a = p[3];
                    if (a == 255) continue;
                    p[0] = (byte)((p[0] * a + 127) / 255); p[1] = (byte)((p[1] * a + 127) / 255); p[2] = (byte)((p[2] * a + 127) / 255);
                }
        });
    }

    /// <summary>"#RRGGBB" oder "#AARRGGBB"; Unlesbares wird weiß.</summary>
    public static (byte R, byte G, byte B) ParseColor(string s)
        => uint.TryParse(s.AsSpan().TrimStart('#'), System.Globalization.NumberStyles.HexNumber, null, out uint v) ? ((byte)(v >> 16), (byte)(v >> 8), (byte)v) : ((byte)255, (byte)255, (byte)255);

    public static Frame Solid(int w, int h, string color)
    {
        var (r, g, b) = ParseColor(color); var f = Frame.Rent(w, h); uint v = 0xFF000000 | (uint)r << 16 | (uint)g << 8 | b;
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(f.Data.AsSpan(0, w * h * 4)).Fill(v); f.Opaque = true; return f;
    }

    /// <summary>Setzt src mit Mittelpunkt (cx, cy), Maßstab und Drehung in ein sonst durchsichtiges Bild w x h (bilinear, weiche Kanten).</summary>
    public static Frame Place(Frame src, int w, int h, double cx, double cy, double scale, double angle)
    {
        var d = Frame.Rent(w, h, true); d.Opaque = false;
        if (scale < 1e-4) return d;
        double a = angle * Math.PI / 180, c = Math.Cos(a) / scale, s = Math.Sin(a) / scale;
        int sw = src.W, sh = src.H; bool solid = src.Opaque;
        Rows(h, (y0, y1) =>
        {
            fixed (byte* sp = src.Data, dp = d.Data)
                for (int y = y0; y < y1; y++)
                {
                    byte* o = dp + (long)y * w * 4; double ry = y + .5 - cy;
                    // Quellkoordinate wandert je Zielpixel um (c, -s); Bereich außerhalb der Quelle überspringen
                    double u = (.5 - cx) * c + ry * s + sw / 2.0 - .5, v = -(.5 - cx) * s + ry * c + sh / 2.0 - .5, x0 = 0, x1 = w;
                    void Clip(double p, double dp1, double max) { if (Math.Abs(dp1) < 1e-9) { if (p <= -1 || p >= max) x1 = 0; return; } double q = (-1 - p) / dp1, r = (max - p) / dp1; if (q > r) (q, r) = (r, q); x0 = Math.Max(x0, q); x1 = Math.Min(x1, r); }
                    Clip(u, c, sw); Clip(v, -s, sh);
                    for (int x = (int)Math.Max(0, Math.Ceiling(x0)); x < x1; x++)
                    {
                        double uu = u + x * c, vv = v - x * s; int ix = (int)Math.Floor(uu), iy = (int)Math.Floor(vv);
                        int fx = (int)((uu - ix) * 256), fy = (int)((vv - iy) * 256), w11 = fx * fy, w10 = (256 - fx) * fy, w01 = fx * (256 - fy), w00 = (256 - fx) * (256 - fy);
                        bool l = ix >= 0 && ix < sw, r = ix + 1 >= 0 && ix + 1 < sw, t = iy >= 0 && iy < sh, b = iy + 1 >= 0 && iy + 1 < sh;
                        if (!(l && t)) w00 = 0; if (!(r && t)) w01 = 0; if (!(l && b)) w10 = 0; if (!(r && b)) w11 = 0;
                        byte* q = sp + ((long)iy * sw + ix) * 4, q2 = q + sw * 4L; byte* e = o + x * 4;
                        for (int k = 0; k < 4; k++)
                        {
                            int sum = 32768;
                            if (w00 != 0) sum += w00 * (k == 3 && solid ? 255 : q[k]); if (w01 != 0) sum += w01 * (k == 3 && solid ? 255 : q[4 + k]);
                            if (w10 != 0) sum += w10 * (k == 3 && solid ? 255 : q2[k]); if (w11 != 0) sum += w11 * (k == 3 && solid ? 255 : q2[4 + k]);
                            e[k] = (byte)(sum >> 16);
                        }
                    }
                }
        });
        return d;
    }

    /// <summary>Wisch- und Kreisblende von a nach b mit weicher Kante; x läuft von 0 bis 1.</summary>
    public static void Wipe(Frame dst, Frame a, Frame b, Transition kind, double x)
    {
        int w = dst.W, h = dst.H; const float soft = .04f; float edge = (float)(x * (1 + soft)); float asp = (float)w / h, rm = MathF.Sqrt(asp * asp + 1);
        Rows(h, (y0, y1) =>
        {
            fixed (byte* ap = a.Data, bp = b.Data, dp = dst.Data)
                for (int y = y0; y < y1; y++)
                    for (int i = 0; i < w; i++)
                    {
                        float at = kind switch { Transition.WipeRight => (i + .5f) / w, Transition.WipeDown => (y + .5f) / h, _ => MathF.Sqrt(MathF.Pow(((i + .5f) / w * 2 - 1) * asp, 2) + MathF.Pow((y + .5f) / h * 2 - 1, 2)) / rm };
                        int k = (int)(Math.Clamp((edge - at) / soft, 0, 1) * 256); long o = ((long)y * w + i) * 4;
                        for (int c = 0; c < 4; c++) dp[o + c] = (byte)(ap[o + c] * (256 - k) + bp[o + c] * k + 128 >> 8);
                    }
        });
    }

    /// <summary>Legt src an (x, y) mit Deckkraft über dst.</summary>
    public static void Over(Frame dst, Frame src, int x, int y, double opacity)
    {
        int op = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 256);
        if (op == 0) return;
        int x0 = Math.Max(0, x), x1 = Math.Min(dst.W, x + src.W), y0 = Math.Max(0, y), y1 = Math.Min(dst.H, y + src.H);
        if (x1 <= x0 || y1 <= y0) return;
        bool copy = op == 256 && src.Opaque;
        Rows(y1 - y0, (r0, r1) =>
        {
            fixed (byte* sp = src.Data, dp = dst.Data)
                for (int yy = y0 + r0; yy < y0 + r1; yy++)
                {
                    byte* s = sp + ((long)(yy - y) * src.W + (x0 - x)) * 4, d = dp + ((long)yy * dst.W + x0) * 4;
                    int n = x1 - x0;
                    if (copy) { Buffer.MemoryCopy(s, d, n * 4L, n * 4L); continue; }
                    for (int i = 0; i < n; i++, s += 4, d += 4)
                    {
                        int sa = s[3] * op;                 // 0..255*256
                        if (sa == 0) continue;
                        if (sa == 65280) { *(uint*)d = *(uint*)s; continue; } // ganz deckend: dasselbe Ergebnis ohne Rechnen
                        int inv = 65280 - sa;               // 255*256 - sa
                        for (int c = 0; c < 4; c++) d[c] = B((s[c] * op * 255 + d[c] * inv + 32640) / 65280);
                    }
                }
        }, copy ? 1 : 8);
    }

    /// <summary>Addiert src gewichtet auf dst (für Überblendungen: Gewichte ergeben zusammen 1).</summary>
    public static void Add(Frame dst, Frame src, int x, int y, double weight)
    {
        int k = (int)Math.Round(Math.Clamp(weight, 0, 1) * 256);
        int x0 = Math.Max(0, x), x1 = Math.Min(dst.W, x + src.W), y0 = Math.Max(0, y), y1 = Math.Min(dst.H, y + src.H);
        if (k == 0 || x1 <= x0 || y1 <= y0) return;
        Rows(y1 - y0, (r0, r1) =>
        {
            fixed (byte* sp = src.Data, dp = dst.Data)
                for (int yy = y0 + r0; yy < y0 + r1; yy++)
                {
                    byte* s = sp + ((long)(yy - y) * src.W + (x0 - x)) * 4, d = dp + ((long)yy * dst.W + x0) * 4;
                    int i = 0, n = (x1 - x0) * 4; var kv = Vector256.Create((ushort)k); var half = Vector256.Create((ushort)128);
                    for (; i + 32 <= n; i += 32)
                    {
                        var (lo, hi) = Vector256.Widen(Vector256.Load(s + i));
                        var add = Vector256.Narrow((lo * kv + half) >>> 8, (hi * kv + half) >>> 8); var old = Vector256.Load(d + i); var sum = old + add;
                        (sum | Vector256.LessThan(sum, old)).Store(d + i); // Überlauf wird 255
                    }
                    for (; i < n; i++) d[i] = B(d[i] + (s[i] * k + 128 >> 8));
                }
        }, 2);
    }
}
