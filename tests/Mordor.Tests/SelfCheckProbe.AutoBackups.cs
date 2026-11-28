using Mordor.Core;

public static partial class SelfCheckProbe
{
    /// <summary>The automatic backups taken at each start (AutoBackups), in a scratch saves folder.</summary>
    private static void AutoBackupChecks()
    {
        Console.WriteLine("\nautomatic backups of the saves (AutoBackups)");
        string saves = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mordor-autobackup-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        try
        {
            Character Make(string name) => new() { Name = name, Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } } };
            var t0 = new DateTime(2026, 11, 22, 12, 0, 0);
            Check("an empty saves folder: no backup", AutoBackups.Take(saves, t0) == null, true);

            Make("Ann").Save(Path.Combine(saves, "Ann.json"));
            Make("Hob").Save(Path.Combine(saves, "Hob.json"));
            File.WriteAllText(Path.Combine(saves, "store.json"), "{}");
            File.WriteAllText(Path.Combine(saves, "mods.log"), "a");
            var first = AutoBackups.Take(saves, t0);
            Check("the first: taken, into saves\\BACKUP\\auto, naming its characters",
                  $"{first != null} {Path.GetDirectoryName(first?.Path) == AutoBackups.DirFor(saves)} {string.Join(",", first?.Characters ?? new List<string>())}",
                  "True True Ann,Hob");

            File.WriteAllText(Path.Combine(saves, "mods.log"), "b");
            Check("nothing changed but mods.log (written afresh each start): none taken", AutoBackups.Take(saves, t0.AddMinutes(1)) == null, true);
            File.WriteAllText(Path.Combine(saves, "store.json"), "{ }");
            Check("a save changed: taken", AutoBackups.Take(saves, t0.AddMinutes(2)) != null, true);

            // thirty days of two a day, then today's: every one of the last six hours, one an hour for three
            // days, one a day for thirty
            for (int d = 30; d >= 1; d--)
                for (int h = 0; h < 2; h++)
                {
                    File.AppendAllText(Path.Combine(saves, "store.json"), " ");
                    AutoBackups.Take(saves, t0.AddDays(-d).AddHours(h));
                }
            File.AppendAllText(Path.Combine(saves, "store.json"), " ");
            AutoBackups.Take(saves, t0.AddHours(1));
            var kept = AutoBackups.List(saves);
            Check("kept: today's all, both of the last two days, then one a day back to thirty days",
                  $"{kept.Count} {kept[0].Taken:MM-dd HH:mm} {kept[^1].Taken:MM-dd HH:mm}", "34 11-22 13:00 10-24 13:00");

            // a character deleted and a stray file added, then the newest backup put back
            string ann = File.ReadAllText(Path.Combine(saves, "Ann.json"));
            File.Delete(Path.Combine(saves, "Ann.json"));
            File.WriteAllText(Path.Combine(saves, "Zed.json"), File.ReadAllText(Path.Combine(saves, "Hob.json")).Replace("\"Hob\"", "\"Zed\""));
            var newest = kept[0];
            AutoBackups.Restore(saves, newest, t0.AddHours(2));
            Check("a restore: the deleted character back as it was, the one the backup lacks gone",
                  $"{File.Exists(Path.Combine(saves, "Ann.json")) && File.ReadAllText(Path.Combine(saves, "Ann.json")) == ann} {File.Exists(Path.Combine(saves, "Zed.json"))}",
                  "True False");
            Check("... and the saves as they were before it backed up first, Zed in them",
                  AutoBackups.List(saves)[0].Characters.Contains("Zed"), true);
            Check("the interval: 15 minutes unless settings.ini names one of the choices",
                  $"{AutoBackups.MinutesFor(saves)}", "15");
            PortSettings.Write(saves, AutoBackups.SettingKey, "0");
            string atStart = $"{AutoBackups.MinutesFor(saves)}";
            PortSettings.Write(saves, AutoBackups.SettingKey, "7");
            Check("... 0 (only at start) taken, 7 (not offered) read as the default", $"{atStart} {AutoBackups.MinutesFor(saves)}", "0 15");
            using (var copy = new System.IO.Compression.ZipArchive(new MemoryStream(AutoBackups.ZipOf(saves))))
                Check("the saves as one zip (the download): flat, every game file, logs too, settings.ini not",
                      string.Join(",", copy.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal)),
                      "Ann.json,Hob.json,mods.log,store.json");
            Check("settings.ini is never in a backup (it is the device's, as the original's Backup leaves it)",
                  Backups.IsGameFile(Path.Combine(saves, PortSettings.FileName)), false);
        }
        finally { try { Directory.Delete(saves, true); } catch { } }
    }
}
