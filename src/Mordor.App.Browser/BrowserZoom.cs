using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Mordor.App;

/// <summary>
/// The page on a small screen (a phone, a small tablet): the game laid out on a page of at least
/// <see cref="MinWidth"/> by <see cref="MinHeight"/> and drawn scaled down to the screen, as the
/// original's 800x600 desktop on a smaller monitor. A screen that holds that much is drawn at its own
/// size, as before. Touches and clicks land where they are drawn (the scale is a layout transform).
/// Presentation only: nothing of the game's own changes (docs/MOBILE_AND_CLOUD.md, mobile mode).
/// </summary>
internal sealed class BrowserZoom : LayoutTransformControl
{
    /// <summary>The smallest page the game is laid out on: the original's 800 wide, and the town's
    /// and the dungeon's controls whole in 560 high.</summary>
    public const double PageWidth = 800, PageHeight = 560;

    private readonly Control _page;

    /// <summary>The scale the page is drawn at (1: the screen's own size).</summary>
    public static double Scale { get; private set; } = 1;

    public static event Action? ScaleChanged;

    /// <summary>The screen's own size, in CSS pixels.</summary>
    public static Size Screen { get; private set; }

    private static BrowserZoom? _current;

    /// <summary>
    /// The page at the screen's own size whatever it is: the dungeon's phone screen
    /// (DungeonWindow.Phone) is laid out for the phone itself, and its windows over it are fitted
    /// to the screen one by one (BrowserDesktop.Shrink).
    /// </summary>
    public static bool Native
    {
        get => _native;
        set { if (_native == value) return; _native = value; _current?.Fit(Screen); }
    }
    private static bool _native;

    public BrowserZoom(Control page)
    {
        _current = this;
        _page = page;
        Child = page;
        ClipToBounds = true;
        SizeChanged += (_, e) => Fit(e.NewSize);
    }

    private void Fit(Size screen)
    {
        if (screen.Width <= 0 || screen.Height <= 0) return;
        Screen = screen;
        double s = _native ? 1 : Math.Min(1, Math.Min(screen.Width / PageWidth, screen.Height / PageHeight));
        s = Math.Floor(s * 1000) / 1000;
        _page.Width = Math.Floor(screen.Width / s);
        _page.Height = Math.Floor(screen.Height / s);
        LayoutTransform = s >= 1 ? null : new ScaleTransform(s, s);
        if (s != Scale) { Scale = s; ScaleChanged?.Invoke(); }
    }
}
