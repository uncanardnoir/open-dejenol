using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;

namespace Mordor.App;

/// <summary>
/// The page full screen, from a button (wwwroot/fullscreen.js), and the browser's own keys - F11,
/// F12 and the developer tools' Ctrl+Shift keys - kept from the game for the browser. Escape leaves it.
/// </summary>
internal static partial class BrowserFullScreen
{
    private const string Module = "fullscreen";
    private static Task? _loaded;

    public static Task Load(string pageUrl) =>
        _loaded ??= JSHost.ImportAsync(Module, new Uri(new Uri(pageUrl), "fullscreen.js").AbsoluteUri);

    [JSImport("toggle", Module)] private static partial bool ToggleJs();
    [JSImport("isOn", Module)] private static partial bool IsOnJs();

    public static bool Ready => _loaded is { IsCompletedSuccessfully: true };

    /// <summary>Full screen on or off; true when it was asked to go on.</summary>
    public static bool Toggle() => Ready && ToggleJs();

    public static bool IsOn => Ready && IsOnJs();
}
