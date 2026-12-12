# LuaTools Linux feature branch backlog

This is the implementation plan for `feat/linux-feature-parity`. The baseline
is `41e7057`. Use Steam's existing Library, Downloads, Workshop, and game
Properties. Plan around the current Store and Library controls and share their
results with the desktop app. Design for one user with Steam and, sometimes, the
desktop app open together.

The reported Store page appeared after the user accepted Steam's age prompt.
Close the proposal for new Library integration, including automatic entry
creation, shortcut creation, and the proposed build selector. Keep the existing
Library row in regression testing.

## Requests from the original chat

Use this table to check the original requests against the task plan and the
dated verification records below. A code or fixture result still leaves any
listed live check open.

| Request | State | Evidence and acceptance check |
| --- | --- | --- |
| Inspect the project folders, identify the working baseline, and fix the intended branch | Verified | The source checkout under `~/data/projects/LuaToolsLinux` is distinct from the feature worktree. The live tests record the candidate revision. Preserve the source checkout and its PKGBUILD edit. |
| Compare the latest main and test the actual build | Partial | The feature branch contains `origin/main` at `56fbe3a`. Earlier tests and the current Bodycam run record exact revisions. The separate main build still needs its own full live matrix. |
| Clean up Git for `makepkg -si` | Verified build | The clean feature revision `c8d20dd` produced an Arch package in a disposable checkout. The source checkout and its pre-existing PKGBUILD edit were preserved. Installing an upgrade on this system is a separate step. |
| Fix Add reporting success without a download or Library entry | Verified on Mini Pipes | One Store confirmation imported Lua, Steam downloaded, the Library entry resolved, and the game launched. Repeat with an age-gated title after the prompt and test the Library entry point separately. LT-01. |
| Fix occasional first-click failures and Steam crashes during install or removal | Partial | The crash was reproduced and the overlapping SLS Lua reload was removed. Two live passes covered both desktop states. Repeat under an active download, test failed requests and cancellation, and exercise more cycles. LT-02. |
| Remove a test game through LuaTools and check cleanup | Verified on Mini Pipes | Removal cleared LuaTools data and preserved Steam's installed files and client process. Steam uninstall remains the native way to remove its game files. A later missing Store page was explained by Steam’s age prompt. A live Screenbits-specific retest remains open. |
| Fix the four issues previously flagged on the feature branch | Partial | Commit `6d4f34a` added Library install progress and errors, Store Fixes and Save Backup shortcuts for untracked apps, rename draft preservation, and Account sign-in errors. Automated checks passed. Verify all four in live Steam under LT-05 and LT-06. |
| Static analysis of every overlay control and more worthwhile bugs | Partial | Store actions, Library routes, and background state handling have source and regression coverage. Finish the control matrix and keep a short prioritized list tied to actual failures. LT-02, LT-05 and LT-06. |
| Make Library options fit the Steam page | Partial | The selected-game row renders next to Steam's game links. Verify focus, narrow-window layout, controller navigation, and states for tracked, untracked and uninstalled games. LT-05. |
| Fix Edit launch options opening the desktop at App ID 0 and loading forever | Partial | Steam uses native game Properties for the normal editor. The advanced editor receives the App ID and the desktop smoke passed its missing-cache case. Verify the handoff and saving a real launch option live. LT-05 and LT-06. |
| Add clear button feedback, prevent repeated clicks, and check every overlay button | Partial | Busy labels, disabled states, spinners, and reduced motion have automated coverage. The dated control matrix records tested actions. Finish the live click-through, including errors, retries and keyboard focus. LT-06. |
| List which buttons open the desktop and minimize those handoffs | Partial | The inventory below identifies the current routes. The Store and Library already reuse native Steam routes for Library, Workshop and installed-game Properties. Verify each remaining desktop handoff with the app both open and closed. LT-05 and LT-06. |
| Keep the overlay and desktop in sync without adding a separate queue | Partial | Both use the existing state files and download queue. Per-game changes share a lock, and the desktop refreshes from external changes. Verify simultaneous rename, pin, import, removal and sign-in flows. LT-03 and LT-04. |
| Reuse existing functionality and audit redundant code across the project | Partial | The old Linux popup startup was removed. Packaging helpers and install paths are shared where applicable. Finish the ownership audit and retain the smaller client's unique tests. LT-04, LT-07 and LT-08. |
| Compare the repos from the earlier list and identify features worth adding | Partial | STM and Windows LuaTools were checked for install and depot workflows. Do a source-backed pass over the remaining repos, recording which gaps are real, useful and feasible on Linux. The previous chatbot report was supplied as a lead, with its conclusions unverified. LT-10. |
| Use the existing Library instead of creating another one | Dropped by request | The Store issue was the age prompt. Keep regression coverage for the existing row and Steam handoffs. |
| Flatten the desktop UI, keep text readable, and refine motion and button states | Partial | The desktop uses darker, flatter surfaces, wrapping text, and reduced-motion support. The nine-page smoke passed. Check the smallest supported windows, long labels, live errors, and every dialog before claiming there is no spill. |
| Fix formatting and overflow in Fixes | Partial | Long notes wrap in a narrow fixture. Late responses are scoped to the selected game. Verify real API content in the list and drawer, including malformed notes, long paths and errors. LT-06. |
| Finish the 10 feature tasks and make the branch mergeable | Partial | LT-01 through LT-10 retain independent acceptance checks. The worktree contains latest main and can merge cleanly. Complete the live checks that still remain. The user reserved the merge into main. |
| Use Mini Pipes for general Steam regression tests | Verified | Both recorded general Steam test cycles used Mini Pipes. Keep Bodycam for the separate historical-build case. |
| Check cloud saves, achievements, stats and playtime | Partial | Ludusavi local backup and restore preview passed. Cloud-managed offline edits are guarded by tests. Use a configured provider to verify uploads and conflicts, and a supported setup to verify achievement sync on Linux. |
| Start the Bodycam version paired with the fix catalog entry | Verified with cached manifest | One Store click started v0.9.1 build `26707677` using the exact depot manifest. With an empty cache, Steam returned HTTP 401 for that historical manifest. Importing the valid local manifest through the Store retried successfully. In-place rollback, a full download and launch remain open. |
| Preserve the existing backend and keep Steam purchases in Steam | In scope | Compare the Windows and STM flows against the port's shared provider/import paths. Keep version selection and Steam installation status explicit. Test the current paths before considering replacement of any backend. |
| Redesign the desktop in Rust in a separate branch | Deferred by request | Finish and verify the feature branch first. Rust is a separate branch with its own parity and UI test plan. |

