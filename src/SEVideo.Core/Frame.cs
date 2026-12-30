using System.Collections.Concurrent;

namespace SEVideo.Core;

/// <summary>BGRA-Bild aus einem Puffer-Pool. Dispose gibt den Speicher zurück.</summary>
public sealed class Frame : IDisposable
{
    static readonly ConcurrentDictionary<int, ConcurrentBag<byte[]>> Pool = new();
    byte[]? _data;
    public int W { get; }
    public int H { get; }
    public int Stride => W * 4;
    public bool Opaque { get; set; } = true;
    public byte[] Data => _data ?? throw new ObjectDisposedException(nameof(Frame));

    Frame(int w, int h, byte[] d) { W = w; H = h; _data = d; }

    public static Frame Rent(int w, int h, bool clear = false)
    {
        int size = w * h * 4 + 64;
        byte[] d = Pool.TryGetValue(size, out var bag) && bag.TryTake(out var x) ? x : GC.AllocateUninitializedArray<byte>(size);
        if (clear) Array.Clear(d);
        return new Frame(w, h, d);
    }
    public Frame Copy()
    {
        var f = Rent(W, H); Buffer.BlockCopy(Data, 0, f.Data, 0, Stride * H); f.Opaque = Opaque; return f;
    }
    public void Dispose()
    {
        var d = Interlocked.Exchange(ref _data, null);
        if (d == null) return;
        if (Pool.Count > 40) Pool.Clear();
        var bag = Pool.GetOrAdd(d.Length, _ => new());
        if (bag.Count < 8) bag.Add(d);
    }
    public (byte B, byte G, byte R, byte A) At(int x, int y)
    {
        int i = y * Stride + x * 4; return (Data[i], Data[i + 1], Data[i + 2], Data[i + 3]);
    }
}
