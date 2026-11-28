using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Mordor.App;

/// <summary>
/// What the browser build keeps between visits, in the browser's IndexedDB (wwwroot/persist.js): the
/// installer the game was started from, and the files the game writes - the saves, settings.ini, the
/// crash log - which otherwise live only in the page's in-memory file system and go with the page.
///
/// The saved files are put back at start, before the game reads any of them (<see cref="Restore"/>).
/// After that the folders they live in (<see cref="Watch"/>) are looked over every two seconds, and
/// again whenever the page is hidden or goes away, and whatever changed, appeared or went is written
/// back (<see cref="Sync"/>), so a tab closed or a page that dies loses at most the last moment's
/// writes. A file is read again only when its size or time changed, or its time is too recent to
/// tell a second write from the first (the in-memory file system's times are whole seconds), and is
/// sent only when its bytes differ from what was last kept.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("browser")]
internal static partial class BrowserPersist
{
    private const string Module = "opendejenol-persist";

    [JSImport("open", Module)] [return: JSMarshalAs<JSType.Promise<JSType.Void>>] private static partial Task Open();
    [JSImport("persist", Module)] [return: JSMarshalAs<JSType.Promise<JSType.String>>] private static partial Task<string> AskToPersist();
    [JSImport("loadFiles", Module)] [return: JSMarshalAs<JSType.Promise<JSType.Number>>] private static partial Task<int> LoadFiles();
    [JSImport("putFiles", Module)] [return: JSMarshalAs<JSType.Promise<JSType.Void>>] private static partial Task PutFiles([JSMarshalAs<JSType.Array<JSType.Number>>] byte[] packed, string[] deleted);
    [JSImport("loadInstaller", Module)] [return: JSMarshalAs<JSType.Promise<JSType.String>>] private static partial Task<string?> LoadInstaller();
    [JSImport("takenLength", Module)] private static partial int TakenLength();
    [JSImport("takeInto", Module)] private static partial void TakeInto([JSMarshalAs<JSType.MemoryView>] Span<byte> into);
    [JSImport("keepInstaller", Module)] [return: JSMarshalAs<JSType.Promise<JSType.Void>>] private static partial Task KeepInstallerJs(string name, [JSMarshalAs<JSType.Array<JSType.Number>>] byte[] data);
    [JSImport("forgetInstaller", Module)] [return: JSMarshalAs<JSType.Promise<JSType.Void>>] private static partial Task ForgetInstallerJs();
    [JSImport("onHide", Module)] private static partial void OnHide([JSMarshalAs<JSType.Function>] Action callback);
    [JSImport("restart", Module)] public static partial void Restart();

    /// <summary>The storage could be opened: everything below does nothing when it could not.</summary>
    public static bool On { get; private set; }

    private sealed record Kept(long Length, DateTime Time, byte[] Data);

    private static readonly Dictionary<string, Kept> _kept = new(StringComparer.Ordinal);
    private static readonly List<string> _roots = new();
    private static DateTime _lastLook = DateTime.MinValue;
    private static DispatcherTimer? _timer;

    /// <summary>
    /// Opens the storage and asks the browser to keep it. Answers what to tell the player, or null
    /// when all went well. <paramref name="moduleUrl"/> is persist.js's address.
    /// </summary>
    public static async Task<string> Start(string moduleUrl)
    {
        try
        {
            await JSHost.ImportAsync(Module, moduleUrl);
            await Open();
            On = true;
        }
        catch (Exception e) { return "this browser's storage could not be opened, so nothing will be kept after this visit: " + e.Message; }
        try { return "storage kept from eviction: " + await AskToPersist(); }
        catch (Exception e) { return "storage kept from eviction: could not ask (" + e.Message + ")"; }
    }

    /// <summary>The kept files written back where they were. Answers how many.</summary>
    public static async Task<int> Restore()
    {
        if (!On) return 0;
        int length = await LoadFiles();
        var all = Take(length);
        int n = 0, at = 0;
        while (at < all.Length)
        {
            int nameLength = BitConverter.ToInt32(all, at);
            string path = Encoding.UTF8.GetString(all, at + 4, nameLength);
            at += 4 + nameLength;
            int size = BitConverter.ToInt32(all, at);
            var data = all.AsSpan(at + 4, size).ToArray();
            at += 4 + size;
            if (!Path.IsPathRooted(path) || path.Split('/', '\\').Contains("..")) continue;
            try
            {
                if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
                File.WriteAllBytes(path, data);
                _kept[path] = new Kept(data.Length, File.GetLastWriteTimeUtc(path), data);
                n++;
            }
            catch (Exception e) { Console.WriteLine($"page: could not put back {path}: {e.Message}"); }
        }
        return n;
    }

