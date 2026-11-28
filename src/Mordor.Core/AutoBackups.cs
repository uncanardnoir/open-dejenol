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
        var files = Saved(savesDir);
        if (files.Count == 0) return null;
        var contents = files.Select(f => (Name: System.IO.Path.GetFileName(f), Bytes: File.ReadAllBytes(f))).ToList();
        string hash = HashOf(contents);
        var newest = List(savesDir).FirstOrDefault();
        if (newest != null && ManifestOf(newest.Path).Hash == hash) return null;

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
        string dir = DirFor(savesDir);
        Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, Prefix + now.ToString(Stamp, System.Globalization.CultureInfo.InvariantCulture) + Ext);
        SafeFile.WriteAllBytes(path, ms.ToArray());
        Prune(savesDir, now);
        return new Entry(path, now, ms.Length, characters);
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
    public static void Restore(string savesDir, Entry backup, DateTime now)
    {
        Take(savesDir, now);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var zip = ZipFile.OpenRead(backup.Path))
            foreach (var e in zip.Entries)
            {
                if (e.Name == Manifest || e.FullName.Contains('/') || e.FullName.Contains('\\')) continue;
                using var s = e.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                SafeFile.WriteAllBytes(System.IO.Path.Combine(savesDir, e.Name), ms.ToArray());
                names.Add(e.Name);
            }
        foreach (string f in Saved(savesDir))
            if (!names.Contains(System.IO.Path.GetFileName(f)))
                try { File.Delete(f); } catch { }
    }

    /// <summary>
    /// The game files (<see cref="Backups.GameFilesIn"/>) less the logs: mods.log is written afresh at every
    /// start, and would make every start a change.
    /// </summary>
    private static List<string> Saved(string savesDir) =>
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
