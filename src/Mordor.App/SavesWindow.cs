using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Mordor.Core;

namespace Mordor.App;

/// <summary>
/// The port's own Saves window, opened from Options' File Backups: everything about where the saves are
/// and how they are kept safe, in one place. Where the saves folder is (and on a PC a button to open it);
/// how often the automatic backups (<see cref="AutoBackups"/>) are taken, a backup taken now, and one put
/// back; the import of the original Mordor's saves; and a copy of all the saves as one .zip - in a
/// browser, downloaded, since the browser's storage is the only place they otherwise are, and on a PC
/// saved where the player chooses. The import from a PC, in a browser, takes such a zip back.
///
/// Putting saves back (a restore, an import) is from the main menu only, as the original's Backup and
/// Restore are; looking, backing up and downloading are allowed in play too.
/// </summary>
public sealed class SavesWindow : MordorWindow
{
    private static readonly IBrush Text = FixedColour.SavesText;
    private static readonly IBrush Heading = FixedColour.SavesHeading;
    private static readonly IBrush Dim = FixedColour.SavesDim;

    private readonly OptionsWindow _owner;
    private readonly string _gameDir, _savesDir;
    private readonly bool _inGame;
    private readonly TextBlock _newest = new() { Foreground = Text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _said = new() { Foreground = FixedColour.SavesSaid, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

    public SavesWindow(OptionsWindow owner, string gameDir, bool inGame)
    {
        _owner = owner;
        _gameDir = gameDir;
        _savesDir = Saves.DirFor(gameDir);
        _inGame = inGame;

        Title = "Saves";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        ShowInTaskbar = false;
        Background = FixedColour.SavesGround;
        FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace");

        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 120, HorizontalContentAlignment = HorizontalAlignment.Center };
        close.Click += (_, _) => Close();

        Content = new Border
        {
            Padding = new Thickness(14),
            Child = new StackPanel
            {
                Spacing = 10,
                Width = 470,
                Children =
                {
                    Group("Where your saves are", Location()),
#if BROWSER
                    Group("Google Drive", Drive()),
#endif
                    Group("Automatic backups", Automatic()),
                    Group("Copies and imports", Copies()),
                    _said,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { close } },
                },
            },
        };
        ShowNewest();
    }

