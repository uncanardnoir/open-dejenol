using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Mordor.Core;

/// <summary>
/// The port's own safety net, beside the original's Backup and Restore (<see cref="Backups"/>, which
/// copies to a directory the player picks): at each start, and every <see cref="Every"/> while the game runs, the saves are put into a zip in
/// <c>saves\BACKUP\auto</c> - every game file <see cref="Backups.GameFilesIn"/> names, the same set
/// the original's Backup copies - unless nothing has changed since the newest one. Every one of
/// the last hours is kept, then one an hour, then one a day (<see cref="Prune"/>).
///
/// It is for what the other safeguards do not cover: a character saved wrong and saved again (the
/// last-good copies, SaveRecovery, are at most five minutes old), a character deleted, a saves folder
/// emptied. A restore takes a backup of the saves as they are first, then writes the backup's files
/// and only then removes the game files the backup does not have, so a failure part way never costs
/// a file.
/// </summary>
public static class AutoBackups
{
    /// <summary>How often a backup is taken while the game runs (it is skipped when nothing has changed).</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    /// <summary>The player's choice in settings.ini (the Saves window): minutes between backups, 0 for only at start.</summary>
    public const string SettingKey = "AutoBackupMinutes";

    /// <summary>The choices the Saves window offers, in minutes; 0 is "only when the game starts".</summary>
    public static readonly int[] Choices = { 5, 15, 30, 60, 0 };

    /// <summary>The minutes between backups this saves folder's settings.ini asks for: <see cref="Every"/> unless it names one of <see cref="Choices"/>.</summary>
    public static int MinutesFor(string savesDir)
    {
        string v = PortSettings.Load(savesDir).AutoBackupMinutes;
        return int.TryParse(v, out int m) && Choices.Contains(m) ? m : (int)Every.TotalMinutes;
    }

    /// <summary>
    /// Every game file in the saves folder (the logs too) in one zip, as the Saves window's download and
    /// "Save a copy" give it: flat, so the import from a PC takes it back as it is.
    /// </summary>
    public static byte[] ZipOf(string savesDir)
    {
        DungeonState.FlushPending();
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (string f in Backups.GameFilesIn(savesDir))
            {
                var e = zip.CreateEntry(System.IO.Path.GetFileName(f), CompressionLevel.Optimal);
                using var s = e.Open();
                s.Write(File.ReadAllBytes(f));
            }
        return ms.ToArray();
    }
    public const int KeepAllHours = 6, KeepHourlyDays = 3, KeepDailyDays = 30;
    private const string Prefix = "saves-", Ext = ".zip", Manifest = "_backup.txt";
    private const string Stamp = "yyyyMMdd-HHmmss";

    /// <summary>A backup: its file, when it was taken, its size, and the characters in it.</summary>
    public sealed record Entry(string Path, DateTime Taken, long Bytes, IReadOnlyList<string> Characters);

    public static string DirFor(string savesDir) => System.IO.Path.Combine(savesDir, "BACKUP", "auto");

