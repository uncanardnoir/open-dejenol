using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Mordor.App;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using Mordor.Core;
using Mordor.Modding;

/// <summary>
/// The page: the game's windows on a <see cref="BrowserDesktop"/>, and before them the browser's first
/// run - the player's installer picked (or, for a local check only, fetched from <c>?installer=</c> on
/// the same origin), unpacked in the page by InstallerUnpack, and the game started as the PC starts it:
/// the pictures read out (Art), then the title screen. Nothing leaves the page.
///
/// What a visit leaves is kept in the browser (<see cref="BrowserPersist"/>): the saved files are put
/// back before anything reads them, and the installer of the last visit, kept, starts the game again
/// without asking. A button over the title screen forgets it, for another one; another brings in the
/// saves of OpenDejenol on a PC (<see cref="BrowserImport"/>), and shows the title screen again on them.
/// </summary>
internal sealed class BrowserStart : Avalonia.Controls.Grid
{
    private readonly string _href;
    private readonly BrowserDesktop _desktop = new();
    private readonly StackPanel _first;
    private readonly Button _pick;
    private readonly Button _forget = new() { Content = "Forget the installer kept in this browser", IsVisible = false };
    private readonly Button _change = new() { Content = "Use a different installer...", IsVisible = false, FontSize = 11, Opacity = 0.75 };
    private readonly Button _import = new() { Content = "Import saves from PC...", IsVisible = false, FontSize = 11, Opacity = 0.75 };
    private readonly TextBlock _status = new() { Foreground = Brushes.Gainsboro, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    // the import's panel, over everything while it is up (BrowserImport)
    private readonly Grid _sheet = new() { Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), IsVisible = false };
    private readonly SelectableTextBlock _sheetText = new() { Foreground = Brushes.Gainsboro, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly WrapPanel _sheetButtons = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _sheetTitle = new() { Text = "Import saves from PC", FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Brushes.White,
                                                     Margin = new Thickness(0, 0, 0, 10), [DockPanel.DockProperty] = Dock.Top };
    // the saves kept in Google Drive (DriveSync): its status, in a corner while the game runs
    private readonly Button _drive = new() { IsVisible = false, FontSize = 11, Opacity = 0.8, Padding = new Thickness(6, 2),
                                             HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4) };
    private readonly BrowserTouchPad _pad;
    private bool _started, _hasKept, _changeAsked;

