using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Mordor.App;

/// <summary>
/// The page's desktop: every <see cref="MordorWindow"/> shown as a panel - a title bar to drag it by
/// and close it with, the window below - stacked, brought forward on a click, and shaded while a dialog
/// it owns is up. The game's main frame (the town and the dungeon, frmMain on the PC) fills the page
/// and follows the browser's size. The windows' controls are the page's own, so the mouse, the keys,
/// popups and drag and drop are the browser's, with nothing handed over.
/// </summary>
public sealed class BrowserDesktop : Canvas
{
    public static BrowserDesktop? Current { get; private set; }

    private const double TitleHeight = 26;
    private readonly Dictionary<MordorWindow, Frame> _frames = new();
    private readonly List<MordorWindow> _order = new();   // bottom to top
    private MordorWindow? _active;
    private int _cascade;

    private sealed class Frame
    {
        public required DockPanel Panel;
        public required TextBlock Title;
        public required DockPanel Bar;
        public required Border Shade;
        public required Grid Body;
    }

    public BrowserDesktop()
    {
        Current = this;
        Background = new SolidColorBrush(Color.Parse("#1b1b24"));
        ClipToBounds = true;
        SizeChanged += (_, _) => { foreach (var w in _frames.Keys.Where(IsMainFrame).ToList()) Fill(w); Refit(); };
        AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top || _keysHooked) return;
            _keysHooked = true;
            top.AddHandler(KeyDownEvent, (_, e) => Stray(e, KeyDownEvent), Avalonia.Interactivity.RoutingStrategies.Tunnel);
            top.AddHandler(KeyUpEvent, (_, e) => Stray(e, KeyUpEvent), Avalonia.Interactivity.RoutingStrategies.Tunnel);
            top.AddHandler(TextInputEvent, (_, e) =>
            {
                if (_redirecting || Owner(e.Source) != null || _active is not { } w) return;
                e.Handled = true;
                _redirecting = true;
                try { w.Focus(); w.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Text = e.Text, Source = w }); }
                finally { _redirecting = false; }
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            // a key the game took more than 50 ms over, in the console: the page has one thread, so
            // a slow key is a stall in everything else, the sound included
            var keyTime = new System.Diagnostics.Stopwatch();
            top.AddHandler(KeyDownEvent, (_, _) => keyTime.Restart(), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            top.AddHandler(KeyDownEvent, (_, e) =>
            {
                long ms = keyTime.ElapsedMilliseconds;
                if (ms > 50) Console.WriteLine($"spike: slow key {e.KeyModifiers}+{e.Key}: {ms} ms");
            }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        };
    }

    private bool _keysHooked, _redirecting;

    private static MordorWindow? Owner(object? source) => source as MordorWindow ?? (source as Visual)?.FindAncestorOfType<MordorWindow>();