    /// <summary>
    /// The saves put into a new backup, unless there are none or they are just as the newest backup
    /// has them; then the old ones beyond the keeping rule go. The backup taken, or null.
    /// </summary>
    public static Entry? Take(string savesDir, DateTime now)
    {
        string? hash = HashOfSaves(savesDir);
        if (hash == null) return null;
        var newest = List(savesDir).FirstOrDefault();
        if (newest != null && ManifestOf(newest.Path).Hash == hash) return null;

        var packed = Pack(savesDir)!;
        string dir = DirFor(savesDir);
        Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, Prefix + now.ToString(Stamp, System.Globalization.CultureInfo.InvariantCulture) + Ext);
        SafeFile.WriteAllBytes(path, packed.Zip);
        Prune(savesDir, now);
        return new Entry(path, now, packed.Zip.Length, packed.Characters);
    }

    /// <summary>
    /// A zip in the backups' form (<see cref="Pack"/>: one from the cloud, CloudSaves) kept among the
    /// backups as taken <paramref name="now"/>, so the Saves window can put it back.
    /// </summary>
    public static void Keep(string savesDir, byte[] zip, DateTime now)
    {
        string dir = DirFor(savesDir);
        Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, Prefix + now.ToString(Stamp, System.Globalization.CultureInfo.InvariantCulture) + Ext);
        if (File.Exists(path)) path = System.IO.Path.Combine(dir, Prefix + now.AddSeconds(1).ToString(Stamp, System.Globalization.CultureInfo.InvariantCulture) + Ext);
        SafeFile.WriteAllBytes(path, zip);
        Prune(savesDir, now);
    }

    /// <summary>The saves packed as a backup packs them, with the hash its manifest carries and the characters in it.</summary>
    public sealed record Packed(byte[] Zip, string Hash, IReadOnlyList<string> Characters);

    /// <summary>
    /// The saves (<see cref="SavedFiles"/>) in one zip, with a manifest of their hash and characters:
    /// the backups' form, and the cloud's (CloudSaves). Null when there are none.
    /// </summary>
    public static Packed? Pack(string savesDir)
    {
        DungeonState.FlushPending();   // a save the browser page put off (DungeonState.DeferSaves) is in it
        var files = SavedFiles(savesDir);
        if (files.Count == 0) return null;
        var contents = files.Select(f => (Name: System.IO.Path.GetFileName(f), Bytes: File.ReadAllBytes(f))).ToList();
        string hash = HashOf(contents);
        var characters = files.Where(Backups.IsCharacterFile).Select(f => System.IO.Path.GetFileNameWithoutExtension(f)).ToList();
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in contents)
            {
                var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var s = e.Open();
                s.Write(bytes);
            }
            var m = zip.CreateEntry(Manifest);
            using (var w = new StreamWriter(m.Open(), new UTF8Encoding(false)))
            {
                w.WriteLine(hash);
                foreach (string c in characters) w.WriteLine(c);
            }
        }
        return new Packed(ms.ToArray(), hash, characters);
    }

    /// <summary>The hash a <see cref="Pack"/> of the saves would carry, without packing them; null when there are none.</summary>
    public static string? HashOfSaves(string savesDir)
    {
        DungeonState.FlushPending();
        var files = SavedFiles(savesDir);
        if (files.Count == 0) return null;
        return HashOf(files.Select(f => (System.IO.Path.GetFileName(f), File.ReadAllBytes(f))));
    }

    /// <summary>
    /// A packed zip checked whole before it is trusted: it opens, its files are flat, its manifest's hash
    /// is the hash of what it holds (so a byte changed anywhere shows), every .json in it reads as JSON,
    /// and it holds at least one file. Null when it is sound, else what is wrong; with the hash and
    /// characters of its manifest.
    /// </summary>
    public static string? Check(byte[] zipBytes, out string hash, out IReadOnlyList<string> characters)
    {
        hash = "";
        characters = Array.Empty<string>();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
            var contents = new List<(string Name, byte[] Bytes)>();
            string? manifest = null;
            foreach (var e in zip.Entries)
            {
                if (e.FullName.Contains('/') || e.FullName.Contains('\\')) return $"it holds a folder ({e.FullName})";
                using var s = e.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                if (e.FullName == Manifest) { manifest = Encoding.UTF8.GetString(ms.ToArray()); continue; }
                contents.Add((e.FullName, ms.ToArray()));
            }
            if (manifest == null) return "it has no manifest";
            if (contents.Count == 0) return "it holds no saves";
            var lines = manifest.Split('\n').Select(l => l.Trim()).ToList();
            string said = lines[0];
            if (HashOf(contents) != said) return "its files are not the ones its manifest names (damaged)";
            foreach (var (name, bytes) in contents)
                if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    try { using var _ = System.Text.Json.JsonDocument.Parse(bytes); }
                    catch (Exception ex) { return $"{name} does not read ({ex.Message})"; }
            hash = said;
            characters = lines.Skip(1).Where(l => l != "").ToList();
            return null;
        }
        catch (Exception ex) { return "it does not open as a zip (" + ex.Message + ")"; }
    }

    /// <summary>The backups, newest first.</summary>
    public static List<Entry> List(string savesDir)
    {
        var found = new List<Entry>();
        string dir = DirFor(savesDir);
        if (!Directory.Exists(dir)) return found;
        foreach (string f in Directory.GetFiles(dir, Prefix + "*" + Ext))
        {
            string stamp = System.IO.Path.GetFileNameWithoutExtension(f)[Prefix.Length..];
            if (!DateTime.TryParseExact(stamp, Stamp, System.Globalization.CultureInfo.InvariantCulture,
                                        System.Globalization.DateTimeStyles.None, out var taken)) continue;
            var (_, characters) = ManifestOf(f);
            found.Add(new Entry(f, taken, new FileInfo(f).Length, characters));
        }
        return found.OrderByDescending(e => e.Taken).ToList();
    }

    /// <summary>
    /// The keeping rule: every backup of the last <see cref="KeepAllHours"/> hours; before that the
    /// newest of each hour for <see cref="KeepHourlyDays"/> days; before that the newest of each day for
    /// <see cref="KeepDailyDays"/> days; the rest are removed. The newest is always kept.
    /// </summary>
    public static void Prune(string savesDir, DateTime now)
    {
        var all = List(savesDir);
        var hours = new HashSet<DateTime>();
        var days = new HashSet<DateTime>();
        for (int i = 0; i < all.Count; i++)
        {
            var e = all[i];
            var age = now - e.Taken;
            var hour = new DateTime(e.Taken.Year, e.Taken.Month, e.Taken.Day, e.Taken.Hour, 0, 0);
            bool keep = i == 0
                        || age.TotalHours < KeepAllHours
                        || age.TotalDays < KeepHourlyDays && hours.Add(hour)
                        || age.TotalDays < KeepDailyDays && days.Add(e.Taken.Date);
            // a backup kept marks its hour and day as had, so an older one that hour or day goes
            if (keep) { hours.Add(hour); days.Add(e.Taken.Date); }
            if (!keep) { try { File.Delete(e.Path); } catch { } }
        }
    }

    /// <summary>
    /// The saves put back as <paramref name="backup"/> has them: the saves as they are now backed up
    /// first; then every file in the backup written (SafeFile); then the game files it does not have
    /// removed.
    /// </summary>
    public static void Restore(string savesDir, Entry backup, DateTime now) =>
        RestoreFrom(savesDir, File.ReadAllBytes(backup.Path), now);

    /// <summary><see cref="Restore"/> from a zip's bytes: one from the cloud (CloudSaves), checked first (<see cref="Check"/>).</summary>
    public static void RestoreFrom(string savesDir, byte[] zipBytes, DateTime now)
    {
        Take(savesDir, now);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read))
            foreach (var e in zip.Entries)
            {
                if (e.Name == Manifest || e.FullName.Contains('/') || e.FullName.Contains('\\')) continue;
                using var s = e.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                SafeFile.WriteAllBytes(System.IO.Path.Combine(savesDir, e.Name), ms.ToArray());
                names.Add(e.Name);
            }
        foreach (string f in SavedFiles(savesDir))
            if (!names.Contains(System.IO.Path.GetFileName(f)))
                try { File.Delete(f); } catch { }
    }

    /// <summary>
    /// The game files (<see cref="Backups.GameFilesIn"/>) less the logs: mods.log is written afresh at every
    /// start, and would make every start a change.
    /// </summary>
    public static List<string> SavedFiles(string savesDir) =>
        Backups.GameFilesIn(savesDir).Where(f => !f.EndsWith(".log", StringComparison.OrdinalIgnoreCase)).ToList();

    private static string HashOf(IEnumerable<(string Name, byte[] Bytes)> contents)
    {
        using var sha = SHA256.Create();
        foreach (var (name, bytes) in contents.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            byte[] n = Encoding.UTF8.GetBytes(name + "\n");
            sha.TransformBlock(n, 0, n.Length, null, 0);
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!);
    }

    private static (string Hash, List<string> Characters) ManifestOf(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var m = zip.GetEntry(Manifest);
            if (m == null) return ("", new List<string>());
            using var r = new StreamReader(m.Open());
            string hash = r.ReadLine() ?? "";
            var characters = new List<string>();
            while (r.ReadLine() is { } line) if (line.Trim() != "") characters.Add(line.Trim());
            return (hash, characters);
        }
        catch { return ("", new List<string>()); }
    }
}
