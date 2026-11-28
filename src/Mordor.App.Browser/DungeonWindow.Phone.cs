using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.Core;

namespace Mordor.App;

/// <summary>
/// The dungeon on a phone held sideways (docs/MOBILE_AND_CLOUD.md, mobile mode; the mockup of
/// 2026-11-22): one screen at the phone's own size in place of the frame's windows - the movement
/// pad, the party, Items / Spells / Companions / Stats down the left; the view, the monsters and
/// what the fight and the square say in the middle; the automap and the messages; the buffers and
/// Open, Take, Defend, Fight down the right, under the right thumb.
///
/// Presentation only. The view, the monster list, the messages and the map are the game's own
/// controls, lent to this screen and given back; the rest shows what the game's own labels and
/// pictures show. Every button is the game's key for it, pressed into the dungeon as from a
/// keyboard: Shift and a digit a buffer, f d o t, Alt and a digit a member of the party, Ctrl-i,
/// p, o and s the pages. Nothing here decides anything.
///
/// Browser only: the PC's dungeon never has it.
/// </summary>
public partial class DungeonWindow
{
    private Grid? _phGrid;
    private Button? _phBack;
    private bool _phOn, _phPanels, _phHooked;
    private readonly List<Action> _phGiveBack = new();
    private DispatcherTimer? _phTimer;
    private PhonePartyList _phPartyList = null!;
    private readonly Button[] _phBuffers = new Button[10];
    private UniformGrid _phMonsters = null!;
    private Border _phMap = null!, _phMessages = null!, _phView = null!;
    private StackPanel _phMonsterRows = null!;
    private ToggleButton _phShift = null!;
    private (double w, double h, double font) _phSaved;

    /// <summary>
    /// The phone screen in front of the frame's windows: Party Information's rows, the character window
    /// and the toolbar are not drawn while it is (each step cost tens of milliseconds on a phone), and are
    /// drawn again as they come back (<see cref="PhoneCatchUp"/>).
    /// </summary>
    partial void PhoneCovers(ref bool covered) => covered = _phOn && !_phPanels;

    partial void PhoneScreen(ref bool up) => up = _phOn;

    private void PhoneCatchUp()
    {
        Guarded("drawing the windows again", () => { RetitleDungeon(); RefreshPartyRows(); });
    }

    /// <summary>The phone screen is up.</summary>
    public bool PhoneOn => _phOn;

    private static readonly IBrush PhText = new SolidColorBrush(Color.Parse("#ececf2"));
    private static readonly IBrush PhKey = new SolidColorBrush(Color.Parse("#34343e"));
    private static readonly IBrush PhKeyEdge = new SolidColorBrush(Color.Parse("#4a4a58"));
    private static readonly IBrush PhAction = new SolidColorBrush(Color.Parse("#2e3a4e"));
    private static readonly IBrush PhFight = new SolidColorBrush(Color.Parse("#8a2e2e"));
    private static readonly IBrush PhPage = new SolidColorBrush(Color.Parse("#262636"));
    private static readonly IBrush PhPanel = new SolidColorBrush(Color.Parse("#14141d"));
    private static readonly IBrush PhPanelEdge = new SolidColorBrush(Color.Parse("#2c2c3a"));

