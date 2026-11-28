using System.Globalization;

namespace Mordor.Core;

/// <summary>A file in the cloud's app folder: its id there, name, when it was last written, size, and the small labels kept with it.</summary>
public sealed record CloudFile(string Id, string Name, DateTime Modified, long Size, IReadOnlyDictionary<string, string> Props);

/// <summary>
/// A cloud drive's app folder, as the saves' sync needs it: a flat list of named files with small
/// labels. One provider is one of these (the browser's Google Drive, GoogleDriveStore); the sync
/// itself (<see cref="CloudSaves"/>) is the same for every provider.
/// </summary>
public interface ICloudStore
{
    Task<List<CloudFile>> List();
    Task<byte[]> Read(CloudFile file);
    /// <summary>A file written whole: a new one, or <paramref name="replacing"/>'s contents and labels replaced.</summary>
    Task<CloudFile> Write(string name, byte[] data, IReadOnlyDictionary<string, string> props, CloudFile? replacing);
    Task Delete(CloudFile file);
}

/// <summary>The cloud wants the player to sign in again (an expired or withdrawn permission).</summary>
public sealed class CloudSignInException : Exception
{
    public CloudSignInException(string message) : base(message) { }
}

/// <summary>
/// The saves kept in the player's own cloud drive and shared by their devices (docs/MOBILE_AND_CLOUD.md,
/// Phase M3). The port's own; the original has nothing like it.
///
/// The saves folder is one world - characters and shared tables change together - so it travels whole,
/// as one zip in the AutoBackups form (<see cref="AutoBackups.Pack"/>), never merged file by file:
///  - <c>world.zip</c>: the saves as last sent, labelled with their hash, the device and the time;
///  - <c>lease.txt</c>: which device is playing, renewed every few minutes while it plays;
///  - <c>snapshot-yyyyMMdd.zip</c>: one a day for a week, then one a week for five, for going back;
///  - <c>conflict-yyyyMMdd-HHmmss.zip</c>: the cloud's saves when the player chose this device's over them.
///
/// The device always saves to its own storage first, as without the cloud; the cloud is brought up to
/// date from it (<see cref="Push"/>), and is read only at the main menu (<see cref="Start"/>), before a
/// character is loaded. Which way the saves go is told by the hash both sides last agreed on, the base,
/// kept in this device's settings.ini: whichever side has not changed since takes the other's; when both
/// have, the player chooses, and the side not chosen is kept (an automatic backup here, a conflict
/// copy in the cloud). Every zip is checked whole (<see cref="AutoBackups.Check"/>) before it is sent and
/// before it is used. A damaged cloud copy is never put over the device's saves: the device's are sent
/// in its place, or, on a device with none, the newest snapshot that checks out is used. Putting saves in place goes through AutoBackups.RestoreFrom, which
/// takes a backup of the device's saves first.
/// </summary>
public sealed class CloudSaves
{
    /// <summary>settings.ini: the provider the saves are kept with ("GoogleDrive"), empty when none.</summary>
    public const string OnKey = "CloudSaves";
    /// <summary>settings.ini: this device's id for the lease, made once.</summary>
    public const string DeviceKey = "CloudDevice";
    /// <summary>settings.ini: the hash this device and the cloud last agreed on.</summary>
    public const string BaseKey = "CloudBase";

    public const string WorldName = "world.zip", LeaseName = "lease.txt";
    public const string SnapshotPrefix = "snapshot-", ConflictPrefix = "conflict-";
    /// <summary>A lease renewed within this long means its device is playing.</summary>
    public static readonly TimeSpan LeaseFresh = TimeSpan.FromMinutes(10);
    /// <summary>How often a playing device renews its lease, changed saves or not.</summary>
    public static readonly TimeSpan Heartbeat = TimeSpan.FromMinutes(4);
    public const int KeepDailyDays = 7, KeepWeeklyDays = 35, KeepConflictDays = 30;

    public enum Outcome
    {
        /// <summary>The device and the cloud already agree (or there is nothing anywhere).</summary>
        Same,
        /// <summary>The device's saves were sent.</summary>
        Uploaded,
        /// <summary>The cloud's saves were put in place of the device's.</summary>
        Downloaded,
        /// <summary>Both changed since they last agreed: the player chooses (<see cref="Resolve"/>).</summary>
        Conflict,
        /// <summary>Another device holds the lease: the player chooses (<see cref="Start"/> with takeOver).</summary>
        OpenElsewhere,
        /// <summary>The sync has stopped until the next start: another device took over, or the cloud has saves this one has not got.</summary>
        Held,
        /// <summary>The cloud could not be reached or used; the device's saves are as they were.</summary>
        Failed,
    }

