using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Mordor.Core;

namespace Mordor.App;

/// <summary>
/// The party on the phone screens (DungeonWindow.Phone, CityWindow.Phone): a row a member - the name,
/// the hits over the spell points as bars (QoL's when they are on) and figures, the experience bar under
/// them (QoL's Next), what ails the member (Party Information's Status, the row tinted red), the order
/// in a fight. A tap is the party list's own switch to the member, a double tap F5 for them, a row
/// dragged onto another swaps the two - each the frame's own, handed in. Presentation only; browser only.
/// </summary>
internal sealed class PhonePartyList
{
    private const double BarsWidth = 64;
    private static readonly IBrush Text = new SolidColorBrush(Color.Parse("#ececf2"));
    private static readonly IBrush Edge = new SolidColorBrush(Color.Parse("#2c2c3a"));
    private static readonly IBrush Blue = new SolidColorBrush(Color.Parse("#8fb0ff"));

    private readonly Party _party;
    private readonly Func<short, Monster?> _monster;
    private readonly Func<short, Item?> _item;
    private readonly Func<Character, string?> _order;
    private readonly Action<int> _select, _progress;
    private readonly Action<int, int> _swap;
    private string _sig = "";

    /// <summary>The rows.</summary>
    public StackPanel View { get; } = new();

    /// <param name="order">A member's order in a fight, or null out of one.</param>
    /// <param name="select">The party list's switch to a member (Alt and the number).</param>
    /// <param name="progress">F5 for a member.</param>
    /// <param name="swap">One member let go on another (Party Information's drop of one name on another).</param>
    public PhonePartyList(Party party, Func<short, Monster?> monster, Func<short, Item?> item, Func<Character, string?> order,
                          Action<int> select, Action<int> progress, Action<int, int> swap)
    {
        _party = party; _monster = monster; _item = item; _order = order;
        _select = select; _progress = progress; _swap = swap;
    }