    /// <summary>The phone screen on or off (BrowserStart, twice a second).</summary>
    public void Phone(bool on)
    {
        if (on == _phOn) return;
        // a dungeon being left is the town's until the frame is handed back: nothing more is lent
        if (on && _ended) return;
        if (Host.Parent is not Panel holder) return;
        if (!_phHooked)
        {
            _phHooked = true;
            // the map and the messages back in their windows before the town takes the map back
            Ended += () => Guarded("leaving the phone screen", () => Phone(false));
        }
        if (on)
        {
            _phGrid ??= PhoneBuild();
            if (!holder.Children.Contains(_phGrid)) holder.Children.Add(_phGrid);
            _phFull ??= PhoneFullBuild();
            if (!holder.Children.Contains(_phFull)) holder.Children.Add(_phFull);
            _phFullMsgs ??= PhoneFullMessagesBuild();
            if (!holder.Children.Contains(_phFullMsgs)) holder.Children.Add(_phFullMsgs);
            _phChars ??= PhoneCharactersBuild();
            if (!holder.Children.Contains(_phChars)) holder.Children.Add(_phChars);
            if (!holder.Children.Contains(_phFull)) holder.Children.Add(_phFull);
            _phBack ??= PhoneBackButton();
            if (!holder.Children.Contains(_phBack)) holder.Children.Add(_phBack);
            _phOn = true;
            _phPanels = false;
            PhoneShow();
            // the map is on this screen from the start: the Map button's own opening (F8)
            if (_automap == null || !_automapChild.IsVisible) OnOpenAutomap(null, null!);
            _phTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => PhoneTick());
            _phTimer.Start();
            PhoneTick();
        }
        else
        {
            if (_phFull != null) PhoneFullMap(false);
            PhoneFullMessages(false);
            PhoneCharacters(false);
            _phOn = false;
            _phTimer?.Stop();
            PhoneGiveBack();
            if (!_ended) PhoneCatchUp();
            if (_phGrid != null) _phGrid.IsVisible = false;
            if (_phBack != null) _phBack.IsVisible = false;
            Host.IsVisible = true;
            Tools.IsVisible = !_options.NoToolbar;
        }
    }

    /// <summary>The phone screen in front, the game's controls lent to it.</summary>
    private void PhoneShow()
    {
        _phPanels = false;
        Host.IsVisible = false;
        Tools.IsVisible = false;
        _phGrid!.IsVisible = true;
        _phBack!.IsVisible = false;
        PhoneBorrow();
    }

    /// <summary>A page of the game's own windows in front (Items, Spells, Companions, Stats), with a way back.</summary>
    // ---------------------------------------------------------------- the characters screen

    private Grid? _phChars;
    private Border _phCharLeft = null!;
    private LayoutTransformControl _phCharRight = null!;
    private StackPanel _phCharNames = null!;
    private TextBlock _phCharProgress = null!;

    /// <summary>The characters screen's header line: F5's two lines for the member in command (Progress.NextLevel, Progress.Quest).</summary>
    private void PhoneCharProgress()
    {
        string next = Progress.NextLevel(_ch);
        string? quest = Progress.Quest(_ch, id => _monsters.FirstOrDefault(m => m.Id == id), id => _itemsById.TryGetValue(id, out var qi) ? qi : null);
        _phCharProgress.Text = quest == null ? next : next + "\n" + quest;
    }
    private bool _phCharsOn;
    private Control? _phCharBody, _phSheetBody;
    private (int Level, int X, int Y) _phCharsAt;

    /// <summary>
    /// The character window and Objects &amp; Spells side by side over the screen (the Characters
    /// button), the game's own two windows lent to it - their tabs, lists and buttons are theirs - with
    /// the party's names along the top to switch to (Alt and the number) and Back.
    /// </summary>
    private void PhoneCharacters(bool on)
    {
        if (on == _phCharsOn || _phChars == null) return;
        if (on)
        {
            if (!_phOn) return;
            PhoneFullMap(false);
            PhoneFullMessages(false);
            // the windows are drawn while they are shown
            _phPanels = true;
            PhoneCatchUp();
            // Objects & Spells opened on its Items page, as Ctrl-i opens it, unless it is up already
            if (!SheetPanel.IsVisible) PhonePress(Key.I, KeyModifiers.Control);
            _phCharBody = _characterChild.Body;
            _characterChild.Body = null;
            _phCharLeft.Child = _phCharBody;
            _phSheetBody = _sheetChild.Body;
            _sheetChild.Body = null;
            _phCharRight.Child = _phSheetBody;
            _phCharsOn = true;
            _phCharsAt = (_level, _nav.X, _nav.Y);
            PhoneCharNames();
            _phChars.IsVisible = true;
        }
        else
        {
            _phCharLeft.Child = null;
            _phCharRight.Child = null;
            if (_phCharBody != null && _characterChild.Body == null) _characterChild.Body = _phCharBody;
            if (_phSheetBody != null && _sheetChild.Body == null) _sheetChild.Body = _phSheetBody;
            _phCharBody = _phSheetBody = null;
            _phCharsOn = false;
            _phChars.IsVisible = false;
            _phPanels = false;
        }
    }

    /// <summary>The party's names along the top of the characters screen, the one in command lit.</summary>
    private void PhoneCharNames()
    {
        _phCharNames.Children.Clear();
        for (int i = 0; i < _party.Members.Count; i++)
        {
            int slot = i;
            bool selected = i == _party.SelectedIndex;
            var b = new Button
            {
                Content = _party.Members[i].Name.TrimEnd(), FontSize = 15, Focusable = false, Height = 40, MinWidth = 72, Padding = new Thickness(12, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.Parse(selected ? "#9ee88f" : "#ececf2")), FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                Background = selected ? new SolidColorBrush(Color.Parse("#1f2a1f")) : PhPage, BorderBrush = PhKeyEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            };
            b.Click += (_, _) =>
            {
                PhonePress(slot switch { 0 => Key.D1, 1 => Key.D2, 2 => Key.D3, _ => Key.D4 }, KeyModifiers.Alt);
                PhoneCharNames();
            };
            _phCharNames.Children.Add(b);
        }
    }

    private Grid PhoneCharactersBuild()
    {
        // the character window at the size it is drawn for (300 by 360), fitted to the screen's height
        _phCharLeft = new Border { Width = CityWindow.CharacterDrawnAt.Width, Height = CityWindow.CharacterDrawnAt.Height };
        var left = new Viewbox { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = _phCharLeft };
        // Objects & Spells over the rest, its hand made larger: its lists take the room as in a larger window
        _phCharRight = new LayoutTransformControl { LayoutTransform = new ScaleTransform(1.4, 1.4) };
        var right = new Border { Background = PhPanel, ClipToBounds = true, Child = _phCharRight };
        Grid.SetColumn(right, 2);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,8,*"), Children = { left, right } };
        var back = new Button
        {
            Content = "Back", Focusable = false, Width = 88, Height = 40, FontSize = 15, Foreground = PhText, Background = PhFight,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        back.Click += (_, _) => PhoneCharacters(false);
        _phCharNames = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var head = new DockPanel { Height = 44, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(back, Dock.Right);
        head.Children.Add(back);
        DockPanel.SetDock(_phCharNames, Dock.Left);
        head.Children.Add(_phCharNames);
        // what the next level needs and the guild quest - what F5 says - in the room the header has
        _phCharProgress = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#8fd9d9")), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 0) };
        head.Children.Add(_phCharProgress);
        var page = new DockPanel { Margin = new Thickness(24, 6, 24, 8) };
        DockPanel.SetDock(head, Dock.Top);
        page.Children.Add(head);
        page.Children.Add(body);
        return new Grid { IsVisible = false, Background = new SolidColorBrush(Color.Parse("#0a0a12")), Children = { page } };
    }

    private void PhonePanels()
    {
        if (!_phOn) return;
        PhoneFullMap(false);
        PhoneFullMessages(false);
        _phPanels = true;
        PhoneGiveBack();
        PhoneCatchUp();
        _phGrid!.IsVisible = false;
        Host.IsVisible = true;
        _phBack!.IsVisible = true;
    }

    // ---------------------------------------------------------------- lending

    private void PhoneBorrow()
    {
        if (_phGiveBack.Count > 0) return;
        // the view, 101 pixels square, drawn a little larger into its box
        Lend(ViewCanvas, c => _phView.Child = new Viewbox { Stretch = Stretch.Uniform, Child = c }, () => ((Viewbox)_phView.Child!).Child = null);
        // the monster rows, one column, as wide as the box
        _phSaved = (MonsterList.Width, MonsterList.Height, MessageLog.FontSize);
        Lend(MonsterList, c => { MonsterList.Width = double.NaN; MonsterList.Height = double.NaN; _phMonsterRows.Children.Insert(0, c); },
             () => { _phMonsterRows.Children.Remove(MonsterList); MonsterList.Width = _phSaved.w; MonsterList.Height = _phSaved.h; });
        // the messages, out of their window
        if (_messagesChild.Body is Control messages)
        {
            _messagesChild.Body = null;
            _phMessages.Child = messages;
            MessageLog.FontSize = 13;
            // a line longer than the box is swiped across, rather than cut off
            var hWas = ScrollViewer.GetHorizontalScrollBarVisibility(MessageLog);
            ScrollViewer.SetHorizontalScrollBarVisibility(MessageLog, ScrollBarVisibility.Auto);
            // a double tap opens the messages over the whole screen here; lstMessages_DblClick's
            // emptying of the window (OnClearMessages) is the full view's Clear button meanwhile
            _phGiveBack.Add(() =>
            {
                if (messages.Parent is Border box) box.Child = null;
                MessageLog.FontSize = _phSaved.font;
                ScrollViewer.SetHorizontalScrollBarVisibility(MessageLog, hWas);
                if (_messagesChild.Body == null) _messagesChild.Body = messages;
            });
        }
        PhoneTakeMap();
    }

    // ---------------------------------------------------------------- the messages full screen

    private Grid? _phFullMsgs;
    private Border _phFullMsgHost = null!;
    private bool _phMsgsFull;

    /// <summary>A double tap on the messages (lstMessages_DblClick): on the phone screen, the messages over the whole screen and back.</summary>
    partial void PhoneMessagesDoubleTap(ref bool taken)
    {
        if (!_phOn || _phPanels) return;
        taken = true;
        PhoneFullMessages(!_phMsgsFull);
    }

    /// <summary>The messages over the whole screen, in a larger hand (a double tap on them), or back in their box.</summary>
    private void PhoneFullMessages(bool on)
    {
        if (on == _phMsgsFull || _phFullMsgs == null) return;
        if (on)
        {
            if (!_phOn || _phMessages.Child is not Control messages) return;
            _phMessages.Child = null;
            _phFullMsgHost.Child = messages;
            MessageLog.FontSize = 16;
        }
        else if (_phFullMsgHost.Child is Control messages)
        {
            _phFullMsgHost.Child = null;
            _phMessages.Child = messages;
            MessageLog.FontSize = 13;
        }
        _phMsgsFull = on;
        _phFullMsgs.IsVisible = on;
        if (on) Dispatcher.UIThread.Post(() => { if (MessageLog.ItemCount > 0) MessageLog.ScrollIntoView(MessageLog.ItemCount - 1); }, DispatcherPriority.Background);
    }

    private Grid PhoneFullMessagesBuild()
    {
        _phFullMsgHost = new Border { Background = PhPanel, BorderBrush = PhPanelEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true };
        Button Head(string label, IBrush bg) => new()
        {
            Content = label, Focusable = false, Width = 88, Height = 40, FontSize = 15, Foreground = PhText, Background = bg, Margin = new Thickness(8, 0, 0, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        var close = Head("Close", PhFight);
        close.Click += (_, _) => PhoneFullMessages(false);
        // lstMessages_DblClick's own emptying of the window
        var clear = Head("Clear", PhKey);
        clear.Click += (_, _) => { if (_phOn) ClearMessages(); };
        var head = new DockPanel { Height = 44, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(clear, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(clear);
        head.Children.Add(new TextBlock { Text = "Messages", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#8fb0ff")), VerticalAlignment = VerticalAlignment.Center });
        var page = new DockPanel { Margin = new Thickness(24, 6, 24, 8) };
        DockPanel.SetDock(head, Dock.Top);
        page.Children.Add(head);
        page.Children.Add(_phFullMsgHost);
        return new Grid { IsVisible = false, Background = new SolidColorBrush(Color.Parse("#0a0a12")), Children = { page } };
    }

    /// <summary>A control of the dungeon window's drawing moved here, and its way back to the same place.</summary>
    private void Lend(Control c, Action<Control> put, Action unput)
    {
        if (c.Parent is not Panel from) return;
        int at = from.Children.IndexOf(c);
        from.Children.Remove(c);
        put(c);
        _phGiveBack.Add(() =>
        {
            unput();
            if (c.Parent == null) from.Children.Insert(Math.Min(at, from.Children.Count), c);
        });
    }

    /// <summary>The automap's drawing into the map box, whenever its window has one (it is made afresh at times).</summary>
    private void PhoneTakeMap()
    {
        if (_automapChild.Body is not Control body || _automap is not { } map) return;
        if (_phMap.Child is Control old && old != body) _phMap.Child = null;
        _automapChild.Body = null;
        _phMap.Child = body;
        // the level is changed with a swipe here: the level bar's buttons and slider make way
        var hidden = body.GetLogicalDescendants().OfType<Control>()
            .Where(c => c.Name is "ShallowerBtn" or "DeeperBtn" or "LevelSlider" && c.IsVisible).ToList();
        foreach (var c in hidden) c.IsVisible = false;
        // the box's size as the map's form (AutomapWindow.Phone), once it has been laid out
        Dispatcher.UIThread.Post(() => { if (body.Parent == _phMap) map.PhoneForm(_phMap.Bounds.Size); }, DispatcherPriority.Loaded);
        _phGiveBack.Add(() =>
        {
            foreach (var c in hidden) c.IsVisible = true;
            map.PhoneForm(null);
            if (_phMap.Child == body) _phMap.Child = null;
            if (_automapChild.Body == null && body.Parent == null) _automapChild.Body = body;
        });
    }

    // ---------------------------------------------------------------- the map full screen

    private Grid _phFull = null!;
    private Border _phFullMap = null!;
    private Viewbox _phFullView = null!;
    private Grid _phFullPic = null!;
    private TextBlock _phFullLevel = null!, _phFullInfo = null!;
    private AutomapWindow? _phFullLender;
    private Control? _phFullImage;
    private bool _phFullOn;
    private double _phZoom = 1;
    private Vector _phPan;

    /// <summary>
    /// The automap over the whole screen (a tap on the small one): the level's picture and marks lent
    /// to a view that fits them whole and is pinched and panned; or back in the map.
    /// </summary>
    private void PhoneFullMap(bool on)
    {
        if (on == _phFullOn) return;
        if (on)
        {
            if (!_phOn || _automap is not { } map || map.PhoneLendPicture(_phFullPic) is not { } image) return;
            _phFullLender = map;
            _phFullImage = image;
            _phFullLevel.Bind(TextBlock.TextProperty, map.PhoneLevelLabel.GetObservable(TextBlock.TextProperty));
            _phFullInfo.Bind(TextBlock.TextProperty, map.PhoneInfoLabel.GetObservable(TextBlock.TextProperty));
            _phFullOn = true;
            _phFull.IsVisible = true;
            PhoneZoomTo(1, default);
        }
        else
        {
            _phFullOn = false;
            _phFull.IsVisible = false;
            PhoneZoomTo(1, default);
            _phFullLender?.PhoneReturnPicture();
            _phFullLender = null;
            _phFullImage = null;
        }
    }

    private void PhoneZoomTo(double zoom, Vector pan)
    {
        _phZoom = zoom; _phPan = pan;
        _phFullView.RenderTransformOrigin = RelativePoint.TopLeft;
        _phFullView.RenderTransform = zoom <= 1.001 ? null : new MatrixTransform(Matrix.CreateScale(zoom, zoom) * Matrix.CreateTranslation(pan.X, pan.Y));
        if (zoom <= 1.001) { _phZoom = 1; _phPan = default; }
    }

    private Grid PhoneFullBuild()
    {
        _phFullPic = new Grid();
        _phFullView = new Viewbox { Stretch = Stretch.Uniform, Child = _phFullPic };
        _phFullMap = new Border { Background = new SolidColorBrush(Color.Parse("#0f1430")), ClipToBounds = true, Child = _phFullView };
        WireFullMap(_phFullMap);
        _phFullLevel = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#8fb0ff")), VerticalAlignment = VerticalAlignment.Center };
        _phFullInfo = new TextBlock { FontSize = 13, Foreground = new SolidColorBrush(Color.Parse("#8fb0ff")), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(16, 0) };
        var close = new Button
        {
            Content = "Close", Focusable = false, Width = 88, Height = 40, FontSize = 15, Foreground = PhText, Background = PhFight,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        close.Click += (_, _) => PhoneFullMap(false);
        var head = new DockPanel { Height = 44, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(_phFullLevel, Dock.Left);
        head.Children.Add(close);
        head.Children.Add(_phFullLevel);
        head.Children.Add(new TextBlock
        {
            Text = "Tap a square · swipe for levels · pinch to zoom", FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#6a7299")),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 12, 0), [DockPanel.DockProperty] = Dock.Right,
        });
        head.Children.Add(_phFullInfo);
        var page = new DockPanel { Margin = new Thickness(24, 6, 24, 8) };
        DockPanel.SetDock(head, Dock.Top);
        page.Children.Add(head);
        page.Children.Add(_phFullMap);
        return new Grid { IsVisible = false, Background = new SolidColorBrush(Color.Parse("#0a0a12")), Children = { page } };
    }

    /// <summary>The square under a point of the full-screen view, through the picture lent to it.</summary>
    private Mordor.Modding.AutomapSquare? PhoneFullSquare(Avalonia.Input.PointerEventArgs e) =>
        _phFullImage is { } img && _phFullLender is { } map ? map.PhoneSquareAt(e.GetPosition(img)) : null;

    /// <summary>
    /// The full-screen map's fingers: two pinch it larger or smaller (up to six times, about the point
    /// between them), one pans it while it is larger and otherwise swipes to the next or previous level
    /// (the game's &lt; and &gt;), and a tap is a click on the square under it - the mods told of it,
    /// then their menu for it (Cartographer's routes), or a waiting pick answered. A long press is the
    /// right button, as anywhere (touch.js).
    /// </summary>
    private void WireFullMap(Control box)
    {
        var pts = new Dictionary<int, Point>();
        Point down = default;
        bool moved = false, multi = false;
        double startDist = 1, startZoom = 1;
        Vector startPan = default;
        Point startMid = default;
        Point Mid() { var a = pts.Values.ToArray(); return new Point((a[0].X + a[1].X) / 2, (a[0].Y + a[1].Y) / 2); }
        double Dist() { var a = pts.Values.ToArray(); return Math.Max(1, Math.Sqrt(Math.Pow(a[0].X - a[1].X, 2) + Math.Pow(a[0].Y - a[1].Y, 2))); }
        box.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Pointer.Type == PointerType.Mouse && e.GetCurrentPoint(box).Properties.IsRightButtonPressed)
            {
                _phFullLender?.PhoneRightSquare(PhoneFullSquare(e), _phFullImage ?? box);
                e.Handled = true;
                return;
            }
            var p = e.GetPosition(box);
            pts[e.Pointer.Id] = p;
            if (pts.Count == 1) { down = p; moved = false; multi = false; startPan = _phPan; }
            else if (pts.Count == 2) { multi = true; startDist = Dist(); startZoom = _phZoom; startMid = Mid(); startPan = _phPan; }
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        box.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (!pts.ContainsKey(e.Pointer.Id)) return;
            var p = e.GetPosition(box);
            pts[e.Pointer.Id] = p;
            if (pts.Count >= 2)
            {
                double z = Math.Clamp(startZoom * Dist() / startDist, 1, 6);
                // the point of the map under the fingers stays under them
                // the view sits centred in the box, so its own top left - where the zoom is about - is not the box's
                Vector o = _phFullView.Bounds.Position;
                Vector local = ((Vector)startMid - o - startPan) / startZoom;
                PhoneZoomTo(z, (Vector)Mid() - o - local * z);
            }
            else if (!multi)
            {
                if (!moved && Len(p - down) > 10) moved = true;
                if (moved && _phZoom > 1.001) PhoneZoomTo(_phZoom, startPan + (Vector)(p - down));
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        box.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (!pts.Remove(e.Pointer.Id)) return;
            if (multi)
            {
                // one finger of a pinch lifted: the other pans on from where it is
                if (pts.Count == 1) { down = pts.Values.First(); startPan = _phPan; }
                else if (pts.Count == 0) multi = false;
                moved = true;
                return;
            }
            if (pts.Count > 0) return;
            var d = e.GetPosition(box) - down;
            if (!moved)
            {
                if (PhoneFullSquare(e) is { } square) _phFullLender?.PhoneTapSquare(square, _phFullImage ?? box);
            }
            else if (_phZoom <= 1.001 && Math.Abs(d.X) >= 40 && Math.Abs(d.X) > Math.Abs(d.Y) * 1.5)
                PhonePress(d.X < 0 ? Key.OemPeriod : Key.OemComma, KeyModifiers.Shift);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        // a touch called off (a long press, turned into the right button) is no finger any more
        box.AddHandler(PointerCaptureLostEvent, (_, e) => { pts.Remove(e.Pointer.Id); if (pts.Count == 0) multi = false; },
            Avalonia.Interactivity.RoutingStrategies.Direct | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void PhoneGiveBack()
    {
        var steps = _phGiveBack.ToList();
        _phGiveBack.Clear();
        steps.Reverse();
        foreach (var s in steps) Guarded("giving back to the dungeon window", s);
    }

    // ---------------------------------------------------------------- keeping up

    private void PhoneTick()
    {
        if (!_phOn) return;
        if (!_phPanels && _automapChild.Body != null) PhoneTakeMap();
        // moved while the characters screen is up - a spell or an item cast from it (Teleport, an
        // Ethereal Portal): back to the dungeon, where the party now is
        if (_phCharsOn && (_level, _nav.X, _nav.Y) != _phCharsAt) PhoneCharacters(false);
        if (_phCharsOn) PhoneCharProgress();
        _phPartyList.Refresh();
        for (int i = 0; i < 10; i++) _phBuffers[i].Opacity = HoldsSomething(i) ? 1 : 0.45;
        PhoneMonsters();
        // the square's caption a link while there is something TAKE takes there (UseStairs: stairs either way, a chute)
        bool takeable = _nav.Floor.Has(_nav.X, _nav.Y, Floor.STAIRS_DOWN) || _nav.Floor.Has(_nav.X, _nav.Y, Floor.STAIRS_UP) || _nav.Floor.Has(_nav.X, _nav.Y, Floor.CHUTE);
        _phCaption.IsHitTestVisible = takeable;
        _phCaptionText.TextDecorations = takeable ? TextDecorations.Underline : null;
        _phCaptionText.Foreground = takeable ? new SolidColorBrush(Color.Parse("#8fb0ff")) : MsgText.Foreground;
    }

    private string _phMonstersSig = "";

    /// <summary>
    /// The monster groups' pictures two by two, as monShowMonsters draws them (ShowPortraits: a group
    /// with any of it standing, a blank for one invisible to the character, Asmodeus' own slot
    /// skipped): a tap on one is its number, the game's own aim at that group (TargetGroup), and the
    /// group aimed at is outlined.
    /// </summary>
    private void PhoneMonsters()
    {
        var all = _combat?.Monsters ?? (IReadOnlyList<CombatMonster>?)_waiting;
        var runs = all is { Count: > 0 } ? CombatMonster.Runs(all) : new List<List<CombatMonster>>();
        int aimedAt = all != null && _party.OrderFor(_ch).Target is int t && t >= 0 && t < all.Count ? runs.FindIndex(r => r.Contains(all[t])) : -1;
        var shown = runs.Select((r, n) => (r, n)).Where(x => x.r.Any(m => m.Alive) && !Asmodeus.Is(x.r[0].Def)).Take(4).ToList();
        string sig = string.Join("|", shown.Select(x => $"{x.n}/{x.r[0].Def.Id}/{x.r.Count(m => m.Alive)}")) + "#" + aimedAt + "#" + _ch.SeeingInvisible + "#" + CombatPanel.IsVisible;
        if (sig == _phMonstersSig) return;
        _phMonstersSig = sig;
        _phMonsters.Children.Clear();
        foreach (var (run, n) in shown)
        {
            var def = run[0].Def;
            Control face = MonsterProperty.Has(def, MonsterProperty.Invisible) && !_ch.SeeingInvisible
                ? new Border()
                : new Image { Source = LoadPortrait(def), Stretch = Stretch.Uniform };
            if (face is Image img) RenderOptions.SetBitmapInterpolationMode(img, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
            int digit = n + 1;
            var b = new Button
            {
                Content = face, Focusable = false, Padding = new Thickness(0), Margin = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent, CornerRadius = new CornerRadius(3),
                BorderBrush = n == aimedAt ? new SolidColorBrush(Color.Parse("#f0d070")) : Brushes.Transparent,
                BorderThickness = new Thickness(2),
            };
            // a plain number aims at that group (MAINMOD2.BAS:4131-4158) - up to nine of them
            if (digit <= 9) b.Click += (_, _) => PhonePress(Key.D0 + digit);
            _phMonsters.Children.Add(b);
        }
    }

    /// <summary>A key of the game's, as typed in the dungeon.</summary>
    private void PhonePress(Key key, KeyModifiers mods = KeyModifiers.None)
    {
        if (!_phOn) return;
        Press(key, mods);
        PhoneTick();
    }

    /// <summary>
    /// A tap on the small map: a step that way, north up the map - the way the party faces is the
    /// arrow up, a quarter to the right is Shift and the arrow right (turn and step), and so on, as
    /// the keyboard's Shift and an arrow do; the party ends facing the way it went.
    /// </summary>
    private void PhoneMapStep(Point p, Size box)
    {
        double dx = p.X - box.Width / 2, dy = p.Y - box.Height / 2;
        int want = Math.Abs(dx) > Math.Abs(dy) ? (dx > 0 ? (int)Facing.East : (int)Facing.West) : (dy > 0 ? (int)Facing.South : (int)Facing.North);
        // a party that has lost its bearings (a rotator: the facing shown as "?") does not know which way north is:
        // the quarters are then ahead, right, behind and left of it, as the keys are, and tell it nothing more
        int turn = Leader.LostFacing
            ? (Math.Abs(dx) > Math.Abs(dy) ? (dx > 0 ? 1 : 3) : (dy > 0 ? 2 : 0))
            : (want - (int)_nav.Facing + 4) % 4;
        switch (turn)
        {
            case 0: PhonePress(Key.Up); break;
            case 1: PhonePress(Key.Right, KeyModifiers.Shift); break;
            case 2: PhonePress(Key.Down, KeyModifiers.Shift); break;
            default: PhonePress(Key.Left, KeyModifiers.Shift); break;
        }
    }

    // ---------------------------------------------------------------- the screen

    private Button _phCaption = null!;
    private TextBlock _phCaptionText = null!;

    private Grid PhoneBuild()
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,8,286,8,262"),
            Margin = new Thickness(24, 8), Background = new SolidColorBrush(Color.Parse("#0a0a12")),
        };
        var under = new Border { Background = new SolidColorBrush(Color.Parse("#0a0a12")) };
        Grid.SetColumnSpan(under, 5);
        under.Margin = new Thickness(-24, -8);
        grid.Children.Add(under);

        // ---- the middle column: the party, the buffers and More, the messages
        var partyColumn = new Grid { RowDefinitions = new RowDefinitions("Auto,6,Auto,6,*") };
        // the party (PhonePartyList): a tap is Alt and the number, a double tap the characters screen,
        // a row dragged onto another swaps them
        _phPartyList = new PhonePartyList(_party, id => _monsters.FirstOrDefault(x => x.Id == id), Lookup,
            m => _combat != null && !_combat.IsOver ? OptionOf(m) : null,
            slot => PhonePress(slot switch { 0 => Key.D1, 1 => Key.D2, 2 => Key.D3, _ => Key.D4 }, KeyModifiers.Alt),
            _ => PhoneCharacters(true),
            (from, to) => { if (_phOn) Guarded("rearranging the party", () => DropMemberOn(from, to)); });
        partyColumn.Children.Add(new Border { Background = PhPanel, BorderBrush = PhPanelEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = _phPartyList.View, VerticalAlignment = VerticalAlignment.Top });
        var buffers = new Grid { ColumnDefinitions = new ColumnDefinitions("*,5,*,5,*,5,*,5,*,5,56"), RowDefinitions = new RowDefinitions("40,5,40") };
        for (int i = 0; i < 10; i++)
        {
            int slot = i;
            var b = Key44((i + 1).ToString(), PhKey, 15);
            b.Width = double.NaN; b.Height = double.NaN;
            b.HorizontalAlignment = HorizontalAlignment.Stretch; b.VerticalAlignment = VerticalAlignment.Stretch;
            ToolTip.SetTip(b, $"Buffer {i + 1} (Shift+{(i + 1) % 10})");
            // Shift and the buffer's digit (MAINMOD2.BAS:4131-4158)
            b.Click += (_, _) => PhonePress(slot == 9 ? Key.D0 : Key.D1 + slot, KeyModifiers.Shift);
            Grid.SetRow(b, i < 5 ? 0 : 2);
            Grid.SetColumn(b, 2 * (i % 5));
            buffers.Children.Add(b);
            _phBuffers[i] = b;
        }
        var more = Key44("More", PhPage, 13);
        more.Width = double.NaN; more.Height = double.NaN;
        more.HorizontalAlignment = HorizontalAlignment.Stretch; more.VerticalAlignment = VerticalAlignment.Stretch;
        Grid.SetColumn(more, 10); Grid.SetRowSpan(more, 3);
        more.Click += (_, _) => _phMore.IsVisible = !_phMore.IsVisible;
        buffers.Children.Add(more);
        Grid.SetRow(buffers, 2);
        partyColumn.Children.Add(buffers);
        _phMessages = new Border { Background = PhPanel, BorderBrush = PhPanelEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true };
        Grid.SetRow(_phMessages, 4);
        partyColumn.Children.Add(_phMessages);
        Grid.SetColumn(partyColumn, 2);
        grid.Children.Add(partyColumn);

        // ---- the left column, under the left thumb: the view and the monsters, then what the fight and the square say
        var fightColumn = new Grid { RowDefinitions = new RowDefinitions("Auto,6,*") };
        Grid.SetColumn(fightColumn, 0);
        // as tall as the monster pictures whether they are up or not, so the box under it never moves
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Height = 108 };
        _phView = new Border { Width = 100, Height = 100, Background = Brushes.Black, BorderBrush = PhPanelEdge, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top };
        var viewCell = new Grid { VerticalAlignment = VerticalAlignment.Top };
        viewCell.Children.Add(_phView);
        var dead = Mirror(CombatTitle, 13, center: true);
        dead.VerticalAlignment = VerticalAlignment.Center;
        dead.Background = new SolidColorBrush(Color.Parse("#808080"));
        viewCell.Children.Add(dead);
        top.Children.Add(viewCell);
        _phMonsters = new UniformGrid { Columns = 2, Rows = 2, Width = 108, Height = 108 };
        var monsters = new Border { Child = _phMonsters };
        monsters.Bind(IsVisibleProperty, CombatPanel.GetObservable(IsVisibleProperty));
        top.Children.Add(monsters);
        var pos = Mirror(PosText, 13); pos.TextWrapping = TextWrapping.NoWrap; pos.Margin = new Thickness(0, 0, 0, 2);
        var head = new StackPanel(); head.Children.Add(pos); head.Children.Add(top);
        fightColumn.Children.Add(head);

        var text = new StackPanel { Spacing = 6 };
        // the fight, each line in a place of its own so nothing moves as lines come and go: the
        // engaged picture top left - a tap on it the order between Fight and Defend - the monster
        // groups beside it (room for four kept), then the character's hit and the monster's hit
        var fight = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*"), RowDefinitions = new RowDefinitions("Auto,38,38") };
        var stateImg = new Image { Width = 38, Height = 38 };
        stateImg.Bind(Image.SourceProperty, StateIcon.GetObservable(Image.SourceProperty));
        var state = new Button
        {
            Content = stateImg, Focusable = false, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        ToolTip.SetTip(state, "Fight / Defend");
        // f, or d for a member fighting already: the game's own keys (d is Defend only with monsters about)
        state.Click += (_, _) =>
        {
            if (_party.OrderFor(_ch).Kind == OrderKind.Fight && MonstersHere) PhonePress(Key.D);
            else PhonePress(Key.F);
        };
        Grid.SetRowSpan(state, 3);
        fight.Children.Add(state);
        _phMonsterRows = new StackPanel { Spacing = 2, MinHeight = 62, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(_phMonsterRows, 1);
        fight.Children.Add(_phMonsterRows);
        var hit = Mirror(CombatHit, 14, keepPlace: true);
        Grid.SetRow(hit, 1); Grid.SetColumn(hit, 1);
        fight.Children.Add(hit);
        var monsterHit = Mirror(CombatMonsterHit, 14, keepPlace: true);
        Grid.SetRow(monsterHit, 2); Grid.SetColumn(monsterHit, 1);
        fight.Children.Add(monsterHit);
        // out of a fight its room is kept, empty, so the caption and what follows never move up and down
        fight.Bind(OpacityProperty, CombatPanel.GetObservable(IsVisibleProperty).Select(v => v ? 1.0 : 0.0));
        fight.Bind(IsHitTestVisibleProperty, CombatPanel.GetObservable(IsVisibleProperty));
        text.Children.Add(fight);
        // the square's caption (lblSquareInfo): a link to TAKE where there is something to take
        _phCaptionText = Mirror(MsgText, 14);
        _phCaption = new Button
        {
            Content = _phCaptionText, Focusable = false, Padding = new Thickness(0, 4), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left, Cursor = new Cursor(StandardCursorType.Hand),
        };
        _phCaption.Bind(IsVisibleProperty, MsgText.GetObservable(TextBlock.TextProperty).Select(s => !string.IsNullOrEmpty(s)));
        _phCaption.Click += (_, _) => PhonePress(Key.T);
        text.Children.Add(_phCaption);
        // the chest: its picture (a tap opens it, as a click does), what it is and the count
        var chest = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var chestPic = new Button { Focusable = false, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        var chestImg = new Image { Width = 44, Height = 44 };
        chestImg.Bind(Image.SourceProperty, ChestIcon.GetObservable(Image.SourceProperty));
        chestPic.Content = chestImg;
        chestPic.Bind(IsVisibleProperty, ChestIcon.GetObservable(Image.SourceProperty).Select(s => s != null));
        chestPic.Click += (_, _) => PhonePress(Key.O);
        chest.Children.Add(chestPic);
        var chestWords = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var ct = Mirror(ChestText, 14); ct.Bind(IsVisibleProperty, ChestPanel.GetObservable(IsVisibleProperty));
        var cg = Mirror(ChestGauge, 13); cg.Bind(IsVisibleProperty, ChestPanel.GetObservable(IsVisibleProperty));
        chestWords.Children.Add(ct);
        chestWords.Children.Add(cg);
        chest.Children.Add(chestWords);
        // the chest at the foot of the box, whatever the lines above it say
        DockPanel.SetDock(chest, Dock.Bottom);
        // Wait for Rescue, when it is up (the dead)
        var wait = new Button { Content = "Wait for Rescue", Focusable = false, Height = 44, FontSize = 14, Foreground = PhText, Background = PhAction, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        wait.Bind(IsVisibleProperty, WaitBtn.GetObservable(IsVisibleProperty));
        wait.Click += (_, _) => { if (_phOn) OnWait(null, null!); };
        text.Children.Add(wait);
        var textBox = new Border
        {
            Background = PhPanel, BorderBrush = PhPanelEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6), ClipToBounds = true,
            Child = new DockPanel { Children = { chest, new ScrollViewer { Content = text, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } } },
        };
        Grid.SetRow(textBox, 2);
        fightColumn.Children.Add(textBox);
        grid.Children.Add(fightColumn);

        // ---- the right, under the right thumb: the automap - a tap a step that way, a swipe across
        // another level, the corner button the map over the whole screen
        _phMap = new Border { Background = new SolidColorBrush(Color.Parse("#0f1430")), BorderBrush = PhPanelEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true };
        WireSwipe(_phMap);
        _phMap.SizeChanged += (_, e) => { if (_phOn && !_phPanels && _phMap.Child != null) _automap?.PhoneForm(e.NewSize); };
        // the four quarters, drawn faintly over the map
        var quarters = new Avalonia.Controls.Shapes.Path
        {
            Stroke = new SolidColorBrush(Color.FromArgb(70, 143, 176, 255)), StrokeThickness = 1, IsHitTestVisible = false, Stretch = Stretch.Fill,
            Data = Geometry.Parse("M0,0 L1,1 M1,0 L0,1"),
        };
        var full = Key44("", new SolidColorBrush(Color.FromArgb(235, 38, 38, 54)), 18);
        // four corners pointing out: the map over the whole screen (the fonts have no such sign)
        full.Content = new Avalonia.Controls.Shapes.Path
        {
            Stroke = PhText, StrokeThickness = 2, Width = 20, Height = 20, Stretch = Stretch.Uniform,
            Data = Geometry.Parse("M0,6 L0,0 L6,0 M14,0 L20,0 L20,6 M20,14 L20,20 L14,20 M6,20 L0,20 L0,14"),
        };
        full.Width = 44; full.Height = 40;
        full.HorizontalAlignment = HorizontalAlignment.Right; full.VerticalAlignment = VerticalAlignment.Top; full.Margin = new Thickness(0, 6, 6, 0);
        ToolTip.SetTip(full, "The map over the whole screen");
        full.Click += (_, _) => PhoneFullMap(true);
        // turning on the spot - the game's own arrows left and right - at the foot of the map, for a party that
        // has lost its bearings (a rotator) as much as for any other
        Button Turn(Key key, string geometry, HorizontalAlignment side, string tip)
        {
            var b = Key44("", new SolidColorBrush(Color.FromArgb(235, 38, 38, 54)), 18);
            b.Width = 52; b.Height = 44;
            b.HorizontalAlignment = side; b.VerticalAlignment = VerticalAlignment.Bottom; b.Margin = new Thickness(6);
            b.Content = new Avalonia.Controls.Shapes.Path { Stroke = PhText, StrokeThickness = 2.5, Width = 24, Height = 20, Stretch = Stretch.Uniform, Data = Geometry.Parse(geometry) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => PhonePress(key);
            return b;
        }
        var turnLeft = Turn(Key.Left, "M20,16 A9,9 0 1 0 6,6 M6,0 L6,6 L12,6", HorizontalAlignment.Left, "Turn left");
        var turnRight = Turn(Key.Right, "M4,16 A9,9 0 1 1 18,6 M18,0 L18,6 L12,6", HorizontalAlignment.Right, "Turn right");
        var mapCell = new Grid { Children = { _phMap, quarters, full, turnLeft, turnRight } };
        Grid.SetColumn(mapCell, 4);
        grid.Children.Add(mapCell);

        // ---- More: the dungeon's other commands, each the game's key, over the fight and the party columns
        _phMore = PhoneMore();
        Grid.SetColumn(_phMore, 0);
        Grid.SetColumnSpan(_phMore, 3);
        grid.Children.Add(_phMore);
        return grid;
    }

    private Border _phMore = null!;

    private Border PhoneMore()
    {
        var list = new WrapPanel { Orientation = Orientation.Horizontal };
        void Command(string label, Action act, string tip)
        {
            var b = new Button
            {
                Content = label, FontSize = 14, Focusable = false, Width = 128, Height = 44, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(4, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Background = PhKey, Foreground = PhText, BorderBrush = PhKeyEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => { _phMore.IsVisible = false; if (_phOn) act(); };
            list.Children.Add(b);
        }
        void Keyed(string label, Key key, KeyModifiers mods, string tip) => Command(label, () => PhonePress(key, mods), tip);
        Keyed("Ask to Join", Key.A, KeyModifiers.None, "a");
        Keyed("Ask to Leave", Key.L, KeyModifiers.Alt, "Alt+L");
        Keyed("Pickup Body", Key.P, KeyModifiers.None, "p");
        Keyed("Drop Body", Key.L, KeyModifiers.None, "l");
        Keyed("Give", Key.G, KeyModifiers.None, "g");
        Keyed("Swap Items", Key.S, KeyModifiers.None, "s");
        Keyed("Allow to Join", Key.J, KeyModifiers.None, "j: monsters offering to join");
        Keyed("Pool Gold", Key.P, KeyModifiers.Alt, "Alt+P");
        Keyed("Party Options", Key.O, KeyModifiers.Alt, "Alt+O");
        Keyed("Stop", Key.Space, KeyModifiers.None, "space: stop fighting, opening");
        Keyed("Control Panel", Key.F10, KeyModifiers.None, "F10");
        // the dungeon window's own Exit button
        Command("Exit", () => OnExitToTown(null, null!), "the Exit button");
        var close = new Button
        {
            Content = "Close", FontSize = 14, Focusable = false, Width = 88, Height = 44, HorizontalAlignment = HorizontalAlignment.Right,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = PhFight, Foreground = PhText, CornerRadius = new CornerRadius(6),
        };
        close.Click += (_, _) => _phMore.IsVisible = false;
        DockPanel.SetDock(close, Dock.Bottom);
        return new Border
        {
            IsVisible = false, Background = new SolidColorBrush(Color.Parse("#f0101018")), BorderBrush = PhKeyEdge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 10, 2, 10),
            Child = new DockPanel { Children = { close, new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } } },
        };
    }

    private Button PhoneBackButton()
    {
        var back = new Button
        {
            Content = "Back", Focusable = false, Width = 88, Height = 44, FontSize = 15, Foreground = PhText, Background = PhFight,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 24, 8),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, IsVisible = false,
        };
        back.Click += (_, _) => { if (_phOn) PhoneShow(); };
        return back;
    }

    private Button Key44(string label, IBrush bg, double size) => new()
    {
        Content = label, FontSize = size, Focusable = false, Width = 44, Height = 44, Padding = new Thickness(0),
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        Background = bg, Foreground = PhText, BorderBrush = PhKeyEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
    };

    private Button Arrow(string glyph, Key key, int row, int col, string tip)
    {
        var b = Key44(glyph, PhKey, 24);
        b.Width = b.Height = 48;
        ToolTip.SetTip(b, tip);
        Grid.SetRow(b, row); Grid.SetColumn(b, col);
        b.Click += (_, _) =>
        {
            var mods = _phShift.IsChecked == true ? KeyModifiers.Shift : KeyModifiers.None;
            PhonePress(key, mods);
        };
        return b;
    }

    private Button? _phDefend;

    private Button Action(string label, Key key, int row, int col, IBrush bg, Func<bool>? when = null)
    {
        var b = Key44(label, bg, 12);
        b.Height = double.NaN; b.VerticalAlignment = VerticalAlignment.Stretch;
        Grid.SetRow(b, row); Grid.SetColumn(b, col);
        b.Click += (_, _) => { if (when == null || when()) PhonePress(key); };
        return b;
    }

    /// <summary>A page of the game's windows: Ctrl and its letter, then those windows in front.</summary>
    private Button Page(string label, Key key)
    {
        var b = new Button
        {
            Content = label, FontSize = 12, Focusable = false, Height = 44, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = PhPage, Foreground = PhText, BorderBrush = PhKeyEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
        };
        b.Click += (_, _) => { PhonePanels(); PhonePress(key, KeyModifiers.Control); };
        return b;
    }

    /// <summary>What one of the game's labels says, at a size for the phone.</summary>
    private static TextBlock Mirror(TextBlock source, double size, bool center = false, bool keepPlace = false)
    {
        var t = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap, TextAlignment = center ? TextAlignment.Center : TextAlignment.Left };
        t.Bind(TextBlock.TextProperty, source.GetObservable(TextBlock.TextProperty));
        t.Bind(TextBlock.ForegroundProperty, source.GetObservable(TextBlock.ForegroundProperty));
        t.Bind(TextBlock.FontWeightProperty, source.GetObservable(TextBlock.FontWeightProperty));
        // a line that keeps its place stays there empty, in a slot two lines tall (a long line with a large
        // number wraps rather than being cut); any other goes while it says nothing
        if (keepPlace) { t.MaxLines = 2; t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Top; }
        else t.Bind(IsVisibleProperty, source.GetObservable(TextBlock.TextProperty).Select(s => !string.IsNullOrEmpty(s)));
        return t;
    }

    /// <summary>
    /// The small map: a tap opens it over the whole screen, a swipe across it pages it as the game's
    /// &lt; and &gt; do (AutomapKeys), and a long press (the right button) is its own right click.
    /// </summary>
    private static double Len(Point d) => Math.Sqrt(d.X * d.X + d.Y * d.Y);

    private void WireSwipe(Control map)
    {
        Point? from = null;
        map.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Pointer.Type == PointerType.Mouse && e.GetCurrentPoint(map).Properties.IsRightButtonPressed) { from = null; _automap?.PhoneRight(e); e.Handled = true; return; }
            from = e.GetPosition(map);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        map.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (from is not Point p) return;
            from = null;
            var d = e.GetPosition(map) - p;
            // a tap a step that way (PhoneMapStep); the corner button has the map over the whole screen
            if (Len(d) < 10) { PhoneMapStep(p, map.Bounds.Size); return; }
            if (Math.Abs(d.X) < 40 || Math.Abs(d.X) < Math.Abs(d.Y) * 1.5) return;
            PhonePress(d.X < 0 ? Key.OemPeriod : Key.OemComma, KeyModifiers.Shift);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
    }
}

internal static class PhoneObservable
{
    /// <summary>A projection of an observable, without System.Reactive.</summary>
    public static IObservable<TOut> Select<TIn, TOut>(this IObservable<TIn> source, Func<TIn, TOut> f) => new Mapped<TIn, TOut>(source, f);

    private sealed class Mapped<TIn, TOut>(IObservable<TIn> source, Func<TIn, TOut> f) : IObservable<TOut>
    {
        public IDisposable Subscribe(IObserver<TOut> o) => source.Subscribe(new Obs(o, f));

        private sealed class Obs(IObserver<TOut> o, Func<TIn, TOut> f) : IObserver<TIn>
        {
            public void OnCompleted() => o.OnCompleted();
            public void OnError(Exception e) => o.OnError(e);
            public void OnNext(TIn v) => o.OnNext(f(v));
        }
    }
}
