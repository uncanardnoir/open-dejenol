using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Mordor.App;

/// <summary>
/// The page's sound, made ready before the title screen. The SoundFont is fetched from beside the
/// page (the csproj puts the PC's soundfont folder there) into the page's own file system, where
/// <see cref="MidiPlayer.FindSoundFont"/> looks on the PC, so the music is the PC's synthesizer with
/// the same SoundFont - the only player a page has. Then <see cref="Audio.Init"/> starts reading it,
/// and the page waits for that: the PC's Audio waits on first use, which one thread cannot.
/// </summary>
internal static class BrowserAudio
{
    private const string SoundFontName = "TimGM6mb.sf2";

    /// <summary>The SoundFont fetched and written; false when it could not be (the game then plays without music).</summary>
    public static async Task<bool> FetchSoundFontAsync(string pageUrl)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var http = new HttpClient();
            byte[] bytes = await http.GetByteArrayAsync(new Uri(new Uri(pageUrl), "soundfont/" + SoundFontName));
            string dir = Path.Combine(AppContext.BaseDirectory, "soundfont");
            Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(Path.Combine(dir, SoundFontName), bytes);
            Console.WriteLine($"spike: audio: SoundFont fetched, {bytes.Length / 1024} KB in {sw.ElapsedMilliseconds} ms");
            return true;
        }
        catch (Exception e)
        {
            Console.WriteLine("spike: audio: no SoundFont, so no music: " + e.Message);
            return false;
        }
    }

    /// <summary>The SoundFont in place, and read into the synthesizer, before the title screen asks for THEME.</summary>
    public static async Task PrepareAsync(Task<bool> soundFont, string gameDir)
    {
        await soundFont;
        var sw = Stopwatch.StartNew();
        Audio.Init(gameDir);
        try { await Audio.PlayerLoaded; } catch { }
        Console.WriteLine($"spike: audio: music player ready in {sw.ElapsedMilliseconds} ms (SoundFont {(MidiPlayer.FindSoundFont() ?? "none")}), context {WebAudio.State()}");
    }
}