### Desktop handoffs to verify

| Location | Opens the desktop |
| --- | --- |
| Steam Library game tools | Manage builds, Fixes, Downloads, Back up saves |
| Steam Store Versions | Edit Lua in desktop, Advanced launch editor, Open save backup manager |
| Steam Store Depots | Select depot downloads in desktop, Generate DLC in desktop |
| Steam Store Account | Mode / runtime, Plugin management, All settings |
| Steam Store Fixes and Downloads | Open the desktop Fixes page for online actions that need the desktop, and Full download manager |

Check the label and destination for each handoff and keep Steam's native
Library, Workshop, launch options and Downloads routes covered separately
under LT-05 and LT-06.

## Order of work

| ID | Task | Start after |
| --- | --- | --- |
| LT-01 | Verify the existing Store Add and install flow | Ready |
| LT-02 | Reproduce the first-click failure and intermittent crash | Ready, alongside LT-01 |
| LT-03 | Protect shared writes and refresh both interfaces | Ready |
| LT-04 | Reuse the existing Add and fix operations | LT-01 and LT-03 |
| LT-05 | Simplify the existing overlay controls | LT-03 |
| LT-06 | Close the gaps in button and sign-in testing | Ready, then continue with LT-04 and LT-05 |
| LT-07 | Reduce repeated Steam scans | LT-01 |
| LT-08 | Retire legacy paths and consolidate packaging checks | Ready after confirming each path's consumers |
| LT-09 | Validate the portable release and upgrade | LT-01, LT-02, and LT-06 |
| LT-10 | Evaluate additional features | Native install and sync work reliably |

### LT-01 · Verify the existing Store Add and install flow

**Why.** The install probe can confirm when Steam starts downloading. We still
need to test the existing flow through completion and launch on the feature
branch, with the desktop window closed.

- [ ] Use a disposable test title. Record the app ID, build commit, active
  Steam session mode, download timestamps, and install state. Include a Store
  page with Steam's age prompt and confirm the overlay appears once the user
  has accepted it and reached the actual app page.
- [ ] Trace the current path in
  [OverlayStoreAdd](../src/LuaToolsGui/Services/OverlayStoreAdd.cs),
  [SteamInstallRequestProbe](../src/LuaToolsGui/Services/SteamInstallRequestProbe.cs),
  and [SteamLibraryService](../src/LuaToolsGui/Services/SteamLibraryService.cs).
  Fix the first stage that fails and add a regression check for it.
- [ ] Keep metadata imported, download started, and install complete distinct
  in status messages. Reuse Steam Downloads during transfer and check that the
  existing **Open in Steam Library** action still works for the test title.
- [ ] Keep manual depot or version downloads in the existing Builds and Depots
  workflow.

**Done when.** One Add request starts the expected download, Steam shows
completion, and the test title launches from Steam. The overlay appears on the
Store page after Steam's prompt is resolved. Failures identify the stage that
stopped.

