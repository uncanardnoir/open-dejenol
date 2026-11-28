using System.Runtime.Versioning;
using System.Threading.Tasks;
using Avalonia;
using Mordor.App;
using Avalonia.Browser;


[assembly: SupportedOSPlatform("browser")]

/// <summary>
/// The game in a browser page (docs/MOBILE_AND_CLOUD.md). The page is one view (a browser has no
/// windows): <see cref="BrowserStart"/>, whose desktop shows the game's windows as panels.
/// </summary>
internal sealed partial class Program
{
    private static async Task Main(string[] args)
    {
        string href = args.Length > 0 ? args[0] : "";
        // the sound module first, so the player's first touch of the page (choosing the installer)
        // already unlocks the sound
        await WebAudio.LoadAsync(href);
        App.SingleView = () => new BrowserZoom(new BrowserStart(href));
        // a page has one thread: the saves are written without indentation, and dungeon.json at most
        // once a sync rather than at every area change (SaveJson.Compact, DungeonState.DeferSaves)
        Mordor.Core.SaveJson.Compact = true;
        Mordor.Core.DungeonState.DeferSaves = true;
        // a restore (Options) starts the page again rather than ending a program: the saves kept first
        App.RestartPage = () => { BrowserPersist.Sync(); BrowserPersist.Restart(); };
        // a page has no system fonts: the game's faces fall back to the Liberation fonts built into
        // it, as on Linux (PortFonts), and so do characters a face lacks (the stat arrows' ▲▼)
        const string liberation = "avares://OpenDejenol/Assets/Fonts/Liberation#Liberation Sans";
        await AppBuilder.Configure<App>()
            .WithInterFont()
            .With(new Avalonia.Media.FontManagerOptions
            {
                DefaultFamilyName = liberation,
                FontFallbacks = new[] { new Avalonia.Media.FontFallback { FontFamily = new Avalonia.Media.FontFamily(liberation) } },
            })
            .StartBrowserAppAsync("out");
    }
}
