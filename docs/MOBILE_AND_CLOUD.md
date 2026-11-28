# Mobile and cloud saves - spec (not yet built)

Status: proposal, 2026-10-04; direction decided 2026-11-21 (next section). Companion to docs/MODDING.md.

## Decided, 2026-11-21

**A website first, not store apps.** The game runs in the browser (Avalonia's WebAssembly target) from
a free static host. It reaches Android, iPhone/iPad, Macs and Chromebooks with no store, no
sideloading and no Android developer verification. A native Android app stays the fallback if the
browser build is too slow on phones (the M phases below).

**Two modes, one game.** The same Mordor.Core, the same saves, presentation only:
- **Desktop mode:** today's MDI layout in a browser tab, mouse and keyboard. The pop-up `Window`s
  become in-page overlays, and keys the browser keeps (Ctrl+W, F1) get alternatives.
- **Mobile mode:** first a tablet, or a phone in landscape, with the original layout scaled and touch
  aids (movement pad, command bar, bigger targets, long-press for right-click). Then a phone layout,
  one full-screen panel at a time (M2 below).
- Chosen automatically from the device (touch, screen size), with a switch in settings remembered
  per device. Touch aids are interface conveniences: rules, numbers and messages are unchanged
  (fidelity is behaviour, not graphics).

**The full-version gate stays.** Decklin's Domain owns Mordor and sells the full game ($9.95, through
e-junkie); only the demo installer is a free download (decklinsdemise.com/mordor.htm, checked
2026-11-21). The site ships none of the game. The player picks `MordorSetup.exe`, `M1FULL.zip` or
`MordorDemoSetup.exe` with the browser's file picker; it is unpacked in the page, on their device, and
never sent anywhere. Mordor.Core's GameFiles decides full or shareware, as on the PC. The site cannot
fetch the demo from Decklin's server itself (browsers block cross-site downloads unless that site
allows them), so a one-tap demo needs Decklin's cooperation. Contact Decklin's Domain before going
public: it is their game, a Play listing would need their permission, and they might sell the full
game in-app.

**Send to phone / Send to PC.** The PC game shows a QR code: a one-time code (about 10 minutes, then
spent) for a small server the PC runs on the home network for the transfer. The phone scans it, the
PC's own page hands the game files - and, if wanted, the saves - to the site. Only on the same Wi-Fi;
nothing passes through any server of ours. A page from a public HTTPS site cannot read a plain
home-network address (Chrome asks permission, Safari blocks), so the handover goes through the PC's
own page; the spike settles the details per browser. The same channel backs saves up the other way.

**Saves that move and do not vanish.**
- Done in 0.1.7: one file-name rule on every system, names taken in any case, files renamed to that
  rule when a folder arrives from another system, and `saves-format.json` (an older game refuses a
  newer folder untouched; a self-check fingerprints the save layout so the number is raised). Also
  SafeFile and SaveRecovery (0.1.6): no save is left half-written, and an unreadable character is put
  back from its last good copy.
- In the browser: ask for persistent storage (`navigator.storage.persist()`); prompt "Add to home
  screen" (on iOS that alone stops Safari wiping the site's data after about 7 days unused); the same
  safe saving inside the browser's storage; Export saves to a file, Send to PC, and a reminder after
  a few sessions with no backup. `settings.ini` stays with its device and never travels.
- Import from a PC (browser build, `BrowserImport`): "Import saves from PC..." over the title screen
  takes the PC's saves folder (`%APPDATA%\OpenDejenol\saves`), its files or a .zip of it, through the
  browser's own file chooser (`<input webkitdirectory>`: Chromium's directory picker blocks
  folders under `%APPDATA%` as system folders). Only the game's save files are taken, never
  `settings.ini`; a folder marked by a newer layout (`saves-format.json`) is refused whole; nothing
  is replaced without asking,
  and what is replaced goes to the saves folder's `BACKUP\before-pc-import-<time>` first.

**Hosting:** Cloudflare Pages (free, no bandwidth cap, custom headers if threads need them, 25 MB per
file) or GitHub Pages (free, about 100 GB a month, no custom headers). A first visit loads perhaps
10-30 MB, then cached.

