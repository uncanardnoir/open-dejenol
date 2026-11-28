using System;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace Mordor.App;

/// <summary>
/// The browser's MordorWindow. Every window of the game derives from MordorWindow; on the PC it is an
/// Avalonia Window (Mordor.App/MordorWindow.cs), and here, where a page has no windows, it is a control
/// with the members the game uses of a Window - its title and size, Show, ShowDialog and Close, Opened,
/// Closing, Closed, Activated and Deactivated - that <see cref="BrowserDesktop"/> shows as a panel on
/// the page. Its controls are the page's own: drawn, typed into and dragged natively.
/// </summary>
public class MordorWindow : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<MordorWindow, string?>(nameof(Title));
    public static readonly StyledProperty<SizeToContent> SizeToContentProperty = AvaloniaProperty.Register<MordorWindow, SizeToContent>(nameof(SizeToContent));
    public static readonly StyledProperty<WindowStartupLocation> WindowStartupLocationProperty = AvaloniaProperty.Register<MordorWindow, WindowStartupLocation>(nameof(WindowStartupLocation));
    public static readonly StyledProperty<bool> CanResizeProperty = AvaloniaProperty.Register<MordorWindow, bool>(nameof(CanResize), true);
    public static readonly StyledProperty<WindowState> WindowStateProperty = AvaloniaProperty.Register<MordorWindow, WindowState>(nameof(WindowState));
    public static readonly StyledProperty<bool> ShowInTaskbarProperty = AvaloniaProperty.Register<MordorWindow, bool>(nameof(ShowInTaskbar), true);
    public static readonly StyledProperty<bool> TopmostProperty = AvaloniaProperty.Register<MordorWindow, bool>(nameof(Topmost));
    public static readonly StyledProperty<SystemDecorations> SystemDecorationsProperty = AvaloniaProperty.Register<MordorWindow, SystemDecorations>(nameof(SystemDecorations), SystemDecorations.Full);
    public static readonly StyledProperty<WindowIcon?> IconProperty = AvaloniaProperty.Register<MordorWindow, WindowIcon?>(nameof(Icon));
    public static readonly StyledProperty<bool> ShowActivatedProperty = AvaloniaProperty.Register<MordorWindow, bool>(nameof(ShowActivated), true);

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public SizeToContent SizeToContent { get => GetValue(SizeToContentProperty); set => SetValue(SizeToContentProperty, value); }
    public WindowStartupLocation WindowStartupLocation { get => GetValue(WindowStartupLocationProperty); set => SetValue(WindowStartupLocationProperty, value); }
    public bool CanResize { get => GetValue(CanResizeProperty); set => SetValue(CanResizeProperty, value); }
    public WindowState WindowState { get => GetValue(WindowStateProperty); set => SetValue(WindowStateProperty, value); }
    public bool ShowInTaskbar { get => GetValue(ShowInTaskbarProperty); set => SetValue(ShowInTaskbarProperty, value); }
    public bool Topmost { get => GetValue(TopmostProperty); set => SetValue(TopmostProperty, value); }
    public SystemDecorations SystemDecorations { get => GetValue(SystemDecorationsProperty); set => SetValue(SystemDecorationsProperty, value); }
    public WindowIcon? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public bool ShowActivated { get => GetValue(ShowActivatedProperty); set => SetValue(ShowActivatedProperty, value); }

    public MordorWindow()
    {
        Focusable = true;
        SizeChanged += (_, _) => Resized?.Invoke(this, EventArgs.Empty);
        // a Window's own look under the Fluent theme
        this[!BackgroundProperty] = this.GetResourceObservable("SystemControlBackgroundAltHighBrush").ToBinding();
        this[!ForegroundProperty] = this.GetResourceObservable("SystemControlForegroundBaseHighBrush").ToBinding();
    }

    // ---- where it is ----
    /// <summary>The panel's place on the page, in pixels; moving it moves the panel.</summary>
    public PixelPoint Position
    {
        get => BrowserDesktop.Current?.PositionOf(this) ?? default;
        set => BrowserDesktop.Current?.Move(this, value);
    }
    public event EventHandler<PixelPointEventArgs>? PositionChanged;
    internal void RaisePositionChanged(PixelPoint p) => PositionChanged?.Invoke(this, new PixelPointEventArgs(p));

    /// <summary>The window's own light or dark look, as a Window has it (the page wraps it in a scope).</summary>
    public static readonly StyledProperty<Avalonia.Styling.ThemeVariant?> RequestedThemeVariantProperty =
        AvaloniaProperty.Register<MordorWindow, Avalonia.Styling.ThemeVariant?>(nameof(RequestedThemeVariant));
    public Avalonia.Styling.ThemeVariant? RequestedThemeVariant { get => GetValue(RequestedThemeVariantProperty); set => SetValue(RequestedThemeVariantProperty, value); }

    /// <summary>The windows this one owns that are open.</summary>
    public System.Collections.Generic.IReadOnlyList<MordorWindow> OwnedWindows => BrowserDesktop.Current?.OwnedBy(this) ?? Array.Empty<MordorWindow>();

    /// <summary>The window's size changed.</summary>
    public event EventHandler? Resized;

    public Size ClientSize => Bounds.Size;
    public Size? FrameSize => Bounds.Size;
    public MordorWindow? Owner { get; internal set; }
    public bool IsActive { get; internal set; }
    public bool IsDialog { get; internal set; }
    public double RenderScaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
    public double DesktopScaling => RenderScaling;
    public Screens? Screens => TopLevel.GetTopLevel(this)?.Screens;
    public IStorageProvider StorageProvider => TopLevel.GetTopLevel(this)!.StorageProvider;
    public IClipboard? Clipboard => TopLevel.GetTopLevel(this)?.Clipboard;
    public IFocusManager? FocusManager => TopLevel.GetTopLevel(this)?.FocusManager;
    public IPlatformHandle? TryGetPlatformHandle() => null;

    /// <summary>The window a control is in.</summary>
    public static MordorWindow? Of(Visual? v) => v as MordorWindow ?? v?.FindAncestorOfType<MordorWindow>();

    // ---- its life ----
    public event EventHandler? Opened;
    public event EventHandler? Closed;
    public event EventHandler? Activated;
    public event EventHandler? Deactivated;
    public event EventHandler<WindowClosingEventArgs>? Closing;

    protected virtual void OnOpened(EventArgs e) => Opened?.Invoke(this, e);
    protected virtual void OnClosed(EventArgs e) => Closed?.Invoke(this, e);
    protected virtual void OnClosing(WindowClosingEventArgs e) => Closing?.Invoke(this, e);
    internal void RaiseOpened() => OnOpened(EventArgs.Empty);
    internal void RaiseActivated() { IsActive = true; Activated?.Invoke(this, EventArgs.Empty); }
    internal void RaiseDeactivated() { IsActive = false; Deactivated?.Invoke(this, EventArgs.Empty); }

    private TaskCompletionSource<object?>? _dialog;
    private bool _closed;
    public bool IsClosed => _closed;

    public void Show() => BrowserDesktop.Current!.Show(this, null, modal: false);
    public void Show(MordorWindow owner) => BrowserDesktop.Current!.Show(this, owner, modal: false);
    public void Hide() => BrowserDesktop.Current?.Hide(this);
    public void Activate() => BrowserDesktop.Current?.Activate(this);

    public Task ShowDialog(MordorWindow owner) => ShowDialog<object?>(owner);

    public async Task<TResult> ShowDialog<TResult>(MordorWindow owner)
    {
        _dialog = new TaskCompletionSource<object?>();
        BrowserDesktop.Current!.Show(this, owner, modal: true);
        var result = await _dialog.Task;
        return result is TResult r ? r : default!;
    }

    public void Close() => Close(null);

    public void Close(object? dialogResult) => CloseCore(dialogResult, WindowCloseReason.WindowClosing, programmatic: true);

    /// <summary>The panel's close button: the window is asked, as a system close asks it.</summary>
    internal void UserClose() => CloseCore(null, WindowCloseReason.WindowClosing, programmatic: false);

    private void CloseCore(object? result, WindowCloseReason reason, bool programmatic)
    {
        if (_closed) return;
        var args = MakeClosingArgs(reason, programmatic);
        OnClosing(args);
        if (args.Cancel) return;
        _closed = true;
        BrowserDesktop.Current?.Remove(this);
        OnClosed(EventArgs.Empty);
        _dialog?.TrySetResult(result);
    }

    /// <summary>Avalonia's own closing arguments (their constructor is not public).</summary>
    private static WindowClosingEventArgs MakeClosingArgs(WindowCloseReason reason, bool programmatic)
    {
        var ctor = typeof(WindowClosingEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .OrderByDescending(c => c.GetParameters().Length).First();
        var p = ctor.GetParameters();
        var values = p.Select(x => x.ParameterType == typeof(WindowCloseReason) ? (object)reason
                                 : x.ParameterType == typeof(bool) ? programmatic : null).ToArray();
        return (WindowClosingEventArgs)ctor.Invoke(values);
    }
}