### LT-02 · Reproduce the first-click failure and intermittent Steam crash

**Why.** Both symptoms are intermittent. A second click starting a download and
a Steam process aborting after a click are observations, not yet root causes.

- [ ] Run the exact feature build with the desktop window closed. Repeat the
  Add, install, launch, and Remove from LuaTools sequence on a test title at
  least three times, including a fresh Steam start. Repeat with the desktop app
  open. Use files and test data that can be removed safely.
- [ ] Compare Store and Library install entry points. Capture the timestamps
  for click, request acknowledgement, metadata refresh, download start, and
  any abort. Record which process exited and whether the action was still
  active. If Steam crashes, collect a short, redacted log and the crash details.
- [ ] Exercise immediate double clicks, clicking while a state update arrives,
  cancellation at a supported stage, retry after a reject, and removal during
  and after a job. Verify the UI blocks conflicting operations or explains the
  response.
- [ ] Fix the verified failure, add a regression check at the layer where it
  happened, and record the number of live cycles completed. Keep any crash
  without a verified cause open.

**Done when.** A single click is enough across the tested cycles. Removing
LuaTools metadata reports the result and preserves unrelated files. Any
observed crash has a reproducible case or an explicit remaining test item.

### LT-03 · Share state safely and refresh both interfaces

**Why.** The Store and desktop use the same data files, but desktop Builds
listens for changes from its own process. Shared cache writes can also replace
unrelated fields from an older in-memory copy.

- [ ] For the shared writers in
  [CacheService](../src/LuaToolsGui/Services/CacheService.cs), reuse the
  lock, reload, update, and atomic write pattern from
  [SettingsService](../src/LuaToolsGui/Services/SettingsService.cs).
  Check history and app metadata updates for independent read-modify-write
  gaps, then test two service instances updating separate fields.
- [ ] Refresh only the affected visible app or settings section when shared
  state changes. Reuse the existing Builds, Manage, and Settings refresh
  paths. Preserve selection, keyboard focus, and unsaved text or a settings
  draft when a background update arrives.
- [ ] Verify both directions for import and removal, current build, build names,
  depot pins, sign-in state, and settings. Check that either interface can open
  after a change and see the current state immediately.

**Done when.** Store, Library, and desktop converge on the same values without
a manual refresh. Simultaneous changes to different fields survive. An open
editor keeps user input and reports a conflict if the item being edited changes.

### LT-04 · Reuse the existing download and install operations

**Why.** Steam Add and desktop Add repeat provider selection, downloading, and
import work. Online fixes already use the desktop's job factory and journal,
but they can require the user to reopen the desktop and select the fix again.

- [ ] Trace the Store path and
  [ManifestJobFactory](../src/LuaToolsGui/Services/Downloads/ManifestJobFactory.cs).
  Extract the smallest shared operation for fetching and importing a bundle so
  both entry points use the same validation, progress, and cleanup rules.
  Keep Steam-specific handoff logic in the existing overlay entry point.
- [ ] Keep Steam responsible for normal app downloads. Keep the existing
  per-app lock and the current scheduler where work needs cancellation,
  retry, or background manifest recovery. Implement simple Add around one
  accepted operation per app.
- [ ] Investigate running an explicitly confirmed fix through the existing job
  and journal without the desktop window. Preserve confirmation, progress,
  error reporting, backup, and revert. If the existing job cannot safely run
  without its desktop dependencies, keep the clear desktop handoff until the
  code is ready to reuse.
- [ ] Use shared job state only where the interfaces need it. Avoid recreating
  Steam's Downloads UI or introducing a second scheduler for the same work.

**Done when.** Both Add paths use shared rules and produce consistent results.
Store Add works with the desktop closed. Any fix moved into Steam passes a full
apply and revert test, and its result appears in desktop history when opened.

### LT-05 · Simplify the existing overlay controls

**Why.** The Library already has its own controls. LuaTools earns space there
when an action would otherwise require opening a separate window.

- [ ] Walk Store and Library controls on the same app. Keep Steam's own Play,
  Properties, Downloads, and Workshop wherever they are available. Remove
  redundant LuaTools links only once the native control is verified in that
  view. Combine advanced desktop handoffs where the same screen serves them.
- [ ] Keep the existing Store build switch and desktop Builds screen. Verify that
  either entry point shows which build is active and gives feedback if a switch
  cannot be applied while another operation is running.
- [ ] Keep full Lua editing, the advanced launch editor, runtime or plugin
  setup, and the full save manager in their existing desktop tools. Keep in
  Steam any simple action whose full workflow has been verified there.
- [ ] Check keyboard navigation, focus after refresh, narrow widths, and which
  controls appear for an installed app, an uninstalled tracked app, and an
  app that LuaTools does not track.