**Telemetry, opt-in.** A first-run question, changeable in Options, documented in the README with the
code that sends it:
- website visits: Cloudflare Web Analytics (no cookies);
- the game (PC and web): at most one anonymous ping a day - a random install ID tied to nothing, the
  version, platform, processor, full or demo, mode, mods on - to a small Cloudflare Worker that only
  counts;
- crash reports: "Send this crash report?", with `crash.log` scrubbed of user paths.
Never sent: character names, save contents, file paths; the Worker keeps no IP addresses. Until then,
GitHub's per-file download counts give a free rough measure (installers for new players, update
packages for copies that update). Needs a free Cloudflare account in the owner's name.

### Build order (each step ships on its own)

1. Saves that move between systems - **done for 0.1.7**.
2. Browser spike (2-3 days): an Avalonia Browser head; the title screen in a desktop browser;
   importing the demo through the file picker; town, dungeon, a fight, a save; sound silent. Measure
   load time and speed on a phone browser. No virtualization needed, unlike the Android emulator.
3. Website, desktop mode: overlays for the pop-ups, Web Audio for the effects mixer and MeltySynth,
   persistent browser saves, the home-screen prompt, Export. Mods: not loadable in the browser (no
   runtime code); the QoL mod built in.
4. Send to phone / Send to PC.
5. Mobile mode, tablet.
6. Mobile mode, phone (needs the game flow taken out of CityWindow/DungeonWindow first).
7. Cloud sync, if wanted (the M3 design below; Cloudflare Workers and its database cover a small
   backend free).
Alongside: hosting set up, telemetry once the Cloudflare account exists, and Decklin's Domain asked.

## Goals

1. Play the same port on an Android or iOS **tablet** first, a **phone** second.
2. Keep one game, one set of rules: `Mordor.Core` is shared unchanged, so fidelity carries over.
3. Saves that follow you between the Windows PC and a mobile device ("cloud saves").
4. Nothing of the original's copyrighted material ships in an app: the player brings their own copy.

## Where the code stands (what helps, what blocks)

