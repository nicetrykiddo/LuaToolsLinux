# Arch package draft

For automatic native Steam, verified SLSsteam, legacy-module synchronization and overlay setup, run [the one-command Arch installer](../../scripts/install-arch.sh) instead of only `makepkg -si`. A plain `makepkg -si` builds LuaTools but **does not update SLSsteam**, including any older copy in `~/.local/share/SLSsteam/SLSsteam.so`.

From the LuaToolsLinux checkout, pull the branch you want to build, then run:

```sh
git pull
cd packaging/aur
makepkg -si
```

In this checkout, the recipe packages the exact Git commit you have checked out. A standalone AUR checkout fetches the public `main` branch. Both build the Avalonia client and the pinned native depot helper. The Steam overlay starts at the next desktop login. Open LuaTools once to start it in the current session, or wait until you sign in again. Steam browser debugging must already be enabled.

Before submitting to AUR:

1. Build and inspect on an Arch machine with `dotnet-sdk-10.0` installed: `makepkg -s`, then `namcap` the resulting package.
2. Check the current AUR for an existing LuaTools package and choose a non-duplicating name.
3. Copy `PKGBUILD`, `.SRCINFO`, `luatools-linux`, `luatools-linux.desktop`, and `luatools-overlay.desktop` into a separate AUR Git checkout. Re-run `makepkg --printsrcinfo > .SRCINFO` after metadata changes.
4. Publish the source repository changes before publishing the AUR recipe. The standalone AUR recipe fetches its code from GitHub.

Once published, Arch users install it with `yay -S luatools-linux-git` and launch `luatools-linux` or use the desktop menu. AUR only targets Arch-based distributions; other distributions need their own package formats or a common bundle such as Flatpak.
