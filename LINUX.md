# LuaTools on Linux

## Arch Linux

The source package draft is in `packaging/aur`. It builds the app and pinned depot helper, installs the .NET 8 runtime and Linux desktop libraries, and adds a `luatools-linux` desktop launcher. Git is only required to build the package; Podman is not installed as an app dependency. To build and install it locally on Arch:

```sh
cd packaging/aur
makepkg -si
luatools-linux
```

The AUR entry has not been published yet, so `yay -S luatools-linux-git` will not install this project. Steam itself is optional at package-install time. The package installer does not edit Steam as root.

The full Avalonia client is in `src/LuaToolsGui`. It keeps the Windows client's pages for Home, Add, Manage, Builds, Depots, Mode, Fixes, Downloads, Plugin and Settings, including the download queue, build switching, fixes catalog, and translations. `src/LuaToolsLinux` remains a smaller native client and test harness.

## Build and run

Install the .NET 8 SDK. The full client uses native Steam, `xdg-open`, `fontconfig` (`fc-cache`), and a clipboard provider (`wl-copy` or `xclip`). Wine is needed only for Windows helper programs such as Steamless and SteamAutoCrack. The depot download helper is built from source with a .NET SDK version 9 or newer:

```sh
dotnet build src/LuaToolsGui -c Release
bash scripts/build-linux-depot-helper.sh
dotnet run --project src/LuaToolsGui -c Release
```

To package a self-contained Linux folder, build the depot helper first, then run:

```sh
dotnet publish src/LuaToolsGui -c Release -r linux-x64 --self-contained true -o publish/linux-x64
```

The depot helper script pins the upstream DepotDownloaderMod commit and places its Linux executable in `src/LuaToolsGui/tools/depotdownloader`. This folder is copied into the published client. An existing helper is reused. A fresh build requires a .NET SDK version 9 or newer, `git`, and network access. The Arch PKGBUILD uses the .NET 10 SDK to build the helper and .NET 8 runtime for the app.

On a new fontconfig cache, the client runs `fc-cache` before opening the UI. This avoids a first-launch native crash observed on Arch Linux when fontconfig builds its cache inside the Avalonia process.

## Linux integration

The standalone `--overlay-service` process inserts contextual controls on each game's Steam Store page. It lists games tracked by Steam and Lua files imported by LuaTools. Steam manifests supply download progress and indicate whether Steam reports a complete install. A completed install does not verify a successful launch. A Store source import saves Lua and depot metadata. Choose **Install in Steam** when you want to request a game install. For an unpinned selection it can also open the standard Steam install dialog. The overlay reports that a download started when it observes Steam download or staging progress. Expand **Game details** to compare installed and pinned manifest IDs. The cache check reads the manifest metadata and verifies both IDs. It checks the pinned manifest when a pin exists and the installed manifest when there is no active pin. Fix history comes from local revert journals. The Library and Play links hand off to Steam; a Workshop link opens the game's official Steam Community workshop page. The Versions and Library panels directly open the existing desktop save-backup manager,
using the selected game's Steam App ID and falling back to its tracked name.
A preview must find eligible saves before the dialog enables backup. Ludusavi
handles local backups, restores and optional user-configured cloud sync; LuaTools never forces
a restore, overwrites a cloud version, or silently uploads saves. These links do not install Workshop content or configure cloud syncing. To import a local manifest, select **Add files** and choose a file named `depot_manifest.manifest` with the matching numeric IDs. LuaTools checks the manifest metadata before writing it to Steam’s cache and reports the outcome in the panel. The same picker imports an App ID named Lua file or a ZIP bundle with Lua and depot manifests. It uses the desktop app’s build and auto update rules. For Lua replacements from a file or ZIP bundle, review the changes and confirm in the overlay. Backups are stored under `$XDG_CONFIG_HOME/LuaToolsGui/lua-backups/<appid>/`, or under `~/.config` when `XDG_CONFIG_HOME` is unset. The overlay automatically schedules eligible manifest recovery for games with imported Lua. It copies a valid local legacy manifest first. If Steam records the same depot version as installed, it fetches the missing manifest using your saved lua.tools session. Refreshing the session and retrying temporary errors happen in the background.