**Done when.** Each remaining button either performs its stated action or shows
a clear reason it is unavailable. Existing build switching still works, and the
same action appears once per view.

### LT-06 · Run the remaining live UI and functional checks

**Why.** The baseline has 456 passing .NET tests and 44 passing overlay tests.
Earlier live checks covered rendering, Add's first-click feedback, native
launch options, and some desktop handoffs. Several failure paths have only
been tested with fixtures.

- [ ] Recheck library install progress and error, unavailable Store actions,
  rename drafts during background refresh, and sign-in feedback in live Steam.
  Verify the first Add click, disabled busy controls, retry after a failure,
  and usable reduced-motion feedback. Keep regression tests for these states.
- [ ] Exercise local Lua, ZIP, and manifest import. Check replacement review,
  cancel, and backup. Verify a local fix can be applied and reverted safely and
  an online fix reports whether it was queued or opened in the desktop app.
- [ ] Test browser sign-in success, failure, cancellation, and the saved session
  becoming available to the other interface. Capture only redacted results.
- [ ] Test existing download controls with real jobs. Verify pause and resume
  where supported, cancellation, error or retry, and history in both interfaces.
  Confirm Steam's own download controls remain usable.
- [ ] Maintain a click-to-result matrix with the actual outcome for each control.
  Include Steam-native navigation separately from desktop handoffs, and mark
  cases as **automated**, **live verified**, or **blocked**. Record the exact
  build and reason for any blocked case.

**Done when.** All buttons shipped in Steam have a tested route, immediate
feedback, and a correct result or actionable error. Full workflows that need
external services have a live result or a clearly recorded blocker.

### LT-07 · Reduce repeated Steam scans

**Why.** The overlay currently builds detailed snapshots for all tracked apps
on each scan. This repeats work when the visible page and app data are unchanged.

- [ ] Measure a scan and a click-to-response cycle with a small and a larger
  Library. Keep background manifest recovery working while avoiding repeated
  reads of unchanged saves, build indexes, or fix journals for apps outside
  the current views.
- [ ] After changing which data gets refreshed, run the existing selection
  checks. Switch between app pages and Library Home while an action is pending
  to ensure a stale result cannot attach to a different app.

**Done when.** Polling does less redundant work in the measured case, active
changes still appear promptly, and each Library command stays bound to the
correct app across navigation.

### LT-08 · Remove duplicated maintenance paths

**Why.** On Linux the legacy popup injector exits, yet desktop startup still
hosts its HTTP listener. The repo also builds a smaller Linux client alongside
the shipped client, and several workflows produce overlapping x64 artifacts.

- [ ] Confirm whether any supported browser or plugin still needs the legacy
  listener. If the Linux client has no supported consumer, stop starting the old
  stack by default. Verify the current overlay, desktop protocol links, settings,
  and startup with Steam running and closed.
- [ ] Inventory the unique tests in `src/LuaToolsLinux` and its test harness.
  Port useful checks to the shipped `LuaToolsGui` project before removing
  obsolete CI jobs or retiring the smaller client.
- [ ] Share the packaging and helper build steps that genuinely match between
  Linux CI and release workflows. Preserve the different outputs and installer
  responsibilities for Arch and portable builds. Verify each retained workflow
  produces the expected artifact and runs its existing checks.
- [ ] Update [README](../README.md), [LINUX](../LINUX.md),
  [COMPARISON](../COMPARISON.md), and [CONTRIBUTING](../CONTRIBUTING.md) where they
  still describe superseded paths. Keep platform support and live test results
  separate from documented feature availability.

**Done when.** The supported Linux workflow has an identifiable entry point and
one maintained path for each shared build step. No supported caller or unique
test was lost in the cleanup.

### LT-09 · Validate the release, upgrade, and compatibility paths

- [ ] Build the self-contained x64 archive from the candidate commit. Verify the
  checksum, rootless install, desktop URL handler, session watcher, and first
  overlay launch under a clean user profile.
- [ ] Test an upgrade between two versioned artifacts, a bad or missing archive
  checksum, and uninstall while preserving app settings and user data.
- [ ] Test Steam quitting and restarting, both packaging paths where available,
  and a second Linux setup. Keep Steam Deck, Flatpak, and ARM64 status explicit
  until a suitable environment passes the required checks.
- [ ] Publish only after the release artifact and live test record match the
  reviewed commit. Verify the public download and upgrade path after publication.

**Done when.** A new user can install, open both overlays, upgrade, and uninstall
using the documented path. Release notes state the runtime configurations that
passed and the ones still awaiting tests.

### LT-10 · Evaluate additional features after the core flows

- [ ] **Verify and repair per app.** Start with a read-only report that explains
  which stage is incomplete. Reuse the existing doctor, manifest verification,
  and install checks. Add a repair only for a proven failure and provide a
  way to confirm and recover from changes.
