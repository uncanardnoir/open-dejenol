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
using Mordor.Core;

namespace Mordor.App;

/// <summary>
/// The town on a phone held sideways (docs/MOBILE_AND_CLOUD.md; the mockups of 2026-11-23): one
/// screen at the phone's own size in place of the frame's windows - the party and the messages down
/// the left; the toolbar's two lines, the eight pictures and More along the top; the character window
/// beside Objects &amp; Spells under them. A building's window, when one is up, has the screen to
/// itself: the party's names, its name, the gold and Back along the top, the pack or the character
/// window beside it (Items | Stats), the building drawn as large as fits.
///
/// Presentation only, as the dungeon's (DungeonWindow.Phone): the messages, the character window,
/// Objects &amp; Spells and a building's window are the game's own, lent and given back; the pictures
/// and every button are the game's own handlers and keys. Browser only.
/// </summary>
public partial class CityWindow
{
    private Grid? _tGrid, _tBuilding;
    private bool _tOn;
    private readonly List<Action> _tGiveBack = new();
    private DispatcherTimer? _tTimer;
    private PhonePartyList _tParty = null!;
    private Border _tMessages = null!, _tCharHost = null!, _tSvcHost = null!, _tSide = null!;
    private LayoutTransformControl _tSheetHost = null!;
    private Viewbox _tCharView = null!, _tSvcView = null!;
    private TextBlock _tGold = null!, _tExp = null!, _tSvcTitle = null!, _tSvcGold = null!;
    private StackPanel _tNames = null!;
    private Button _tItemsTab = null!, _tStatsTab = null!;
    private Control? _tCharBody, _tSheetBody;
    private Svc? _tSvc;
    private bool _tStats;
    private string _tNamesSig = "";
    private Grid _tChars = null!;
    private StackPanel _tCharNames = null!;
    private TextBlock _tCharProgress = null!;
    private bool _tCharsOn;
    private string _tCharNamesSig = "";

    private static readonly IBrush TText = new SolidColorBrush(Color.Parse("#ececf2"));
    private static readonly IBrush TKey = new SolidColorBrush(Color.Parse("#34343e"));
    private static readonly IBrush TPage = new SolidColorBrush(Color.Parse("#262636"));
    private static readonly IBrush TEdge = new SolidColorBrush(Color.Parse("#4a4a58"));
    private static readonly IBrush TPanel = new SolidColorBrush(Color.Parse("#14141d"));
    private static readonly IBrush TPanelEdge = new SolidColorBrush(Color.Parse("#2c2c3a"));
    private static readonly IBrush TBack = new SolidColorBrush(Color.Parse("#8a2e2e"));
    private static readonly IBrush TGround = new SolidColorBrush(Color.Parse("#0a0a12"));

    /// <summary>The town's phone screen is up.</summary>
    public bool PhoneOn => _tOn;

    partial void PhoneScreen(ref bool up) => up = _tOn;

