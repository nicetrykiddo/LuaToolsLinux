# LuaToolsLinux security, reliability, and UI audit
**Date:** December 29, 2026  
**Target:** `main`; Linux Steam overlay/desktop, native SLSsteam integration, and legacy Linux/Windows paths.  
**Scope:** Focused source audit across app startup, Store UI, native depot integration, config writes, local HTTP API, browser debug bridge, downloads, auth/session storage, file transfer, plugin lifecycle, and release scripts. Existing automated tests were supplemented with regression cases.

## Fixed in this audit

| Severity | Finding | Remediation | Regression coverage |
| --- | --- | --- | --- |
| High | Redundant Steam Store controls competed with Steam's own Install, Library, launch options, Workshop and Downloads | Removed redundant Store buttons; left raw depot picker behind an Advanced disclosure; kept LuaTools' actual functionality | `steam-store-native.test.cjs` |
| High | `AdditionalApps` and decryption-key YAML were written in separate operations; a partial failure could leave a visible but undownloadable app | Combined both updates in one validated, atomic `SyncManagedApp`; removal cleans up managed app/depot entries together | `SlsNativeDepotIntegrationTests` |
| High | Changing a saved build or editing live Lua did not always synchronize SLSsteam's selected keys/manifests | Synchronize from the vault layer; restore old Lua when native configuration fails | `LuaVaultTests` |
| High | Localhost API accepted destructive routes on unintended HTTP methods and emitted wildcard CORS; malformed requests could cause side effects | Validate Host and browser Origin; require exact HTTP verbs and numeric app IDs; bound body size/time; safe error replies; use normal cleanup on removal | `HttpServerServiceTests` |
| High | Legacy Windows CEF injector recognized a substring of the Steam URL rather than its HTTPS origin | Require the exact Store host and local CDP sockets; re-check origin in page script; bound RPC messages | `LegacyInjectorTests` |
| Critical | Raw depot decryption-key staging used default file permissions inside predictable shared temp paths | Create owner-only 0600 files inside private 0700 directories; reject staging symlinks | `DepotKeyFileSecurityTests` |
| High | Other Lua, manifest, and fix staging files, snapshots, and SLSsteam backups could have overly broad file permissions | Use private atomic staged writes and tighten existing SLSsteam, auth, settings, backup and legacy Linux stores | `SafeFilesTests`, `SlsConfigurationTests`, `CacheServiceTests`, `LaunchModStoreTests`, other targeted tests |
| Critical | Steam depot-key donation defaulted on and targeted an HTTP endpoint | Make donations explicit opt-in, refuse transport without validated HTTPS, and disable unavailable UI controls | `DonateKeysSecurityTests` |
| Medium | Anonymous app-launch analytics contacted an external service without explicit consent | Consent required (default OFF); explain that the remote server receives an IP address | `AnalyticsConsentTests` |
| High | External signed downloads could follow HTTPS to plaintext HTTP before the caller detected the redirect | Dedicated no-auto-redirect HTTP client; manually validate HTTPS at every hop and cap redirect depth | `SignedDownloadUrlSafetyTests` and `OnlineFixWorkflowTests` |
| High | Windows plugin installer recursively deleted a nonempty directory with the CDP marker name | Refuse nonempty/unowned marker content; restrict shell-special characters in junction commands | `CdpMarkerSafetyTests` |
| Medium | Failed raw depot handoff could leave Steam closed or die with the overlay service, risking incomplete transfers | Restore previously running Steam; place the transfer worker in an independent user scope, reject unsafe cgroups; preserve files and let Steam validate | `StandaloneOverlayTests`, `DepotSteamImportTests` |
| Medium | A throwing UI event handler made a committed Lua/depot update appear to have failed | Treat post-commit observer exceptions as refresh-only errors | `LuaVaultTests` |
| Medium | Cache and launch-mod persistence used predictable temp paths, could leave torn state or silently swallow durability errors | Unique private staging, atomic replace and diagnostic output on persistence errors | `CacheServiceTests`, `LaunchModStoreTests` |

## Native installation contract

Steam's **normal Install** downloads directly into Steam's selected Library. The Advanced raw depot downloader is intentionally separate, stages content without forging installed appmanifests, and offers a confirmed **Use files in Steam…** handoff where Steam has an incomplete registered installation. Steam itself validates those files.

The successful December 29 log for app **960990** reported **one mounted depot (960991)** and Steam scheduler **No Error**. Later `ownership ticket (Access Denied)` messages occurred after that update during launch. These are distinct conditions; the app must never call a download failed solely because a later launch ticket is denied.

## Outstanding risks and unverified behavior

1. **Not all possible crashes eliminated.** Linux CI and unit tests do not simulate every installed Steam version, Proton combination, GPU/desktop environment, third-party plugin, or Windows release. Live integration tests remain mandatory.
2. **Steam entitlement / ownership-ticket failures** depend on Steam's account/content systems and third-party runtime hooks. LuaTools cannot safely fabricate a server-side entitlement or assert that running the game is guaranteed.
3. **Raw-file transfer across filesystems or a sudden power loss** needs destructive-failure injection tests on real filesystems. Existing transfer avoids overwriting Steam files and preserves copies on routine exceptions, but is not a fully journaled transaction.
4. **Third-party package and release assets** are still a supply-chain trust boundary. The AUR depot helper is pinned to an upstream git commit, but users must independently trust its publisher. Some remote artifact verification is conditional on upstream metadata.
5. **External service APIs and callback flows** should receive endpoint-specific integration tests. Network mocks verify schema and local safeguards, not server behavior.
6. **Installer and SLSsteam runtime changes** may require a full Steam restart. A YAML update does not hot-reload Steam's package/depot planner.
7. **Cross-process file races** in code paths outside the shared cache/config write gates deserve continued investigation before introducing automatic filesystem repair.

## Release verification protocol

- Run `dotnet test src/LuaToolsGui/LuaToolsGui.csproj` only if that project actually contains tests; the canonical test suite is `dotnet test tests/LuaToolsGui.Tests/LuaToolsGui.Tests.csproj` plus `node --test tests/steam-store-native.test.cjs`.
- Verify all GitHub Actions for the exact release commit: **build**, **Linux native checks**, **Linux distro smoke**.
- Do not install a build if one of those workflows is red.
- Keep a clean Steam session and an owned test game for live installation validation. A Library icon or successful install API acknowledgment is *not* a completed download.
- Do not change active game files, kill Steam, or reinstall the package while a native depot download or raw transfer is active.
- For a local developer checkout, update with `git pull --ff-only` after stashing any uncommitted changes, then force a clean AUR build (`makepkg -Cfsi`).