    private Control Location()
    {
        var panel = new StackPanel { Spacing = 6 };
#if BROWSER
        var kept = new TextBlock { Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(Line("In this browser's storage for this site, and nowhere else. Clearing the browser's "
                                + "site data, or uninstalling the browser, removes them - download a copy to keep one safe."));
        panel.Children.Add(kept);
        Opened += async (_, _) => kept.Text = await BrowserImport.StorageKept()
            ? "The browser has agreed to keep this storage even when space runs short."
            : "The browser has not promised to keep this storage when space runs short.";
#else
        var path = new TextBox { Text = _savesDir, IsReadOnly = true, FontSize = 12 };
        var open = Wide("Open Folder");
        open.Click += (_, _) => OpenFolder(_savesDir);
        panel.Children.Add(path);
        panel.Children.Add(open);
#endif
        return panel;
    }

#if BROWSER
    /// <summary>The saves kept in the player's Google Drive too, and shared with their other browsers (DriveSync).</summary>
    private Control Drive()
    {
        var panel = new StackPanel { Spacing = 6 };
        bool on = DriveSync.IsOn(_savesDir);
        DriveSync.Prepare();
        if (!on)
        {
            panel.Children.Add(Line("Keep your saves in your own Google Drive, and play them in any browser where you sign in. "
                                    + "They are still written here first; Drive gets them within a minute."));
            var use = Wide("Keep My Saves in Google Drive...");
            use.IsEnabled = !_inGame && DriveSync.OfferConnect != null;
            use.Click += (_, _) =>
            {
                var offer = DriveSync.OfferConnect;
                Close();
                _owner.Close();
                offer?.Invoke(true);
            };
            panel.Children.Add(use);
            if (_inGame) panel.Children.Add(new TextBlock { Text = "Turned on from the main menu.", Foreground = Dim, FontSize = 11 });
            return panel;
        }
        var status = new TextBlock { Foreground = Text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        void Show() => status.Text = (DriveSync.Halted ?? (DriveSync.Status == "" ? "Google Drive: not connected" : DriveSync.Status)).Replace("Google Drive: ", "Now: ");
        Show();
        panel.Children.Add(Line("Your saves are kept in your Google Drive, in a folder only this game can see, and brought from "
                                + "there when you open the game. They are written here first, and sent within a minute of changing."));
        panel.Children.Add(status);
        var now = Wide("Save to Drive Now");
        now.IsEnabled = DriveSync.SignedIn;
        now.Click += async (_, _) =>
        {
            var r = await DriveSync.Push();
            Show();
            Say(r?.Message ?? "Not connected to Google Drive: click its status at the bottom right to connect.");
        };
        panel.Children.Add(now);
        var stop = Wide("Stop Keeping Saves in Google Drive");
        bool asked = false;
        stop.Click += (_, _) =>
        {
            if (!asked)
            {
                asked = true;
                stop.Content = "Click again to stop (your saves stay here and in Drive)";
                return;
            }
            DriveSync.TurnOff(_savesDir);
            stop.IsEnabled = now.IsEnabled = false;
            status.Text = "Stopped. Your saves are in this browser, and in Drive as they were last sent.";
        };
        panel.Children.Add(stop);
        return panel;
    }
#endif

    private Control Automatic()
    {
        int minutes = AutoBackups.MinutesFor(_savesDir);
        static string Caption(int m) => m == 0 ? "Only when the game starts" : m == 60 ? "Every hour" : $"Every {m} minutes";
        var every = new ComboBox
        {
            ItemsSource = AutoBackups.Choices.Select(Caption).ToList(),
            SelectedIndex = Array.IndexOf(AutoBackups.Choices, minutes),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontSize = 12,
        };
        every.SelectionChanged += (_, _) =>
        {
            if (every.SelectedIndex < 0) return;
            int m = AutoBackups.Choices[every.SelectedIndex];
            if (Environment.GetEnvironmentVariable("MORDOR_TEST") == null)
                PortSettings.Write(_savesDir, AutoBackups.SettingKey, m.ToString(System.Globalization.CultureInfo.InvariantCulture));
            TitleWindow.ScheduleBackups(m);
        };
        var now = Wide("Back Up Now");
        now.Click += (_, _) =>
        {
            var taken = TitleWindow.TakeBackup();
            Say(taken != null ? "A backup was taken." : "Nothing has changed since the last backup, so none was needed.");
            ShowNewest();
        };
        var restore = Wide("Restore an Automatic Backup...");
        restore.IsEnabled = !_inGame;
        restore.Click += async (_, _) => await _owner.RestoreAutomatic(this);
        var panel = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Line("A backup of your saves is taken when the game starts, then as often as you choose here "
                     + "(only when something has changed). Kept: every one from the last "
                     + $"{AutoBackups.KeepAllHours} hours, one an hour for {AutoBackups.KeepHourlyDays} days, "
                     + $"one a day for {AutoBackups.KeepDailyDays} days."),
                every,
                _newest,
                now,
                restore,
            },
        };
#if !BROWSER
        var folder = Wide("Open Backups Folder");
        folder.Click += (_, _) => OpenFolder(System.IO.Directory.CreateDirectory(AutoBackups.DirFor(_savesDir)).FullName);
        panel.Children.Add(folder);
#endif
        return panel;
    }