    /// <summary>One side's saves: their hash, where and when they were saved, the characters in them.</summary>
    public sealed record Side(string Hash, string Device, DateTime At, IReadOnlyList<string> Characters);

    /// <summary>What a sync did. <paramref name="SettingsChanged"/>: the player's settings here were changed to the cloud's.</summary>
    public sealed record Result(Outcome Outcome, string Message, Side? Cloud = null, Side? Here = null, bool NeedsSignIn = false,
                                bool SettingsChanged = false);

    private readonly ICloudStore _store;
    private readonly string _savesDir;
    private readonly string _device, _deviceName;
    private readonly Func<DateTime> _utcNow;
    private DateTime _leaseRenewed = DateTime.MinValue;
    private byte[]? _conflictZip;
    private Side? _conflictCloud;

    /// <summary>Why the sync stopped, until the next <see cref="Start"/>; null while it runs.</summary>
    public string? Halted { get; private set; }

    /// <summary>When the device's saves last reached the cloud or came from it, UTC.</summary>
    public DateTime? LastSynced { get; private set; }

    public CloudSaves(ICloudStore store, string savesDir, string deviceName, Func<DateTime>? utcNow = null)
    {
        _store = store;
        _savesDir = savesDir;
        _deviceName = deviceName;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _device = DeviceId(savesDir);
    }

    /// <summary>This device's id, made and kept in settings.ini the first time.</summary>
    public static string DeviceId(string savesDir)
    {
        string id = PortSettings.Read(savesDir, DeviceKey);
        if (id.Length >= 8) return id;
        id = Guid.NewGuid().ToString("N");
        PortSettings.Write(savesDir, DeviceKey, id);
        return id;
    }

    public string Base
    {
        get => PortSettings.Read(_savesDir, BaseKey);
        private set => PortSettings.Write(_savesDir, BaseKey, value);
    }

    /// <summary>
    /// At the main menu: the lease looked at, then the device's saves and the cloud's brought together.
    /// <paramref name="mayReplace"/> false (a character is in play) holds rather than replacing the
    /// device's saves. <paramref name="takeOver"/> plays here although another device holds the lease.
    /// </summary>
    public async Task<Result> Start(bool mayReplace, bool takeOver = false)
    {
        Halted = null;
        _conflictZip = null;
        try
        {
            var files = await _store.List();
            if (!takeOver && Lease(files) is { } lease && lease.Device != _device && _utcNow() - lease.At < LeaseFresh)
                return new Result(Outcome.OpenElsewhere,
                    $"Your saves are open on {lease.Name}, which was playing {Ago(lease.At)}.",
                    Cloud: new Side("", lease.Name, lease.At, Array.Empty<string>()));

            string? here = AutoBackups.HashOfSaves(_savesDir);
            var (cloud, cloudZip, damaged) = await Sound(World(files));
            string? note = null;
            if (damaged != null)
            {
                // a damaged cloud copy never takes saves from this device: if it has any, they go up in
                // its place; only a device with none takes the newest sound snapshot
                if (here != null)
                {
                    var sent = await Upload(files, $"The cloud's copy of your saves was damaged ({damaged}); this device's were sent in its place.");
                    return await Finish(sent, files, mayReplace);
                }
                foreach (var snap in files.Where(f => SnapshotDay(f.Name) != null).OrderByDescending(f => f.Modified))
                {
                    (cloud, cloudZip, _) = await Sound(snap);
                    if (cloud != null) break;
                }
                note = cloud == null ? $"The cloud's copy of your saves was damaged ({damaged}), and no earlier copy there could be read."
                                     : $"The cloud's copy of your saves was damaged ({damaged}); the newest sound copy, saved {Ago(cloud.At)}, was used.";
            }
            string b = Base;
            Result result;
            if (cloud == null && here == null) result = new Result(Outcome.Same, Join(note, "Nothing is saved yet, here or in the cloud."));
            else if (cloud == null) result = await Upload(files, Join(note, "Your saves were sent to the cloud."));
            else if (here == cloud.Hash)
            {
                Base = here;
                LastSynced = _utcNow();
                result = new Result(Outcome.Same, Join(note, "Your saves here and in the cloud are the same."), cloud);
            }
            else if (here == null || here == b)
            {
                if (!mayReplace) return Hold($"The cloud has newer saves, from {cloud.Device} {Ago(cloud.At)}; they are brought here at the main menu.", cloud);
                Download(cloudZip!, cloud);
                result = new Result(Outcome.Downloaded, Join(note, $"Your saves were brought from the cloud (saved on {cloud.Device} {Ago(cloud.At)})."), cloud);
            }
            else if (cloud.Hash == b) result = await Upload(files, Join(note, "Your saves were sent to the cloud."));
            else
            {
                if (!mayReplace) return Hold($"The cloud has saves from {cloud.Device} that this device has not got, and this device has some the cloud has not; you choose between them at the main menu.", cloud);
                _conflictZip = cloudZip;
                _conflictCloud = cloud;
                var packed = AutoBackups.Pack(_savesDir);
                var mine = new Side(here, _deviceName, LastChange(), packed?.Characters ?? Array.Empty<string>());
                return new Result(Outcome.Conflict,
                    Join(note, "Both this device and the cloud have saves the other has not seen."), cloud, mine);
            }
            return await Finish(result, files, mayReplace);
        }
        catch (CloudSignInException e) { return new Result(Outcome.Failed, e.Message, NeedsSignIn: true); }
        catch (Exception e) { return new Result(Outcome.Failed, "The cloud could not be reached: " + e.Message); }
    }