Open **Fixes** on a game's Steam Store page to load its online catalog. Sign in
to LuaTools and finish installing the game before selecting **Download & apply
fix**. After confirmation, LuaTools opens the desktop app if needed and sends
the selected fix to its download queue. Follow the job in **Downloads**. To undo
an installed fix, close the game and choose **Revert fix** in the same tab.
LuaTools restores the recorded originals and removes files created by the fix.

The standalone service opens the Steam links through the desktop URL handler. **Downloads** opens Steam’s native queue for pause and resume. Use **Settings → Sign in** to complete lua.tools sign-in in your browser. Both interfaces use the saved session. The Steam Store page issues requests only through the overlay’s own browser context. It does not load Avalonia, serve the desktop app's HTTP backend, or depend on the desktop app being open. The Arch recipe installs an XDG autostart entry that briefly activates a systemd user path unit watching native Steam's PID file. The overlay starts during Steam startup and exits after Steam has been absent for 10 seconds, allowing short client re-execs. Launching the app once activates the watcher immediately; the Settings switch controls activation. The watcher uses the existing systemd user manager, not a permanent LuaTools process. The manual --overlay-service command remains available for development. Steam's Chromium debugging endpoint must be available. The watcher requires systemd and the native Steam PID-file location (~/.steam/steam.pid); Flatpak and nonstandard installations have not been validated. Fix application and cloud-save handling still use the desktop app where supported.

Selecting a saved build updates the Lua selection. When Steam has different
files installed, Store and Library show the mismatch and the Depots tab lists
both manifest IDs. The desktop **Builds → Download depots** tool downloads
the selected version's files into a separate folder. The picker shows each
manifest and defaults to a build-specific folder for numbered builds. SteamDB
history is a reference for public builds. Downloads use the saved Lua version
with its depot manifests. `--doctor-app <appid>` shows the installed and selected
manifest IDs.

