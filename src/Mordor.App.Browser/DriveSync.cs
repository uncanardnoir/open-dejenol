using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Avalonia.Threading;
using Mordor.Core;

namespace Mordor.App;

/// <summary>
/// The browser build's saves kept in the player's Google Drive (CloudSaves over GoogleDriveStore), when
/// they choose it in the Saves window. The saves are still written to this browser's storage first, as
/// without Drive (BrowserPersist); Drive is brought up to date from them a minute after they change and
/// when the page is hidden, and they are brought from Drive at the main menu, after the player connects
/// (BrowserStart). The sign-in is Google's own pop-up (wwwroot/gdrive.js), which a browser opens only
/// straight after a click, so every connect is a button; its permission lasts about an hour, and the
/// status line asks for another click when it runs out. Until then the saves pile up here, and go to
/// Drive when it is back.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("browser")]
internal static partial class DriveSync
{
    private const string Module = "opendejenol-gdrive";
    /// <summary>The OAuth client of the game's Google Cloud project: public by design (a page's client has no secret).</summary>
    public const string ClientId = "13930782288-5dgbo9rre5oklkq3cj6dkvev1sn9t4es.apps.googleusercontent.com";
    /// <summary>The hidden app folder of the player's Drive, and nothing else in it.</summary>
    public const string Scope = "https://www.googleapis.com/auth/drive.appdata";
    public const string Provider = "GoogleDrive";

    [JSImport("prepare", Module)] [return: JSMarshalAs<JSType.Promise<JSType.Void>>] private static partial Task PrepareJs();
    [JSImport("ready", Module)] private static partial bool ReadyJs();
    [JSImport("signIn", Module)] [return: JSMarshalAs<JSType.Promise<JSType.String>>] private static partial Task<string> SignInJs(string clientId, string scope);
    [JSImport("signOut", Module)] private static partial void SignOutJs(string token);
    [JSImport("deviceName", Module)] private static partial string DeviceNameJs();

    private static bool _loaded, _busy, _skipped;
    private static string? _token;
    private static DateTime _expires;
    private static CloudSaves? _engine;
    private static DispatcherTimer? _timer;

    /// <summary>What the status line says; empty while Drive is not in use.</summary>
    public static string Status { get; private set; } = "";
    /// <summary>The status needs the player: a sign-in, or a look at why the sync stopped.</summary>
    public static bool NeedsAttention { get; private set; }
    public static event Action? Changed;

    /// <summary>The title screen's offer to connect (BrowserStart), first time or not; set by the page.</summary>
    public static Action<bool>? OfferConnect { get; set; }

    /// <summary>Why the sync stopped this visit, or null.</summary>
    public static string? Halted => _engine?.Halted;

    public static async Task<string?> Load(string moduleUrl)
    {
        try
        {
            await JSHost.ImportAsync(Module, moduleUrl);
            _loaded = true;
            BrowserPersist.Hidden += () => _ = Push();
            return null;
        }
        catch (Exception e) { return e.Message; }
    }

    public static bool IsOn(string savesDir) => PortSettings.Read(savesDir, CloudSaves.OnKey) == Provider;

    public static bool SignedIn => _token != null && DateTime.UtcNow < _expires;

    /// <summary>Google's sign-in script fetched ahead of the click that needs it.</summary>
    public static void Prepare()
    {
        if (_loaded) _ = Fetch();
        static async Task Fetch()
        {
            try { await PrepareJs(); }
            catch (Exception e) { Console.WriteLine("page: " + e.Message); }
        }
    }

    /// <summary>
    /// Google's sign-in pop-up. Call it first thing in a click handler, before anything is awaited, or the
    /// browser blocks the pop-up. Null when signed in, else why not.
    /// </summary>
    public static async Task<string?> SignIn()
    {
        if (!_loaded) return "the Drive sign-in could not be set up in this page";
        Task<string> asked;
        try
        {
            if (!ReadyJs()) { Prepare(); return "Google's sign-in is still loading; try again in a moment"; }
            asked = SignInJs(ClientId, Scope);
        }
        catch (Exception e) { return e.Message; }
        try
        {
            string[] got = (await asked).Split('|');
            _token = got[0];
            _expires = DateTime.UtcNow.AddSeconds(Math.Max(60, (int.TryParse(got[1], out int s) ? s : 3600) - 60));
            return null;
        }
        catch (Exception e) { return CleanJsError(e.Message); }
    }

    /// <summary>At the main menu, signed in: the saves brought together with Drive's (CloudSaves.Start), and kept in sync from then on.</summary>
    public static async Task<CloudSaves.Result> Start(string savesDir, bool mayReplace, bool takeOver = false)
    {
        _engine = new CloudSaves(new GoogleDriveStore(() => SignedIn ? _token : null), savesDir, DeviceName());
        _skipped = false;
        var r = await Guarded(() => _engine.Start(mayReplace, takeOver));
        if (r.Outcome != CloudSaves.Outcome.Failed && !IsOn(savesDir)) PortSettings.Write(savesDir, CloudSaves.OnKey, Provider);
        After(r);
        return r;
    }