    /// <summary>The rows drawn again when anything they show has changed.</summary>
    public void Refresh(bool force = false)
    {
        var shown = Mordor.Modding.ModHost.Active.ShownPartyColumns();
        var hpsp = shown.FirstOrDefault(c => c.Column.Header == "HP/SP");
        var cols = shown.Where(c => c.Column.Header != "HP/SP").ToList();
        object? Cell(int c, Character m) => Mordor.Modding.ModHost.Active.PartyCell(cols[c].Mod, cols[c].Column, m, _monster, _item);
        var sig = string.Join("|", _party.Members.Select(m =>
                      $"{m.Name}/{m.CurHits}/{m.MaxHits}/{m.CurSpellPoints}/{m.MaxSpellPoints}/{m.IsDead}/{PartyRow.Status(m)}/{_order(m)}/{m.Guild.Level}/{m.Guild.Experience}"
                      + string.Concat(Enumerable.Range(0, cols.Count).Select(c => "/" + (Cell(c, m) is Control ? "" : Cell(c, m)?.ToString())))))
                  + "#" + _party.SelectedIndex + "#" + cols.Count + "#" + (hpsp.Column != null);
        if (sig == _sig && !force) return;
        _sig = sig;
        View.Children.Clear();
        for (int i = 0; i < _party.Members.Count; i++)
        {
            var m = _party.Members[i];
            bool selected = i == _party.SelectedIndex;
            // Party Information's Status column (modUpdateStats, FRMGROUP.BAS:436-452): "Po", "Di",
            // "Pa" run together, or "OK" - the row tinted red while it is anything but OK
            bool well = PartyRow.StatusIsWell(m);
            int slot = i;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions($"*,6,{BarsWidth},6,34"), RowDefinitions = new RowDefinitions("Auto,Auto") };
            row.Children.Add(new TextBlock
            {
                Text = m.Name.TrimEnd(), FontSize = 16, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = new SolidColorBrush(Color.Parse(m.IsDead ? "#8a8a9c" : selected ? "#9ee88f" : "#ececf2")),
                FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
            });

            // hits over spells: QoL's bars when they are on (hits green to red, spells blue to purple), else plain ones
            Control bars;
            if (hpsp is var (hpMod, hpCol) && hpCol != null && Mordor.Modding.ModHost.Active.PartyCell(hpMod, hpCol, m, _monster, _item) is Control qolBars)
            {
                if (qolBars is Decorator { Child: Control inner }) inner.Margin = default;   // edge to edge with the bar under it
                qolBars.Margin = default;
                bars = new Border { VerticalAlignment = VerticalAlignment.Center, Child = qolBars };
            }
            else
            {
                var plain = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
                plain.Children.Add(Bar(m.CurHits, m.MaxHits, "#5fc24f"));
                plain.Children.Add(Bar(m.CurSpellPoints, m.MaxSpellPoints, "#5d8cf0"));
                bars = plain;
            }
            Grid.SetColumn(bars, 2);
            row.Children.Add(bars);
            // the figures: hits over spell points, as Party Information's Hits and Spells columns have them
            var figures = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            figures.Children.Add(new TextBlock { Text = m.CurHits.ToString(), FontSize = 13, Foreground = Text, TextAlignment = TextAlignment.Right });
            figures.Children.Add(new TextBlock { Text = m.CurSpellPoints.ToString(), FontSize = 12, Foreground = Blue, TextAlignment = TextAlignment.Right });
            Grid.SetColumn(figures, 4);
            Grid.SetRowSpan(figures, 2);
            row.Children.Add(figures);

            // under the name: what ails the member, then the order in a fight, then a mod's words
            var under = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
            if (!well) under.Children.Add(new TextBlock { Text = PartyRow.Status(m), FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#ff8080")), VerticalAlignment = VerticalAlignment.Center });
            if (_order(m) is { Length: > 0 } order) under.Children.Add(new TextBlock { Text = order, FontSize = 12, Foreground = Blue, VerticalAlignment = VerticalAlignment.Center });
            // under the bars, as wide as they are: a mod's drawn cell (QoL's experience bar)
            var drawnCells = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
            for (int c = 0; c < cols.Count; c++)
            {
                object? cell = Cell(c, m);
                if (cell is Control drawn)
                {
                    drawn.Margin = default;
                    drawnCells.Children.Add(new Border { Height = 16, Child = drawn });
                }
                else if (cell?.ToString() is { Length: > 0 } words)
                {
                    string header = cols[c].Column.Header;
                    under.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(header) ? words : $"{header} {words}", FontSize = 12, Foreground = Text, VerticalAlignment = VerticalAlignment.Center });
                }
            }
            if (under.Children.Count > 0) { Grid.SetRow(under, 1); row.Children.Add(under); }
            if (drawnCells.Children.Count > 0) { Grid.SetRow(drawnCells, 1); Grid.SetColumn(drawnCells, 2); row.Children.Add(drawnCells); }

            var b = new Button
            {
                Content = row, MinHeight = 44, Focusable = false, Padding = new Thickness(6, 3), CornerRadius = new CornerRadius(0),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.Parse(!well ? (selected ? "#4a2420" : "#3a1a1c") : selected ? "#1f2a1f" : "#00000000")),
                BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Edge,
            };
            b.Click += (_, _) => _select(slot);
            b.DoubleTapped += (_, e) =>
            {
                e.Handled = true;
                if (_party.SelectedIndex != slot) _select(slot);
                _progress(slot);
            };
            DragRow(b, slot);
            View.Children.Add(b);
        }
    }

    private static Control Bar(int cur, int max, string colour)
    {
        double f = max > 0 ? Math.Clamp((double)cur / max, 0, 1) : 0;
        var fill = new Grid { ColumnDefinitions = new ColumnDefinitions($"{f.ToString(System.Globalization.CultureInfo.InvariantCulture)}*,{(1 - f).ToString(System.Globalization.CultureInfo.InvariantCulture)}*") };
        if (f > 0) fill.Children.Add(new Border { Background = new SolidColorBrush(Color.Parse(colour)), CornerRadius = new CornerRadius(3) });
        return new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.Parse("#2a2a35")), ClipToBounds = true, Child = fill };
    }

    // ---------------------------------------------------------------- a row dragged onto another

    private int _dragFrom = -1;
    private double _dragY;
    private bool _dragging;

    private void DragRow(Control row, int slot)
    {
        row.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            _dragFrom = slot; _dragging = false; _dragY = e.GetPosition(View).Y;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        row.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (_dragFrom != slot) return;
            double y = e.GetPosition(View).Y;
            if (!_dragging && Math.Abs(y - _dragY) > 12) _dragging = true;
            if (_dragging) Mark(slot, RowAt(y));
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        row.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (_dragFrom != slot) return;
            _dragFrom = -1;
            if (!_dragging) return;
            _dragging = false;
            Mark(-1, -1);
            int to = RowAt(e.GetPosition(View).Y);
            e.Handled = true;
            if (to < 0 || to == slot) return;
            _swap(slot, to);
            Refresh(force: true);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        row.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) =>
        {
            if (_dragFrom != slot) return;
            _dragFrom = -1; _dragging = false; Mark(-1, -1);
        }, Avalonia.Interactivity.RoutingStrategies.Direct | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private int RowAt(double y)
    {
        for (int i = 0; i < View.Children.Count; i++)
        {
            var b = View.Children[i].Bounds;
            if (y >= b.Top && y < b.Bottom) return i;
        }
        return -1;
    }

    /// <summary>The dragged row dimmed and the row under the finger outlined (nothing for -1).</summary>
    private void Mark(int from, int over)
    {
        for (int i = 0; i < View.Children.Count; i++)
        {
            if (View.Children[i] is not Button r) continue;
            r.Opacity = i == from ? 0.5 : 1;
            bool target = i == over && over != from;
            r.BorderBrush = target ? new SolidColorBrush(Color.Parse("#f0d070")) : Edge;
            r.BorderThickness = target ? new Thickness(0, 2, 0, 2) : new Thickness(0, 0, 0, 1);
        }
    }
}
