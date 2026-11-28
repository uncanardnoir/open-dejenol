using System;
using System.IO;
using Mordor.Modding;

namespace Mordor.App;

/// <summary>
/// The mods that come with the port, in the browser. On the PC they are DLLs in <c>mods\</c> beside the
/// program, each loaded in a context of its own (ModHost); a page cannot load an assembly from a folder,
/// so the browser build compiles their sources into itself (Mordor.App.Browser.csproj, with BROWSER
/// defined) and carries each mod.json as a resource. They are handed to the host here, in the order the
/// PC finds their folders, and from then on are found, listed, switched and run as on the PC.
/// </summary>
internal static class BrowserMods
{
    /// <summary>Each mod: its folder's name under mods\ (the resource's), and its entry type.</summary>
    private static readonly (string Folder, Type Entry)[] All =
    {
        ("Cartographer", typeof(Mordor.Mod.Cartographer.CartographerMod)),
        ("DpsMeter", typeof(Mordor.Mod.DpsMeter.DpsMeterMod)),
        ("Kaizen", typeof(Mordor.Mod.Kaizen.KaizenMod)),
        ("QoL", typeof(Mordor.Mod.QoL.QolMod)),
    };

    public static void AddTo(ModHost host)
    {
        var asm = typeof(BrowserMods).Assembly;
        foreach (var (folder, entry) in All)
        {
            string name = $"mods/{folder}/{ModApi.ManifestFile}";
            using var s = asm.GetManifestResourceStream(name)
                ?? throw new FileNotFoundException("the browser build carries no " + name);
            using var r = new StreamReader(s);
            host.AddBuiltIn(ModManifest.Parse(r.ReadToEnd(), name), entry, "mods/" + folder + " (built in)");
        }
    }
}