    public static async Task<CloudSaves.Result> Resolve(bool keepCloud)
    {
        if (_engine == null) return new CloudSaves.Result(CloudSaves.Outcome.Failed, "Not connected to Google Drive.");
        var r = await Guarded(() => _engine.Resolve(keepCloud));
        After(r);
        return r;
    }

    /// <summary>Drive brought up to date with the saves here, if connected and running; null when it was not tried.</summary>
    public static async Task<CloudSaves.Result?> Push()
    {
        if (_engine == null || _busy) return null;
        if (!SignedIn)
        {
            if (_token != null) { _token = null; Set("Google Drive: sign in again to keep saving there", attention: true); }
            return null;
        }
        var r = await Guarded(() => _engine.Push());
        After(r);
        return r;
    }

    /// <summary>
    /// In play, signed in again: sending resumed, or, after a visit begun without Drive, started - holding
    /// rather than bringing anything from Drive under a loaded character.
    /// </summary>
    public static async Task<CloudSaves.Result> Resume(string savesDir)
    {
        if (_engine == null) return await Start(savesDir, mayReplace: false);
        return await Push() ?? new CloudSaves.Result(CloudSaves.Outcome.Same, "Up to date.");
    }

    /// <summary>This visit without Drive: the saves stay here, and go to Drive at the next connect.</summary>
    public static void Skip()
    {
        _skipped = true;
        _engine = null;
        Set("Google Drive: not connected this visit", attention: true);
    }

    /// <summary>Drive no longer used: the saves stay here, and in Drive as they were; the permission given back.</summary>
    public static void TurnOff(string savesDir)
    {
        PortSettings.Write(savesDir, CloudSaves.OnKey, "");
        if (_token != null) { try { SignOutJs(_token); } catch { } }
        _token = null;
        _engine = null;
        _timer?.Stop();
        Set("", attention: false);
    }

    /// <summary>The status line for a game that keeps its saves in Drive, before anything is tried.</summary>
    public static void Waiting() => Set("Google Drive: not connected", attention: true);

    private static async Task<CloudSaves.Result> Guarded(Func<Task<CloudSaves.Result>> act)
    {
        _busy = true;
        Set("Google Drive: working...", attention: false);
        try { return await act(); }
        catch (Exception e) { return new CloudSaves.Result(CloudSaves.Outcome.Failed, "Something went wrong with Google Drive: " + e.Message); }
        finally { _busy = false; }
    }

    private static void After(CloudSaves.Result r)
    {
        // saves brought from Drive are kept in this browser at once, not at the next look
        if (r.Outcome == CloudSaves.Outcome.Downloaded) BrowserPersist.Sync();
        if (r.NeedsSignIn) _token = null;
        string when = _engine?.LastSynced is DateTime t ? " " + t.ToLocalTime().ToString("HH:mm") : "";
        switch (r.Outcome)
        {
            case CloudSaves.Outcome.Same:
            case CloudSaves.Outcome.Uploaded:
            case CloudSaves.Outcome.Downloaded:
                Set("Google Drive: saved" + when, attention: false);
                StartTimer();
                break;
            case CloudSaves.Outcome.Held:
                Set("Google Drive: stopped - click for why", attention: true);
                break;
            case CloudSaves.Outcome.Failed:
                Set(r.NeedsSignIn ? "Google Drive: sign in again to keep saving there" : "Google Drive: not reached - tries again in a minute", attention: r.NeedsSignIn);
                if (!r.NeedsSignIn) StartTimer();
                break;
            default:
                Set("Google Drive: waiting for your choice", attention: true);
                break;
        }
        Console.WriteLine("page: Google Drive: " + r.Outcome + ": " + r.Message.Replace('\n', ' '));
    }

    private static void StartTimer()
    {
        if (_timer != null) { _timer.Start(); return; }
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += async (_, _) => { if (!_skipped) await Push(); };
        _timer.Start();
    }

    private static void Set(string status, bool attention)
    {
        Status = status;
        NeedsAttention = attention;
        Changed?.Invoke();
    }

    private static string DeviceName()
    {
        try { return DeviceNameJs(); }
        catch { return "a browser"; }
    }

    /// <summary>A JavaScript error's message without the stack the runtime adds to it.</summary>
    private static string CleanJsError(string message)
    {
        int at = message.IndexOf('\n');
        message = at > 0 ? message[..at] : message;
        return message.StartsWith("Error: ", StringComparison.Ordinal) ? message[7..] : message;
    }
}
