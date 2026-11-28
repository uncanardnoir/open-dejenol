using System.Text;
using Mordor.Core;

public static partial class SelfCheckProbe
{
    /// <summary>A cloud drive's app folder in memory, for CloudSaves.</summary>
    private sealed class FakeCloud : ICloudStore
    {
        public readonly List<(CloudFile File, byte[] Data)> Files = new();
        private int _next;
        public Func<DateTime> Now = () => DateTime.UtcNow;

        public Task<List<CloudFile>> List() => Task.FromResult(Files.Select(f => f.File).ToList());
        public Task<byte[]> Read(CloudFile file) => Task.FromResult(Files.First(f => f.File.Id == file.Id).Data.ToArray());
        public Task<CloudFile> Write(string name, byte[] data, IReadOnlyDictionary<string, string> props, CloudFile? replacing)
        {
            if (replacing != null) Files.RemoveAll(f => f.File.Id == replacing.Id);
            var file = new CloudFile(replacing?.Id ?? (++_next).ToString(), name, Now(), data.Length, new Dictionary<string, string>(props));
            Files.Add((file, data.ToArray()));
            return Task.FromResult(file);
        }
        public Task Delete(CloudFile file) { Files.RemoveAll(f => f.File.Id == file.Id); return Task.CompletedTask; }
        public bool Has(string prefix) => Files.Any(f => f.File.Name.StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <summary>The saves kept in a cloud and shared by two devices (CloudSaves), with a cloud in memory.</summary>
    private static void CloudSaveChecks()
    {
        Console.WriteLine("\nthe saves kept in the cloud, shared by devices (CloudSaves)");
        string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mordor-cloud-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        try
        {
            string a = Directory.CreateDirectory(Path.Combine(root, "a")).FullName;
            string b = Directory.CreateDirectory(Path.Combine(root, "b")).FullName;
            var clock = new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);
            var cloud = new FakeCloud { Now = () => clock };
            CloudSaves.Result Run(Task<CloudSaves.Result> t) => t.GetAwaiter().GetResult();
            Character Make(string name) => new() { Name = name, Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } } };
            string Same(string x, string y) => $"{AutoBackups.HashOfSaves(x) == AutoBackups.HashOfSaves(y)}";

            Make("Ann").Save(Path.Combine(a, "Ann.json"));
            File.WriteAllText(Path.Combine(a, "store.json"), "{\"shelf\":1}");
            var pc = new CloudSaves(cloud, a, "PC", () => clock);
            var phone = new CloudSaves(cloud, b, "Phone", () => clock);

            var r = Run(pc.Start(mayReplace: true));
            Check("the first device, an empty cloud: its saves sent, with the lease and the day's snapshot",
                  $"{r.Outcome} {cloud.Has(CloudSaves.WorldName)} {cloud.Has(CloudSaves.LeaseName)} {cloud.Has(CloudSaves.SnapshotPrefix)}",
                  "Uploaded True True True");

            clock = clock.AddMinutes(2);
            r = Run(phone.Start(mayReplace: true));
            Check("a second device while the first plays: told where they are open, nothing changed",
                  $"{r.Outcome} {r.Cloud?.Device} {AutoBackups.SavedFiles(b).Count}", "OpenElsewhere PC 0");
            r = Run(phone.Start(mayReplace: true, takeOver: true));
            Check("... continued there: the cloud's saves brought down whole", $"{r.Outcome} {Same(a, b)}", "Downloaded True");

            File.WriteAllText(Path.Combine(a, "store.json"), "{\"shelf\":2}");
            clock = clock.AddMinutes(1);
            r = Run(pc.Push());
            Check("the first device, still playing, saves: it stops sending, as the other took over",
                  $"{r.Outcome} {pc.Halted != null} {Run(pc.Push()).Outcome}", "Held True Held");

            File.WriteAllText(Path.Combine(b, "store.json"), "{\"shelf\":3}");
            clock = clock.AddMinutes(1);
            r = Run(phone.Push());
            Check("the second device saves: sent", $"{r.Outcome} {Run(phone.Push()).Outcome}", "Uploaded Same");