    /// <summary>After a <see cref="Outcome.Conflict"/>: the cloud's saves put here, or this device's sent over them (the cloud's kept as a conflict copy).</summary>
    public async Task<Result> Resolve(bool keepCloud)
    {
        if (_conflictZip == null || _conflictCloud == null) return new Result(Outcome.Failed, "There is nothing to choose between.");
        var zip = _conflictZip;
        var cloud = _conflictCloud;
        _conflictZip = null;
        _conflictCloud = null;
        try
        {
            var files = await _store.List();
            Result result;
            if (keepCloud)
            {
                Download(zip, cloud);
                result = new Result(Outcome.Downloaded, "The cloud's saves are in place; this device's were kept as an automatic backup.", cloud);
            }
            else
            {
                // the cloud's saves kept here too, as an automatic backup the Saves window can put back
                AutoBackups.Keep(_savesDir, zip, _utcNow().ToLocalTime());
                await _store.Write(ConflictPrefix + _utcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip", zip,
                                   new Dictionary<string, string> { ["hash"] = cloud.Hash, ["device"] = cloud.Device }, null);
                result = await Upload(files, "This device's saves were sent; the cloud's were kept as an automatic backup here, and as a conflict copy in the cloud.");
            }
            return await Finish(result, await _store.List(), mayApply: true);
        }
        catch (CloudSignInException e) { return new Result(Outcome.Failed, e.Message, NeedsSignIn: true); }
        catch (Exception e) { return new Result(Outcome.Failed, "The cloud could not be reached: " + e.Message); }
    }

    /// <summary>
    /// While playing: the device's saves sent when they changed, unless another device has taken over or
    /// the cloud has moved on since they last agreed (then the sync holds until the next start, and the
    /// device's saves stay as they are). The lease renewed every <see cref="Heartbeat"/>.
    /// </summary>
    public async Task<Result> Push()
    {
        if (Halted != null) return new Result(Outcome.Held, Halted);
        try
        {
            string? here = AutoBackups.HashOfSaves(_savesDir);
            bool changed = here != null && here != Base;
            if (!changed && _utcNow() - _leaseRenewed < Heartbeat && !SettingsChangedHere()) return new Result(Outcome.Same, "Up to date.");
            var files = await _store.List();
            if (Lease(files) is { } lease && lease.Device != _device)
                return Hold($"Your saves are now being played on {lease.Name}; this device stopped sending them. Its own saves are kept here.", null);
            var world = World(files);
            if (world != null && world.Props.TryGetValue("hash", out var cloudHash) && cloudHash != Base)
                return Hold($"The cloud has saves from {Label(world, "name")} that this device has not got; this device stopped sending its own, which are kept here.", null);
            var result = changed ? await Upload(files, "Saved to the cloud.") : new Result(Outcome.Same, "Up to date.");
            return await Finish(result, files, mayApply: false);
        }
        catch (CloudSignInException e) { return new Result(Outcome.Failed, e.Message, NeedsSignIn: true); }
        catch (Exception e) { return new Result(Outcome.Failed, "The cloud could not be reached: " + e.Message); }
    }

