# LuaTools Linux rewrite

This is an independent native frontend built in a separate project on top of the original repository history. The upstream Windows application remains unchanged. The experimental Avalonia fork is not a base dependency.

## Run on Linux

With the .NET 8 SDK installed, from the repository root:

```sh
dotnet run --project src/LuaToolsLinux
```

On Arch Linux, the SDK package is `dotnet-sdk-8.0`.

## Initial scope

- Native Avalonia application with direct navigation (no WPF command bindings).
- Steam root detection for native and Flatpak installations, plus explicit configuration.
- XDG settings stored separately from upstream.
- Read-only installed library inspection, including secondary library paths and search.

The original Windows project is not part of the Linux build. Plugin installation, Windows DLL loaders, updater, and other upstream features are not implemented in this preview. The library reader is intentionally local and read-only.

## Smoke test

1. Start the Linux project; Home, Library and Settings must each switch pages.
2. Verify the displayed Steam root, or enter a valid root and save.
3. Reopen the app and verify settings persist.
4. Compare the installed library list and search against your existing Steam library.
5. Check that an unavailable secondary library produces a warning rather than terminating the app.

Build and GUI smoke tests must be performed on a machine with .NET 8 and a Linux desktop.
