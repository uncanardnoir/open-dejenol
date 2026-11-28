#if !BROWSER
using Avalonia.Controls;

namespace Mordor.App;

/// <summary>
/// Every window of the game derives from this. On the PC (and Linux) it is exactly an Avalonia
/// <see cref="Window"/> and adds nothing, so the desktop game behaves as it always has.
///
/// The browser build compiles the same sources with BROWSER defined, where there are no windows: there
/// MordorWindow is a control with the members the game uses of a Window (title, size, Show, ShowDialog,
/// Close, its events) and the page shows it as a panel (MordorWindow.Browser.cs in Mordor.App.Browser).
/// </summary>
public class MordorWindow : Window
{
    /// <summary>The window a control is in (the browser's MordorWindow has the same).</summary>
    public static MordorWindow? Of(Avalonia.Visual? v) => v == null ? null : TopLevel.GetTopLevel(v) as MordorWindow;

    /// <summary>Closed already: the browser's MordorWindow has the same, for code shared by both.</summary>
    public bool IsClosed { get; private set; }

    public MordorWindow()
    {
        // Linux (issue #6, Bazzite KDE; reproduced under KWin on X11): the keyboard focus is one for the
        // whole program, and a window being activated there does not take it from a window only hidden.
        // The title is hidden while the town is up, so after Run its "Create a Character" button kept
        // the focus and every key in town went to the hidden title - nothing worked until a control
        // that takes the focus was clicked. A focus left in another window is let go when this one is
        // activated, so a key comes to this window (its own key handling, as with nothing focused). A
        // port necessity. Windows moves the focus itself and is left as it was.
        if (!System.OperatingSystem.IsWindows())
            Activated += (_, _) =>
            {
                if (FocusManager?.GetFocusedElement() is Avalonia.Visual v && TopLevel.GetTopLevel(v) != this)
                    FocusManager.ClearFocus();
            };
    }

    protected override void OnClosed(System.EventArgs e)
    {
        IsClosed = true;
        base.OnClosed(e);
    }
}
#endif