- [ ] **Controller navigation and Steam Deck.** Test the small Library controls
  and existing Steam screens on real hardware before adding a separate UI.
- [ ] **Workshop downloads and save tools.** Keep the official Workshop page
  and current save manager. Revisit downloads or additional save actions once a
  specific user workflow needs more than those existing tools.
- [ ] **Other storage and platforms.** Start with Steam's existing storage
  choices. Revisit exposing a destination in LuaTools only if a supported flow
  cannot use them. Treat Flatpak and ARM64 as separate compatibility work with
  runnable test environments.

## Verification on 9 December 2026

Desktop and overlay changes were made on `feat/linux-feature-parity`.
The live Steam client used the SLSsteam session. The test title was OpenTTD
(App ID 1536610). It had no previous Lua or appmanifest in the test library.

| Task | Result in this pass | What still needs evidence |
| --- | --- | --- |
| LT-01 | Live source lookup, import, Steam download, completed install, and Library entry. Added regressions for a bare Lua using a staging filename and a slow Steam handoff. | Successful launch and an age-confirmation transition. |
| LT-02 | Reproduced two failures. A temporary filename beginning with digits could be mistaken for an App ID. The Steam download probe could time out before Steam published the appmanifest. The Store removal test kept the executable and Steam client intact. | Three complete clean cycles in both desktop states and the root cause of any intermittent Steam process crash. |
| LT-03 | The shared cache merges writes under a cross-process lock. The desktop notices external import and removal in Manage without a refresh click. Builds preserves the selected app and checks for conflicting file changes before saving a draft. Settings and session data reload from disk. | Repeat concurrent build rename, depot pin edits, and browser sign-in in live Steam. |
| LT-04 | Store and desktop reuse the manifest provider dispatch and import validation. Both use the existing per-app install coordination. | Apply and revert an online fix end to end. Keep the existing desktop handoff for jobs that require the desktop. |
| LT-05 | Recognized the direct Steam Library shell target. Store and Library progress messages now follow Steam's current state. Verified the Library row lives with Steam's native Play and game links. | Verify redundancy, focus, and navigation in each installed, uninstalled, and untracked state before dropping shortcuts. |
| LT-06 | Passed the .NET and Node suites, desktop navigation smoke at reduced motion, and native wrapping checks for long Fixes notes. Covered Store lookup and confirmation, import pending, install reporting, and removal in live Steam. | Browser sign-in success and cancellation, real download queue controls, and remaining live Steam handoffs. |
| LT-07 | Fix journals and saved builds for background apps are reused for ten seconds. The visible app refreshes immediately, and manifest recovery still runs on each scan. The fixture deletes a fix record between scans to check both behaviors. | Compare timed scans in a larger Steam library and exercise navigation during a live job. |
| LT-08 | Linux no longer starts the old popup listener. CI and release share the x64 payload build. The smaller client passed its existing smoke tests and remains in CI for its unique coverage. | Port any remaining unique checks before retiring the smaller client. |
| LT-09 | Built and checksummed a self-contained x64 archive. Rootless installation, reinstall over an existing payload, uninstall with settings kept, and missing or bad checksum handling passed. Ubuntu 22.04 ran `--doctor` with ICU installed. | Upgrade between two released versions, full Steam sessions on a second system, and Steam Deck, Flatpak, and ARM64 tests. |
| LT-10 | A per-app read-only report can reuse the appmanifest, imported Lua, and depot checks. The existing Workshop, save manager, and Steam storage controls cover the current requests. | Begin a new feature after the launch path passes. Controller and Deck checks need the hardware. |

### Steam run

All times are local (+05:30).

1. At 15:52, the Store showed the source list and accepted the import
   confirmation. The provider response was rejected before Steam received
   an install command. Staged downloads use a unique prefix. Bare Lua now
   checks the original provider basename and still validates the App ID
   declared in the file.
2. On the next build, one confirmation at 15:55:36 imported the Lua at
   15:55:49. Steam started transferring at 15:56:15 and reported fully
   installed at 15:56:46. The old probe timed out before the transfer.
   The new timing covers that preparation interval.
3. Steam opened the Library entry and showed its Play button. Play failed
   with **Compatibility tool failed** (`AppError_51`). The game process did
   not start. Steam recorded an unknown compatibility tool for this title.
4. Remove from LuaTools finished at 16:04:34. The test Lua was removed, the
   Steam appmanifest remained, and the executable checksum was unchanged.
   The Steam process stayed running.

### Control coverage

