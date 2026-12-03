# Linux port comparison

Checked on 4 December 2026 against each project's published README and repository. This compares product scope, not game compatibility or release quality. A documented feature is not proof that it works on every Steam build.

| Project | Interface and focus | Packaging and setup | What it offers that this port does not yet verify |
| --- | --- | --- | --- |
| [LuaToolsLinux (this project)](README.md) | Native Avalonia desktop client with Home, Add, Manage, Builds, Depots, Mode, Fixes, Downloads, Plugin, and Settings | Arch `PKGBUILD` built locally with `makepkg -si`; .NET 8 client and native depot helper | Its full Steam add → install → launch path remains unverified. No released AUR package or AppImage updater yet. |
| [luatools-moon](https://github.com/swwayps/luatools-moon) | Steam overlay plugin for Lumen and slsteam-moon | One-command installer for native x86-64 Steam | Store-page overlay and integrated setup are its focus. It is not a standalone desktop client. |
| [Water's luatools-linux](https://gitlab.com/waterguyjp/luatools-linux) | Native Avalonia/FluentAvalonia desktop port | Self-contained x64/arm64 tarballs and per-user installer | Documents a complete runtime-stack installer and Linux releases. Its README claims full feature parity; we have not independently tested that claim. |
| [Steam Tool Manager](https://gitlab.com/stmproject/stm) | Go CLI and TUI for SLSsteam | Per-user installer, `stm install`, managed launchers | `doctor`, repair, verification, cloud and achievement workflows, and sanitized support reports. It is a different interface from a LuaTools desktop client. |
| [fitzypopper/LuaTools-linux](https://github.com/fitzypopper/LuaTools-linux) | Avalonia fork of the Windows client | Source build documented | Its README describes the UI port and XDG integration; we have not verified its Steam workflows. |
| [Star123451/LuaToolsLinux](https://github.com/Star123451/LuaToolsLinux) | Steam plugin with SLSsteam/ACCELA | Shell installer | Archived read-only on 27 June 2026. |

## Where this port can stand out

This project combines a full LuaTools desktop UI, Arch source packaging, a native depot helper, 29 translations, and an automated service suite. Those are concrete parts of the repository. They do **not** establish that it is better overall than Moon, Water, or STM. In particular, STM's repair diagnostics and Water's released installers are ahead of this port in documented deployment experience.

The near-term quality bar is an installable package whose features match its README, clear diagnostics, and an end-to-end test with a game the Steam account can access. See [Linux status and tests](LINUX.md). Comparison claims should be updated after those checks, not before.
