using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SEVideo.Core;

namespace SEVideo;

/// <summary>
/// Wiedergabe. Ein eigener Thread besitzt Renderer und Tonausgabe; die Tonuhr gibt den Takt vor,
/// das Bild lässt bei Überlast Frames aus. Die Oberfläche ruft nur die öffentlichen Methoden auf.
/// </summary>
public sealed class Player : IDisposable
{
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly object _lock = new();
    Project _p;
    volatile bool _quit;
    bool _reqPlay, _reqPause, _reqRender = true;
    double _reqSeek = double.NaN;
    double _pos;
    int _w = 640, _h = 360;
    Frame? _pending;
    volatile bool _playing;
    readonly ManualResetEventSlim _closed = new(true);

    public volatile bool Loop;
    public bool Playing => _playing;
    public double Position { get { lock (_lock) return double.IsNaN(_reqSeek) ? _pos : _reqSeek; } }
    /// <summary>Wird aus dem Wiedergabe-Thread gemeldet, wenn ein Bild zum Abholen bereitliegt.</summary>
    public event Action? FrameReady;
    public event Action? StateChanged;
    public float LevelL, LevelR;
    public int Dropped { get; private set; }
    public string? AudioError { get; private set; }

    public Player(Project p)
    {
        _p = p;
        _thread = new Thread(Run) { IsBackground = true, Name = "Player", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    /// <summary>Erst aufrufen, wenn FrameReady abonniert ist, sonst geht das erste Bild verloren.</summary>
    public void Start() => _thread.Start();

    public Frame? TakeFrame() => Interlocked.Exchange(ref _pending, null);
    public void SetProject(Project snapshot) { lock (_lock) { _p = snapshot; _reqRender = true; } _wake.Set(); }
    public void SetSize(int w, int h) { lock (_lock) { if (w == _w && h == _h) return; _w = w; _h = h; _reqRender = true; } _wake.Set(); }
    public void Seek(double t) { lock (_lock) { _reqSeek = Math.Max(0, t); _reqRender = true; } _wake.Set(); }
    public void Play() { lock (_lock) { _reqPlay = true; _reqPause = false; } _wake.Set(); }
    public void Pause() { lock (_lock) { _reqPause = true; _reqPlay = false; } _wake.Set(); }

    /// <summary>Hält an und gibt alle geöffneten Dateien frei, damit sie gelöscht werden können.</summary>
    public void CloseFiles() { Pause(); _closed.Reset(); _wake.Set(); _closed.Wait(1500); }

    sealed class Source(Player owner, long start) : IWaveProvider, IDisposable
    {
        readonly Mixer _mix = new();
        float[] _buf = new float[8192];
        long _pos = start;
        bool _dead;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Mixer.Rate, 2);
        public int Read(byte[] buffer, int offset, int count)
        {
            lock (_mix)
            {
                int n = count / 8;
                if (_dead) { Array.Clear(buffer, offset, count); return count; }
                if (_buf.Length < n * 2) _buf = new float[n * 2];
                Project p; lock (owner._lock) p = owner._p;
                try { _mix.Mix(p, _pos, n, _buf); }
                catch (Exception e) { App.Log(e); Array.Clear(_buf); }
                float l = 0, r = 0;
                for (int i = 0; i < n * 2; i += 2) { l = Math.Max(l, Math.Abs(_buf[i])); r = Math.Max(r, Math.Abs(_buf[i + 1])); }
                owner.LevelL = Math.Max(l, owner.LevelL * 0.8f); owner.LevelR = Math.Max(r, owner.LevelR * 0.8f);
                Buffer.BlockCopy(_buf, 0, buffer, offset, n * 8);
                _pos += n;
                return n * 8;
            }
        }
        public void Dispose() { lock (_mix) { _dead = true; _mix.Dispose(); } }
    }

    void Run()
    {
        using var rend = new Renderer();
        WasapiOut? wo = null; Source? src = null;
        var sw = new Stopwatch(); double anchor = 0; long lastFrame = -1; bool useAudio = false, failed = false;

        void StopAudio()
        {
            if (wo != null) { try { wo.Stop(); wo.Dispose(); } catch (Exception e) { App.Log(e); } wo = null; }
            src?.Dispose(); src = null; LevelL = LevelR = 0;
        }
        void StartAt(double t)
        {
            StopAudio();
            anchor = t; lastFrame = -1; failed = false; rend.ResetPreroll();
            try
            {
                src = new Source(this, (long)Math.Round(t * Mixer.Rate));
                wo = new WasapiOut(AudioClientShareMode.Shared, true, 120);
                wo.PlaybackStopped += (_, a) => { if (a.Exception != null) { App.Log(a.Exception); failed = true; } };
                wo.Init(src); wo.Play(); useAudio = true; AudioError = null;
            }
            catch (Exception e)
            {
                // Kein Tongerät: Bild läuft nach Systemuhr weiter
                App.Log(e); AudioError = "Kein Tonausgabegerät verfügbar"; StopAudio(); useAudio = false;
            }
            sw.Restart();
        }
        double Clock()
        {
            if (useAudio && failed) { anchor = _pos; sw.Restart(); useAudio = false; AudioError = "Tonausgabe unterbrochen"; }
            if (!useAudio) return anchor + sw.Elapsed.TotalSeconds;
            try { return anchor + (double)wo!.GetPosition() / wo.OutputWaveFormat.AverageBytesPerSecond; }
            catch (Exception e) { App.Log(e); failed = true; return _pos; }
        }

        while (!_quit)
        {
            Project p; bool render; double seek; int w, h; bool state = false;
            lock (_lock)
            {
                p = _p; render = _reqRender; _reqRender = false; seek = _reqSeek; w = _w; h = _h;
                if (!double.IsNaN(seek)) { _pos = seek; _reqSeek = double.NaN; }
                if (_reqPlay) { _reqPlay = false; if (!_playing) { _playing = true; state = true; seek = _pos; } }
                if (_reqPause) { _reqPause = false; if (_playing) { _playing = false; state = true; render = true; } }
            }
            try
            {
                if (_playing)
                {
                    double end = Loop && p.HasRange ? p.RangeEnd : p.Length, begin = Loop && p.HasRange ? p.RangeStart : 0;
                    if (!double.IsNaN(seek))
                    {
                        if (seek >= end - p.Frame / 2) { seek = begin; lock (_lock) _pos = seek; }
                        StartAt(seek);
                    }
                    if (state) StateChanged?.Invoke();
                    double t = Clock();
                    if (t >= end)
                    {
                        if (Loop && end > begin) { lock (_lock) _pos = begin; StartAt(begin); continue; }
                        StopAudio(); _playing = false; lock (_lock) { _pos = end; _reqRender = true; }
                        StateChanged?.Invoke(); continue;
                    }
                    lock (_lock) if (double.IsNaN(_reqSeek)) _pos = t;
                    long f = (long)Math.Floor(t / p.Frame + 1e-6);
                    if (f != lastFrame || render)
                    {
                        if (lastFrame >= 0 && f > lastFrame + 1) Dropped += (int)(f - lastFrame - 1);
                        lastFrame = f;
                        Post(rend.Render(p, p.FromFrame(f), w, h));
                        rend.Preroll(p, t);
                    }
                    else Thread.Sleep(2);
                }
                else
                {
                    if (state) { StopAudio(); lock (_lock) _pos = p.Quant(_pos); StateChanged?.Invoke(); }
                    if (render) { rend.ForgetErrors(); double t; lock (_lock) t = _pos; Post(rend.Render(p, p.Quant(t), w, h)); }
                    else _wake.WaitOne(250);
                }
            }
            catch (Exception e) { App.Log(e); Thread.Sleep(50); }
            if (!_playing && !_closed.IsSet) { StopAudio(); if (rend.CloseFiles()) _closed.Set(); else { Thread.Sleep(10); _wake.Set(); } }
        }
        StopAudio();
    }

    void Post(Frame f)
    {
        var old = Interlocked.Exchange(ref _pending, f);
        if (old != null) old.Dispose(); else FrameReady?.Invoke();
    }

    public void Dispose() { _quit = true; _wake.Set(); if (_thread.IsAlive) _thread.Join(3000); TakeFrame()?.Dispose(); }
}