The **Mode** screen detects independently installed upstream SLSsteam on native
Linux Steam. It supports the upstream home launcher and Arch package. Use the
[upstream setup guide](https://github.com/AceSLS/SLSsteam/wiki/Installation)
for installation and updates. Existing modules and configuration stay where
they are. If upgrading from a LuaTools-managed Moon install, switch to the
upstream launcher before using the SLSsteam API.

LuaTools reads upstream `API` and `ManifestIds` for install routing. Its Lua
import settings and saved builds apply to files managed by LuaTools. A pinned
build needs an active upstream API and matching `ManifestIds` to use the Steam
install button. If those checks fail, **Builds → Download depots** remains the
path for getting the selected version in a separate folder. The
[live verification record](tasks/todo.md#verification-on-12-december-2026)
records coverage under earlier integrations.

The Game data editor displays Steam’s local achievement, stat and playtime data.
When a CloudRedirect cache exists for the current account and game, LuaTools
keeps those fields read-only. Automatic CloudRedirect deployment and achievement
sync remain unverified on Linux.

The Plugin page installs the store overlay into the user's Linux config directory and enables Steam's Chromium debugging port. Enabling Steam browser debugging for the first time can require a Steam restart.

## Standalone Steam overlay setup

The packaged overlay starts when native Steam starts, after the session watcher has been activated. Initial browser setup is still required. Restart Steam after the first install, then open a **game Store page** and find the inline LuaTools section above the purchase area. There is no bottom-right popup. For manual troubleshooting, `luatools-linux --setup-overlay` and `luatools-linux --doctor` are available. The Library also shows a selected-game panel in recognized
Steam loopback Library detail views, with Install, Manage, Fixes, Downloads and
Workshop actions. It does not replace Steam's native Library controls or touch the
Shift+Tab in-game overlay. On the current Steam client the Library details DOM
lives in the main Steam window, whose target URL is `about:blank`; the panel
checks its actual `steamloopback.host/index.html` frame. It requires Steam's
selected-app tracker to match the one visible game hero before showing actions.
The Library panel was observed live on the Bodycam details page. Other Steam
versions and Library layouts still need validation. No React or SteamClient
internals are modified. The Store controls and desktop app share settings,
Steam files, and saved Lua builds. They still have separate in-flight download queues.

## Overlay and desktop coverage

| Workflow | Steam overlay | Desktop app |
| --- | --- | --- |
| Game Store page, source lookup, online manifest import and local Lua/ZIP import | Inline controls per game. Manifest-only bundles report the saved manifests. | Available |
| Sync missing manifests for Steam-recorded installed depots | Available | Available |
| Steam Library, Install and Play | Install and Play hand off to Steam. Active Steam installs link to Steam Downloads. | Steam client actions where offered |
| Fixes catalog and patch application | On-demand catalog; confirmed actions enter the desktop scheduler and install journal | Available where supported |
| Revert a locally recorded fix | Available | Available |
| Switch saved versions and presets | Available under Versions | Available |
| Version and DNS settings | Shared from desktop settings | Available |
| lua.tools browser sign-in | Available under Account | Available |
| Steam download queue | Opens Steam Downloads | Steam manages its own queue |
| LuaTools download queue and full integration setup | Per-game manifest queue only; full queue not yet shared | Available |
| Steam Workshop and save-backup tools | Workshop browsing link; desktop save-backup link | Save-backup tools available in Settings |
| CloudRedirect on Linux | Unavailable | Hidden on Linux |

## Tested behavior

The full GUI navigation smoke test opens every main page. The test suite covers the full client's model and service logic, including key sync. On this machine, a saved session authenticated against `lua.tools`, the Luie source downloaded `2406770.lua`, and the Lua imported successfully into an isolated Steam fixture. The GUI opened the Bodycam detail view through `luatools://game/2406770`. Plugin installation was also tested in isolated config. These probes did not alter the user's Steam files.

In one earlier local session, Steam displayed Bodycam (2406770) and started a native download. That observation did not establish a completed download or successful launch. The old duplicate depot folder in Downloads was later moved to Trash at the user's request; it should not be treated as a current install test. The public Fixes API returned Bodycam's manifest and fix slots, but authenticated fix application remains untested. Other source providers and interactive Discord OAuth also need live validation. CloudRedirect is currently hidden on Linux. Portable installs use the release updater. An unpacked development folder has no in-place update path.

## Rootless install (Steam Deck and immutable Linux)

On SteamOS and other systems where `pacman` is read-only, do not alter the
system keyring or disable the read-only root filesystem. Download the tagged
**linux-x64** release archive and adjacent `.sha256` file into the same
directory, then run `bash scripts/install-portable.sh /path/to/archive.tar.gz`
from this repository. After the first tagged release, download its
`install-portable.sh` asset and run `bash install-portable.sh --latest` to fetch
the stable archive and checksum without a checkout. A checksum is required
for both paths. The self-contained app still needs system ICU and desktop
libraries such as fontconfig and X11. The installer creates a
desktop launcher and a user-level systemd Steam session watcher without root.
The watcher uses the two `luatools-steam-session` units under
`$XDG_CONFIG_HOME/systemd/user` (normally `~/.config/systemd/user`).
**Settings → Startup** controls the overlay on both portable and Arch installs.
Upgrading keeps a disabled overlay off. If you customized the launcher,
desktop entry or units, the installer stops before replacing them.
Run `~/.local/bin/luatools-linux --doctor`, then
`~/.local/bin/luatools-linux --setup-overlay`. Use `luatools-linux --doctor-app <appid>` to see one app’s import, Steam install, and depot cache status. Set up native Steam separately. SLSsteam is optional. SteamOS runtime compatibility is pending
verification. To remove the portable client and startup units, run
`bash scripts/install-portable.sh --uninstall`. This deliberately preserves
your game files, Lua imports and application settings. AUR-managed installs
must be removed through pacman, not this portable cleanup command.

## Stable and beta release channels

Settings → Application updates → Release channel chooses `Stable` (default)
or `Beta`. Stable checks only GitHub's latest non-prerelease. Beta examines
the newest published stable/prerelease versions and uses the existing
SHA-256-verified rootless updater where installed. Package-manager-owned
builds are never overwritten. Beta builds are opt-in and can be less stable.

## Distribution, CI and releases

On relevant pushes to `main`, `linux-distro-smoke.yml` runs the browser-overlay Node
tests and shell syntax checks in Ubuntu, Fedora and Arch containers. These are
**distribution compatibility smoke checks**, not Steam Deck validation or an
end-to-end Steam download test. A physical Steam session is still required to
validate SLSsteam, store embedding, downloads, game launch and uninstallation.

The `linux-release.yml` workflow packages a full, self-contained **linux-x64**
tarball including the pinned native depot helper. The installer tests run against that archive before publication. Manual dispatch publishes CI
artifacts only. A version tag such as `v1.1.4` publishes to GitHub
Releases with versioned and stable-download archive names, SHA-256 files and
the standalone installer. Prerelease tags use a GitHub prerelease. The workflow
does not verify a tag signature, and no public release has been published yet.
The tarball alone does not install systemd units or desktop launchers. Use
the rootless install script above to configure those per-user integrations,
or install the Arch package for system integration. The GitHub release workflow does not publish the AUR. Portable installs made through
`install-portable.sh` automatically check GitHub release metadata, stage
new archives after SHA-256 verification, and hand them to the rootless installer on
exit. AUR builds remain owned by pacman. No in-place updates are made to Steam files.
ARM64 remains a desktop-only experimental preview until the native helper
and Steam integration are validated.

## Troubleshooting

Run `luatools-linux --doctor` before changing Steam files. It reports the detected Steam root, whether Steam is running, whether the optional SLSsteam launcher and module exist, whether a known integration module is loaded into a running Steam process, and whether Steam browser debugging is reachable for the standalone overlay. It does **not** prove that the account can install a game.

- **Game appears in Manage but not Steam:** Manage lists files imported by LuaTools. Check the import result and Steam path in Settings. Open the game in Steam to check whether an install is available.
- **No Steam overlay button:** run `luatools-linux --doctor`. If browser debugging is unavailable, the standalone overlay cannot connect to Steam's Store page.
- **Steam says "No licenses":** the Steam client refused a game install for the signed-in Steam account. A LuaTools sign-in gives access to LuaTools sources. Lua and manifest imports finish in LuaTools. If you already have a standalone copy, Steam supports adding its launcher through **Games → Add a Non-Steam Game to My Library**.
- **`makepkg -si` did not include a change:** commit the change first. The package recipe builds the checkout's committed HEAD, not uncommitted files.
- **Helper build says the SDK is too old:** install a .NET SDK version 9 or newer; the Arch package uses SDK 10. The GUI itself targets .NET 8.
- **Pause/Resume is missing:** only supported depot jobs can pause; other download types use Cancel. The controls are on Downloads.

## Checks

```sh
dotnet test tests/LuaToolsGui.Tests -c Release
dotnet run --project tests/LuaToolsLinux.Tests -c Release
dotnet run --project src/LuaToolsGui -c Release -- --doctor
dotnet run --project src/LuaToolsGui -c Release -- --smoke-test
dotnet run --project src/LuaToolsLinux -c Release -- --smoke-test --app-id 2406770
```

The GUI smoke test needs a desktop or Xvfb. The smaller client's app-specific smoke check reports installed Lua and game-folder status independently. It does not modify Steam.

Discord: https://discord.gg/luatools

## Windows game-data parity (offline Linux editor)

Manage → select a game → **Achievements, stats & playtime** opens the
corresponding Steam account's cached achievement/stat schema and local
playtime. These operations reuse the Windows LuaTools file readers/writers,
and require Steam to be fully closed before any write; Steam rewrites files
from memory when running. The original local files are backed up once as
`.bak`. Protected stats, invalid values and incremental-only decreases are
rejected. If a game has no cached schema, achievement/stat editing is
unavailable. Steam may resynchronize these values on next login. This is
not a port of Windows' live SAM SteamClient helper, which is Windows-only.

CloudRedirect-managed games are deliberately read-only for achievements, stats and
playtime in this Linux parity editor. Its sync format and multi-file transaction
cannot be safely verified through the Windows-only live helper.

Fix downloads from the Steam Store go through the desktop download queue;
its Denuvo fix job downloads **and then applies** the patch through the
existing journal-backed install routine. A confirmed manifest job likewise
imports its manifest rather than only downloading it.