| Control group | Verified behavior | Coverage |
| --- | --- | --- |
| Store Add, source list, confirm, removal | Source discovery reports availability. Confirm enters a pending state. Removal preserves Steam's installed files. | Live and automated |
| Store and Library Install, progress, retry | Steam state overrides a stale timeout, duplicate clicks are gated, and the probe waits for delayed preparation. | Download live verified. Retry and overlap automated. |
| Native Play, Library, Downloads, Workshop, launch options | Existing Steam routes are retained. The OpenTTD Library entry resolved and Play entered Steam's launch flow. | Library and Play live verified. Launch completion blocked. Other route checks automated. |
| Versions, rename, depot pins, local import review | Source and target IDs are validated. Existing drafts and pending state survive redraws. | Automated and isolated file fixtures |
| Fix catalog, confirm, queue, revert | Loading and failures stay in the active game detail. Existing job and rollback controls are wired. | Catalog layout and rollback fixtures verified. Online apply and revert pending. |
| Downloads, pause, resume, cancel, history | Existing Steam and LuaTools download tools retain their different job controls. | Automated. Live LuaTools job controls pending. |
| Account, settings, add, setup, save, and advanced editor handoffs | Bindings and supported local routes are covered. | Automated and desktop smoke. Browser authentication still needs verification. |

Rust is scheduled for a separate branch after the live checks above are complete.

## Verification on 12 December 2026

The feature branch incorporates main at `56fbe3a`. The live Steam tests used
the SLSsteam session and Mini Pipes (App ID 1888660).

| Check | Result |
| --- | --- |
| Reproduce the crash | Before the fix, import succeeded at 03:10:09 and Steam crashed at 03:10:10 as SLSsteam reloaded its Lua. The crash trace went through SLSsteam and LuaJIT. |
| Mini Pipes with desktop closed | One confirmation imported at 03:13:09. Steam started downloading at 03:13:25, finished at 03:13:36, and launched at 03:14:38. Store removal finished after the game closed. |
| Mini Pipes with desktop open | A fresh import installed at 03:17:28. Steam launched the game at 03:21:13. Store removal completed at 03:25:52. |
| File and process checks | In both passes, removal deleted the test Lua and preserved the appmanifest and executable checksum. Steam stayed on the same PIDs. |
| Save backups | With the released Ludusavi binary and isolated save files, the desktop preview showed the selected save and then rejected an empty preview for the same game. Local backup content and the restore preview also verified. |
| Game data | Isolated Steam fixtures verify that an offline playtime edit is blocked when CloudRedirect manages that game and that other titles still accept local edits. |
| Bodycam old build | Fix catalog metadata pairs v0.9.1 build `26707677` with the fix archive. Steam recorded installed build `26975234`, and the selected old manifest is missing from the local cache. Store, Library, and doctor now distinguish this mismatch. Inspection left the installed game and fix archive alone. |
| Packaging | The rootless x64 archive passed checksum, reinstall, bad and missing checksum, and uninstall preservation checks. |

The native Mini Pipes tests covered a fresh Steam process and both desktop
states. Broader verification still includes age confirmation, separate Library
install and download control tests, live browser authorization and online fix
apply/revert, transfers with a configured cloud account, and a live Bodycam
downgrade. Linux runtime coverage is native x64. Steam Deck, Flatpak, ARM64,
and upgrades between separate tagged versions still need dedicated runs.

## Bodycam live test on 12 December 2026

The running candidate's embedded revision was
`ee97ec32620f0ddd17ff49f1152f41849e54f26e`, built from the clean feature
worktree. The system-installed package was `f512350`. Its running overlay was
paused while the candidate was tested. Times below are local (+05:30).

| Check | Result |
| --- | --- |
| Verify the target | The Bodycam v0.9.1 fix catalog entry pairs build `26707677` with `Bodycam.zip`. The saved selection specifies depot `2406771`, manifest `3682289723492604685`. |
| Verify the existing downloader | At 03:48:10, the desktop Depots action requested the pinned manifest. The provider returned it, LuaTools validated it, and the existing downloader transferred old-build files to a separate test folder. Pause, Resume and Cancel worked. The standalone transfer was intentionally stopped after testing the controls. |
| Select the version through Steam | The Store selection was blocked while the desktop job held the per-app lock. After pausing it, the same Store action applied the saved version at 03:49:18. Steam's Library row reported the installed version mismatch. |
| Check the native install after restart | Steam restarted normally. It did not queue Bodycam or change its target build. The appmanifest still recorded build `26975234` and manifest `1046445221056998967`. The installed-app path supplies no install command for this mismatch, and its install probe treats an installed app as complete. |
| Check test cleanup | The original Bodycam appmanifest, Lua contents, and SLS configuration matched their pre-test checksums. The validated depot manifest remains in the cache. The isolated partial transfer did not replace the installed game. |

