using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Mordor.Core;

namespace Mordor.App;

/// <summary>
/// The PC's saves brought into the browser: the player chooses their saves folder, its files, or a .zip
/// of it (wwwroot/import.js, the browser's own file chooser), and the save files in it are copied into
/// the browser's saves folder - <see cref="Saves.DirFor"/> of the game in the page, which, with no
/// <c>saves</c> beside the unpacked game, is the per-user one, as on a PC with an installed copy.
/// <see cref="BrowserPersist"/> keeps them from then on, like any file the game writes there.
///
/// Only the files the game itself keeps at the top of a saves folder are taken (<see cref="Classify"/>):
/// the characters (a .json that reads as a named character, as <see cref="Backups.IsCharacterFile"/>
/// tells one), the parties, the shared tables, the guild log and the bundled mods' data - not settings.ini,
/// which stays with its device (docs/MOBILE_AND_CLOUD.md).
/// A character or a party is written under the name the game gives it (<see cref="Character.SafeFileName"/>),
/// whatever its file was called. The folder's save-format marker (<see cref="SaveFormat"/>) is read
/// first: saves written by a newer OpenDejenol are refused whole, as the menu would refuse them. The
/// marker itself is not copied; the menu stamps the folder when it next opens.
///
/// Nothing in the browser's saves folder is replaced unless the player says so, and what is replaced
/// is first copied into its <c>BACKUP\before-pc-import-&lt;time&gt;</c> folder, as the original saves'
/// import does (SaveImport).
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("browser")]
internal static partial class BrowserImport
{
    private const string Module = "opendejenol-import";

    [JSImport("pick", Module)] [return: JSMarshalAs<JSType.Promise<JSType.Number>>] private static partial Task<int> PickJs(bool folder);
    [JSImport("takenLength", Module)] private static partial int TakenLength();
    [JSImport("takeInto", Module)] private static partial void TakeInto([JSMarshalAs<JSType.MemoryView>] Span<byte> into);

    /// <summary>Where the PC keeps the saves when nothing is beside the game folder (Saves.PerUserDir).</summary>
    public const string PcPlace = @"%APPDATA%\OpenDejenol\saves";

    private const int MaxFiles = 4000;
    private const long MaxFile = 32L << 20, MaxTotal = 128L << 20;

