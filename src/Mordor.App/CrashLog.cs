using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Mordor.Core;

namespace Mordor.App;

/// <summary>
/// Somewhere for a crash to go. Without this an unhandled exception on the UI thread takes the
/// whole process with it and the window simply vanishes - which from the other side of the screen
/// looks exactly like "the game just closed", with nothing to go on afterwards.
///
/// Every exception that reaches here is written to <c>crash.log</c> beside the saves folder in use
/// (for <c>saves\</c> beside the game folder, that is beside the game folder), or in the per-user
/// folder when that cannot be written (<see cref="PortFiles"/>), with the time and what the player
/// was doing, and appended rather than overwritten so a run of them can be compared.
/// </summary>
public static class CrashLog
{
    private static readonly object Gate = new();

    /// <summary>
    /// Which build on which machine, for a crash.log sent in with a bug report: the version, the
    /// system and the processor (an ARM64 build runs natively; an x64 one may run emulated).
    /// </summary>
    private static string Running
    {
        get
        {
            try
            {
                var asm = typeof(CrashLog).Assembly;
                string version = (asm.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                    is { Length: > 0 } a ? ((System.Reflection.AssemblyInformationalVersionAttribute)a[0]).InformationalVersion : asm.GetName().Version?.ToString()) ?? "?";
                int plus = version.IndexOf('+');   // the commit the SDK appends
                if (plus > 0) version = version[..plus];
                return $"OpenDejenol {version}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, "
                     + $"{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} on {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}";
            }
            catch { return "?"; }
        }
    }

    /// <summary>What the player was last doing, so the log says more than the stack does.</summary>
    public static string Context
    {
        get => _context;
        set
        {
            if (value == _context) return;
            _context = value;
            lock (Gate)
            {
                _trail.Enqueue((DateTime.Now, value));
                while (_trail.Count > TrailLength) _trail.Dequeue();
            }
            KeepMarker();
        }
    }
    private static string _context = "starting up";

    /// <summary>The last few things the player did, with their times: a crash's lead-up, not just its last step.</summary>
    private static readonly Queue<(DateTime At, string What)> _trail = new();
    private const int TrailLength = 10;

    private static string Trail()
    {
        lock (Gate) return string.Join(Environment.NewLine, _trail.Select(t => $"  {t.At:HH:mm:ss}  {t.What}"));
    }

    /// <summary>The mods running, "id version" each, or "none".</summary>
    private static string Mods()
    {
        try
        {
            var live = Mordor.Modding.ModHost.Active.Live.Select(m => $"{m.Id} {m.Manifest.Version}").ToList();
            return live.Count == 0 ? "none" : string.Join(", ", live);
        }
        catch { return "?"; }
    }

