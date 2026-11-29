# Launcher improvements

The launcher (`launcher/`, .NET 9 + Avalonia 11) is a tray app that installs
the server from GitHub releases, keeps it running, and registers itself to
start at login. The engine room is in decent shape: the process supervisor
has crash backoff and a give-up threshold, updates are staged in `.download`
and `.new` and swapped in atomically, and there are headless UI tests. What's
thin is everything around it. The tray menu has two items (About, Quit). Once
the server is running, the user can't open it, see that it's running, or do
anything about it when it isn't.

This document lists what exists, what's broken, and what's missing, then
proposes a phased plan.

## What's there today

- Tray icon with "About Jukebox" and "Quit".
- About window showing launcher version, installed and latest server version,
  update status, and server process state.
- Autostart registration on every launch (Run key, LaunchAgent plist, XDG
  autostart). Enable only; `Disable()` is never called.
- One update check at launch. Downloads the platform archive from the latest
  `jukebox-media-server-v*` release, stops the server, swaps the directory,
  and starts it again.
- Server supervision: starts the server, appends stdout/stderr to
  `logs/server.log` (rotated at 5 MB), restarts on crash with 1–30 s backoff,
  gives up after 5 crashes in 2 minutes, and kills an orphan from a previous
  launch using a PID file.
- Release workflow publishing single-file binaries as `.zip`/`.tar.gz`.

## Problems found

These are bugs or gaps in what already exists, ordered by impact.

1. There's no single-instance guard. If the user double-clicks the launcher
   while the autostarted copy is running, the second copy reads the PID file,
   kills the first copy's server as an "orphan", and starts its own. The first
   copy's supervisor sees a crash and restarts, and the two fight over port
   1990 until one hits the crash threshold. There are also two tray icons.
2. "Running" means "the process spawned", not "the server is serving". A port
   conflict or a boot crash shows "Server running" for a moment and then
   becomes a crash loop with a generic message.
3. On Windows the server is always hard-killed (`TrySignalTerminate` returns
   false), so it never gets a graceful shutdown. If the launcher itself
   crashes, the server is orphaned until the next launch.
4. Launcher errors go nowhere. Every failure is `Console.Error.WriteLine`, and
   in a `WinExe` there is no console. When the update fails or autostart can't
   be written, nobody will ever know.
5. After the server reaches `Failed`, the only recovery is "restart the
   launcher". There's no retry button.
6. Updates only happen at launch. A launcher that runs for weeks never updates
   the server. When an update does run, it restarts the server even if someone
   is in the middle of a movie.
7. Downloads aren't verified. No checksum, so a truncated-but-complete-length
   or tampered archive gets installed.
8. The previous version is deleted right after a successful swap. If the new
   version crash-loops, the user is stuck on a broken server (this already
   happened with 0.5.2).
9. Autostart can't be turned off from the app, and it's re-enabled on every
   launch. It also points at wherever the user happened to unzip the exe (often
   `Downloads`), and nothing cleans it up if they delete that file.
10. The launcher never updates itself. Users are stuck on whatever launcher
    build they first downloaded.
11. Distribution is a bare executable in an archive. On macOS that means no
    `.app` bundle, no `LSUIElement`, no signing or notarization, so Gatekeeper
    blocks it and it may show a Dock icon. On Windows it's unsigned, so
    SmartScreen warns, and there's no Start menu entry or uninstaller.

## Plan

Five phases. Each is shippable on its own; phase 1 should go first because it
fixes real bugs.

### Phase 1: Robustness

