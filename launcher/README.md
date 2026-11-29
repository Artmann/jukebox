# Jukebox Launcher

Cross-platform tray-icon launcher for Jukebox. .NET 9 + Avalonia 11.

## Build

```sh
dotnet restore launcher/Launcher.sln
dotnet build   launcher/Launcher.sln -c Release
```

## Run

```sh
dotnet run --project launcher/Launcher
```

No main window appears — look for the tray / menu-bar icon. Right-click it for the About entry.

## Test

```sh
dotnet test launcher/Launcher.sln
```

UI tests use `Avalonia.Headless.XUnit` so they run without a display on all three OSes in CI. Service collaborators are mocked with `Moq` and wired through `App.ConfigureServices` from `TestAppBuilder`.

Tests live in the sibling `Launcher.Tests/` project. This is the standard .NET convention; at project granularity it satisfies the repo's "tests next to implementation" guideline.

### Finding elements in UI tests

Elements that tests need to interact with are tagged in AXAML with `AutomationProperties.AutomationId="..."` — the cross-platform UI Automation equivalent of `data-testid`. The `UiQueries` helper in the test project exposes `window.GetByTestId<TextBlock>("about-version")` and `QueryByTestId<T>` (nullable) so tests read like Testing Library:

```csharp
Assert.Equal("Version 1.2.3", window.GetByTestId<TextBlock>("about-version").Text);
window.GetByTestId<Button>("about-close").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
```

When adding test-targeted elements, set an `AutomationId` rather than `x:Name`. Automation IDs must be unique within a window — `GetByTestId` throws an actionable error if zero or multiple matches are found.

## Versioning

The version is injected at build time from the repo root `package.json`. There is no separate version file to update for the launcher.

## Autostart

The launcher registers itself to start on login the first time it runs (idempotent):

- **Windows** — `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`
- **macOS** — `~/Library/LaunchAgents/com.jukebox.launcher.plist`
- **Linux** — `~/.config/autostart/jukebox-launcher.desktop`

## Running the server

The launcher keeps its files in `%LOCALAPPDATA%\Jukebox` on Windows, `~/Library/Application Support/Jukebox` on macOS and `~/.local/share/Jukebox` on Linux. The server itself is installed under `server/`, and logs go to `logs/launcher.log` and `logs/server.log`.

Only one launcher runs per user. A second launch, for example a manual one while the autostarted copy is running, signals the first to open its About window and then exits.

The server is started with `PORT=1990` and `JUKEBOX_EXIT_ON_STDIN_CLOSE=1`. It reports as running only once it answers HTTP on that port. If it doesn't answer within 2 minutes it is killed and marked as failed. Crashes restart it with backoff, and five crashes within two minutes stop it. The tray's Restart server item recovers from any failed state.

To stop the server, the launcher closes its stdin, which the server treats as a shutdown request, and also sends SIGTERM on macOS and Linux. After 5 seconds it kills the server. On Windows the server runs inside a job object, so it dies with the launcher even if the launcher crashes.

## Dependency injection

Services are registered in `Program.ConfigureServices` and resolved through `App.Services` (a `Microsoft.Extensions.DependencyInjection` container). Add new services there; in tests, swap implementations by overriding `TestAppBuilder.BuildAvaloniaApp`.

## Packaging and releases

Releases are cut by release-please. When it publishes a release (tagged `jukebox-media-server-vX.Y.Z`), `.github/workflows/release-launcher.yml` builds the launcher on Windows, macOS and Linux and packages it with [Velopack](https://github.com/velopack/velopack). The package id is `JukeboxLauncher` and the version is the one in the root `package.json`. The launcher's files go on the same GitHub release as the server archives.

Each OS has its own Velopack channel, named after its runtime identifier: `win-x64`, `osx-arm64` and `linux-x64`. The launcher's `UpdateManager` has to ask for the same channel. The names are deliberately not Velopack's defaults (`win`, `osx`, `linux`), because for a default channel vpk leaves the channel out of the package file name, and all three OSes would then upload the same `JukeboxLauncher-X.Y.Z-full.nupkg` to one release.

For each channel the release gets:

- an installer: `JukeboxLauncher-win-x64-Setup.exe`, `JukeboxLauncher-osx-arm64-Setup.pkg` or `JukeboxLauncher-linux-x64.AppImage`
- a portable zip on Windows and macOS: `JukeboxLauncher-<channel>-Portable.zip`
- the full package `JukeboxLauncher-X.Y.Z-<channel>-full.nupkg`, and a delta package `JukeboxLauncher-X.Y.Z-<channel>-delta.nupkg` when a previous release exists for the channel
- the update feed `releases.<channel>.json`, plus the legacy `RELEASES-<channel>` file

Velopack's `GithubSource`, pointed at this repository, reads `releases.<channel>.json` from each release to find updates. The workflow downloads the previous release of the channel first, so `vpk pack` can build a delta against it, and then merges the new files into the existing release with `vpk upload github --merge`.

On Windows, `Setup.exe` installs per user into `%LocalAppData%\JukeboxLauncher` without asking for admin rights, and adds a Start menu shortcut.

On macOS, the app is `JukeboxLauncher.app` with bundle id `com.jukebox.launcher`. Its `Info.plist` lives in `launcher/Launcher/Info.plist` and sets `LSUIElement`, so the launcher has no Dock icon. vpk copies that file verbatim, so the workflow stamps the version into a copy of it, and any new key has to be added there. The workflow builds the `.icns` icon from `Assets/tray-icon.png`.

On Linux, the launcher ships as an AppImage.

The release also still carries the old bare archives, `jukebox-launcher-windows-x64.zip`, `jukebox-launcher-darwin-arm64.tar.gz` and `jukebox-launcher-linux-x64.tar.gz`. Launchers from before Velopack have no updater, so their users need these to move over by hand. They will be dropped after one more release.

The server archives on the release are listed in a `SHA256SUMS` file, in the usual `sha256sum` format. The launcher downloads it and refuses a server archive whose hash doesn't match.

### Unsigned builds

The launcher isn't code signed or notarized yet, so both Windows and macOS warn on first launch.

On macOS, Gatekeeper blocks the first launch. Right-click the app in Finder and choose Open, then confirm. You can also clear the quarantine flag from a terminal:

```sh
xattr -dr com.apple.quarantine /Applications/JukeboxLauncher.app
```

On Windows, SmartScreen shows a "Windows protected your PC" warning when you run the installer. Choose "More info" and then "Run anyway".

The macOS pack step in the workflow has a commented placeholder showing where the signing and notarization options go once there is a Developer ID certificate.