    /// <summary>A sync that went through: the lease renewed, and the settings brought together with the cloud's.</summary>
    private async Task<Result> Finish(Result result, List<CloudFile> files, bool mayApply)
    {
        if (result.Outcome == Outcome.Failed) return result;
        await RenewLease(files);
        return await SyncSettings(files, mayApply)
            ? result with { SettingsChanged = true, Message = result.Message + " Your settings were brought from the cloud too." }
            : result;
    }

    // ---- the player's settings (their share of settings.ini) ----

    /// <summary>The cloud's copy of the player's settings: <see cref="SharedSettings"/>, labelled with its hash.</summary>
    public const string SettingsName = "settings.ini";
    /// <summary>settings.ini: the hash of the settings this device and the cloud last agreed on.</summary>
    public const string SettingsBaseKey = "CloudSettingsBase";

    /// <summary>
    /// The keys of settings.ini's "Loading Information" that belong to the device, not the player: the
    /// frame's place, the notices it has shown, its backups' schedule and date, the PC's music player,
    /// and this sync's own bookkeeping. Everything else there - the Options window's boxes and volumes,
    /// the character last played - travels.
    /// </summary>
    private static readonly HashSet<string> DeviceKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "NotFirstTime", "Limited", "Frame", "LastBackup", "Music", "SoundCanvas",
        AutoBackups.SettingKey, OnKey, DeviceKey, BaseKey, SettingsBaseKey,
    };

    /// <summary>
    /// Whether a key of settings.ini travels with the saves: the Options window's ("Loading Information",
    /// less <see cref="DeviceKeys"/>) and every mod's (<c>[Mod:id]</c>: enabled, and its settings) but a
    /// mod window's place (<c>Window.*</c>). Not the fonts: a phone has not the PC's.
    /// </summary>
    public static bool Travels(string section, string key) =>
        section.Equals("Loading Information", StringComparison.OrdinalIgnoreCase) ? !DeviceKeys.Contains(key)
        : section.StartsWith("Mod:", StringComparison.OrdinalIgnoreCase) && !key.StartsWith("Window.", StringComparison.OrdinalIgnoreCase);

    /// <summary>The settings that travel, in one form whatever the file's order: sections and keys sorted.</summary>
    public static string SharedSettings(string savesDir) => Canonical(Ini.Read(PortSettings.PathFor(savesDir)).Entries());

    private static string Canonical(IEnumerable<(string Section, string Key, string Value)> entries)
    {
        var text = new System.Text.StringBuilder();
        string? section = null;
        foreach (var e in Distinct(entries).OrderBy(e => e.Section, StringComparer.Ordinal).ThenBy(e => e.Key, StringComparer.Ordinal))
        {
            if (e.Section != section) { text.Append('[').Append(e.Section).Append("]\n"); section = e.Section; }
            text.Append(e.Key).Append('=').Append(e.Value).Append('\n');
        }
        return text.ToString();
    }

    /// <summary>The travelling keys, each once (the first, as the Ini reads it).</summary>
    private static IEnumerable<(string Section, string Key, string Value)> Distinct(IEnumerable<(string Section, string Key, string Value)> entries) =>
        entries.Where(e => Travels(e.Section, e.Key))
               .GroupBy(e => (e.Section.ToLowerInvariant(), e.Key.ToLowerInvariant())).Select(g => g.First());

    private static IEnumerable<(string Section, string Key, string Value)> Parse(string text) =>
        Ini.Parse(text.Split('\n')).Entries();

    /// <summary>The cloud's settings written into this device's settings.ini, its own keys left alone. Whether anything changed.</summary>
    public static bool ApplySettings(string savesDir, string text)
    {
        string path = PortSettings.PathFor(savesDir);
        var local = Ini.Read(path);
        bool changed = false;
        foreach (var (section, key, value) in Distinct(Parse(text)))
            if (!local.Has(section, key) || local.Text(section, key) != value)
            {
                local.Set(section, key, value);
                changed = true;
            }
        if (changed)
        {
            Directory.CreateDirectory(savesDir);
            local.Write(path);
        }
        return changed;
    }

    private static string HashText(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    /// <summary>
    /// The settings brought together with the cloud's, as the saves are: the side unchanged since they
    /// last agreed takes the other's (this device takes the cloud's only when <paramref name="mayApply"/>,
    /// at the main menu, before the mods read them); both changed, this device's go up - settings are
    /// small things, not worth a question. The first time, the two are merged key by key, the side with
    /// more settings set winning where they differ (a fresh browser's handful of defaults does not
    /// overwrite a PC's). Whether this device's settings changed.
    /// </summary>
    private async Task<bool> SyncSettings(List<CloudFile> files, bool mayApply)
    {
        string local = SharedSettings(_savesDir), mine = HashText(local);
        string b = PortSettings.Read(_savesDir, SettingsBaseKey);
        var cloudFile = files.Where(f => f.Name == SettingsName).OrderByDescending(f => f.Modified).FirstOrDefault();
        string cloudHash = cloudFile != null && cloudFile.Props.TryGetValue("hash", out var h) ? h : "";
        async Task Send(string text, string hash)
        {
            await _store.Write(SettingsName, System.Text.Encoding.UTF8.GetBytes(text), new Dictionary<string, string>
            {
                ["hash"] = hash, ["device"] = _device, ["name"] = Short(_deviceName),
                ["at"] = _utcNow().ToString("o", CultureInfo.InvariantCulture),
            }, cloudFile);
            PortSettings.Write(_savesDir, SettingsBaseKey, hash);
        }
        if (cloudFile == null)
        {
            if (local != "") await Send(local, mine);
            return false;
        }
        if (cloudHash == mine) { PortSettings.Write(_savesDir, SettingsBaseKey, mine); return false; }
        if (b == "")
        {
            if (!mayApply) return false;
            string cloud = System.Text.Encoding.UTF8.GetString(await _store.Read(cloudFile));
            var here = Distinct(Parse(local)).ToList();
            var there = Distinct(Parse(cloud)).ToList();
            var (first, second) = there.Count >= here.Count ? (there, here) : (here, there);
            string merged = Canonical(first.Concat(second));
            bool changed = ApplySettings(_savesDir, merged);
            string mergedHash = HashText(merged);
            if (mergedHash != cloudHash) await Send(merged, mergedHash);
            else PortSettings.Write(_savesDir, SettingsBaseKey, mergedHash);
            return changed;
        }
        if (mine == b)
        {
            if (!mayApply) return false;
            bool changed = ApplySettings(_savesDir, System.Text.Encoding.UTF8.GetString(await _store.Read(cloudFile)));
            PortSettings.Write(_savesDir, SettingsBaseKey, cloudHash);
            return changed;
        }
        await Send(local, mine);
        return false;
    }

    private bool SettingsChangedHere() => HashText(SharedSettings(_savesDir)) != PortSettings.Read(_savesDir, SettingsBaseKey);

    // ---- the parts ----

    private Result Hold(string why, Side? cloud)
    {
        Halted = why;
        return new Result(Outcome.Held, why, cloud);
    }

    private void Download(byte[] zip, Side cloud)
    {
        AutoBackups.RestoreFrom(_savesDir, zip, _utcNow().ToLocalTime());
        Base = cloud.Hash;
        LastSynced = _utcNow();
    }

    /// <summary>The device's saves packed, checked, and sent as world.zip; a day's snapshot kept; old ones let go.</summary>
    private async Task<Result> Upload(List<CloudFile> files, string said)
    {
        var packed = AutoBackups.Pack(_savesDir);
        if (packed == null) return new Result(Outcome.Same, "Nothing is saved here yet.");
        if (AutoBackups.Check(packed.Zip, out _, out _) is string problem)
            return new Result(Outcome.Failed, $"A save on this device does not read ({problem}), so it was not sent; the cloud's copy is as it was.");
        var now = _utcNow();
        var props = new Dictionary<string, string>
        {
            ["hash"] = packed.Hash,
            ["device"] = _device,
            ["name"] = Short(_deviceName),
            ["at"] = now.ToString("o", CultureInfo.InvariantCulture),
        };
        await _store.Write(WorldName, packed.Zip, props, World(files));
        Base = packed.Hash;
        LastSynced = now;
        await Snapshot(files, packed.Zip, props, now);
        return new Result(Outcome.Uploaded, said, Here: new Side(packed.Hash, _deviceName, now, packed.Characters));
    }

    private async Task Snapshot(List<CloudFile> files, byte[] zip, Dictionary<string, string> props, DateTime now)
    {
        string today = SnapshotPrefix + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".zip";
        if (!files.Any(f => f.Name == today)) await _store.Write(today, zip, props, null);
        foreach (var f in Prunable(files, now)) await _store.Delete(f);
    }

    /// <summary>
    /// The snapshots past keeping: every one of the last <see cref="KeepDailyDays"/> days is kept, then
    /// the newest of each week up to <see cref="KeepWeeklyDays"/> days; conflict copies for
    /// <see cref="KeepConflictDays"/> days.
    /// </summary>
    public static List<CloudFile> Prunable(IEnumerable<CloudFile> files, DateTime utcNow)
    {
        var gone = new List<CloudFile>();
        var weeks = new HashSet<string>();
        foreach (var (f, day) in files.Select(f => (f, Day: SnapshotDay(f.Name))).Where(x => x.Day != null).OrderByDescending(x => x.Day))
        {
            double age = (utcNow.Date - day!.Value).TotalDays;
            string week = ISOWeek.GetYear(day.Value) + "-" + ISOWeek.GetWeekOfYear(day.Value);
            bool keep = age < KeepDailyDays || age < KeepWeeklyDays && !weeks.Contains(week);
            if (keep) weeks.Add(week); else gone.Add(f);
        }
        gone.AddRange(files.Where(f => f.Name.StartsWith(ConflictPrefix, StringComparison.Ordinal) && utcNow - f.Modified > TimeSpan.FromDays(KeepConflictDays)));
        return gone;
    }

    private static DateTime? SnapshotDay(string name) =>
        name.StartsWith(SnapshotPrefix, StringComparison.Ordinal) && name.EndsWith(".zip", StringComparison.Ordinal)
        && DateTime.TryParseExact(name[SnapshotPrefix.Length..^4], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;

    /// <summary>A cloud zip read and checked whole: its side and bytes, or what is wrong with it; all null when there is no file.</summary>
    private async Task<(Side? Side, byte[]? Zip, string? Damaged)> Sound(CloudFile? f)
    {
        if (f == null) return (null, null, null);
        byte[] zip = await _store.Read(f);
        if (AutoBackups.Check(zip, out string hash, out var characters) is string problem) return (null, null, problem);
        return (new Side(hash, Label(f, "name"), At(f), characters), zip, null);
    }

    private async Task RenewLease(List<CloudFile> files)
    {
        var now = _utcNow();
        await _store.Write(LeaseName, new byte[] { (byte)'\n' }, new Dictionary<string, string>
        {
            ["device"] = _device,
            ["name"] = Short(_deviceName),
            ["at"] = now.ToString("o", CultureInfo.InvariantCulture),
        }, files.Where(f => f.Name == LeaseName).OrderByDescending(f => f.Modified).FirstOrDefault());
        _leaseRenewed = now;
    }

    private static (string Device, string Name, DateTime At)? Lease(List<CloudFile> files)
    {
        var f = files.Where(f => f.Name == LeaseName).OrderByDescending(f => f.Modified).FirstOrDefault();
        if (f == null || !f.Props.TryGetValue("device", out var device)) return null;
        return (device, Label(f, "name"), At(f));
    }

    private static CloudFile? World(List<CloudFile> files) =>
        files.Where(f => f.Name == WorldName).OrderByDescending(f => f.Modified).FirstOrDefault();

    private static string Label(CloudFile f, string key) => f.Props.TryGetValue(key, out var v) && v != "" ? v : "another device";

    private static DateTime At(CloudFile f) =>
        f.Props.TryGetValue("at", out var v) && DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
            ? at.ToUniversalTime() : f.Modified;

    /// <summary>When the device's saves last changed: the newest save file's time.</summary>
    private DateTime LastChange()
    {
        var times = AutoBackups.SavedFiles(_savesDir).Select(File.GetLastWriteTimeUtc).ToList();
        return times.Count == 0 ? _utcNow() : times.Max();
    }

    private string Ago(DateTime utc)
    {
        var age = _utcNow() - utc;
        if (age < TimeSpan.FromMinutes(1)) return "just now";
        if (age < TimeSpan.FromHours(1)) return $"{(int)age.TotalMinutes} minute{((int)age.TotalMinutes == 1 ? "" : "s")} ago";
        var local = utc.ToLocalTime();
        return local.Date == _utcNow().ToLocalTime().Date
            ? "at " + local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : "on " + local.ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>A label's value kept short (a cloud's labels are small: Google Drive's take 124 bytes with their key).</summary>
    private static string Short(string s) => s.Length <= 60 ? s : s[..60];

    private static string Join(string? note, string text) => note == null ? text : note + "\n\n" + text;
}