1. Single instance. Take a named lock at startup (a named `Mutex` on Windows, a
   `flock`'d lock file under the data directory on macOS/Linux). A second
   launch sends "show" over a local named pipe to the running instance, which
   opens the status window, then exits.
2. Health check. After spawning, poll `http://127.0.0.1:{port}/` until it
   answers. Stay in `Starting` until then. Before spawning, check whether the
   port is already bound and fail fast with a specific message.
3. Graceful stop and lifetime binding. Redirect the server's stdin and have the
   server exit cleanly when stdin closes (small server change). Stop becomes:
   close stdin, wait the grace period, then kill. On Windows, also put the
   server in a Job Object with `KILL_ON_JOB_CLOSE` so it can't outlive a crashed
   launcher.
4. Launcher log. Replace `Console.Error` with a logger writing to
   `logs/launcher.log` with the same rotation as `server.log`.
5. Retry from `Failed`. Expose `RestartAsync` on the process manager and wire
   it to the tray and status window.
6. Handle OS logoff/shutdown so the server stops gracefully instead of being
   killed with the session.

Error messages:

- Port in use: "Jukebox couldn't start because port 1990 is already in use by
  another program. Close that program, or change the port in Settings, then
  click Restart server."
- Health check timeout (60 s): "The server started but isn't responding. Check
  the log for details, then click Restart server."
- Second instance (shown only if the pipe fails): "Jukebox is already running.
  Look for its icon in the system tray."

### Phase 2: Tray and status window

The tray menu becomes:

```
● Jukebox is running            (disabled, reflects state)
Open Jukebox                    (default action; left-click on Windows)
Copy address for other devices
─────────
Restart server
Check for updates
Open logs folder
─────────
Start Jukebox at login   ✓
About Jukebox
Quit Jukebox
```

- Tray icon variants for running, starting/updating, and error, plus a tooltip
  with the current status. Use a template (monochrome) icon on macOS and ship
  16/24/32/48 px sizes in the `.ico`.
- Replace the About window with a status window: state with a clear next step
  when something is wrong, local URL, LAN URLs with a QR code for phones and
  TVs, versions, last update check, and buttons for Open, Restart, Check for
  updates, and Open logs.
- Native notifications for first install finished ("Jukebox is ready" with an
  Open action), update installed, and server failed.
- First run opens Jukebox in the browser once the health check passes, so a new
  user isn't left staring at nothing.

### Phase 3: Updates

1. Check every 6 hours and on demand from the menu, not just at launch.
2. Don't restart during playback. Add a server endpoint that reports active
   streams. If anything is playing, download and stage the update and apply it
   once the server has been idle for 10 minutes.
3. Verify downloads. The release workflow publishes `SHA256SUMS`, and the
   updater refuses archives that don't match.
4. Keep the previous version as `server.previous`. If the new version fails the
   health check or crash-loops within 5 minutes of an update, roll back
   automatically, remember the bad version, and skip it until a newer one
   ships.
5. Launcher self-update with Velopack: call `VelopackApp.Build().Run()` at the
   top of `Program.Main`, check with `UpdateManager` pointed at a
   `GithubSource` for this repo on the same 6-hour schedule, and apply on quit
   or when the user clicks "Restart to update". Velopack also gives us delta
   updates and the installers in phase 4. Because it updates from release
   assets, phase 4's packaging has to land before self-update can ship, so do
   both in one go.

   Error message when a launcher update fails: "Jukebox couldn't update
   itself to {version}. It will keep running the current version and try
   again later."

Error messages:

- Checksum mismatch: "The downloaded update for {version} was damaged and
  wasn't installed. Jukebox will try again in 6 hours, or you can click Check
  for updates."
- Rolled back: "Jukebox {version} wouldn't start, so we went back to
  {previous}. We'll skip {version} until a fix is released."
- Offline: "Couldn't check for updates because GitHub is unreachable. We'll try
  again in 6 hours."

### Phase 4: Distribution

Velopack (`vpk pack`) produces the installers, run from the release workflow.
Code signing is deferred: builds ship unsigned for now.

- Windows: Velopack `Setup.exe`, installed per-user under `%LOCALAPPDATA%`, with
  a Start menu shortcut and an Add/Remove Programs entry whose uninstall hook
  removes the autostart entry. SmartScreen will warn ("More info → Run
  anyway") until we sign.
- macOS: a real `JukeboxLauncher.app` bundle with `LSUIElement=true` and a
  template tray icon, packaged by Velopack. Unsigned, so the first launch needs
  right-click → Open (or `xattr -dr com.apple.quarantine`). The release notes
  and README must say so. Autostart keeps the LaunchAgent, pointing into the
  installed bundle.
- Linux: Velopack AppImage plus a `.desktop` file and icon.
- Autostart always points at the installed location, so it stays valid.
- Signing later: an Apple Developer account is available, so macOS signing and
  notarization can be added to the workflow without changing the packaging.

### Phase 5: Settings

A small settings file (`launcher-settings.json`) and a Settings tab in the
status window:

- Start at login (on by default, respected instead of re-enabled every launch).
- Server port, passed to the server as `PORT`.
- Automatic updates on/off.

## Server changes needed

- Exit gracefully when stdin closes (phase 1).
- An endpoint reporting whether anything is playing (phase 3).

## Testing

Keep the existing pattern: headless Avalonia tests for UI, fakes for
`IProcessFactory`, temp directories for installs. New areas to cover are the
single-instance handoff, health-check state transitions, rollback, deferred
updates while playing, checksum rejection, and settings persistence.

## Decisions

- Velopack for the installers and launcher self-update.
- No code signing for now. An Apple Developer account exists, so macOS signing
  can be added later.

## Open questions

- Should the launcher own the port setting, or should the server's own config
  file be the source of truth? Recommendation: the launcher owns it and passes
  `PORT`, since it needs the port for the health check and the Open action
  anyway.