    public BrowserStart(string href)
    {
        _href = href;
        _pick = new Button { Content = "Choose MordorSetup.exe, M1FULL.zip or MordorDemoSetup.exe...", IsEnabled = false };
        _pick.Click += async (_, _) => await Pick();
        _forget.Click += async (_, _) =>
        {
            await BrowserPersist.ForgetInstaller();
            _hasKept = false;
            _forget.IsVisible = false;
            Say("the kept installer is forgotten; your saved characters are still here");
        };
        _change.Click += async (_, _) => await Change();
        _first = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 12,
            MaxWidth = 640,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children =
            {
                new TextBlock { Text = "OpenDejenol", FontSize = 24, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gainsboro, Text =
                    "Mordor: The Depths of Dejenol, played from your own copy. Choose the full game's MordorSetup.exe "
                    + "or M1FULL.zip, or the free demo's MordorDemoSetup.exe. It is unpacked here in the page and never sent anywhere. "
                    + "This browser keeps it, and your saved games, for your next visit." },
                _pick,
                _forget,
                _status,
            },
        };
        _import.Click += (_, _) => OfferImport();
        BrowserImport.OfferImport = OfferImport;
        ToolTip.SetTip(_import, "Bring in characters and saves from OpenDejenol on a PC. There they are in "
                                + BrowserImport.PcPlace + " (or a saves folder beside your game folder).");
        Children.Add(_desktop);
        Children.Add(_first);
        // the browser's full screen on a button too (F11 is the browser's in a page: fullscreen.js)
        var full = new Button { Content = "Full screen", IsVisible = false, FontSize = 11, Opacity = 0.75 };
        full.Click += (_, _) => BrowserFullScreen.Toggle();
        _ = BrowserFullScreen.Load(href);
        var corner = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6),
            Children = { full, _import, _change },
        };
        Children.Add(corner);
        // on a phone (the page at the screen's own size) the title screen fills the height at the left, and
        // these go down the right beside it, large enough for a finger
        void Corner()
        {
            bool phone = BrowserZoom.Native;
            corner.Orientation = phone ? Orientation.Vertical : Orientation.Horizontal;
            corner.Margin = phone ? new Thickness(0, 12, 24, 0) : new Thickness(6);
            foreach (var b in new[] { full, _import, _change })
            {
                b.FontSize = phone ? 15 : 11;
                b.MinHeight = phone ? 44 : 0;
                b.MinWidth = phone ? 220 : 0;
                b.HorizontalContentAlignment = HorizontalAlignment.Center;
                b.VerticalContentAlignment = VerticalAlignment.Center;
            }
        }
        SizeChanged += (_, _) => Corner();
        _sheet.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#22222e")), BorderBrush = new SolidColorBrush(Color.Parse("#2d3a66")),
            BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(4), Padding = new Thickness(18),
            MaxWidth = 620, Margin = new Thickness(16), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new DockPanel
            {
                Children =
                {
                    _sheetTitle,
                    new Border { Child = _sheetButtons, Margin = new Thickness(0, 12, 0, 0), [DockPanel.DockProperty] = Dock.Bottom },
                    new ScrollViewer { Content = _sheetText, MaxHeight = 420 },
                },
            },
        });
        Children.Add(_drive);
        _drive.Click += async (_, _) => await DriveClicked();
        DriveSync.Changed += () =>
        {
            _drive.Content = DriveSync.Status;
            _drive.IsVisible = DriveSync.Status != "";
            _drive.Opacity = DriveSync.NeedsAttention ? 1 : 0.6;
        };
        DriveSync.OfferConnect = first => CloudOffer(first);
        _pad = new BrowserTouchPad(_desktop);
        Children.Add(_pad);
        // a phone held upright draws the game at half its size: a word to turn it, until put away
        var turn = new Button
        {
            Content = "Turn your phone sideways for a bigger view   ×", FontSize = 22, IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(16, 16, 16, 40), Padding = new Thickness(18, 12),
            Background = new SolidColorBrush(Color.Parse("#2d3a66")), Foreground = Brushes.White,
        };
        bool turnDismissed = false;
        turn.Click += (_, _) => { turnDismissed = true; turn.IsVisible = false; };
        Children.Add(turn);
        void Upright() => turn.IsVisible = !turnDismissed && Bounds.Height > Bounds.Width * 1.2 && BrowserZoom.Scale < 0.75;
        SizeChanged += (_, _) => Upright();
        Children.Add(_sheet);
        // the corner buttons over the title screen only, not over the game; the import only while
        // nothing is up over the title screen
        var look = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        look.Tick += (_, _) =>
        {
            // (only while the title screen is in front: on a small screen a window over it reaches the corner)
            bool title = !_first.IsVisible && !_sheet.IsVisible && _desktop.Showing<TitleWindow>() && _desktop.Active is TitleWindow;
            _change.IsVisible = _hasKept && title;
            _import.IsVisible = title && _desktop.Active is TitleWindow;
            full.IsVisible = title && BrowserFullScreen.Ready;
            full.Content = BrowserFullScreen.IsOn ? "Leave full screen" : "Full screen";
            // the dungeon's phone screen, on a phone held sideways (DungeonWindow.Phone)
            bool phone = _pad.PhoneWanted();
            // a name asked for on a touch screen is tapped from a list, with no keyboard (NamePicker.TapList)
            NamePicker.TapList = _pad.TouchSeen;
            BrowserZoom.Native = phone;
            // the dungeon's phone screen while it has the frame, the town's otherwise
            if (_desktop.Find<CityWindow>() is { } city)
            {
                var below = city.Below;
                if (below != null) { city.Phone(false); below.Phone(phone); }
                else city.Phone(phone);
            }
            _pad.Update();
        };
        look.Start();
        AttachedToVisualTree += async (_, _) =>
        {
            if (_started) return;
            _started = true;
            // the movement pad from the first touch on (BrowserTouchPad): never on a PC with no touch
            TopLevel.GetTopLevel(this)?.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (e.Pointer.Type == Avalonia.Input.PointerType.Touch) _pad.TouchSeen = true;
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            await Startup();
        };
    }

    /// <summary>The kept files put back, then the game started from the kept installer, if there is one.</summary>
    private async Task Startup()
    {
        Say(await BrowserPersist.Start(ModuleUrl("persist.js")));
        if (await BrowserImport.Load(ModuleUrl("import.js")) is string importError) Say("the import from a PC could not be set up: " + importError);
        if (await DriveSync.Load(ModuleUrl("gdrive.js")) is string driveError) Say("Google Drive could not be set up: " + driveError);
        bool restored = false;
        try
        {
            int n = await BrowserPersist.Restore();
            Say(n == 0 ? "no saved files in this browser yet" : $"{n} saved file(s) put back from this browser");
            restored = true;
        }
        catch (Exception e) { Say("the saved files could not be put back, so none will be kept this visit: " + e.Message); }
        // the launch settings, the per-user saves and the crash log (UserFolders); the saves folder
        // itself is added when the game folder is known, should it be elsewhere
        if (restored) BrowserPersist.Watch(UserFolders.Roaming);
        _pick.IsEnabled = true;
        if (Query("installer") is string url) { await Fetch(url); return; }
        if (await BrowserPersist.KeptInstaller() is { } kept)
        {
            _hasKept = true;
            _forget.IsVisible = true;
            Say($"starting from the installer kept in this browser, {kept.Name}");
            await Begin(kept.Data, kept.Name, keep: false);
        }
    }

    private string ModuleUrl(string file)
    {
        try { return new Uri(new Uri(_href), file).ToString(); }
        catch { return "../" + file; }   // from _framework/, where the runtime imports it
    }

    private string? Query(string key)
    {
        int q = _href.IndexOf('?');
        if (q < 0) return null;
        foreach (var part in _href[(q + 1)..].Split('&'))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0] == key) return Uri.UnescapeDataString(kv[1]);
        }
        return null;
    }

    private void Say(string line)
    {
        _status.Text = (_status.Text ?? "") + line + "\n";
        Console.WriteLine("page: " + line);
    }

    private async Task Pick()
    {
        var top = TopLevel.GetTopLevel(this);
        if (top == null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Your Mordor installer or zip", AllowMultiple = false });
        if (files.Count == 0) return;
        await using var s = await files[0].OpenReadAsync();
        var ms = new MemoryStream();
        await s.CopyToAsync(ms);
        await Begin(ms.ToArray(), files[0].Name, keep: true);
    }

    private async Task Fetch(string url)
    {
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(_href) };
            await Begin(await http.GetByteArrayAsync(url), Path.GetFileName(url), keep: true);
        }
        catch (Exception e) { Say($"could not fetch {url}: {e.Message}"); }
    }

    /// <summary>
    /// The other-installer button, pressed twice (the second time to say yes): the saves kept now,
    /// the installer forgotten, and the page started again at the first-run panel.
    /// </summary>
    private async Task Change()
    {
        if (!_changeAsked)
        {
            _changeAsked = true;
            _change.Content = "Forget this installer and choose another? Click again (saved games are kept)";
            DispatcherTimer.RunOnce(() => { _changeAsked = false; _change.Content = "Use a different installer..."; }, TimeSpan.FromSeconds(5));
            return;
        }
        BrowserPersist.Sync();
        await BrowserPersist.ForgetInstaller();
        BrowserPersist.Restart();
    }

    // ---- the import of the PC's saves (BrowserImport) ----

    /// <summary>The import's panel with <paramref name="text"/> and its buttons; no buttons closes it.</summary>
    private void Sheet(string? text, params (string Label, Func<Task> Act)[] buttons)
    {
        if (text == null)
        {
            _sheet.IsVisible = false;
            _cloudGate?.TrySetResult();   // the start's Drive step over: the mods and the title screen go on
            return;
        }
        _sheetText.Text = text;
        _sheetButtons.Children.Clear();
        foreach (var (label, act) in buttons)
        {
            var b = new Button { Content = label, Margin = new Thickness(0, 0, 8, 6) };
            b.Click += async (_, _) =>
            {
                foreach (var other in _sheetButtons.Children) other.IsEnabled = false;
                try { await act(); }
                catch (Exception e) { Sheet("Something went wrong: " + e.Message, ("Close", Close)); }
            };
            _sheetButtons.Children.Add(b);
        }
        _sheet.IsVisible = true;
    }

    private Task Close() { Sheet(null); return Task.CompletedTask; }

    private static string SavesDir => Saves.DirFor(TitleWindow.GameDir);

    /// <summary>The import button: where the PC keeps the saves, and the two ways to choose them.</summary>
    private void OfferImport()
    {
        _sheetTitle.Text = "Import saves from PC";
        Sheet("Bring your characters, parties, automap, Hall of Records and the rest of your saves over from OpenDejenol on a PC.\n\n"
              + "On a PC they are in this folder (you can type or paste it into the address bar of the box that opens):\n\n"
              + "    " + BrowserImport.PcPlace + "\n\n"
              + "If you keep a \"saves\" folder beside your game folder, they are in that one instead; on Linux they are in "
              + "~/.config/OpenDejenol/saves, and an older version kept them in %APPDATA%\\Mordor Port\\saves.\n\n"
              + "Choose that folder, or the files in it, or a .zip of it. Only the game's own save files are taken. "
              + "You will be asked before any save already in this browser is replaced, and a replaced one is kept in the "
              + "saves folder's BACKUP.",
              ("Choose the saves folder...", () => ChooseImport(folder: true)),
              ("Choose files or a .zip...", () => ChooseImport(folder: false)),
              ("Cancel", Close));
    }

    private async Task ChooseImport(bool folder)
    {
        // an older browser never says its chooser was closed with nothing chosen: the panel stays usable
        foreach (var b in _sheetButtons.Children) b.IsEnabled = true;
        var chosen = await BrowserImport.Choose(folder);
        if (chosen.Files == null)
        {
            if (chosen.Problem == null) OfferImport();   // cancelled: back to the choice
            else Sheet("Nothing was imported: " + chosen.Problem, ("Try again", () => { OfferImport(); return Task.CompletedTask; }), ("Close", Close));
            return;
        }
        Review(BrowserImport.Make(chosen.Files, SavesDir));
    }

    /// <summary>What the import would do, and the player's go-ahead - asked for by name for every file it would replace.</summary>
    private void Review(BrowserImport.Plan plan)
    {
        var again = ("Choose again...", (Func<Task>)(() => { OfferImport(); return Task.CompletedTask; }));
        if (plan.Refused != null)
        {
            Sheet("Nothing was imported: " + plan.Refused + Skipped(plan), again, ("Close", Close));
            return;
        }
        var text = new StringBuilder();
        text.Append(plan.Folder == "" ? "Found" : $"Found in {plan.Folder.Replace('/', '\\')}").Append(":\n");
        void List(string head, List<BrowserImport.Item> items)
        {
            if (items.Count == 0) return;
            text.Append('\n').Append(head).Append('\n');
            foreach (var i in items.OrderByDescending(i => i.IsCharacter).ThenBy(i => i.Target, StringComparer.OrdinalIgnoreCase))
                text.Append("  ").Append(i.What).Append("  (").Append(i.Target).Append(")\n");
        }
        var fresh = plan.New;
        var replacing = plan.Replacing;
        List("New here:", fresh);
        List("Already in this browser, and different - these would be REPLACED:", replacing);
        if (plan.Unchanged.Count > 0) text.Append($"\n{plan.Unchanged.Count} file(s) already here exactly as chosen.\n");
        text.Append(Skipped(plan));
        if (!BrowserPersist.On) text.Append("\n\nThis browser's storage could not be opened, so the imported saves last this visit only.");
        if (fresh.Count == 0 && replacing.Count == 0)
        {
            Sheet(text + "\n\nThere is nothing to import.", again, ("Close", Close));
            return;
        }
        if (replacing.Count == 0)
            Sheet(text.ToString(), ($"Import {fresh.Count} file(s)", () => Import(plan, replace: false)), again, ("Cancel", Close));
        else if (fresh.Count == 0)
            Sheet(text.ToString(), ($"Replace {replacing.Count} file(s)", () => Import(plan, replace: true)), again, ("Cancel", Close));
        else
            Sheet(text.ToString(),
                  ($"Import all, replacing {replacing.Count}", () => Import(plan, replace: true)),
                  ($"Only the {fresh.Count} new", () => Import(plan, replace: false)),
                  again, ("Cancel", Close));
    }

    private static string Skipped(BrowserImport.Plan plan)
    {
        var text = new StringBuilder();
        if (plan.Skipped.Count > 0)
        {
            text.Append("\nNot imported:\n");
            foreach (string s in plan.Skipped.Take(12)) text.Append("  ").Append(s).Append('\n');
            if (plan.Skipped.Count > 12) text.Append($"  and {plan.Skipped.Count - 12} more\n");
        }
        if (plan.Elsewhere > 0) text.Append($"\n{plan.Elsewhere} file(s) in other folders (backups, copies) were not looked at.\n");
        return text.ToString();
    }

    private Task Import(BrowserImport.Plan plan, bool replace)
    {
        var done = BrowserImport.Apply(plan, replace);
        // kept in the browser at once, not at the next look (BrowserPersist)
        BrowserPersist.Sync();
        Say($"imported {done.Written} save file(s) from a PC" + (done.KeptIn != null ? $"; the ones replaced are in {done.KeptIn}" : ""));
        var text = new StringBuilder($"{done.Written} file(s) imported.");
        var characters = plan.Items.Where(i => i.IsCharacter && !i.Same && (replace || i.Existing == null)
                                                && !done.Failed.Any(f => f.StartsWith(i.Target + ":", StringComparison.Ordinal))).Select(i => i.What).ToList();
        if (characters.Count > 0) text.Append("\n\n").Append(string.Join("\n", characters))
                                      .Append("\n\nThey are on the title screen: Load Character.");
        if (done.KeptIn != null)
            text.Append($"\n\nThe files replaced were kept in the saves folder's BACKUP\\{Path.GetFileName(done.KeptIn)}.");
        if (done.Failed.Count > 0) text.Append("\n\nThese could not be written:\n  " + string.Join("\n  ", done.Failed));
        // the title screen made again, so that it reads the saves as they now are, as at a start
        if (done.Written > 0)
        {
            _desktop.Find<TitleWindow>()?.Close();
            new TitleWindow().Show();
        }
        Sheet(text.ToString(), ("Close", Close));
        return Task.CompletedTask;
    }

    // ---- the saves kept in Google Drive (DriveSync) ----

    /// <summary>The start waiting on the Drive step (the connect, and whatever it brings), or null.</summary>
    private TaskCompletionSource? _cloudGate;

    private void CloudSheet(string text, params (string Label, Func<Task> Act)[] buttons)
    {
        // settings brought from Drive after the mods started: they read them again only at the next start
        if (_cloudGate == null && text.Contains("settings were brought", StringComparison.Ordinal))
            text += " Mod settings among them take effect the next time you open the game.";
        _sheetTitle.Text = "Google Drive";
        Sheet(text, buttons);
    }

    private Task SkipDrive()
    {
        DriveSync.Skip();
        return Close();
    }

    /// <summary>The offer to connect: at the start of a visit that keeps its saves in Drive, or the first time, from the Saves window.</summary>
    private void CloudOffer(bool first)
    {
        DriveSync.Prepare();
        if (first)
            CloudSheet("Keep your saves in your own Google Drive, and play them in any browser where you sign in with the same Google account.\n\n"
                       + "They go in a hidden folder that only this game can see, and the game cannot see anything else in your Drive. "
                       + "Your saves are still written to this browser first, so nothing waits on the connection; they go to Drive within "
                       + "a minute of changing. When you open the game, the newest saves are brought from Drive before you play.\n\n"
                       + "One device plays at a time: opening the game on another device asks before it takes over. If two devices "
                       + "have both changed the saves, you choose which to keep, and the other is kept too.\n\n"
                       + "Google asks you to sign in, in a small window, and to allow the game its folder.",
                       ("Connect to Google Drive", () => Connect(first: true)),
                       ("Cancel", Close));
        else
            CloudSheet("Your saves are kept in Google Drive. Connect to bring in the newest before you play.\n\n"
                       + "Without connecting, you play on the saves in this browser, and they go to Drive the next time you connect.",
                       ("Connect to Google Drive", () => Connect(first: false)),
                       ("Play without Drive this time", SkipDrive));
    }

    /// <summary>Google's sign-in (first, while the click still counts), then the saves brought together with Drive's.</summary>
    private async Task Connect(bool first)
    {
        if (await DriveSync.SignIn() is string problem)
        {
            CloudSheet($"Not connected: {problem}.\n\nYour saves in this browser are as they were.",
                       ("Try again", () => Connect(first)),
                       first ? ("Cancel", Close) : ("Play without Drive this time", SkipDrive));
            return;
        }
        await Started(await DriveSync.Start(SavesDir, mayReplace: true), first);
    }

    private Task Started(CloudSaves.Result r, bool first)
    {
        switch (r.Outcome)
        {
            case CloudSaves.Outcome.Same:
            case CloudSaves.Outcome.Uploaded:
                if (first || r.Message.Contains("damaged", StringComparison.Ordinal))
                    CloudSheet((first ? "Connected: your saves are kept in Google Drive from now on.\n\n" : "") + r.Message, ("Close", Close));
                else Sheet(null);
                break;
            case CloudSaves.Outcome.Downloaded:
                FreshTitle();
                CloudSheet(r.Message, ("Close", Close));
                break;
            case CloudSaves.Outcome.Conflict:
                CloudSheet(ConflictText(r),
                           ("Use Drive's saves", () => Resolved(keepCloud: true)),
                           ("Use this browser's saves", () => Resolved(keepCloud: false)),
                           ("Decide later", SkipDrive));
                break;
            case CloudSaves.Outcome.OpenElsewhere:
                CloudSheet(r.Message + "\n\nIf you continue here, it stops saving to Drive: whatever it has not sent stays on it, and you "
                           + "choose between the two the next time it connects. If you have just closed the game there, continue here.",
                           ("Continue here", async () => await Started(await DriveSync.Start(SavesDir, mayReplace: true, takeOver: true), first)),
                           ("Play without Drive this time", SkipDrive));
                break;
            default:
                CloudSheet(r.Message + "\n\nYour saves in this browser are as they were.",
                           ("Try again", () => Connect(first)),
                           first ? ("Cancel", Close) : ("Play without Drive this time", SkipDrive));
                break;
        }
        return Task.CompletedTask;
    }

    private async Task Resolved(bool keepCloud)
    {
        var r = await DriveSync.Resolve(keepCloud);
        if (r.Outcome == CloudSaves.Outcome.Downloaded) FreshTitle();
        CloudSheet(r.Message, ("Close", Close));
    }

    private static string ConflictText(CloudSaves.Result r)
    {
        static string Names(IReadOnlyList<string> c) => c.Count == 0 ? "no characters" : string.Join(", ", c);
        static string When(DateTime utc) => OptionsWindow.When(utc.ToLocalTime());
        var c = r.Cloud!;
        var h = r.Here!;
        return r.Message + "\n\n"
               + $"In Google Drive: saved on {c.Device}, {When(c.At)}\n    {Names(c.Characters)}\n\n"
               + $"In this browser: last changed {When(h.At)}\n    {Names(h.Characters)}\n\n"
               + "Whichever you choose, the other is kept as an automatic backup here (Options, Saves, Restore an Automatic Backup); "
               + "if you choose this browser's, Drive's are kept in Drive too.";
    }

    /// <summary>The title screen made again on the saves as they now are, as at a start.</summary>
    private void FreshTitle()
    {
        if (_cloudGate != null) return;   // at the start: the title screen is not up yet, and comes after
        _desktop.Find<TitleWindow>()?.Close();
        new TitleWindow().Show();
    }

    /// <summary>
    /// The status line clicked: why the sync stopped; a connect (at the main menu, everything; in play, only
    /// sending, as nothing is brought from Drive under a loaded character); or the state, and a save now.
    /// </summary>
    private async Task DriveClicked()
    {
        if (_sheet.IsVisible) return;
        if (DriveSync.Halted is string why)
        {
            CloudSheet(why + "\n\nIt starts again the next time you open the game, or reload the page.", ("Close", Close));
            return;
        }
        if (!DriveSync.NeedsAttention)
        {
            CloudSheet("Your saves are kept in Google Drive. " + DriveSync.Status.Replace("Google Drive: ", "Last ") + ".",
                       ("Save to Drive now", async () =>
                       {
                           var pushed = await DriveSync.Push();
                           CloudSheet(pushed?.Message ?? "Not connected.", ("Close", Close));
                       }),
                       ("Close", Close));
            return;
        }
        if (_desktop.Active is TitleWindow) { await Connect(first: false); return; }
        if (await DriveSync.SignIn() is string problem)
        {
            CloudSheet($"Not connected: {problem}.", ("Close", Close));
            return;
        }
        var r = await DriveSync.Resume(SavesDir);
        if (r.Outcome is CloudSaves.Outcome.Held or CloudSaves.Outcome.Failed) CloudSheet(r.Message, ("Close", Close));
    }

    private async Task Begin(byte[] bytes, string name, bool keep)
    {
        Say($"unpacking {name}...");
        // the music's SoundFont comes down while the installer is unpacked
        var soundFont = BrowserAudio.FetchSoundFontAsync(_href);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        var sw = Stopwatch.StartNew();
        try
        {
            Directory.CreateDirectory("/mordor/in");
            string installer = Path.Combine("/mordor/in", Path.GetFileName(name));
            File.WriteAllBytes(installer, bytes);
            var result = InstallerUnpack.Unpack(installer);
            if (!result.Ok || result.Dir == null) { Say(result.Message); return; }
            Say($"{result.Message} ({sw.ElapsedMilliseconds} ms)");
            var found = GameFolder.Resolve();
            if (!found.IsPlayable || found.Found == null) { Say("the game files did not check out: " + found.Found?.Reason); return; }
            LimitedVersion.Apply(found.Found);
            string dir = found.Found.Dir;
            sw.Restart();
            if (Art.Prepare(dir) is string artError) { Say("the pictures could not be read: " + artError); return; }
            Say($"pictures ready ({sw.ElapsedMilliseconds} ms)");
            BrowserPersist.Watch(Saves.DirFor(dir));
            await BrowserAudio.PrepareAsync(soundFont, dir);
            TitleWindow.GameDir = dir;
            _first.IsVisible = false;
            // saves kept in Google Drive: brought from there, with the player's settings, once they connect -
            // before the mods and the title screen read either
            if (DriveSync.IsOn(SavesDir))
            {
                DriveSync.Prepare();
                DriveSync.Waiting();
                _cloudGate = new TaskCompletionSource();
                CloudOffer(first: false);
                await _cloudGate.Task;
                _cloudGate = null;
            }
            // the theme saved in settings.ini, as the PC reads it at start (App); a page has no
            // desktop of windows to hand it
            ThemeSelection.Initialize(null);
            // the mods, as the PC starts them (App's Start): those compiled in, switched on by settings.ini
            ModStartup.Start(dir);
            Say($"mods: {ModHost.Active.Discovered.Count} found, {ModHost.Active.Loaded.Count} loaded");
            new TitleWindow().Show();
            if (keep && await BrowserPersist.KeepInstaller(Path.GetFileName(name), bytes))
            {
                _hasKept = true;
                Say($"{Path.GetFileName(name)} is kept in this browser for next time");
            }
        }
        catch (Exception e) { Say("failed: " + e); }
    }
}