| Area | State | Mobile impact |
|---|---|---|
| Rules (`Mordor.Core`) | .NET 8, no UI, one Windows call (`lstrcmpiW` in LibrarySearch, which already has a managed fallback) | Runs as-is on Android/iOS |
| UI framework | Avalonia 11.2.3 | Avalonia has Android and iOS targets; the same XAML/C# compiles |
| Window model | Already one top-level window with an MDI frame inside (`MdiFrame`) | Good: mobile apps have one view. But many dialogs are separate `Window`s (OriginalBox, NamePicker, PasswordBox, Options, Help, Exchange, Hall, Mods, a mod's settings window) and must become in-view overlays |
| Code structure | `CityWindow` / `DungeonWindow` are large code-behind classes mixing layout, input and game flow | The main cost: a phone layout needs the flow separated from the desktop layout |
| Audio | Done: effects through the port's own 8-channel mixer out via SDL3 (`AudioOut`) everywhere; MIDI through Windows' own player (MCI) on Windows by default, otherwise MeltySynth with the bundled TimGM6mb SoundFont (`MidiPlayer`; Options: Use built-in soundfont) | - |
| Other Windows APIs | `user32` (foreground/frame), `comdlg32` ChooseFont, `gdi32` | Replace with Avalonia equivalents (font picker from installed fonts; no foreground tricks) |
| Mods | AssemblyLoadContext + Harmony | Android: plugin loading works under the Mono JIT, Harmony partly. iOS: no runtime code loading or JIT, so mods can only be compiled in (the QoL mod built into the app, its toggles kept) |
| Game data | Read from the player's `game_files` at runtime | Needs an import step on mobile (below) |
| Bundled originals | None in the build since 2026-10: pictures and help are extracted from the player's copy at first run (docs/GAME_FILES.md). Still in the repo: `decompiled*/`, and git history holds the old Assets | A public repo needs a fresh history (no Assets/help in old commits) and a decision on `decompiled*/` |

## Native app phases (the fallback since 2026-11-21; the website comes first)

## Phase M0 - feasibility spike (about 1-2 days of agent work)

- Split the app into heads: `Mordor.App` (shared UI library), `Mordor.App.Desktop` (today's exe), `Mordor.App.Android`; iOS later (needs a Mac or a cloud Mac for builds).
- `ISingleViewApplicationLifetime` on Android; the MDI frame as the root view.
- Stub audio (silent) and the Windows-only calls behind an interface.
- Import: a file picker for a zip or folder of the player's Mordor install (Android Storage Access Framework), copied into app storage; verify MDATA*.MDR / MORDOR.EXE / WAV / MID by name and size.
- Run in the Android emulator on a tablet profile: town, dungeon, a fight, save, reload.
- Exit: a list of what broke (paths, fonts, dialogs, input), with sizes for the later phases.

## Phase M1 - tablet, landscape (about 1-2 weeks)

The original's 800x600 desktop layout fits a 10-11" tablet in landscape almost unchanged.

- **Dialogs as overlays**: one modal-overlay host inside the root view; every `Window`-based dialog becomes a content panel shown in it (OriginalBox, NamePicker, PasswordBox, Exchange, Hall, Options, Mods, a mod's settings window, Help).
- **Touch input**:
  - tap = click; double-tap = double-click (Use, swap); long-press = right-click (automap re-plot) and tooltips;
  - drag threshold from the touch tap size (about 10 px), not the mouse's 4;
  - an on-screen movement pad (turn left/right, forward, turn round; Shift-step via a hold modifier) over the dungeon view;
  - a compact command bar for keyboard-only commands (Pool, Swap, Search, Pickup/Drop body, Cast, Leave...) - every key in `fn1521` reachable by touch;
  - an optional hardware keyboard works as on desktop.
- **Sizes**: minimum touch target about 40 DIP: the form-drawn windows grow through the existing `FormGrowth` mechanism with a "touch" scale, rather than per-window edits.
- **Audio**: WAV player + MeltySynth MIDI with a bundled free GM SoundFont (or the player's own .sf2).
- **Fonts**: MS Sans Serif / Courier New are not on Android/iOS: ship free metric-compatible stand-ins (e.g. a sans and a monospace with permissive licences) as the defaults; the Options font list reads installed fonts.
- **Mods**: Android loads mods from the app's mods folder; iOS builds the QoL mod in.
- **Saves**: app-private storage; export/import of the save folder as a zip (also the bridge to cloud saves until M3).

## Phase M2 - phone layout (about 2-4 weeks)

A phone cannot hold the MDI desktop. A separate **mobile shell** over the same game flow:

- One full-screen panel at a time, switched by a bottom tab bar: **Dungeon** (view + movement pad + monster strip + message line), **Party**, **Character**, **Items**, **Spells**, **Map**, **Messages**.
- Town services (Store, Guild, Bank, Morgue, Seer, Confinement, Library) as full-screen pages with the same controls stacked vertically.
- Prerequisite refactor: move the game flow out of `CityWindow`/`DungeonWindow` code-behind into controllers both shells drive (input → command, state → view). This is most of the cost, and it also makes the desktop code easier to test.
- Portrait and landscape.

## Built, 2026-11-22: a phone in landscape (browser build, first step of mobile mode)

The desktop layout, fitted to a phone held sideways, with touch working throughout:
- `BrowserZoom`: the game laid out on a page of at least 800x560 and drawn scaled down to a smaller
  screen (a Pixel in landscape: about 0.74); a screen that holds it is drawn at its own size.
- `BrowserDesktop`: a window bigger than the page (Create Character) drawn smaller to fit it whole,
  and dialogs centred over a window as drawn. The title screen's corner buttons show only while it is
  in front.
- `wwwroot/touch.js`: (1) the canvas size put right where Chrome's device emulation reports its
  device-pixel box in CSS pixels (Avalonia laid out at a half or a third of the screen and every tap
  landed elsewhere; a real phone already reports it right, and DevTools' phone view now matches it);
  (2) press and hold half a second for a right click; (3) text a phone keyboard inserts whole
  (`insertText`, which Avalonia 11.2 drops) handed to the game as its characters' key presses.
- `BrowserTouchPad`: big ← ↑ → ↓ buttons in a corner while the dungeon is up, from the first touch on
  (never on a PC without one); each is the arrow key pressed into the game's frame, as typed. ◀▶ moves
  it to the other side.
- Held upright, a note to turn the phone sideways (dismissible).

Not yet: the phone layout (M2 below), a command bar for keyboard-only commands, bigger touch targets
in the game's own windows.

## Built, 2026-11-22: the dungeon's phone screen (browser build)

To the user's mockup of the same day (843x390, a canvas artifact "Phone dungeon mockup"): on a touch
screen held sideways and smaller than 800x560, the dungeon is one screen at the phone's own size in
place of the frame's windows (`DungeonWindow.Phone.cs`, browser only; `BrowserZoom.Native` puts the
page at the screen's size while it is up):
- left: the pad (Shift is sticky: it shifts the next arrow), the party (44-pixel rows; a tap is Alt and
  the member's number), and Items / Spells / Comp. / Stats (Ctrl-i, p, o, s);
- middle: the position line, the view, up to four monster pictures two by two, the monster rows, the
  two hit lines, the square's caption, the chest (a tap on it is o) and Wait for Rescue;
- the automap (a swipe across it is Shift-, or Shift-.; its level bar's buttons and slider hidden)
  over the messages;
- right, under the thumb: buffers 1-10 (Shift and the digit), then Open, Take, Defend, Fight (o t d f).

Presentation only: every button is the game's key, pressed into the dungeon as from the keyboard. The
view, the monster rows, the messages and the automap's drawing are the game's own controls, lent to
this screen and given back to their windows (on the pages, on leaving the screen and before the town
takes the map back); the position line, the hit lines, the captions and the pictures show what the
game's own labels and images show. The automap is given the box's size as its form's
(`AutomapWindow.Phone.cs`), so modAdjustMap's small-form placement centres it on the party. The pages
show the game's own windows at the phone's size, with a Back button to the phone screen. A dungeon
being left never lends anything again.

Added the same day, from the user's first go on it: More (the other dungeon commands, each the
game's key, and the Exit button); each member's order in a fight and the mods' party columns (QoL's
Next, its quest mark) on a second line under the name; the chest at the foot of the middle box; the
messages scrolled sideways; Defend pressing d only with monsters about (otherwise d is Objects &
Spells' Drop, MAINMOD2.BAS:3594-3607). A tap on the small map opens it over the whole screen: a pinch
zooms it (a presentation transform on picPicture, up to six times), one finger pans it zoomed and
otherwise swipes the level, and a tap is the left button's click and then the square's menu
(Cartographer's routes), or answers a waiting pick; a long press is the right button there and on the
small map.

Later the same evening: Characters (the character window and Objects & Spells side by side, closed by
a move made from it), the messages over the whole screen on a double tap (lstMessages_DblClick asks
the phone screen first), the automap's full screen as the level's picture lent to a fitted view, and
a fight's lines each in a place of their own.

## Built, 2026-11-23: the town's phone screen (browser build)

To the user's mockups of the day (the canvas's Town and Store artboards; `CityWindow.Phone.cs`): the
party (`PhonePartyList`, shared with the dungeon) and the messages down the left; the toolbar's two
lines, frmCity's eight pictures (their own images, each its Alt letter's handler) and More along the
top; the character window beside Objects & Spells under them. A building's window, when one is up,
has the screen: the party's names, its title, the gold and Back (its own EXIT) along the top, Items |
Stats beside it (the pack or the character window, lent there in turn), and the building drawn as
large as fits up to 1.6 times. The messages, the character window, Objects & Spells and the building
are the game's own controls, lent and given back; the town's screen gives way to the dungeon's while
the dungeon has the frame. Party Information's drop of one name on another is `DropMemberOn` in town
too.

Not yet: the buildings' insides laid out for the phone (they are the PC's forms, scaled), dragging
from the pack onto a building's Item box by touch (typing the slot number works), the phone held
upright.

## Built, 2026-11-23: the dungeon's second pass, the title screen, an installable app

From the user's first play on a real phone (a Pixel 7 Pro, over adb's wireless debugging and
`adb reverse tcp:47135 tcp:47135`, so the phone's localhost is the PC's server) and the canvas's
"Dungeon, second pass" board:
- The dungeon: the left thumb's column is the party, the buffers with More, and the messages; the
  right thumb's is the automap, whose four quarters are steps north, east, south and west - the
  arrow up for the way the party faces, else Shift and the arrow (the game's own turn and step), so
  the party ends facing the way it went - with a corner button for the map over the whole screen. The
  arrow pad and the Open, Take, Fight and Defend buttons are gone: the engaged picture is Fight, or
  Defend for a member fighting already (f / d); the square's caption is a link to TAKE while the
  square has stairs either way or a chute (UseStairs' three); the chest picture is Open; a monster
  group's picture is its number (the game's aim, TargetGroup), the group aimed at outlined. A double
  tap on a member is the Characters screen, whose header has F5's lines (Progress.NextLevel,
  Progress.Quest).
- The page is never zoomed by the browser (the viewport and `touch-action`), so a pinch is the
  full-screen map's alone.
- NamePicker.TapList (the browser on a touch screen): frmInteract's names as buttons to tap - Load
  Character, Cast on who, Ask to Join - a tap being the list's line and OK; no box to type in.
- On a phone held sideways a dialog smaller than the screen is drawn larger to fill most of it (at
  most 1.6 times), and the title screen as high as the screen, at the left, its corner buttons down
  the right.
- `manifest.json` (display fullscreen, orientation landscape, the game's own icon): Chrome's "Add to
  Home screen" / "Install app" makes it an app that opens full screen and sideways. Full screen chosen
  stays chosen (fullscreen.js): the next touch after a phone has dropped it puts it back and locks
  the screen sideways.

## Built, 2026-11-22: saves in Google Drive (browser build)

The M3 design below, option B, Google Drive first; the browser build only for now (the desktop app
would need a loopback sign-in).
- `Mordor.Core/CloudSaves.cs`: the sync, provider-free over `ICloudStore` (list, read, write with
  labels, delete), tested with an in-memory store (SelfCheckProbe.CloudSaves). The world travels
  whole as `world.zip` in the AutoBackups form (manifest hash checked on every send and every use);
  `lease.txt` names the playing device (renewed every 4 minutes, fresh for 10);
  `snapshot-yyyyMMdd.zip` daily for 7 days, then weekly to 35; `conflict-*.zip` for 30 days. The
  base hash, device id and provider are in the device's settings.ini (`CloudBase`, `CloudDevice`,
  `CloudSaves`). Which way: the side unchanged since the base takes the other's; both changed, the
  player chooses, and the side not chosen is kept as a local automatic backup (and in the cloud as a
  conflict copy). A damaged cloud copy never replaces a device's saves.
- The player's settings travel too (`settings.ini` in the cloud, separately from the world, with its
  own base `CloudSettingsBase`): the Options window's keys and every `[Mod:id]` key, but not the
  device's - the frame's place, mod windows' places (`Window.*`), fonts, the PC's music player
  (`Music`, `SoundCanvas`), the notices shown, the backup schedule and date, the sync's own keys
  (`CloudSaves.Travels`). Both sides changed: this device's win (no question for a setting). The first
  time, merged key by key, the side with more keys set winning where they differ. They are taken
  only at the main menu: in the browser the Drive step comes before the mods start.
- `Mordor.App.Browser`: `GoogleDriveStore` (Drive v3, `appDataFolder`, appProperties as labels),
  `DriveSync` (token, a push a minute and on page hide, status), `wwwroot/gdrive.js` (Google Identity
  Services token pop-up, scope `drive.appdata`, loaded only when Drive is used). The connect sheet
  at the title screen, the status line bottom right, and Options, Saves, Google Drive.
- Google Cloud project: the owner's; OAuth client (web) with `http://localhost:47135` as an origin;
  consent screen in Testing (test users only). Public release: production status, a hosted origin,
  homepage and privacy policy, domain verification.
- Adding iCloud (CloudKit JS, $99/year developer membership, no file history), Dropbox or OneDrive is
  another `ICloudStore`.

## Phase M3 - cloud saves

### What a "save" is

The saves folder is a whole **world**, shared by every character in it, as in the original's multi-user design:

| File | Size today | Kind |
|---|---|---|
| `dungeon.json` | ~650 KB | world: every level's rooms, bodies, chests |
| `automap.json` | ~70 KB | world: the shared map |
| `library.json`, `store.json`, `records.json`, `confinement.json`, `guildmasters.json`, `MDATA9.MDR`, `roster.json` | small | world |
| `<name>.json` | ~10-15 KB each | one per character |
| `party-<leader>.json` | tiny | party lists |
| `settings.ini`, `mods.log` | tiny | this device's settings (do not sync `mods.log`) |

About 0.9 MB in all, roughly 100-150 KB gzipped. Writes happen on every area change and on quit.

### The hard part: two devices, one world

Character files and the world files change together, and the original never merged two copies of a world. So sync should not try to merge:

- **One active device at a time.** Starting the game "checks out" the world (a lease with device name and time). Another device that starts sees "This world is open on HOME-PC since 21:04 - Wait / Take over / Play offline".
- **Take over** keeps the other device's last upload as the truth, and saves the local unsynced copy as a dated conflict copy (never deletes).
- **Every upload is versioned** (keep the last N snapshots), so any bad sync can be rolled back from a "Restore an earlier save" list.
- **Upload points**: on quit, on returning to town, and every few minutes of play if changed; **download** at start (and before taking over).
- **Offline** play is allowed; it uploads next time, with the same conflict rule.

### Where cloud saves could live

| Option | Cross-platform (PC, Android, iOS) | Backend to run | Cost | Notes |
|---|---|---|---|---|
| **A. A synced folder** (OneDrive / Dropbox / Google Drive desktop folder, iCloud Drive) chosen as the save folder | PC only, practically; mobile file providers don't keep a live folder in sync | None | Free | Works on desktop today with one setting (the port already supports `MORDOR_SAVES`). Risk: the sync client can write a conflict copy mid-session. Needs the lease file to be safe. |
| **B. The player's own cloud drive through its API** (OneDrive/Graph, Google Drive, Dropbox) | Yes | None (OAuth app registration only) | Free | Saves stay in the player's account; we hold no data. One provider to start (OneDrive fits a Windows user; Google Drive fits Android). OAuth sign-in on each device. |
| **C. Platform game services**: Google Play Games Saved Games, Apple GameKit/iCloud | No: Android-only or Apple-only | None | Free | Built for this (snapshots, conflict callbacks), but each locks the save to one ecosystem and neither reaches the PC. Requires store distribution. |
| **D. Our own small backend**: Supabase (Postgres + Storage + Auth), Firebase (Firestore/Storage + Auth), or Cloudflare (Workers + R2 + D1) | Yes | Yes (small) | Free tier covers personal use; pennies beyond | Full control: leases, versions, a "shared world" with friends later. But we would hold user data and run a service: accounts, security, backups. |

**Recommendation:**
1. **Now (desktop):** option A as a "Save folder" setting with a lease file and conflict detection - a few days, no services.
2. **With mobile:** option **B with one provider** (OneDrive or Google Drive, your choice) implementing the lease/versions above in a hidden app folder of the player's own drive. No backend, no data held by us, works on PC, Android and iOS.
3. **Only if you want shared worlds between different players** (the original's multi-user idea): option D, since leases and permissions between people need a server.

## Licensing and distribution (before anything public)

- Private use (sideloaded APK, your own iPad via a free/paid Apple developer account): fine as the repo stands.
- Public store release or public repo: the images and help are no longer in the build (extracted from the player's copy at first run, docs/GAME_FILES.md); still to do: a fresh git history without the old Assets, a decision on `decompiled*/`, and the rights to Mordor's name.
- iOS: no mods at runtime (built-in QoL only); Apple review rules on emulator-like apps don't apply (it's a native app), but the "bring your own game files" step must be clear.

## Open decisions for you

1. Tablet-only first (M0-M1), or go straight to phone (M2)?
2. Android first (recommended: faster builds, sideloading) or iOS?
3. Cloud provider for option B: OneDrive or Google Drive?
4. Is a desktop "Save folder" setting (option A) wanted now as a stopgap?
