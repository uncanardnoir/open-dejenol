using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Mordor.App;

/// <summary>
/// The page's <see cref="AudioOut"/>: the same streams the PC opens through SDL3 (the effects'
/// WaveMix, the music's synthesizer), out through Web Audio (wwwroot/audio.js). The PC's AudioOut.cs
/// is left out of this build (the csproj); the game's code calls this one the same way.
///
/// SDL asks for more sound from its own thread. A page has one thread, so here a timer on the UI
/// thread keeps each stream a little ahead of what is playing: it calls the stream's fill for a
/// chunk and hands the bytes to the page, which queues them after the last chunk. The music keeps
/// more queued (its synthesizer is the costly part, and a late chunk is a gap in a tune); the
/// effects less, since an effect is heard only once the sound queued before it has played.
/// </summary>
internal sealed class AudioOut : IDisposable
{
    public const int S16 = 0x8010;   // SDL_AUDIO_S16LE
    public const int F32 = 0x8120;   // SDL_AUDIO_F32LE

    /// <summary>Writes the next <paramref name="bytes"/> of sound.</summary>
    public delegate void Filler(Span<byte> bytes);

    private static readonly List<AudioOut> _open = new();
    private static DispatcherTimer? _timer;
    private static int _lastId;

    private readonly Filler _fill;
    private readonly int _id;
    private readonly int _rate;
    private readonly string _what;
    private readonly double _lead;
    private readonly byte[] _chunk;
    private bool _disposed;
    private readonly int _chunkFrames;
    private long _frames, _renderTicks;
    private double _nextReport = 5;

    private AudioOut(Filler fill, int id, int format, int channels, int rate)
    {
        _fill = fill;
        _id = id;
        _rate = rate;
        int frameBytes = (format == F32 ? 4 : 2) * channels;
        // the music (float, from the synthesizer): about 0.4 s queued, in chunks of about 0.09 s;
        // the effects (WaveMix's 16-bit): about 0.1 s, in chunks of about 0.025 s
        bool music = format == F32;
        _what = music ? "music" : "effects";
        _lead = music ? 0.4 : 0.1;
        _chunkFrames = music ? 4096 : 512;
        _chunk = new byte[_chunkFrames * frameBytes];
    }

    /// <summary>
    /// A stream of <paramref name="channels"/> interleaved samples in <paramref name="format"/> at
    /// <paramref name="rate"/>, playing; null when the page's sound module did not load.
    /// </summary>
    public static AudioOut? Open(int format, int channels, int rate, Filler fill)
    {
        if (!WebAudio.Loaded) { LastError = "the page's sound module did not load"; return null; }
        try
        {
            var o = new AudioOut(fill, ++_lastId, format, channels, rate);
            WebAudio.Open(o._id, channels, rate, format == F32);
            _open.Add(o);
            o.TopUp();
            _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(20), DispatcherPriority.Normal, (_, _) => Pump());
            _timer.Start();
            return o;
        }
        catch (Exception e)
        {
            LastError = e.Message;
            return null;
        }
    }

    /// <summary>Why the last <see cref="Open"/> gave null, for the log.</summary>
    public static string? LastError { get; private set; }

    /// <summary>
    /// The effects mixed up to now, before a new effect: the page mixes only when its thread is free,
    /// where the PC's sound thread keeps mixing while the game works, so a busy moment (a fight's
    /// last blow and all that follows it) could otherwise flush a sound before any of it was mixed.
    /// </summary>
    public static void CatchUp()
    {
        foreach (var o in _open.ToArray()) if (o._what == "effects") o.TopUp();
    }

    private static void Pump()
    {
        foreach (var o in _open.ToArray()) o.TopUp();
        if (_open.Count == 0) _timer?.Stop();
    }

    /// <summary>Chunks made and handed over until the page has <see cref="_lead"/> seconds queued.</summary>
    private void TopUp()
    {
        if (_disposed) return;
        try
        {
            double ahead = WebAudio.Ahead(_id);
            for (int n = 0; ahead < _lead && n < 16 && !_disposed; n++)
            {
                long t0 = Stopwatch.GetTimestamp();
                _fill(_chunk);
                _renderTicks += Stopwatch.GetTimestamp() - t0;
                _frames += _chunkFrames;
                ahead = WebAudio.Push(_id, _chunk);
            }
            Report();
        }
        catch (Exception e) { Console.WriteLine($"spike: audio {_what}: fill threw: {e}"); }
    }

    /// <summary>What making the sound costs, in the console: ms of the page's thread per second of sound.</summary>
    private void Report()
    {
        double seconds = (double)_frames / _rate;
        if (seconds < _nextReport) return;
        _nextReport = _nextReport == 5 ? 30 : _nextReport + 60;
        double ms = _renderTicks * 1000.0 / Stopwatch.Frequency;
        Console.WriteLine($"spike: audio {_what}: {seconds:F1} s made in {ms:F0} ms, {ms / seconds:F1} ms per second of sound, context {WebAudio.State()}");
    }

    /// <summary>The stream stopped and what it had queued dropped.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _open.Remove(this);
        try { WebAudio.Close(_id); } catch { }
    }
}

/// <summary>wwwroot/audio.js, imported once at start-up (<see cref="LoadAsync"/>).</summary>
internal static partial class WebAudio
{
    private const string Module = "opendejenol-audio";

    public static bool Loaded { get; private set; }

    /// <summary>The module, from beside the page; its listeners unlock the sound on the first touch.</summary>
    public static async Task LoadAsync(string pageUrl)
    {
        try
        {
            await JSHost.ImportAsync(Module, new Uri(new Uri(pageUrl), "audio.js").AbsoluteUri);
            Loaded = true;
        }
        catch (Exception e) { Console.WriteLine("spike: audio: the sound module did not load: " + e.Message); }
    }

    [JSImport("open", Module)]
    public static partial void Open(int id, int channels, int rate, bool isFloat);

    [JSImport("push", Module)]
    public static partial double Push(int id, [JSMarshalAs<JSType.MemoryView>] Span<byte> bytes);

    [JSImport("ahead", Module)]
    public static partial double Ahead(int id);

    [JSImport("close", Module)]
    public static partial void Close(int id);

    [JSImport("state", Module)]
    public static partial string State();
}