    private Control Copies()
    {
        var panel = new StackPanel { Spacing = 6 };
#if BROWSER
        var download = Wide("Download My Saves (.zip)");
        download.Click += (_, _) => Download();
        panel.Children.Add(Line("All your saves as one .zip in your Downloads. \"Import Saves from PC\" takes it back, "
                                + "here or in another browser; on a PC, unzip it into the saves folder."));
        panel.Children.Add(download);
        var fromPc = Wide("Import Saves from PC...");
        fromPc.IsEnabled = !_inGame && BrowserImport.OfferImport != null;
        fromPc.Click += (_, _) =>
        {
            // the panel is the title screen's own: the windows over it closed first
            var offer = BrowserImport.OfferImport;
            Close();
            _owner.Close();
            offer?.Invoke();
        };
        panel.Children.Add(fromPc);
#else
        var copy = Wide("Save a Copy as .zip...");
        copy.Click += async (_, _) => await SaveCopy();
        panel.Children.Add(Line("All your saves as one .zip, to keep somewhere safe or to take to the game in a browser "
                                + "(its \"Import Saves from PC\" takes the zip as it is)."));
        panel.Children.Add(copy);
#endif
        var original = Wide("Import Original Mordor Saves...");
        original.IsEnabled = !_inGame;
        original.Click += async (_, _) => await ImportWindow.Run(this, _gameDir, _savesDir);
        panel.Children.Add(Line("Characters and the shared world from the original Mordor 1.1's DATA folder. Nothing is "
                                + "replaced without asking, and what is replaced is kept in BACKUP first."));
        panel.Children.Add(original);
        if (_inGame)
            panel.Children.Add(new TextBlock { Text = "Restoring and importing are from the main menu only.", Foreground = Dim, FontSize = 11 });
        return panel;
    }

    private static string ZipName => $"opendejenol-saves-{DateTime.Now:yyyy-MM-dd-HHmm}.zip";

#if BROWSER
    private void Download()
    {
        try
        {
            byte[] zip = AutoBackups.ZipOf(_savesDir);
            string? problem = BrowserImport.Download(ZipName, zip);
            Say(problem == null ? $"Downloaded {ZipName} ({zip.Length / 1024} KB)." : "The download did not start: " + problem);
        }
        catch (Exception ex)
        {
            CrashLog.Write("downloading the saves", ex);
            Say("The saves could not be put into a zip: " + ex.Message);
        }
    }
#else
    private async Task SaveCopy()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save a copy of your saves",
            SuggestedFileName = ZipName,
            DefaultExtension = "zip",
            FileTypeChoices = new[] { new FilePickerFileType("Zip") { Patterns = new[] { "*.zip" } } },
        });
        string? path = file?.TryGetLocalPath();
        if (path == null) return;
        try
        {
            byte[] zip = AutoBackups.ZipOf(_savesDir);
            SafeFile.WriteAllBytes(path, zip);
            Say($"Saved {System.IO.Path.GetFileName(path)} ({zip.Length / 1024} KB).");
        }
        catch (Exception ex)
        {
            CrashLog.Write("saving a copy of the saves", ex);
            Say("The copy could not be saved: " + ex.Message);
        }
    }

    private static void OpenFolder(string dir)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            else
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open", dir) { UseShellExecute = false });
        }
        catch (Exception ex) { CrashLog.Write("opening the saves folder", ex); }
    }
#endif

    private void ShowNewest()
    {
        var newest = AutoBackups.List(_savesDir).FirstOrDefault();
        _newest.Text = newest == null ? "No automatic backup yet." : "Newest backup: " + OptionsWindow.When(newest.Taken);
    }

    private void Say(string text)
    {
        _said.Text = text;
        _said.IsVisible = true;
    }

    private static TextBlock Line(string text) => new() { Text = text, Foreground = Text, FontSize = 12, TextWrapping = TextWrapping.Wrap };

    private static Button Wide(string text) => new()
    {
        Content = text,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Center,
    };

    private static Border Group(string caption, Control body) => new()
    {
        BorderBrush = FixedColour.BoxLine,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(10, 8),
        Child = new StackPanel
        {
            Spacing = 6,
            Children = { new TextBlock { Text = caption, Foreground = Heading, FontWeight = FontWeight.Bold, FontSize = 11 }, body },
        },
    };
}