            clock = clock.AddMinutes(20);
            r = Run(pc.Start(mayReplace: false));
            Check("the first device again, in play, both sides changed: held, its saves untouched",
                  $"{r.Outcome} {File.ReadAllText(Path.Combine(a, "store.json"))}", "Held {\"shelf\":2}");
            r = Run(pc.Start(mayReplace: true));
            Check("... at the main menu: the choice, naming the other device", $"{r.Outcome} {r.Cloud?.Device} {r.Here?.Characters.Count}", "Conflict Phone 1");
            r = Run(pc.Resolve(keepCloud: false));
            Check("... this device's kept: sent, the cloud's kept as a backup here and a conflict copy there",
                  $"{r.Outcome} {cloud.Has(CloudSaves.ConflictPrefix)} {AutoBackups.List(a).Count} {File.ReadAllText(Path.Combine(a, "store.json"))}", "Uploaded True 1 {\"shelf\":2}");

            clock = clock.AddMinutes(20);
            r = Run(phone.Start(mayReplace: true));
            Check("the second device, unchanged since: the first's saves brought down, its own kept as a backup",
                  $"{r.Outcome} {File.ReadAllText(Path.Combine(b, "store.json"))} {AutoBackups.List(b).Count > 0}", "Downloaded {\"shelf\":2} True");

            // a damaged cloud copy: a byte changed in world.zip
            int w = cloud.Files.FindIndex(f => f.File.Name == CloudSaves.WorldName);
            var bad = cloud.Files[w].Data.ToArray();
            bad[bad.Length / 2] ^= 0x5A;
            cloud.Files[w] = (cloud.Files[w].File, bad);
            string before = File.ReadAllText(Path.Combine(b, "store.json"));
            clock = clock.AddMinutes(20);
            r = Run(phone.Start(mayReplace: true));
            Check("a damaged cloud copy, a device with saves: never put over them; the device's sent in its place",
                  $"{r.Outcome} {r.Message.Contains("damaged")} {File.ReadAllText(Path.Combine(b, "store.json")) == before}", "Uploaded True True");
            w = cloud.Files.FindIndex(f => f.File.Name == CloudSaves.WorldName);
            cloud.Files[w] = (cloud.Files[w].File, bad);
            string c = Directory.CreateDirectory(Path.Combine(root, "c")).FullName;
            clock = clock.AddMinutes(20);
            r = Run(new CloudSaves(cloud, c, "Tablet", () => clock).Start(mayReplace: true));
            Check("... a device with none: the newest sound snapshot, said so",
                  $"{r.Outcome} {r.Message.Contains("damaged")} {File.Exists(Path.Combine(c, "Ann.json"))}", "Downloaded True True");

            File.WriteAllText(Path.Combine(b, "store.json"), "{\"shelf\":");
            clock = clock.AddMinutes(20);
            string cloudWorld = $"{cloud.Files.First(f => f.File.Name == CloudSaves.WorldName).File.Props["hash"]}";
            var tablet = new CloudSaves(cloud, b, "Phone", () => clock);
            r = Run(tablet.Start(mayReplace: true, takeOver: true));
            Check("a save on the device that does not read: not sent, the cloud's copy as it was",
                  $"{r.Outcome} {cloud.Files.First(f => f.File.Name == CloudSaves.WorldName).File.Props["hash"] == cloudWorld}", "Failed True");