**Open task.** Confirm a supported native Steam update or rollback path for
an already-installed game with a different depot selection. Completion means
Steam reports the target build and depot after the transfer, with the user's
existing game data preserved. The existing standalone depot path has passed
manifest retrieval, transfer start, pause, resume and cancellation. A complete
standalone download and a launch of v0.9.1 remain unverified.

### Clean Bodycam download test

Steam uninstalled v0.9.2 at 03:55:23. The remaining files were moved out of
the install directory and the save data was backed up. The original feature
build refused the first clean install at 03:56:35 because the runtime had
the newer manifest registered. Commit `b107b07` allows replacing a conflicting
manifest only for a confirmed non-shared base game depot. The compact Store
controls now show **Install with LuaTools** and the active saved build before
the user opens any tabs.

| Check | Result |
| --- | --- |
| One-click install | At 03:59:35, the compact Store panel showed selected build `26707677`. One click began the normal Steam handoff. |
| Verify the requested content | At 03:59:49, Steam logged `Downloading 70343 chunks for depot 2406771 (3682289723492604685)`. That is the v0.9.1 manifest. Steam's provisional `TargetBuildID` still showed the public branch build, so the actual transfer was verified using the depot manifest. |
| Cancel and remove partial files | At 04:00:23, Steam recorded cancellation and successful uninstall. Bodycam's appmanifest and game directories were absent. The profile data was preserved and the runtime's test manifest entry was restored to its pre-test value. |
| Regression checks | 479 .NET tests and 50 overlay tests passed. The clean download used the package with embedded revision `b107b07`. |

This completes the requested download-start check. A complete install or launch
of the older build was outside this run. The existing installed-game flow still
needs a supported in-place rollback path.

## Merge candidate verification

Application revision `c8d20dd` includes the current remote main revision
`56fbe3a`. The feature branch tree merged cleanly in a Git dry run. The public
feature ref was fetched and is an ancestor of the local candidate.

| Check | Result |
| --- | --- |
| Desktop Bodycam version picker | Live Depots page chose saved build `26707677`. The download picker displayed manifest `3682289723492604685` and the default folder ending in `build-26707677`. Existing depot transfers use the selected version's manifest and metadata. |
| Steam Store and Library | Both showed saved build `26707677`. An empty Steam cache prompted Steam to request the right manifest but its CDN returned HTTP 401. The Store **Import a file** control accepted the valid local copy. At 04:23:28, **Install with LuaTools** started the right depot. Steam canceled and removed the partial install at 04:23:30. Library returned to Install with the selected build and cleared the previous download message. |
| Public build history | The live Store feed returned HTTP 403. The overlay released its loading control, kept the SteamDB link, and left the saved build selectable. Public history documents available records and can be incomplete. |
| Fixes and navigation | Live desktop Fixes opened and loaded the catalog. Automated fixtures covered late results, the wrong-game revert, reattaching active progress, wrapped notes, Library focus, and queued actions during game switches. |
| Build and package | 489 .NET tests and 57 overlay tests passed. Nine-page GUI smoke, Linux core smoke, the Arch `makepkg` build, and the checksummed portable installer passed. The Arch package was built without replacing the installed package. |

The core branch changes are ready for merge review. Keep uncached historical
manifest acquisition, an in-place Bodycam rollback, live cloud sync and
achievements, browser sign-in, and additional Linux environments open. This run
stopped the Bodycam transfer after verification and preserved the test machine's
account and runtime configuration.

### Online fix apply and revert

Live Steam loaded the Bodycam catalog on the first visit to **Fixes**. The
manifest action was available and **Install game to apply fix** was disabled
while Bodycam was uninstalled. The signed download, automatic apply, retry
after a failed write, and revert passed against a stub HTTP service and
disposable files. Steam overlay tests covered pending controls, duplicate clicks,
and status scoped to the selected game. A real third-party package and a live
authenticated download are still unverified.

### Upstream SLSsteam migration

LuaTools now detects the upstream home and Arch layouts. Tests cover a missing
runtime, a previous managed installation, an exact loaded module, the Steam
install dialog, and historical builds with matching or missing manifest pins.
The Steam Store overlay opened on Mini Pipes and loaded its Fixes list during
a live session. This machine still had the previous external module in its
Steam session. A live installation with a clean upstream SLSsteam session
remains unverified.

## Past work to keep covered

The Library row, native launch options, desktop launch-editor loading fix,
Library install feedback, Store shortcut gating, rename draft preservation,
sign-in feedback, and button pending states are implemented in the baseline.
They stay in LT-06 for regression and live verification. The portable installer
and update code also exist. LT-09 covers the remaining release validation.

<details>
<summary>Original Linux porting checklist (historical)</summary>

The unchecked items below record the original port plan. Use the backlog above
for current feature branch work.

## Phase 1: Foundation

