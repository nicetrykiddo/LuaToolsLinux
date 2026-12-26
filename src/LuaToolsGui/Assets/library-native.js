(() => {
  // One-time migration for Steam windows left open during an upgrade.
  if (location.origin !== 'https://steamloopback.host') return null;
  document.getElementById('luatools-local-collection')?.remove();
  document.getElementById('luatools-library-controls')?.remove();
  delete globalThis.luatoolsLibraryState;
  delete globalThis.luatoolsLibraryStatus;
  delete globalThis.luatoolsLibraryStatusAction;
  delete globalThis.luatoolsNavigationFinished;
  return null;
})()