            // the player's settings travel; the device's do not
            string pcDir = Directory.CreateDirectory(Path.Combine(root, "pc2")).FullName;
            string edgeDir = Directory.CreateDirectory(Path.Combine(root, "edge2")).FullName;
            var cloud2 = new FakeCloud { Now = () => clock };
            Make("Ann").Save(Path.Combine(pcDir, "Ann.json"));
            File.WriteAllText(Path.Combine(pcDir, PortSettings.FileName),
                "[Loading Information]\nFrame=1,2,3,4,0\nNoMusic=True\nMusic=Soundfont\n\n[Mod:QoL]\nEnabled=True\nHideUnusableInStore=True\n"
                + "\n[Mod:Kaizen]\nEnabled=True\nWindow.Kaizen.Place=5,6,7,8,0\n\n[Fonts]\nPro=Courier New\n");
            Make("Ann").Save(Path.Combine(edgeDir, "Ann.json"));
            File.WriteAllText(Path.Combine(edgeDir, PortSettings.FileName), "[Loading Information]\nFrame=9,9,9,9,1\n\n[Mod:QoL]\nEnabled=False\n");
            string S(string dir, string section, string key) => Ini.Read(Path.Combine(dir, PortSettings.FileName)).Text(section, key, "-");
            clock = clock.AddMinutes(30);
            r = Run(new CloudSaves(cloud2, pcDir, "PC", () => clock).Start(mayReplace: true));
            Check("settings: the first device's sent, but not its frame, fonts, music player or mod windows",
                  $"{r.Outcome} {cloud2.Has(CloudSaves.SettingsName)} {CloudSaves.SharedSettings(pcDir).Contains("Frame")} {CloudSaves.SharedSettings(pcDir).Contains("Window.")} {CloudSaves.SharedSettings(pcDir).Contains("Courier")} {CloudSaves.SharedSettings(pcDir).Contains("\nMusic=")}",
                  "Uploaded True False False False False");
            clock = clock.AddMinutes(30);
            var edge = new CloudSaves(cloud2, edgeDir, "Edge", () => clock);
            r = Run(edge.Start(mayReplace: true));
            Check("... a fresh browser: the PC's taken where they differ (it has more set), its own frame kept, said so",
                  $"{r.SettingsChanged} {S(edgeDir, "Mod:QoL", "Enabled")} {S(edgeDir, "Mod:QoL", "HideUnusableInStore")} {S(edgeDir, "Loading Information", "NoMusic")} {S(edgeDir, "Loading Information", "Frame")} {S(edgeDir, "Mod:Kaizen", "Window.Kaizen.Place")}",
                  "True True True True 9,9,9,9,1 -");
            PortSettings.Write(edgeDir, "Frame", "0,0,0,0,0");
            Check("... a device key changed: nothing to send", $"{Run(edge.Push()).Outcome}", "Same");
            var ini = Ini.Read(Path.Combine(edgeDir, PortSettings.FileName));
            ini.Set("Mod:QoL", "HideUnusableInStore", "False");
            ini.Write(Path.Combine(edgeDir, PortSettings.FileName));
            clock = clock.AddMinutes(1);
            string saves2 = $"{cloud2.Files.First(f => f.File.Name == CloudSaves.WorldName).File.Props["hash"]}";
            r = Run(edge.Push());
            Check("... a setting changed in play: sent, the saves not sent again",
                  $"{Encoding.UTF8.GetString(cloud2.Files.First(f => f.File.Name == CloudSaves.SettingsName).Data).Contains("HideUnusableInStore=False")} {cloud2.Files.First(f => f.File.Name == CloudSaves.WorldName).File.Props["hash"] == saves2}",
                  "True True");
            clock = clock.AddMinutes(30);
            r = Run(new CloudSaves(cloud2, pcDir, "PC", () => clock).Start(mayReplace: true));
            Check("... the first device again: takes it at the main menu", $"{r.SettingsChanged} {S(pcDir, "Mod:QoL", "HideUnusableInStore")} {S(pcDir, "Loading Information", "Frame")}",
                  "True False 1,2,3,4,0");

            var day = new DateTime(2026, 11, 22, 0, 0, 0, DateTimeKind.Utc);
            var snaps = Enumerable.Range(0, 60).Select(i => new CloudFile(i.ToString(), $"{CloudSaves.SnapshotPrefix}{day.AddDays(-i):yyyyMMdd}.zip",
                                                                         day.AddDays(-i), 1, new Dictionary<string, string>())).ToList();
            snaps.Add(new CloudFile("x", CloudSaves.ConflictPrefix + "20261001-120000.zip", day.AddDays(-52), 1, new Dictionary<string, string>()));
            var gone = CloudSaves.Prunable(snaps, day.AddHours(12));
            Check("snapshots kept: every day for a week, then one a week to five weeks; old conflict copies go",
                  $"{snaps.Count - gone.Count} {gone.Any(g => g.Id == "x")}", "11 True");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