    /// <summary>
    /// Keeps the files under <paramref name="dir"/> from now on, and starts the looking over and
    /// the page-hide hook the first time.
    /// </summary>
    public static void Watch(string dir)
    {
        if (!On) return;
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        if (!_roots.Any(r => Under(full, r)))
        {
            _roots.RemoveAll(r => Under(r, full));
            _roots.Add(full);
            Console.WriteLine("page: keeping the files in " + full);
        }
        if (_timer != null) return;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => Sync();
        _timer.Start();
        OnHide(() => { Sync(); Hidden?.Invoke(); });
    }

    /// <summary>The page hidden or going away, after the files were kept (DriveSync sends them on).</summary>
    public static event Action? Hidden;

    private static bool Under(string path, string root) =>
        path == root || path.StartsWith(root + "/", StringComparison.Ordinal);

    /// <summary>The kept files brought up to date with the watched folders: changed and new ones written, gone ones deleted.</summary>
    public static void Sync()
    {
        // the dungeon's rooms, saved at most once a sync in a page (DungeonState.DeferSaves)
        try { Mordor.Core.DungeonState.FlushPending(); } catch { }
        if (!On || _roots.Count == 0) return;
        try
        {
            var now = DateTime.UtcNow;
            // a file written since the last look has a time no earlier than a second before it; at
            // the first look every file is read
            var settled = _lastLook == DateTime.MinValue ? DateTime.MaxValue : _lastLook.AddSeconds(-2);
            var present = new HashSet<string>(StringComparer.Ordinal);
            var changed = new List<(string Path, byte[] Data)>();
            foreach (string root in _roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (string f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    // a save half made (SafeFile) is not one to keep
                    if (f.EndsWith(Mordor.Core.SafeFile.TempSuffix, StringComparison.OrdinalIgnoreCase)) continue;
                    present.Add(f);
                    var info = new FileInfo(f);
                    long length = info.Length;
                    var time = info.LastWriteTimeUtc;
                    _kept.TryGetValue(f, out var was);
                    if (was != null && was.Length == length && was.Time == time && time < settled) continue;
                    byte[] data = File.ReadAllBytes(f);
                    if (was != null && was.Data.AsSpan().SequenceEqual(data)) { _kept[f] = was with { Time = time }; continue; }
                    _kept[f] = new Kept(data.Length, time, data);
                    changed.Add((f, data));
                }
            }
            var gone = _kept.Keys.Where(k => _roots.Any(r => Under(k, r)) && !present.Contains(k)).ToArray();
            foreach (string k in gone) _kept.Remove(k);
            _lastLook = now;
            if (changed.Count == 0 && gone.Length == 0) return;
            _ = Send(changed, gone);
        }
        catch (Exception e) { Console.WriteLine("page: the saves could not be looked over: " + e.Message); }
    }

    private static async Task Send(List<(string Path, byte[] Data)> changed, string[] gone)
    {
        var packed = new MemoryStream();
        foreach (var (path, data) in changed)
        {
            var name = Encoding.UTF8.GetBytes(path);
            packed.Write(BitConverter.GetBytes(name.Length));
            packed.Write(name);
            packed.Write(BitConverter.GetBytes(data.Length));
            packed.Write(data);
        }
        try
        {
            await PutFiles(packed.ToArray(), gone);
            Console.WriteLine($"page: kept {changed.Count} changed file(s), {gone.Length} removed");
        }
        catch (Exception e)
        {
            // tried again at the next look
            foreach (var (path, _) in changed) _kept.Remove(path);
            Console.WriteLine("page: the saves could not be kept: " + e.Message);
        }
    }

    /// <summary>The installer kept by an earlier visit, or null.</summary>
    public static async Task<(string Name, byte[] Data)?> KeptInstaller()
    {
        if (!On) return null;
        try
        {
            if (await LoadInstaller() is not string name) return null;
            return (name, Take(TakenLength()));
        }
        catch (Exception e) { Console.WriteLine("page: the kept installer could not be read: " + e.Message); return null; }
    }

    public static async Task<bool> KeepInstaller(string name, byte[] data)
    {
        if (!On) return false;
        try { await KeepInstallerJs(name, data); return true; }
        catch (Exception e) { Console.WriteLine("page: the installer could not be kept: " + e.Message); return false; }
    }

    public static async Task ForgetInstaller()
    {
        if (!On) return;
        try { await ForgetInstallerJs(); }
        catch (Exception e) { Console.WriteLine("page: the installer could not be forgotten: " + e.Message); }
    }

    private static byte[] Take(int length)
    {
        var buffer = new byte[length];
        TakeInto(buffer);
        return buffer;
    }
}
