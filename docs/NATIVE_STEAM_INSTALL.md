# Steam native Install: integration contract and diagnosis

This document records the actual engineering boundary for LuaToolsLinux's **SLSsteam-based**
Steam integration. **No LuaMoon is required or installed by this project.**

## Why a game can be in Steam's Library but its Install dialog shows 0 B

A Library registration is not a depot download plan. Upstream AceSLS/SLSsteam
registers games through `AdditionalApps`, but its own configuration describes
a crucial limitation: unowned apps do not receive depots from
`CUserAppManager::BuildDepotDependency`. That call can produce zero depots even
when the game appears in the Library and its Lua has valid keys.

The Steam client also selects depots according to platform/Proton, architecture,
language, DLC relationships and package membership. After selection it must be
able to request manifests and authorize the content. A reported content-log
`failed to update ownership ticket (Access Denied)` is a distinct access
failure, not evidence that LuaTools did or did not import the metadata.

A Steam install dialog showing **0 B** means Steam currently has no effective
downloadable depot plan. A depot's publicly declared 43 GiB size is metadata:
it does **not** mean the Steam client accepted it.

## Layers (what each component actually does)

| Layer | LuaToolsLinux | Upstream SLSsteam | Other runtime implementations |
| --- | --- | --- | --- |
| Steam Library app registration | Owns marked `AdditionalApps` entries and cleans only those on removal | Reads `AdditionalApps` into client subscription enumeration | Also registers apps |
| Depot declarations / decryption keys | Synchronizes active keyed Lua depots to `AdditionalDepots` and `DecryptionKeys` for the installed SLSsteam plugin | Base SLSsteam does not turn the app into a complete download plan | Extended runtime hooks may inject package-0 app IDs **and** depot IDs |
| Manifest version selection | Synchronizes active `ManifestIds`; leaves commented pins unpinned | Supports manifest overrides for depots already selected | Extended runtimes may provision appinfo, local manifests and request codes |
| Steam Install button | Invokes the existing Steam/native SLSsteam request; reads actual Steam appmanifests and content logs | Triggers Steam install but cannot guarantee a usable plan | Extended runtimes can add package/appinfo/depot request hooks |
| Authorization / account content access | Cannot grant server entitlements | Cannot guarantee Steam authorizes content | Must still satisfy content access / request-code requirements |

**Do not mistake the SpaceBunny log saying "injected N depotIds into package 0"
for proof Steam has a complete package.** Package-0 app IDs, per-app depot
dependencies, appinfo/platform selection and request codes are separate steps.
That plugin reports depot IDs and keys globally, not an independently verified
app-specific download plan.

## Native Install versus Advanced raw depot downloads

**Steam's normal Install button downloads straight into the selected Steam library.**
LuaTools does not set a second output folder for that operation.

The Advanced raw-depot downloader is separate: it starts in
`~/Downloads/LuaTools Depots/<appid>/` to avoid writing into game files that
Steam may be concurrently updating. It does not mark a game installed.

When a raw download finishes, **Steam Store overlay → LuaTools → Downloads →
Use files in Steam…** can transfer it into the destination from Steam's existing,
incomplete `appmanifest_<appid>.acf`. An explicit confirmation is required:
Steam will close normally, the worker will move only files that do not already
exist in Steam (never overwriting), and Steam will reopen for validation.
If the game is already fully installed, the handoff is intentionally refused:
use Steam **Verify integrity of game files** instead. It does not invent
appmanifests or bypass account access checks.

The worker must live independently of `luatools-steam-session.service`, since
that unit can stop when Steam shuts down. New headless workers use a separate
`systemd-run --user --scope` unit; unsafe inherited-service workers reject
shutdown-triggering transfers instead of dying halfway through. The UI reports
failures in recent download history after Steam restarts.

A successfully mounted depot and a completed Steam scheduler are evidence of
download success even when later, launch-time ownership-ticket warnings appear.
Such warnings may reflect authorization or launch behavior and should be
investigated separately; never silently rewrite Steam entitlements.

## User-safe troubleshooting

1. Verify `luatools-linux --doctor-app APPID`: check the Library entry, active
   depot counts/keys, native content hook, platform hint, and zero-depot
   diagnostic. This tool does **not** expose the decryption keys.
2. For Windows-only depots, open **Steam → Properties → Compatibility** and
   verify Proton is enabled. Do not assume that having Proton installed means
   Steam actually selected Windows depots.
3. Quit Steam normally after changing SLSsteam configuration, then relaunch
   through its SLSsteam wrapper. Client hooks do not automatically rebuild a
   package/depot plan when a YAML file changes.
4. Inspect *current* errors rather than old log lines:
   `grep 'AppID APPID' ~/.local/share/Steam/logs/content_log.txt | tail -30`
   and `grep -Ei 'package|depot|manifest|MRC|denied|error' ~/.SLSsteam.log | tail -50`.
5. An actual test succeeds **only** when Steam reports nonzero mounted depots,
   downloads real content and writes a populated InstalledDepots appmanifest.
   Steam's Install button appearing, or an API install request being accepted,
   is not success.
6. If Steam reports denied account ownership/content access, verify the signed-in
   Steam account owns the app or has legitimate access. Metadata/key import
   cannot grant that permission.

Never clear all Steam config, delete owned games, invent an appmanifest, or claim
a zero-depot 117 MB Steam bootstrap is a successful 43 GB game download.
Do not automatically replace the user's SLSsteam runtime with LuaMoon or
SLSsteam-Plus. They are different runtimes with different configuration contracts.

## References (reviewed 2026-12)

- Upstream SLSsteam: https://github.com/AceSLS/SLSsteam/blob/main/res/config.yaml
- Upstream depot-dependency hook: https://github.com/AceSLS/SLSsteam/blob/main/src/feats/apps.cpp
- slsteam-moon's extended package/appinfo integration (reference only):
  https://github.com/swwayps/slsteam-moon
- Independent SLSsteam manager's documented 0 B and package/depot distinction:
  https://github.com/ccc007ccc/slssteam-manager
- Steamworks depot/platform documentation:
  https://partner.steamgames.com/doc/store/application/depots