    /// <summary>
    /// A key with nowhere to go - the control that had the focus went away, as the city's Dungeon
    /// button does - goes to the window in front, as a Window, which is the root of its own keys,
    /// always has them.
    /// </summary>
    private void Stray(KeyEventArgs e, Avalonia.Interactivity.RoutedEvent<KeyEventArgs> ev)
    {
        if (_redirecting || Owner(e.Source) != null || _active is not { } w) return;
        e.Handled = true;
        _redirecting = true;
        try
        {
            w.Focus();
            w.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = ev, Key = e.Key, KeyModifiers = e.KeyModifiers,
                PhysicalKey = e.PhysicalKey, KeySymbol = e.KeySymbol, KeyDeviceType = e.KeyDeviceType, Source = w,
            });
        }
        finally { _redirecting = false; }
    }

    /// <summary>The town and the dungeon: frmMain, the frame everything else sits in.</summary>
    private static bool IsMainFrame(MordorWindow w) => w is CityWindow or DungeonWindow;

    /// <summary>A window of this kind is up (BrowserStart offers another installer over the title screen only).</summary>
    public bool Showing<T>() where T : MordorWindow => _frames.Any(kv => kv.Key is T && !kv.Key.IsClosed && kv.Value.Panel.IsVisible);

    /// <summary>The open window of this kind, or null (BrowserStart shows the title screen again after an import).</summary>
    public T? Find<T>() where T : MordorWindow => _frames.Keys.OfType<T>().FirstOrDefault(w => !w.IsClosed);

    // ---- showing and closing ----
    public void Show(MordorWindow w, MordorWindow? owner, bool modal)
    {
        if (w.IsClosed) return;
        w.Owner = owner;
        w.IsDialog = modal;
        if (!_frames.TryGetValue(w, out var frame))
        {
            frame = MakeFrame(w);
            _frames[w] = frame;
            Children.Add(frame.Panel);
            // a window that sizes to its content forgets a size of its own, as a Window does
            if (w.SizeToContent.HasFlag(SizeToContent.Width)) w.Width = double.NaN;
            if (w.SizeToContent.HasFlag(SizeToContent.Height)) w.Height = double.NaN;
            frame.Panel.Opacity = 0;   // placed once laid out, then shown
            Dispatcher.UIThread.Post(() =>
            {
                if (w.IsClosed) return;
                if (IsMainFrame(w)) Fill(w); else Place(w, frame);
                frame.Panel.Opacity = 1;
                w.RaiseOpened();
                FocusInto(w);
            }, DispatcherPriority.Loaded);
        }
        frame.Panel.IsVisible = true;
        Activate(w);
        UpdateShades();
    }

    public void Hide(MordorWindow w)
    {
        if (_frames.TryGetValue(w, out var f)) f.Panel.IsVisible = false;
        if (_active == w) ActivateTopmost(w);
    }

    public void Remove(MordorWindow w)
    {
        if (_frames.Remove(w, out var f)) { if (f.Body.Children[0] is Avalonia.Controls.ThemeVariantScope s) s.Child = null; f.Body.Children.Clear(); Children.Remove(f.Panel); }
        _order.Remove(w);
        if (_active == w) { w.RaiseDeactivated(); _active = null; ActivateTopmost(w); }
        UpdateShades();
    }

    public PixelPoint PositionOf(MordorWindow w) =>
        _frames.TryGetValue(w, out var f) ? new PixelPoint((int)GetLeft(f.Panel), (int)GetTop(f.Panel)) : default;

    public void Move(MordorWindow w, PixelPoint p)
    {
        if (!_frames.TryGetValue(w, out var f)) return;
        SetLeft(f.Panel, p.X);
        SetTop(f.Panel, p.Y);
        w.RaisePositionChanged(p);
    }

    // ---- which is in front ----
    private bool Blocked(MordorWindow w) => _order.Any(o => o.Owner == w && o.IsDialog && o.IsVisible);

    /// <summary>A dialog is up over this window (the touch pad presses nothing while one is).</summary>
    public bool HasDialog(MordorWindow w) => Blocked(w);
    public IReadOnlyList<MordorWindow> OwnedBy(MordorWindow w) => _order.Where(o => o.Owner == w && o.IsVisible).ToList();

    /// <summary>The window in front, as the PC's active window (a mod's window opens over it).</summary>
    public MordorWindow? Active => _active;

    public void Activate(MordorWindow w)
    {
        // a window under a dialog hands the click to its dialog
        var dialog = _order.LastOrDefault(o => o.Owner == w && o.IsDialog && o.IsVisible);
        if (dialog != null && dialog != w) { Activate(dialog); return; }
        _order.Remove(w);
        // above its owner's other windows; the owner's chain stays below
        _order.Add(w);
        foreach (var o in OwnedBy(w).ToList()) { _order.Remove(o); _order.Add(o); }
        for (int i = 0; i < _order.Count; i++)
            if (_frames.TryGetValue(_order[i], out var f)) f.Panel.ZIndex = i;
        var top = _order.LastOrDefault(o => o.IsVisible) ?? w;
        if (_active != top)
        {
            var was = _active;
            _active = top;
            was?.RaiseDeactivated();
            top.RaiseActivated();
            FocusInto(top);
        }
    }

    private void ActivateTopmost(MordorWindow except)
    {
        var next = _order.LastOrDefault(o => o != except && o.IsVisible);
        if (next != null) Activate(next);
    }

    /// <summary>The keyboard into a window brought forward: its last focused control, or the window.</summary>
    private static void FocusInto(MordorWindow w)
    {
        var focused = TopLevel.GetTopLevel(w)?.FocusManager?.GetFocusedElement() as Visual;
        if (focused != null && focused.GetVisualAncestors().Contains(w)) return;
        w.Focus();
    }

    private void UpdateShades()
    {
        foreach (var (w, f) in _frames) f.Shade.IsVisible = Blocked(w);
    }

    // ---- where it goes ----
    /// <summary>
    /// A window bigger than the page - Create Character on a phone - drawn smaller to fit it whole,
    /// rather than with its buttons off the screen; any other at its own size. Returns its size as drawn.
    /// </summary>
    private Size Shrink(MordorWindow w, Frame frame, Size size)
    {
        double s = 1;
        if (Bounds.Width > 0 && Bounds.Height > 0 && size.Width > 0 && size.Height > 0)
        {
            double fit = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
            s = Math.Min(1, fit);
            // on the phone screens (the page at the screen's own size) a dialog smaller than the
            // screen - "Cast on who?", a message box - is drawn larger to fill most of it, for a finger
            if (BrowserZoom.Native && w.IsDialog && fit > 1) s = Math.Min(1.6, fit * 0.9);
            // and the title screen as large as the screen holds it
            if (BrowserZoom.Native && w is TitleWindow) s = Math.Min(1.6, fit);
        }
        frame.Panel.RenderTransformOrigin = RelativePoint.TopLeft;
        frame.Panel.RenderTransform = Math.Abs(s - 1) > 0.001 ? new ScaleTransform(s, s) : null;
        return size * s;
    }

    /// <summary>The scale a window is drawn at (below 1 when <see cref="Shrink"/> fitted it to the page).</summary>
    private static double Drawn(Frame f) => f.Panel.RenderTransform is ScaleTransform t ? t.ScaleX : 1;

    /// <summary>The windows fitted again when the page changes size or a window grows.</summary>
    private void Refit()
    {
        foreach (var (w, f) in _frames)
        {
            if (IsMainFrame(w) || !f.Panel.IsVisible) continue;
            var drawn = Shrink(w, f, f.Panel.Bounds.Size);
            // a phone's title screen at the left, as high as it goes; the page's corner buttons go down the right of it
            if (BrowserZoom.Native && w is TitleWindow) { Move(w, new PixelPoint(16, 0)); continue; }
            double x = Math.Clamp(GetLeft(f.Panel), 0, Math.Max(0, Bounds.Width - drawn.Width));
            double y = Math.Clamp(GetTop(f.Panel), 0, Math.Max(0, Bounds.Height - drawn.Height));
            if (x != GetLeft(f.Panel) || y != GetTop(f.Panel)) Move(w, new PixelPoint((int)Math.Round(x), (int)Math.Round(y)));
        }
    }

    private void Place(MordorWindow w, Frame frame)
    {
        var size = frame.Panel.DesiredSize;
        if (size.Width <= 0) { frame.Panel.Measure(Size.Infinity); size = frame.Panel.DesiredSize; }
        size = Shrink(w, frame, size);
        Rect over = w.WindowStartupLocation == WindowStartupLocation.CenterOwner && w.Owner is { } o && _frames.TryGetValue(o, out var of)
            ? new Rect(GetLeft(of.Panel), GetTop(of.Panel), of.Panel.Bounds.Width * Drawn(of), of.Panel.Bounds.Height * Drawn(of))
            : new Rect(Bounds.Size);
        double x, y;
        if (w.WindowStartupLocation == WindowStartupLocation.Manual && w.Owner == null)
        {
            x = 24 + 28 * (_cascade % 8); y = 24 + 28 * (_cascade % 8); _cascade++;
        }
        else { x = over.X + (over.Width - size.Width) / 2; y = over.Y + (over.Height - size.Height) / 2; }
        x = Math.Clamp(x, 0, Math.Max(0, Bounds.Width - size.Width));
        y = Math.Clamp(y, 0, Math.Max(0, Bounds.Height - size.Height));
        Move(w, new PixelPoint((int)Math.Round(x), (int)Math.Round(y)));
    }

    private void Fill(MordorWindow w)
    {
        if (!_frames.TryGetValue(w, out var f)) return;
        f.Bar.IsVisible = false;
        w.Width = Math.Max(400, Bounds.Width);
        w.Height = Math.Max(300, Bounds.Height);
        Move(w, new PixelPoint(0, 0));
    }

    // ---- a panel ----
    private Frame MakeFrame(MordorWindow w)
    {
        var title = new TextBlock { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0), FontSize = 12 };
        title.Bind(TextBlock.TextProperty, w.GetObservable(MordorWindow.TitleProperty));
        var close = new Button { Content = "×", Padding = new Thickness(8, 0), Height = TitleHeight - 4, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        close.Click += (_, _) => { if (!Blocked(w)) w.UserClose(); };
        var bar = new DockPanel { Height = TitleHeight, Background = new SolidColorBrush(Color.Parse("#2d3a66")), Cursor = new Cursor(StandardCursorType.SizeAll) };
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);
        bar.Children.Add(title);
        bar.IsVisible = w.SystemDecorations != SystemDecorations.None;
        var shade = new Border { Background = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), IsVisible = false };
        // the shade takes the clicks while a dialog is up, and hands them to the dialog
        shade.PointerPressed += (_, e) => { Activate(w); e.Handled = true; };
        // the window's own light or dark look, as a Window has it
        var scope = new Avalonia.Controls.ThemeVariantScope { Child = w };
        scope.Bind(Avalonia.Controls.ThemeVariantScope.RequestedThemeVariantProperty, w.GetObservable(MordorWindow.RequestedThemeVariantProperty));
        var body = new Grid { Children = { scope, shade } };
        var panel = new DockPanel { Background = Brushes.Black };
        // a window that grows (one that sizes to its content) is fitted to the page again
        panel.SizeChanged += (_, _) => { if (!IsMainFrame(w) && panel.Opacity > 0) Refit(); };
        DockPanel.SetDock(bar, Dock.Top);
        panel.Children.Add(bar);
        panel.Children.Add(body);
        // a click anywhere in the window brings it forward
        panel.AddHandler(PointerPressedEvent, (_, _) => { if (_active != w) Activate(w); }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        Point? grab = null;
        bar.PointerPressed += (_, e) =>
        {
            Activate(w);
            grab = e.GetPosition(this) - new Point(GetLeft(panel), GetTop(panel));
            e.Pointer.Capture(bar);
            e.Handled = true;
        };
        bar.PointerMoved += (_, e) =>
        {
            if (grab is not Point g) return;
            var p = e.GetPosition(this) - g;
            Move(w, new PixelPoint((int)Math.Max(-200, p.X), (int)Math.Max(0, p.Y)));
        };
        bar.PointerReleased += (_, e) => { grab = null; e.Pointer.Capture(null); };

        w.PropertyChanged += (_, e) =>
        {
            if (e.Property == MordorWindow.WindowStateProperty)
            {
                if (w.WindowState == WindowState.Maximized) Fill(w);
                panel.IsVisible = w.WindowState != WindowState.Minimized;
            }
            else if (e.Property == MordorWindow.SystemDecorationsProperty) bar.IsVisible = w.SystemDecorations != SystemDecorations.None && !IsMainFrame(w);
        };
        return new Frame { Panel = panel, Title = title, Bar = bar, Shade = shade, Body = body };
    }
}