    /// <summary>
    /// A path in the log with the player's own folder as %USERPROFILE%: the logs are pasted into public bug
    /// reports, and the folder names the player.
    /// </summary>
    private static string Private(string text)
    {
        try
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrEmpty(home) ? text : text.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }
        catch { return text; }
    }

    /// <summary>Where the log may go, best first (<see cref="PortFiles.CrashLogPlaces(string)"/>).</summary>
    private static List<string> Places
    {
        get
        {
            // MORDOR_CRASHLOG: a file of its own, for the start-up smoke test in tools/check.sh,
            // which may run while the game is being played and must neither write to the real
            // log nor read the player's lines in it as its own
            string? own = Environment.GetEnvironmentVariable("MORDOR_CRASHLOG");
            if (!string.IsNullOrWhiteSpace(own)) return new List<string> { own };
            // beside the saves folder in use, never inside it - for saves\ beside the game folder
            // that is beside the game folder, where it always was - else the per-user folder
            try { return PortFiles.CrashLogPlaces(TitleWindow.GameDir); }
            catch { return PortFiles.CrashLogPlaces(null, PortFiles.PerUserRoot); }
        }
    }

    public static void Write(string where, Exception ex)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine(new string('-', 78));
            sb.AppendLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {where}");
            sb.AppendLine($"running: {Running}");
            sb.AppendLine($"mods: {Mods()}");
            sb.AppendLine($"doing: {Context}");
            sb.AppendLine("lately:");
            sb.AppendLine(Trail());
            sb.AppendLine(ex.ToString());
            string text = Private(sb.ToString());
            lock (Gate) PortFiles.Append(Places, text);
        }
        catch { /* a crash logger that throws is worse than none */ }
    }

    /// <summary>A plain line in the same log - for things worth knowing that are not exceptions.</summary>
    public static void Note(string line)
    {
        try
        {
            string text = Private($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
            lock (Gate) PortFiles.Append(Places, text);
        }
        catch { }
    }

    // ---------------------------------------------------------------- a session that never closed
    //
    // A crash that kills the process outright - a stack overflow, a failure in native code - runs none
    // of the handlers above, so it left nothing in the log, and from the log alone it could not be
    // told from a game quit normally. A marker file is kept while the game runs and taken away when
    // it closes; one still there at the next start is said in the log, with what the player was doing,
    // and on Windows with what Windows recorded of the crash (its Application event log).

    private static string? _marker;
    private static DateTime _started, _markerWritten;

    private static string MarkerPath => System.IO.Path.Combine(PortFiles.PerUserRoot, "session.running");

    /// <summary>The game starting: a session that never closed is said, and this one is marked.</summary>
    public static void SessionStarted()
    {
        // a test run (MORDOR_TEST, MORDOR_CRASHLOG) keeps to its own files and leaves the player's alone
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MORDOR_TEST"))
            || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MORDOR_CRASHLOG"))) return;
        try
        {
            string path = MarkerPath;
            if (System.IO.File.Exists(path))
            {
                string[] last = System.IO.File.ReadAllLines(path);
                string started = last.Length > 0 ? last[0] : "?";
                Note($"the last session ended without closing - started {started}"
                     + (last.Length > 1 ? $", {last[1]}" : "")
                     + (last.Length > 2 ? Environment.NewLine + "lately:" + Environment.NewLine + string.Join(Environment.NewLine, last.Skip(2)) : ""));
                if (OperatingSystem.IsWindows() && DateTime.TryParseExact(started, "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var since))
                    System.Threading.Tasks.Task.Run(() => WhatWindowsSaw(since));
            }
            System.IO.Directory.CreateDirectory(PortFiles.PerUserRoot);
            _marker = path;
            _started = DateTime.Now;
            KeepMarker(force: true);
        }
        catch { }
    }

    /// <summary>The marker brought up to date: when the session started, the build, and what was lately done.</summary>
    private static void KeepMarker(bool force = false)
    {
        if (_marker == null) return;
        if (!force && DateTime.Now - _markerWritten < TimeSpan.FromSeconds(3)) return;
        try
        {
            _markerWritten = DateTime.Now;
            string text = $"{_started:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{Running}, mods: {Mods()}{Environment.NewLine}{Trail()}";
            System.IO.File.WriteAllText(_marker, Private(text));
        }
        catch { }
    }

    /// <summary>The game closing normally: the marker goes.</summary>
    public static void SessionEnded()
    {
        try { if (_marker != null) System.IO.File.Delete(_marker); } catch { }
        _marker = null;
    }

    /// <summary>
    /// What Windows wrote in its Application log about OpenDejenol stopping since <paramref name="since"/>
    /// (".NET Runtime" and "Application Error" entries), through wevtutil, which every Windows has.
    /// </summary>
    private static void WhatWindowsSaw(DateTime since)
    {
        try
        {
            string from = since.ToUniversalTime().AddMinutes(-1).ToString("yyyy-MM-ddTHH:mm:ss.000Z");
            string query = $"*[System[(Provider[@Name='.NET Runtime'] or Provider[@Name='Application Error']) and TimeCreated[@SystemTime>='{from}']]]";
            var psi = new System.Diagnostics.ProcessStartInfo("wevtutil", $"qe Application /q:\"{query}\" /f:text /c:20 /rd:true")
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
            };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p == null) return;
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10000);
            // the entries are separated by "Event[n]:"; only those naming the game are kept
            var ours = output.Split("Event[", StringSplitOptions.RemoveEmptyEntries)
                .Where(e => e.Contains("OpenDejenol", StringComparison.OrdinalIgnoreCase)).Take(3).ToList();
            if (ours.Count == 0) return;
            const int Most = 4000;
            string said = string.Join(Environment.NewLine + "--" + Environment.NewLine, ours.Select(e => "Event[" + e.Trim()));
            if (said.Length > Most) said = said[..Most] + " ...";
            Note("what Windows recorded of it:" + Environment.NewLine + said);
        }
        catch { }
    }


    /// <summary>Hook everything that can carry an exception out of the program.</summary>
    public static void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Write("unhandled on " + AppDomain.CurrentDomain.FriendlyName, ex);
            SessionEnded();   // this crash is in the log: the next start need not say the session never closed
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write("unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }
}
