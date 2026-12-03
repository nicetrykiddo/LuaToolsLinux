# Arch package draft

`PKGBUILD` builds the current Git revision of the full Avalonia client and the pinned native DepotDownloaderMod helper. `yay` installs the declared Arch dependencies; SteamFlipper and the store plugin are still configured per user from LuaTools' first-run onboarding. SteamFlipper's own installer detects the distribution and can use Podman to avoid a host 32-bit compiler toolchain. It does not run Steam installers as root or rewrite a user's Steam files during package installation.

Before submitting to AUR:

1. Build and inspect on an Arch machine with `dotnet-sdk-10.0` installed: `makepkg -s`, then `namcap` the resulting package.
2. Check the current AUR for an existing LuaTools package and choose a non-duplicating name.
3. Copy `PKGBUILD`, `.SRCINFO`, `luatools-linux`, and `luatools-linux.desktop` into a separate AUR Git checkout. Re-run `makepkg --printsrcinfo > .SRCINFO` after metadata changes.
4. Publish the source repository changes before publishing the AUR recipe. The AUR recipe fetches its code from GitHub.

Once published, Arch users install it with `yay -S luatools-linux-git` and launch `luatools-linux` or use the desktop menu. AUR only targets Arch-based distributions; other distributions need their own package formats or a common bundle such as Flatpak.