    /// <summary>The folders inside a saves folder that hold copies, not the saves themselves.</summary>
    private static readonly HashSet<string> CopyFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "BACKUP", SaveRecovery.GoodDir, SaveRecovery.DamagedDir,
    };

    /// <summary>
    /// The files a saves folder holds besides the characters and parties, by the names the game gives
    /// them (SaveRecovery's world files, GuildLog, the bundled mods' data), with what
    /// each is, and whether it must read as JSON.
    /// </summary>
    private static readonly Dictionary<string, (string What, bool Json)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["roster.json"] = ("the order of the character list", true),
        ["automap.json"] = ("the automap", true),
        ["dungeon.json"] = ("the dungeon's rooms and the deepest level reached", true),
        ["store.json"] = ("the General Store's shelves", true),
        ["library.json"] = ("the Library", true),
        ["records.json"] = ("the Hall of Records", true),
        ["confinement.json"] = ("the Confinement's pens", true),
        ["guildmasters.json"] = ("the guildmasters", true),
        [GuildLog.FileName] = ("the guild log", false),
        [GuildLog.TextName] = ("the guild log as text", false),
        [Mordor.Mod.Cartographer.MapNotes.FileName] = ("the Cartographer mod's notes", true),
        [Mordor.Mod.DpsMeter.DpsTally.FileName] = ("the DPS Meter mod's tally", true),
        [Mordor.Mod.Kaizen.BuffLists.FileName] = ("the Kaizen mod's buff lists", true),
    };

    [JSImport("download", Module)] private static partial void DownloadJs(string name, [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> bytes);
    [JSImport("kept", Module)] [return: JSMarshalAs<JSType.Promise<JSType.Boolean>>] private static partial Task<bool> KeptJs();

    private static bool _loaded;

    /// <summary>The bytes given to the browser to save as a file (the Saves window's download). Answers what went wrong, or null.</summary>
    public static string? Download(string name, byte[] bytes)
    {
        if (!_loaded) return "the download could not be set up in this page";
        try { DownloadJs(name, new ArraySegment<byte>(bytes)); return null; }
        catch (Exception e) { return e.Message; }
    }

    /// <summary>Whether the browser has promised to keep this site's storage, not clear it when space runs short.</summary>
    public static async Task<bool> StorageKept()
    {
        if (!_loaded) return false;
        try { return await KeptJs(); } catch { return false; }
    }

    /// <summary>The title screen's "Import saves from PC" panel, opened from the Saves window too (BrowserStart sets it).</summary>
    public static Action? OfferImport { get; set; }

    /// <summary>The page's half (import.js) loaded. Answers what went wrong, or null.</summary>
    public static async Task<string?> Load(string moduleUrl)
    {
        try { await JSHost.ImportAsync(Module, moduleUrl); _loaded = true; return null; }
        catch (Exception e) { return e.Message; }
    }

    /// <summary>What the player chose: the files with their paths, or null and why (null when they cancelled).</summary>
    public sealed record Chosen(List<(string Path, byte[] Data)>? Files, string? Problem);

    /// <summary>The browser's chooser, for a folder or for files (a .zip among them).</summary>
    public static async Task<Chosen> Choose(bool folder)
    {
        if (!_loaded) return new(null, "the import could not be set up in this page");
        int n = await PickJs(folder);
        if (n == -1) return new(null, null);
        if (n == -2) return new(null, $"that is too much to be a saves folder ({Encoding.UTF8.GetString(Take(TakenLength()))})");
        var all = Take(n);
        var files = new List<(string, byte[])>();
        int at = 0;
        while (at + 8 <= all.Length)
        {
            int nameLength = BitConverter.ToInt32(all, at);
            string path = Encoding.UTF8.GetString(all, at + 4, nameLength);
            at += 4 + nameLength;
            int size = BitConverter.ToInt32(all, at);
            files.Add((path, all.AsSpan(at + 4, size).ToArray()));
            at += 4 + size;
        }
        return new(files, files.Count == 0 ? "there was nothing there that could be a save file" : null);
    }

    private static byte[] Take(int length)
    {
        var buffer = new byte[length];
        TakeInto(buffer);
        return buffer;
    }

    /// <summary>A file to copy: where it came from, the name it is saved under, what it is, and the browser's file it would replace.</summary>
    public sealed record Item(string From, string Target, byte[] Data, string What, bool IsCharacter, string? Existing, bool Same);

    /// <summary>What an import would do, worked out before anything is written.</summary>
    public sealed class Plan
    {
        public string SavesDir = "";
        /// <summary>The folder within what was chosen that the saves were taken from; "" for its top.</summary>
        public string Folder = "";
        public readonly List<Item> Items = new();
        public readonly List<string> Skipped = new();
        /// <summary>Files outside that folder, or in its BACKUP, last-good and damaged folders: not looked at.</summary>
        public int Elsewhere;
        /// <summary>Why nothing may be imported, or null.</summary>
        public string? Refused;
        /// <summary>The marker's layout number, 0 when there was none.</summary>
        public int Format;

        public List<Item> New => Items.Where(i => i.Existing == null).ToList();
        public List<Item> Replacing => Items.Where(i => i.Existing != null && !i.Same).ToList();
        public List<Item> Unchanged => Items.Where(i => i.Same).ToList();
    }

    /// <summary>
    /// What importing <paramref name="chosen"/> into <paramref name="savesDir"/> would do. The files are
    /// looked at in a scratch folder of the page, by the game's own tests; nothing in the saves folder is touched.
    /// </summary>
    public static Plan Make(List<(string Path, byte[] Data)> chosen, string savesDir)
    {
        var plan = new Plan { SavesDir = savesDir };
        string stage = Path.Combine(Path.GetTempPath(), "opendejenol-import");
        try
        {
            if (SaveFormat.TooNew(savesDir, out string mine))
            {
                plan.Refused = $"the saves already in this browser were written by a newer OpenDejenol ({(mine == "" ? "a later version" : mine)}).";
                return plan;
            }
            var files = Expand(chosen, plan.Skipped);
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
            Directory.CreateDirectory(stage);
            var staged = new List<string>();   // relative paths, '/'-separated
            foreach (var (rel, data) in files)
            {
                string full = Path.Combine(stage, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllBytes(full, data);
                if (!staged.Contains(rel)) staged.Add(rel);
            }

            // the saves folder within what was chosen: the shallowest folder holding a character, a
            // roster or a marker (or, failing that, any file a saves folder holds), the copies'
            // folders aside - a zip of the whole OpenDejenol folder holds its launch settings.ini at
            // the top and the saves below
            static string DirOf(string rel) => rel.Contains('/') ? rel[..rel.LastIndexOf('/')] : "";
            static int Depth(string dir) => dir == "" ? 0 : dir.Count(c => c == '/') + 1;
            var looked = staged.Where(r => !DirOf(r).Split('/').Any(CopyFolders.Contains)).ToList();
            var dirs = looked.GroupBy(DirOf).Select(g =>
            {
                string dir = g.Key;
                int characters = g.Count(r => Backups.IsCharacterFile(Path.Combine(stage, r)));
                bool marked = g.Any(r => Name(r).Equals("roster.json", StringComparison.OrdinalIgnoreCase)
                                         || Name(r).Equals(SaveFormat.FileName, StringComparison.OrdinalIgnoreCase));
                int known = g.Count(r => Known.ContainsKey(Name(r)) || Backups.IsPartyFile(r));
                return (Dir: dir, Strong: characters > 0 || marked, Characters: characters, Known: known);
            }).Where(d => d.Strong || d.Known > 0).ToList();
            if (dirs.Count == 0)
            {
                plan.Refused = "nothing in what was chosen is a save file OpenDejenol knows.";
                return plan;
            }
            var root = dirs.OrderByDescending(d => d.Strong).ThenBy(d => Depth(d.Dir))
                           .ThenByDescending(d => d.Characters).ThenByDescending(d => d.Known).First();
            plan.Folder = root.Dir;
            string rootFull = root.Dir == "" ? stage : Path.Combine(stage, root.Dir);

            // the layout the folder was written in (SaveFormat): newer than this game's, or unreadable, refused
            if (File.Exists(SaveFormat.PathFor(rootFull)))
            {
                var (format, by) = SaveFormat.Read(rootFull);
                if (format <= 0)
                {
                    plan.Refused = $"its {SaveFormat.FileName}, which says which version wrote the saves, could not be read, so they were left alone.";
                    return plan;
                }
                if (format > SaveFormat.Current)
                {
                    plan.Refused = $"these saves were written by a newer OpenDejenol ({(by == "" ? "a later version" : by)}) "
                                 + $"than this page ({Updates.Version}); this page could spoil them. Update the page, or play them on that version.";
                    return plan;
                }
                plan.Format = format;
            }

            var have = Directory.Exists(savesDir) ? Directory.GetFiles(savesDir).ToList() : new List<string>();
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rel in staged.OrderBy(r => r, StringComparer.OrdinalIgnoreCase))
            {
                if (DirOf(rel) != root.Dir) { plan.Elsewhere++; continue; }
                string name = Name(rel);
                if (name.Equals(SaveFormat.FileName, StringComparison.OrdinalIgnoreCase)) continue;
                var (target, what, isCharacter, why) = Classify(Path.Combine(stage, rel));
                if (target == null) { plan.Skipped.Add($"{name}: {why}"); continue; }
                if (!taken.Add(target)) { plan.Skipped.Add($"{name}: another file chosen is saved as {target} too"); continue; }
                byte[] data = File.ReadAllBytes(Path.Combine(stage, rel));
                string? existing = have.FirstOrDefault(f => string.Equals(Path.GetFileName(f), target, StringComparison.OrdinalIgnoreCase));
                bool same = existing != null && File.ReadAllBytes(existing).AsSpan().SequenceEqual(data)
                            && Path.GetFileName(existing) == target;
                plan.Items.Add(new Item(rel, target, data, what, isCharacter, existing, same));
            }
            if (plan.Items.Count == 0 && plan.Refused == null)
                plan.Refused = "nothing in what was chosen is a save file OpenDejenol knows.";
        }
        catch (Exception e) { plan.Refused = "the files could not be looked at: " + e.Message; }
        finally { try { if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true); } catch { } }
        return plan;
    }

    private static string Name(string rel) => rel.Contains('/') ? rel[(rel.LastIndexOf('/') + 1)..] : rel;

    /// <summary>
    /// A file at the top of a saves folder: the name the game keeps it under and what it is, or null
    /// and why it is not one of the game's.
    /// </summary>
    private static (string? Target, string What, bool IsCharacter, string Why) Classify(string path)
    {
        string name = Path.GetFileName(path);
        if (name.EndsWith(SafeFile.TempSuffix, StringComparison.OrdinalIgnoreCase)) return (null, "", false, "a save that was never finished");
        if (name.Equals(GuildLog.BackupName, StringComparison.OrdinalIgnoreCase)) return (null, "", false, "the guild log's spare copy, which the game makes again");
        // the options, window places and mods switched on belong to the device (docs/MOBILE_AND_CLOUD.md)
        if (name.Equals(PortSettings.FileName, StringComparison.OrdinalIgnoreCase)) return (null, "", false, "the PC's own settings, which stay on the PC");
        if (Known.TryGetValue(name, out var known))
        {
            string target = Known.Keys.First(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (known.Json && !IsJson(path)) return (null, "", false, "does not read as one of the game's files");
            return (target, known.What, false, "");
        }
        if (Backups.IsPartyFile(path))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("Leader", out var leader) && leader.ValueKind == JsonValueKind.String
                    && leader.GetString() is { } who && Character.SafeFileName(who).Trim() != "")
                    return ("party-" + Character.SafeFileName(who) + ".json", $"the party led by {who.TrimEnd()}", false, "");
            }
            catch { }
            return (null, "", false, "does not read as a party");
        }
        if (Backups.IsCharacterFile(path))
        {
            string who = Character.ReadRaw(path).Name;
            if (Character.SafeFileName(who).Trim() == "") return (null, "", false, "a character whose name cannot be a file name");
            return (Character.SafeFileName(who) + ".json", $"the character {who.TrimEnd()}", true, "");
        }
        return (null, "", false, name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? "does not read as a character or any other save file" : "not a save file the game knows");
    }

    private static bool IsJson(string path)
    {
        try { using var _ = JsonDocument.Parse(File.ReadAllBytes(path)); return true; }
        catch { return false; }
    }

    /// <summary>
    /// The chosen files with every .zip among them opened (one level: a zip in a zip is not), and every
    /// path made a plain relative one - a name with "..", a drive or a root in it is passed over.
    /// </summary>
    private static List<(string Rel, byte[] Data)> Expand(List<(string Path, byte[] Data)> chosen, List<string> skipped)
    {
        var all = new List<(string, byte[])>();
        long total = 0;
        void Add(string path, byte[] data)
        {
            if (all.Count >= MaxFiles || total + data.Length > MaxTotal) { skipped.Add($"{path}: past what one import takes"); return; }
            var parts = path.Split('/', '\\').Where(p => p != "" && p != ".").ToArray();
            if (parts.Length == 0 || parts.Any(p => p == ".." || p.Contains(':') || p.Contains('\0'))) { skipped.Add($"{path}: not a plain file name"); return; }
            all.Add((string.Join('/', parts), data));
            total += data.Length;
        }
        foreach (var (path, data) in chosen)
        {
            bool zip = data.Length >= 4 && data[0] == 'P' && data[1] == 'K' && data[2] == 3 && data[3] == 4;
            if (!zip) { Add(path, data); continue; }
            string under = path.Replace('\\', '/').Split('/').Last();   // "saves.zip", shown as where they were found
            try
            {
                using var archive = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
                foreach (var entry in archive.Entries)
                {
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
                    if (entry.Length > MaxFile) { skipped.Add($"{entry.FullName}: too big to be a save file"); continue; }
                    using var s = entry.Open();
                    var ms = new MemoryStream();
                    s.CopyTo(ms);
                    Add(under + "/" + entry.FullName, ms.ToArray());
                }
            }
            catch (Exception e) { skipped.Add($"{path}: the zip could not be read ({e.Message})"); }
        }
        return all;
    }

    /// <summary>
    /// The Options window's "Import Original Saves..." in a page (ImportWindow.Run): the original game's
    /// DATA folder (or its game folder, or the MDATA files, or a .zip of either) chosen with the page's
    /// chooser, and its MDATA*.MDR files copied into a scratch folder of the page's file system, under
    /// the upper-case names the original gives them, for the import to read as on the PC. Answers that
    /// folder, or why there is none (both null when the player cancelled).
    /// </summary>
    public static async Task<(string? Path, string? Problem)> OriginalIntoPage(MordorWindow owner)
    {
        bool folder = await OriginalBox.Ask(owner, "Import Original Saves",
            "Choose the original Mordor's DATA folder (or the folder with MORDOR.EXE), or its MDATA files or a .zip of them.",
            "A folder...", "Files or a .zip...");
        var chosen = await Choose(folder);
        if (chosen.Files == null) return (null, chosen.Problem);
        var files = Expand(chosen.Files, new List<string>())
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(Name(f.Rel), @"^MDATA\d+B?\.MDR$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                        && !f.Rel.Split('/').SkipLast(1).Any(CopyFolders.Contains))
            .ToList();
        static string DirOf(string rel) => rel.Contains('/') ? rel[..rel.LastIndexOf('/')] : "";
        // the folder with the characters file, MDATA4 - the shallowest, should there be copies deeper down
        string? from = files.Where(f => Name(f.Rel).Equals("MDATA4.MDR", StringComparison.OrdinalIgnoreCase))
                            .Select(f => DirOf(f.Rel)).OrderBy(d => d.Count(c => c == '/')).ThenBy(d => d.Length).FirstOrDefault();
        if (from == null) return (null, "There is no MDATA4.MDR, the original's characters file, in what was chosen.");
        string stage = Path.Combine(Path.GetTempPath(), "opendejenol-original");
        if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        Directory.CreateDirectory(stage);
        foreach (var (rel, data) in files.Where(f => DirOf(f.Rel) == from))
            File.WriteAllBytes(Path.Combine(stage, Name(rel).ToUpperInvariant()), data);
        return (stage, null);
    }

    /// <summary>What was done: how many files written, and the folder the replaced ones were kept in.</summary>
    public sealed record Done(int Written, string? KeptIn, List<string> Failed);

    /// <summary>
    /// The plan carried out: the new files written, and - when <paramref name="replace"/> - the changed
    /// ones too, each browser file replaced copied into BACKUP first. A file whose copy could not be made
    /// is not replaced.
    /// </summary>
    public static Done Apply(Plan plan, bool replace)
    {
        DungeonState.FlushPending();   // a save put off (DungeonState.DeferSaves) goes first, not over what is imported
        string dir = plan.SavesDir;
        var failed = new List<string>();
        int written = 0;
        string? keptIn = null;
        Directory.CreateDirectory(dir);
        foreach (var item in plan.Items)
        {
            if (item.Same) continue;
            if (item.Existing != null && !replace) continue;
            try
            {
                if (item.Existing != null)
                {
                    keptIn ??= Path.Combine(dir, "BACKUP", "before-pc-import-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
                    SafeFile.Copy(item.Existing, Path.Combine(keptIn, Path.GetFileName(item.Existing)));
                }
                string target = Path.Combine(dir, item.Target);
                SafeFile.WriteAllBytes(target, item.Data);
                // a file of another case of the same name ("bob.json" for Bob): the game's name only
                if (item.Existing != null && Path.GetFileName(item.Existing) != item.Target && File.Exists(item.Existing)) File.Delete(item.Existing);
                written++;
            }
            catch (Exception e) { failed.Add($"{item.Target}: {e.Message}"); }
        }
        return new Done(written, keptIn, failed);
    }
}
