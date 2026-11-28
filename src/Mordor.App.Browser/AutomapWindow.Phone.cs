using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Mordor.Core;
using Mordor.Modding;

namespace Mordor.App;

/// <summary>
/// The automap on the dungeon's phone screen (DungeonWindow.Phone). Browser only.
///
/// In its box, out of its child window, the map takes this window's own size for its form's
/// (FormSize), so the box is given here as that size: modAdjustMap's narrow and short forms then do
/// what they do in a small window - the map at its own size, slid to put the party's square in the
/// middle. The size it had comes back with the map's return to its window.
///
/// Over the whole screen the level's picture and its marks (picMaze's drawing, a mod's overlay) are
/// lent to the phone screen's own view, which fits them to the screen whole and pinches them; a tap is
/// turned into the square under it, and the square into the map's own click and menu.
/// </summary>
public partial class AutomapWindow
{
    private (double W, double H)? _phoneWas;

    /// <summary>The phone's box as the form's size, or (null) the window's own size back.</summary>
    internal void PhoneForm(Size? box)
    {
        if (box is Size s)
        {
            if (s.Width <= 0 || s.Height <= 0) return;
            _phoneWas ??= (Width, Height);
            if (Width == s.Width && Height == s.Height) return;
            Width = s.Width;
            Height = s.Height;
            Place(adjust: true);
        }
        else if (_phoneWas is var (w, h))
        {
            _phoneWas = null;
            Width = w;
            Height = h;
        }
    }

    /// <summary>The right button on the small map (a long press): what it does in the map's window (WireMouse).</summary>
    internal void PhoneRight(Avalonia.Input.PointerEventArgs e)
    {
        if (Picking) { CancelPick(); return; }
        if (!OnPicMaze(e)) return;
        if (!OfferMenu(e)) RedrawLevel();
    }

    // ---------------------------------------------------------------- the whole screen

    private (Panel From, int Image, int Marks)? _phoneLent;

    /// <summary>The level's picture and its marks, moved into <paramref name="into"/> (one over the other); the picture.</summary>
    internal Control? PhoneLendPicture(Panel into)
    {
        if (_phoneLent != null || MapImage.Parent is not Panel from) return null;
        int image = from.Children.IndexOf(MapImage), marks = from.Children.IndexOf(MapMarks);
        from.Children.Remove(MapMarks);
        from.Children.Remove(MapImage);
        into.Children.Add(MapImage);
        into.Children.Add(MapMarks);
        _phoneLent = (from, image, marks);
        return MapImage;
    }

    /// <summary>The picture and the marks back in picPicture, where they were, and the map placed again.</summary>
    internal void PhoneReturnPicture()
    {
        if (_phoneLent is not var (from, image, marks)) return;
        _phoneLent = null;
        (MapImage.Parent as Panel)?.Children.Remove(MapImage);
        (MapMarks.Parent as Panel)?.Children.Remove(MapMarks);
        foreach (var (c, at) in new (Control, int)[] { (MapImage, image), (MapMarks, marks) }.OrderBy(t => t.Item2))
            from.Children.Insert(System.Math.Clamp(at, 0, from.Children.Count), c);
        Place(adjust: true);
    }

    /// <summary>The square of the level shown under a point of the lent picture (in its own units), or null off it.</summary>
    internal AutomapSquare? PhoneSquareAt(Point p)
    {
        if (FloorFor(_level) is not { } fl || MapImage.Bounds.Width <= 0 || MapImage.Bounds.Height <= 0 || _mazeW <= 0 || _mazeH <= 0) return null;
        double mx = p.X * _mazeW / MapImage.Bounds.Width, my = p.Y * _mazeH / MapImage.Bounds.Height;
        if (mx < 0 || my < 0 || mx >= _mazeW || my >= _mazeH) return null;
        var (x, y) = AutomapLayout.SquareAt(mx, my, fl.Width, fl.Height);
        return new AutomapSquare(_level, x, y);
    }

    /// <summary>
    /// A tap on a square of the full-screen map: a waiting pick takes it (Cartographer's "Route from
    /// here..."); otherwise it is the left button's click, the mods told of it, then the square's menu
    /// as the right button gives it (Cartographer's routes) - nothing more with no mod offering one.
    /// </summary>
    internal void PhoneTapSquare(AutomapSquare square, Control anchor)
    {
        if (_pick != null) { FinishPick(square); return; }
        if (!ModHost.Active.AutomapHooked) return;
        ModHost.Active.AutomapClick(_view, square);
        RefreshMarks();
        PhoneMenu(square, anchor);
    }

    /// <summary>A long press on a square of the full-screen map: the right button's (WireMouse).</summary>
    internal void PhoneRightSquare(AutomapSquare? square, Control anchor)
    {
        if (Picking) { CancelPick(); return; }
        if (square == null) return;
        if (!PhoneMenu(square, anchor)) RedrawLevel();
    }

    /// <summary><see cref="OfferMenu"/> for a square already found, opened at <paramref name="anchor"/>.</summary>
    private bool PhoneMenu(AutomapSquare square, Control anchor)
    {
        var host = ModHost.Active;
        if (!host.AutomapHooked) return false;
        var items = host.AutomapMenu(_view, square);
        if (items.Count == 0) return false;
        var menu = new ContextMenu();
        UiFonts.Set(menu, DesignFonts.AutoMap);
        // rows a finger can hit (the PC's are a mouse's)
        menu.Styles.Add(new Avalonia.Styling.Style(x => x.OfType<MenuItem>())
        {
            Setters = { new Avalonia.Styling.Setter(MinHeightProperty, 40.0), new Avalonia.Styling.Setter(FontSizeProperty, 15.0) },
        });
        var redraw = new MenuItem { Header = RedrawItem };
        redraw.Click += (_, _) => RedrawLevel();
        menu.Items.Add(redraw);
        menu.Items.Add(new Separator());
        foreach (var (mod, item) in items)
        {
            if (item.IsSeparator) { menu.Items.Add(new Separator()); continue; }
            var mi = new MenuItem { Header = item.Label, IsEnabled = item.IsEnabled };
            if (item.Swatch is { } c)
                mi.Icon = new Border
                {
                    Width = 12, Height = 12, BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)),
                    Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)),
                };
            mi.Click += (_, _) => { ModHost.Active.RunAutomapItem(mod, item); RefreshMarks(); };
            menu.Items.Add(mi);
        }
        _menu?.Close();
        _menu = menu;
        menu.Open(anchor);
        return true;
    }

    /// <summary>The level line and the "You are at..." line, for the full-screen map's own header.</summary>
    internal TextBlock PhoneLevelLabel => LevelLabel;
    internal TextBlock PhoneInfoLabel => InfoLabel;
}