    /// <summary>The town's phone screen on or off (BrowserStart, twice a second); never while the dungeon has the frame.</summary>
    public void Phone(bool on)
    {
        if (on == _tOn) return;
        if (on && _below != null) return;
        if (Host.Parent is not Panel holder) return;
        if (on)
        {
            _tGrid ??= TownBuild();
            if (!holder.Children.Contains(_tGrid)) holder.Children.Add(_tGrid);
            _tBuilding ??= BuildingBuild();
            if (!holder.Children.Contains(_tBuilding)) holder.Children.Add(_tBuilding);
            _tOn = true;
            Host.IsVisible = false;
            Tools.IsVisible = false;
            _tGrid.IsVisible = true;
            _tBuilding.IsVisible = false;
            TownBorrow();
            _tTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => TownTick());
            _tTimer.Start();
            TownTick();
        }
        else
        {
            _tOn = false;
            _tTimer?.Stop();
            TownCharacters(false);
            TownLeaveBuilding();
            TownGiveBack();
            if (_tGrid != null) _tGrid.IsVisible = false;
            if (_tBuilding != null) _tBuilding.IsVisible = false;
            Host.IsVisible = true;
            Tools.IsVisible = !_options.NoToolbar;
        }
    }

    /// <summary>A double tap on the messages (lstMessages_DblClick): on the phone screen, the messages over the whole screen and back.</summary>
    partial void PhoneMessagesDoubleTap(ref bool taken)
    {
        if (!_tOn) return;
        taken = true;
        TownFullMessages(!_tMsgsFull);
    }

    // ---------------------------------------------------------------- lending

    private void TownBorrow()
    {
        if (_tGiveBack.Count > 0) return;
        if (_messagesChild.Body is Control messages)
        {
            double font = MessageLog.FontSize;
            _messagesChild.Body = null;
            _tMessages.Child = messages;
            MessageLog.FontSize = 13;
            _tGiveBack.Add(() =>
            {
                if (messages.Parent is Border b) b.Child = null;
                MessageLog.FontSize = font;
                if (_messagesChild.Body == null) _messagesChild.Body = messages;
            });
        }
        if (_characterChild.Body is Control character)
        {
            _characterChild.Body = null;
            _tCharBody = character;
            _tCharHost.Child = character;
            _tGiveBack.Add(() =>
            {
                if (character.Parent is Border b) b.Child = null;
                if (_characterChild.Body == null) _characterChild.Body = character;
                _tCharBody = null;
            });
        }
        if (_sheetChild.Body is Control sheet)
        {
            _sheetChild.Body = null;
            _tSheetBody = sheet;
            _tSheetHost.Child = sheet;
            _tGiveBack.Add(() =>
            {
                if (sheet.Parent is LayoutTransformControl l) l.Child = null;
                else if (sheet.Parent is Border b) b.Child = null;
                if (_sheetChild.Body == null) _sheetChild.Body = sheet;
                _tSheetBody = null;
            });
        }
    }

    private void TownGiveBack()
    {
        TownFullMessages(false);
        var steps = _tGiveBack.ToList();
        _tGiveBack.Clear();
        steps.Reverse();
        foreach (var s in steps)
        {
            try { s(); }
            catch (Exception ex) { CrashLog.Note($"town phone screen: giving back failed - {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    // ---------------------------------------------------------------- keeping up

    private TextBlock? _toolGold, _toolExp;

    private void TownTick()
    {
        if (!_tOn) return;
        _tParty.Refresh();
        // the toolbar's two lines (its readouts, hidden with it)
        if (_toolGold == null)
        {
            _toolGold = Tools.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text?.StartsWith("You have a total") == true);
            if (_toolGold?.Parent is Panel p) _toolExp = p.Children.OfType<TextBlock>().FirstOrDefault(t => t != _toolGold);
        }
        _tGold.Text = _toolGold?.Text ?? "";
        _tExp.Text = _toolExp?.Text ?? "";
        _tSvcGold.Text = CharStatFile.FormatNumber(_ch.Purse) + " Gold";
        // a building's window up: the screen is its; put away: the town again
        if (_tSvc != null && !_tSvc.Open) TownLeaveBuilding();
        if (_tSvc == null && (ActiveService ?? OpenServices.LastOrDefault()) is { } open) TownEnterBuilding(open);
        if (_tSvc != null) { _tSvcTitle.Text = _tSvc.Title.Text ?? ""; TownFitBuilding(); TownNames(); }
        if (_tCharsOn) { TownCharProgress(); TownFillNames(_tCharNames, ref _tCharNamesSig); }
    }

    // ---------------------------------------------------------------- Characters

    /// <summary>
    /// The Characters screen (a double tap on a member) over the town: the character window and
    /// Objects &amp; Spells, lent to the town's phone screen (TownBorrow), with the party's names and Back.
    /// </summary>
    private void TownCharacters(bool on)
    {
        if (on == _tCharsOn) return;
        if (on)
        {
            if (!_tOn || _tSvc != null) return;
            TownFullMessages(false);
            _tMore.IsVisible = false;
            _tCharNamesSig = "";
            TownFillNames(_tCharNames, ref _tCharNamesSig);
            TownCharProgress();
        }
        _tCharsOn = on;
        _tChars.IsVisible = on;
    }

    /// <summary>The header's line: F5's two lines for the member in command (Progress.NextLevel, Progress.Quest).</summary>
    private void TownCharProgress()
    {
        string next = Progress.NextLevel(_ch);
        string? quest = Progress.Quest(_ch, id => _monsters.FirstOrDefault(m => m.Id == id), id => _itemsById.TryGetValue(id, out var qi) ? qi : null);
        _tCharProgress.Text = quest == null ? next : next + "\n" + quest;
    }

    /// <summary>A key of the game's, as typed in the town.</summary>
    private void TownPress(Key key, KeyModifiers mods = KeyModifiers.None)
    {
        if (!_tOn) return;
        OnKeyDown(new KeyEventArgs { Key = key, KeyModifiers = mods, RoutedEvent = KeyDownEvent });
        Focus();
    }

    private void TownSelect(int slot) => TownPress(slot switch { 0 => Key.D1, 1 => Key.D2, 2 => Key.D3, _ => Key.D4 }, KeyModifiers.Alt);

    // ---------------------------------------------------------------- a building

    private void TownEnterBuilding(Svc s)
    {
        if (s.Child.Body is not Control panel || _tBuilding == null || _tGrid == null) return;
        TownCharacters(false);
        _tSvc = s;
        s.Child.Body = null;
        _tSvcHost.Child = panel;
        s.Header.IsVisible = false;   // its title and EXIT are this screen's header
        TownSide(_tStats);
        _tGrid.IsVisible = false;
        _tBuilding.IsVisible = true;
        _tNamesSig = "";
        TownNames();
        Dispatcher.UIThread.Post(TownFitBuilding, DispatcherPriority.Background);
    }

    private void TownLeaveBuilding()
    {
        if (_tSvc is not { } s) return;
        _tSvc = null;
        if (_tSvcHost.Child is Control panel)
        {
            _tSvcHost.Child = null;
            if (s.Child.Body == null) s.Child.Body = panel;
        }
        s.Header.IsVisible = true;
        TownSideBack();
        if (_tBuilding != null) _tBuilding.IsVisible = false;
        if (_tGrid != null) _tGrid.IsVisible = _tOn;
    }

    /// <summary>Whatever is in the pane beside the building back where the town has it.</summary>
    private void TownSideBack()
    {
        var shown = _tSide.Child;
        _tSide.Child = null;
        // the character window sits in a fitting Viewbox there
        if (shown is Viewbox { Child: Border { Child: Control inner } holder }) { holder.Child = null; shown = inner; }
        if (shown == null) return;
        if (shown == _tCharBody) _tCharHost.Child = shown;
        else if (shown == _tSheetBody) _tSheetHost.Child = shown;
    }

    /// <summary>The pane beside the building: the pack (Objects &amp; Spells) or the character window.</summary>
    private void TownSide(bool stats)
    {
        _tStats = stats;
        if (_tSvc == null) return;
        TownSideBack();
        var body = stats ? _tCharBody : _tSheetBody;
        if (body != null)
        {
            if (body.Parent is Border b) b.Child = null;
            else if (body.Parent is LayoutTransformControl l) l.Child = null;
            _tSide.Child = stats ? new Viewbox { Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top, Child = new Border { Width = CharacterDrawnAt.Width, Height = CharacterDrawnAt.Height, Child = body } } : body;
        }
        _tItemsTab.Background = stats ? Brushes.Transparent : TPage;
        _tStatsTab.Background = stats ? TPage : Brushes.Transparent;
    }

    private Size _tFitted;

    /// <summary>The building's window as large as the room holds it, and no more than 1.6 times its own size.</summary>
    private void TownFitBuilding()
    {
        if (_tSvcHost.Child is not Control panel) return;
        panel.Measure(Size.Infinity);
        var want = panel.DesiredSize;
        if (want.Width <= 0 || want.Height <= 0 || want == _tFitted) return;
        _tFitted = want;
        _tSvcView.MaxWidth = want.Width * 1.6;
        _tSvcView.MaxHeight = want.Height * 1.6;
    }

    /// <summary>The party's names along the top of a building, the one in command lit (Alt and the number).</summary>
    private void TownNames() => TownFillNames(_tNames, ref _tNamesSig);

    /// <summary>The party's names as buttons in <paramref name="target"/>, the one in command lit; rebuilt only when they change.</summary>
    private void TownFillNames(StackPanel target, ref string lastSig)
    {
        string sig = string.Join("|", _party.Members.Select(m => m.Name)) + "#" + _party.SelectedIndex;
        if (sig == lastSig) return;
        lastSig = sig;
        target.Children.Clear();
        for (int i = 0; i < _party.Members.Count; i++)
        {
            int slot = i;
            bool selected = i == _party.SelectedIndex;
            var b = new Button
            {
                Content = _party.Members[i].Name.TrimEnd(), FontSize = 15, Focusable = false, Height = 40, MinWidth = 64, Padding = new Thickness(10, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.Parse(selected ? "#9ee88f" : "#ececf2")), FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                Background = selected ? new SolidColorBrush(Color.Parse("#1f2a1f")) : TPage, BorderBrush = TEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            };
            b.Click += (_, _) =>
            {
                TownSelect(slot);
                _tNamesSig = ""; _tCharNamesSig = "";
                if (_tSvc != null) TownNames();
                if (_tCharsOn) { TownFillNames(_tCharNames, ref _tCharNamesSig); TownCharProgress(); }
            };
            target.Children.Add(b);
        }
    }

    // ---------------------------------------------------------------- the messages full screen

    private Grid? _tFullMsgs;
    private Border _tFullMsgHost = null!;
    private bool _tMsgsFull;

    private void TownFullMessages(bool on)
    {
        if (on == _tMsgsFull || _tFullMsgs == null) return;
        if (on)
        {
            if (!_tOn || _tMessages.Child is not Control messages) return;
            _tMessages.Child = null;
            _tFullMsgHost.Child = messages;
            MessageLog.FontSize = 16;
        }
        else if (_tFullMsgHost.Child is Control messages)
        {
            _tFullMsgHost.Child = null;
            _tMessages.Child = messages;
            MessageLog.FontSize = 13;
        }
        _tMsgsFull = on;
        _tFullMsgs.IsVisible = on;
    }

    // ---------------------------------------------------------------- the screens

    private Button TButton(string label, IBrush bg, double size = 14) => new()
    {
        Content = label, FontSize = size, Focusable = false, Padding = new Thickness(6, 0),
        HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        Background = bg, Foreground = TText, BorderBrush = TEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
    };

    private Grid TownBuild()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("190,8,*"), Margin = new Thickness(24, 8), Background = TGround };
        var under = new Border { Background = TGround, Margin = new Thickness(-24, -8) };
        Grid.SetColumnSpan(under, 3);
        grid.Children.Add(under);

        // ---- the left: the party (a tap selects, a double tap the Characters screen, a drag swaps), the messages under it
        _tParty = new PhonePartyList(_party, id => _monsters.FirstOrDefault(x => x.Id == id), Lookup, _ => null,
            TownSelect, _ => TownCharacters(true), (from, to) => { if (_tOn) DropMemberOn(from, to); });
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,6,*") };
        left.Children.Add(new Border { Background = TPanel, BorderBrush = TPanelEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = _tParty.View });
        _tMessages = new Border { Background = TPanel, BorderBrush = TPanelEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true };
        Grid.SetRow(_tMessages, 2);
        left.Children.Add(_tMessages);
        grid.Children.Add(left);

        // ---- the rest: the toolbar's two lines and More, then frmCity's eight pictures over the room left
        var right = new Grid { RowDefinitions = new RowDefinitions("40,6,*") };
        Grid.SetColumn(right, 2);
        _tGold = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#f0d070")), TextTrimming = TextTrimming.CharacterEllipsis };
        _tExp = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#8fd9d9")), TextTrimming = TextTrimming.CharacterEllipsis };
        var more = TButton("More", TPage, 13);
        more.Width = 72; more.Height = 40;
        more.Click += (_, _) => _tMore.IsVisible = !_tMore.IsVisible;
        var lines = new DockPanel();
        DockPanel.SetDock(more, Dock.Right);
        lines.Children.Add(more);
        lines.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Children = { _tGold, _tExp } });
        right.Children.Add(lines);

        var pictures = new UniformGrid { Rows = 2, Columns = 4 };
        // frmCity's eight pictures, as their own Alt letters call them (FRMCTYM.BAS:183-221)
        var pics = (CityBox.Child as Panel)?.Children.OfType<Button>().Where(b => b.Classes.Contains("pic")).Select(b => (b.Content as Image)?.Source).ToList() ?? new();
        (string Name, Action Go)[] buildings =
        {
            ("General Store", () => ShowStore(this, null!)), ("Morgue", () => ShowMorgue(this, null!)), ("Guilds", () => ShowGuild(this, null!)),
            ("Dungeon", () => { Phone(false); EnterDungeon(null, null!); }),
            ("Confinement", () => ShowConfinement(this, null!)), ("Seer", () => ShowSeer(this, null!)), ("Bank", () => ShowBank(this, null!)),
            ("Exit", () => LeaveTown(null, null!)),
        };
        for (int i = 0; i < buildings.Length; i++)
        {
            var (name, go) = buildings[i];
            var face = new DockPanel();
            var caption = new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = TText, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
            DockPanel.SetDock(caption, Dock.Bottom);
            face.Children.Add(caption);
            if (i < pics.Count && pics[i] != null) face.Children.Add(new Image { Source = pics[i], Stretch = Stretch.Uniform });
            var b = new Button
            {
                Content = face, Focusable = false, Padding = new Thickness(6), Margin = new Thickness(0, 0, i % 4 == 3 ? 0 : 8, i < 4 ? 8 : 0), ClipToBounds = true,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                Background = new SolidColorBrush(Color.Parse("#20202a")), BorderBrush = TEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            };
            b.Click += (_, _) => { if (_tOn) go(); };
            pictures.Children.Add(b);
        }
        Grid.SetRow(pictures, 2);
        right.Children.Add(pictures);
        grid.Children.Add(right);

        // More: the town's other commands, each the game's key, over the pictures
        _tMore = TownMore();
        Grid.SetColumn(_tMore, 2);
        grid.Children.Add(_tMore);

        // ---- Characters, over the whole screen (a double tap on a member): the character window at the
        // size it is drawn for, fitted, and Objects & Spells beside it, made larger - the game's own two
        // windows, lent; the party's names along the top to switch to, F5's lines, Back
        _tCharHost = new Border { Width = CharacterDrawnAt.Width, Height = CharacterDrawnAt.Height };
        _tCharView = new Viewbox { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = _tCharHost };
        _tSheetHost = new LayoutTransformControl { LayoutTransform = new ScaleTransform(1.4, 1.4) };
        var sheet = new Border { Background = TPanel, ClipToBounds = true, Child = _tSheetHost };
        Grid.SetColumn(sheet, 2);
        var panes = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,8,*"), Children = { _tCharView, sheet } };
        var charsBack = TButton("Back", TBack, 15); charsBack.Width = 88; charsBack.Height = 40;
        charsBack.Click += (_, _) => TownCharacters(false);
        _tCharNames = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        _tCharProgress = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#8fd9d9")), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 0) };
        var charsHead = new DockPanel { Height = 44, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(charsBack, Dock.Right); DockPanel.SetDock(_tCharNames, Dock.Left);
        charsHead.Children.Add(charsBack); charsHead.Children.Add(_tCharNames); charsHead.Children.Add(_tCharProgress);
        var charsPage = new DockPanel { Children = { charsHead, panes } };
        DockPanel.SetDock(charsHead, Dock.Top);
        _tChars = new Grid { IsVisible = false, Background = TGround, Margin = new Thickness(-24, -8), Children = { new Border { Padding = new Thickness(24, 6, 24, 8), Child = charsPage } } };
        Grid.SetColumnSpan(_tChars, 3);
        grid.Children.Add(_tChars);

        // the messages over the whole screen
        _tFullMsgHost = new Border { Background = TPanel, BorderBrush = TPanelEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true };
        var close = TButton("Close", TBack, 15); close.Width = 88; close.Height = 40;
        close.Click += (_, _) => TownFullMessages(false);
        var clear = TButton("Clear", TKey, 15); clear.Width = 88; clear.Height = 40; clear.Margin = new Thickness(0, 0, 8, 0);
        clear.Click += (_, _) => { if (_tOn) ClearMessages(); };
        var head = new DockPanel { Height = 44, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(clear, Dock.Right);
        head.Children.Add(close); head.Children.Add(clear);
        head.Children.Add(new TextBlock { Text = "Messages", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#8fb0ff")), VerticalAlignment = VerticalAlignment.Center });
        var page = new DockPanel { Children = { head, _tFullMsgHost } };
        DockPanel.SetDock(head, Dock.Top);
        _tFullMsgs = new Grid { IsVisible = false, Background = TGround, Margin = new Thickness(-24, -8), Children = { new Border { Padding = new Thickness(24, 6, 24, 8), Child = page } } };
        Grid.SetColumnSpan(_tFullMsgs, 3);
        grid.Children.Add(_tFullMsgs);
        return grid;
    }

    private Border _tMore = null!;

    private Border TownMore()
    {
        var list = new WrapPanel { Orientation = Orientation.Horizontal };
        void Command(string label, Action act)
        {
            var b = TButton(label, TKey);
            b.Width = 136; b.Height = 44; b.Margin = new Thickness(0, 0, 8, 8);
            b.Click += (_, _) => { _tMore.IsVisible = false; if (_tOn) act(); };
            list.Children.Add(b);
        }
        Command("Party Options", () => TownPress(Key.O, KeyModifiers.Alt));
        Command("Pool Gold", () => TownPress(Key.P, KeyModifiers.Alt));
        Command("Ask to Join", () => TownPress(Key.A));
        Command("Ask to Leave", () => TownPress(Key.L, KeyModifiers.Alt));
        Command("Give", () => TownPress(Key.G));
        Command("Swap Items", () => TownPress(Key.S));
        Command("Pickup Body", () => TownPress(Key.P));
        Command("Drop Body", () => TownPress(Key.L));
        Command("Control Panel", () => TownPress(Key.F10));
        var close = TButton("Close", TBack, 14); close.Width = 88; close.Height = 44; close.HorizontalAlignment = HorizontalAlignment.Right; close.VerticalAlignment = VerticalAlignment.Bottom;
        close.Click += (_, _) => _tMore.IsVisible = false;
        DockPanel.SetDock(close, Dock.Bottom);
        return new Border
        {
            IsVisible = false, Background = new SolidColorBrush(Color.Parse("#f0101018")), BorderBrush = TEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 10, 2, 10), Margin = new Thickness(0, 60, 0, 0),
            Child = new DockPanel { Children = { close, new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } } },
        };
    }

    private Grid BuildingBuild()
    {
        _tNames = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        _tSvcTitle = new TextBlock { FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#8fb0ff")), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        _tSvcGold = new TextBlock { FontSize = 13, Foreground = new SolidColorBrush(Color.Parse("#f0d070")), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
        var back = TButton("Back", TBack, 15); back.Width = 88; back.Height = 40;
        // the building's own EXIT (its Form_Unload)
        back.Click += (_, _) => { if (_tSvc is { } s) { _svc = s; CloseService(null, null!); TownTick(); } };
        var head = new DockPanel { Height = 44, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(back, Dock.Right); DockPanel.SetDock(_tSvcGold, Dock.Right); DockPanel.SetDock(_tNames, Dock.Left);
        head.Children.Add(back); head.Children.Add(_tSvcGold); head.Children.Add(_tNames); head.Children.Add(_tSvcTitle);

        // the pane beside it: the pack or the character window
        _tItemsTab = TButton("Items", TPage, 14); _tItemsTab.CornerRadius = new CornerRadius(0); _tItemsTab.BorderThickness = new Thickness(0, 0, 1, 1);
        _tStatsTab = TButton("Stats", Brushes.Transparent, 14); _tStatsTab.CornerRadius = new CornerRadius(0); _tStatsTab.BorderThickness = new Thickness(0, 0, 0, 1);
        _tItemsTab.Click += (_, _) => TownSide(false);
        _tStatsTab.Click += (_, _) => TownSide(true);
        var tabs = new UniformGrid { Columns = 2, Rows = 1, Height = 36, Children = { _tItemsTab, _tStatsTab } };
        _tSide = new Border { ClipToBounds = true };
        var sideDock = new DockPanel();
        DockPanel.SetDock(tabs, Dock.Top);
        sideDock.Children.Add(tabs);
        sideDock.Children.Add(_tSide);
        var side = new Border { Width = 236, Background = TPanel, BorderBrush = TPanelEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = sideDock };

        // the building, as large as fits
        _tSvcHost = new Border();
        _tSvcView = new Viewbox { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Child = _tSvcHost };
        var room = new Border { Background = TPanel, BorderBrush = TPanelEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true, Padding = new Thickness(4), Child = _tSvcView };
        Grid.SetColumn(room, 2);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,8,*"), Children = { side, room } };

        var page = new DockPanel { Margin = new Thickness(24, 6, 24, 8) };
        DockPanel.SetDock(head, Dock.Top);
        page.Children.Add(head);
        page.Children.Add(body);
        return new Grid { IsVisible = false, Background = TGround, Children = { page } };
    }
}