- [ ] 1.1 Convert csproj to cross-platform (net8.0, Avalonia packages, remove WPF/WinForms/Velopack)
- [ ] 1.2 Create Platform abstraction layer (IPlatformService, LinuxPlatformService, SteamLocator, ProtocolRegistrar)
- [ ] 1.3 Create Avalonia App.axaml + Program.cs entry point (replaces WPF App.xaml)
- [ ] 1.4 Create MainWindow.ax Avalonia shell (nav rail, tray, theming)

## Phase 2: Core Services Port

- [ ] 2.1 Port SteamService.cs (Linux Steam detection, xdg-open, process management)
- [ ] 2.2 Port ProtocolService.cs (XDG desktop file instead of registry)
- [ ] 2.3 Port SettingsService.cs (XDG paths, remove StartWithWindows registry)
- [ ] 2.4 Port CacheService.cs (minimal changes, paths already work)
- [ ] 2.5 Port LuaInstaller.cs (fix SetCreationTime for Linux)
- [ ] 2.6 Port LuaVault.cs, LuaEditor/LuaFileParser (mostly platform-neutral)
- [ ] 2.7 Port SteamLibraryService.cs (Linux VDF paths, case-sensitive comparison)
- [ ] 2.8 Port SteamAppListCache, SteamAppInfoCache, SteamDepotInfo, CoverCache
- [ ] 2.9 Port ManifestFile.cs, AppInfoFile/BinaryVdf (platform-neutral codecs)

## Phase 3: Download Engine

- [ ] 3.1 Port DownloadQueue, DownloadItem, DownloadJob, DownloadHistory
- [ ] 3.2 Port ManifestJobFactory (zip apply/revert logic)
- [ ] 3.3 Port HttpFileDownloader, ByteFormat
- [ ] 3.4 Port DepotDownloaderService (runs DepotDownloaderMod — needs .NET on Linux)
- [ ] 3.5 Port SteamlessService, SteamAutoCrackService (Windows-only tools: stub or Wine)
- [ ] 3.6 Port GithubProxy, ProxiedFileDownloader

## Phase 4: Unlocker Modes

- [ ] 4.1 Port UnlockerService — mode detection, GitHub API, asset download
- [ ] 4.2 Stub OST/BST install on Linux (DLL proxy = Windows-only, show "not available" message)
- [ ] 4.3 Port CloudRedirectService (stub if Windows-only)

## Phase 5: Plugin & CDP

- [ ] 5.1 Port PluginInstallerService (Linux: symlink instead of junction, no winmm.dll)
- [ ] 5.2 Port CefInjectorService (CDP injection should work if Steam enables it)
- [ ] 5.3 Port HttpServerService (remove netsh, WPF dispatcher → Avalonia)
- [ ] 5.4 Port PluginAddService, PluginLog

## Phase 6: Views (Avalonia XAML Rewrite)

- [ ] 6.1 MainWindow (nav rail + content host)
- [ ] 6.2 HomeView (dashboard, library cards, status tiles)
- [ ] 6.3 DownloadView (search, source selection, install)
- [ ] 6.4 DownloadsView (queue list, progress)
- [ ] 6.5 ManageView (installed list, flyout actions)
- [ ] 6.6 BuildsView (variant management)
- [ ] 6.7 FixesView (Denuvo fix management)
- [ ] 6.8 ModeView (OST/BST/Custom selector)
- [ ] 6.9 SettingsView (language, tray, donate, auth)
- [ ] 6.10 PluginView (install/uninstall status)
- [ ] 6.11 OnboardingView (first-run wizard)
- [ ] 6.12 Supporting views (DropZone, ConfirmOverlay, LaunchOptionsDialog)

## Phase 7: ViewModels Port

- [ ] 7.1 Port all 14 ViewModels (Dispatcher.Invoke → Avalonia Dispatcher)
- [ ] 7.2 Port PagedList, ToastService

## Phase 8: Auth, Analytics & Backend

- [ ] 8.1 Port AuthService (Linux secret store instead of DPAPI)
- [ ] 8.2 Port LuaToolsApiClient, HubcapService, DonateKeysService
- [ ] 8.3 Port AnalyticsService, HardwareAppIdService
- [ ] 8.4 Port DepotCacheMigrationService, AppliedFixIndexService

## Phase 9: Tests & CI

- [ ] 9.1 Update test csproj (net8.0, remove WPF refs)
- [ ] 9.2 Fix any test compilation errors
- [ ] 9.3 Run tests, verify pass
- [ ] 9.4 Update CI workflow for Linux

## Phase 10: Polish & Publish

- [ ] 10.1 Update README.md for Linux
- [ ] 10.2 Update .gitignore for Avalonia
- [ ] 10.3 Test on Arch Linux with KDE
- [ ] 10.4 Commit and push to GitHub

</details>
