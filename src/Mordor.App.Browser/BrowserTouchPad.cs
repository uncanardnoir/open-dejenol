using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Mordor.App;

/// <summary>
/// The movement pad on a touch screen (docs/MOBILE_AND_CLOUD.md, mobile mode): big buttons in a
/// corner while the dungeon is up - turn left, forward, turn right, turn around - for a thumb, where
/// the dungeon window's own arrow buttons are a finger's width. Each button is the arrow key it shows,
/// pressed into the dungeon window as from the keyboard, so what it does is the game's own
/// (FRMDUNM's keys, <see cref="DungeonWindow"/>). Shown from the first touch on, so never on a PC
/// without one, and pressing nothing while a dialog is up. Presentation only.
/// </summary>
internal sealed class BrowserTouchPad : Border
{
    private const double Size = 62;
    private readonly BrowserDesktop _desktop;
    private bool _left;

    /// <summary>A finger has touched the page: the pad may show.</summary>
    public bool TouchSeen { get; set; }

    public BrowserTouchPad(BrowserDesktop desktop)
    {
        _desktop = desktop;
        IsVisible = false;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(12);
        Padding = new Thickness(6);
        CornerRadius = new CornerRadius(10);
        Background = new SolidColorBrush(Color.FromArgb(150, 20, 20, 30));
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{Size},{Size},{Size}"),
            RowDefinitions = new RowDefinitions($"{Size},{Size}"),
        };
        grid.Children.Add(Key("←", Avalonia.Input.Key.Left, 0, 0, "Turn left (←)"));
        grid.Children.Add(Key("↑", Avalonia.Input.Key.Up, 0, 1, "Forward (↑)"));
        grid.Children.Add(Key("→", Avalonia.Input.Key.Right, 0, 2, "Turn right (→)"));
        grid.Children.Add(Key("↓", Avalonia.Input.Key.Down, 1, 1, "Turn around (↓)"));
        // the pad to the other side of the screen, for the other thumb or to see what it covers
        var side = new Button
        {
            Content = "◀▶", FontSize = 13, Focusable = false, Opacity = 0.7,
            Width = Size - 14, Height = Size - 14, Margin = new Thickness(7),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            [Grid.RowProperty] = 1, [Grid.ColumnProperty] = 0,
        };
        ToolTip.SetTip(side, "Move the pad to the other side");
        side.Click += (_, _) =>
        {
            _left = !_left;
            HorizontalAlignment = _left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            Grid.SetColumn(side, _left ? 2 : 0);
        };
        grid.Children.Add(side);
        Child = grid;
    }

    private Button Key(string glyph, Key key, int row, int column, string tip)
    {
        var b = new Button
        {
            Content = glyph, FontSize = 28, Focusable = false,
            Width = Size - 4, Height = Size - 4, Margin = new Thickness(2),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            [Grid.RowProperty] = row, [Grid.ColumnProperty] = column,
        };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => Press(key);
        return b;
    }

    private CityWindow? Dungeon() =>
        _desktop.Find<CityWindow>() is { InDungeon: true } c && _desktop.Showing<CityWindow>() ? c : null;

    /// <summary>The pad shown or not, as the dungeon comes and goes (BrowserStart's look, twice a second).</summary>
    public void Update()
    {
        var d = Dungeon();
        // the phone screen has a pad of its own
        bool phone = d != null && d.Below is { PhoneOn: true };
        IsVisible = TouchSeen && d != null && !phone;
    }

    /// <summary>
    /// The dungeon's phone screen (DungeonWindow.Phone) wanted: a touch screen held sideways, too
    /// small for the game's own windows at their size.
    /// </summary>
    public bool PhoneWanted()
    {
        var s = BrowserZoom.Screen;
        // the town as the dungeon: the frame up, the town or the dungeon in it
        bool frame = (_desktop.Find<CityWindow>() is not null && _desktop.Showing<CityWindow>()) || _desktop.Showing<TitleWindow>();
        return TouchSeen && frame && s.Width > s.Height && (s.Width < BrowserZoom.PageWidth || s.Height < BrowserZoom.PageHeight);
    }

    /// <summary>The arrow key into the game's frame, as typed there (it hands it to the dungeon); nothing while a dialog is up.</summary>
    private void Press(Key key)
    {
        if (Dungeon() is not { } d || _desktop.HasDialog(d) || _desktop.Active is { IsDialog: true }) return;
        if (_desktop.Active != d) _desktop.Activate(d);
        d.Focus();
        d.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = d });
        d.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, Source = d });
    }
}
