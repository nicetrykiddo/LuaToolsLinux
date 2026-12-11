(() => {
  'use strict';
  const shell = location.pathname === '/index.html';
  if (location.origin !== 'https://steamloopback.host' ||
      !(shell || location.pathname.startsWith('/routes/library/') ||
        location.pathname === '/routes/')) return null;
  const games = __LUATOOLS_GAMES_JSON__;
  const storeAdds = __LUATOOLS_STORE_ADDS_JSON__;
  const selectedAppId = __LUATOOLS_SELECTED_APP_ID__;
  const state = globalThis.luatoolsLibraryState ??=
    {appId:0,busy:null,busyAt:0,lastState:null};
  const parseId = text => {
    const match = String(text ?? '').match(/(?:^|\/)(?:app|game|details)\/(\d{1,10})(?:\/|$)/);
    if (!match) return null;
    const parsed = Number(match[1]);
    return parsed > 0 && parsed <= 0xffffffff ? parsed : null;
  };
  const removeStalePanel = () =>
    document.getElementById('luatools-library-controls')?.remove();
  // Library UI URLs sometimes remain on /home while React changes the selected app.
  // Require a visible details panel, never guess from unrelated Library list items.
  let hero = null;
  if (shell) {
    const visibleHeroes = [...document.querySelectorAll('img[src*="library_hero.jpg"]')]
      .filter(img => img.getClientRects().length > 0);
    if (visibleHeroes.length === 1) hero = visibleHeroes[0];
  }
  const details = shell ? hero?.closest('.Panel') :
    document.querySelector('[class*="appdetails_Container"]') ||
    document.querySelector('[class*="appdetails_AppDetails"]') ||
    document.querySelector('[class*="appdetails_OuterContainer"]');
  if (!details) { removeStalePanel(); return null; }
  // A nested [data-appid] may be a DLC, recommendation or another tile, not the
  // selected game. Require an App ID attached to the details container or its URL.
  const routeId = shell ? null : parseId(location.pathname + location.hash);
  const heroId = shell ? Number(hero.getAttribute('src')?.match(
    /\/assets\/(\d{1,10})\/(?:[^/?]+\/)*library_hero\.jpg(?:\?|$)/)?.[1] || 0) : null;
  const containerId = Number(details.getAttribute('data-appid') ||
    details.getAttribute('data-app-id') ||
    details.getAttribute('data-steam-app-id') || 0);
  if (routeId && containerId && routeId !== containerId) {
    removeStalePanel();
    return null;
  }
  // The shell keeps its URL while games change. Match Steam's selected-app
  // tracker to the visible details artwork before showing or running actions.
  if (shell && (!selectedAppId || heroId !== selectedAppId)) {
    removeStalePanel();
    return null;
  }
  const appId = shell ? heroId : routeId || containerId;
  if (!Number.isSafeInteger(appId) || appId <= 0 || appId > 0xffffffff) {
    removeStalePanel();
    return null;
  }
  const game = games.find(g => g.AppId === appId);
  if (!game) { removeStalePanel(); return null; }
  const add = storeAdds.find(item => item.AppId === appId);
  const installSnapshot = JSON.stringify(add ?? null);
  // Steam groups its game links in a visible region before the activity feed.
  const links = shell && [...details.querySelectorAll(':scope > .Panel > div > [role="region"]')]
    .find(region => region.getClientRects().length && region.querySelector('[role="link"]'));
  const anchor = links || (shell ? details.firstElementChild :
    details.querySelector('[class*="appdetails_Header"]') ||
    details.querySelector('[class*="appdetails_PlayBar"]') ||
    details.querySelector('[class*="appdetails_Gamelogo"]'));
  const parent = anchor?.parentElement;
  if (!parent) { removeStalePanel(); return null; }

  let root = document.getElementById('luatools-library-controls');
  if (!root) {
    root = document.createElement('section');
    root.id = 'luatools-library-controls';
    root.setAttribute('aria-label','LuaTools');
    root.attachShadow({mode:'open'});
  }
  if (anchor.nextSibling !== root) parent.insertBefore(root,anchor.nextSibling);
  const sig = JSON.stringify([game.LuaImported,game.SteamInstallState]);
  if (state.appId !== appId) {
    state.busy = null;
    state.installRequest = null;
    state.installTimeout = null;
    state.appId = appId;
    state.lastRender = null;
    globalThis.luatoolsLibraryStatus = null;
    globalThis.luatoolsLibraryStatusAction = null;
  } else if (state.lastState && state.lastState !== sig) {
    state.busy = null;
  }
  state.lastState = sig;
  if (Date.now() - state.busyAt > 7000)
    state.busy = null;
  globalThis.luatoolsNavigationFinished = (action, completedAppId) => {
    if (state.appId === completedAppId && state.busy === action) state.busy = null;
  };
  const next = globalThis.luatoolsStoreActions?.shift() ?? null;
  const shadow = root.shadowRoot;
  const serviceStatus = globalThis.luatoolsLibraryStatus;
  if (state.installRequest) {
    if ((serviceStatus && globalThis.luatoolsLibraryStatusAction === 'install-game') ||
        state.installRequest.snapshot !== installSnapshot)
      state.installRequest = null;
    else if (Date.now() - state.installRequest.at > 15000) {
      state.installRequest = null;
      state.installTimeout = installSnapshot;
    }
  }
  if (state.installTimeout !== installSnapshot) state.installTimeout = null;
  const installBusy = Boolean(state.installRequest || add?.Busy);
  const steamDownloading = ['Downloading','Staging'].includes(game.SteamInstallState);
  const steamInstallStatus = steamDownloading ? 'Steam download in progress.' :
    game.HasVersionMismatch ? 'Steam has a different version installed. Open Manage builds to review the selected depots.' :
    game.SteamInstallState === 'Installed' && (add?.SteamInstallAttempt ||
      globalThis.luatoolsLibraryStatusAction === 'install-game' || state.installTimeout) ?
      'Steam reports the game is installed.' : '';
  const statusText = steamInstallStatus || (state.installRequest ? 'Requesting Steam installation…' :
    serviceStatus || (state.installTimeout ? 'No update from the overlay service. Check Steam Downloads before retrying.' :
      add?.SteamInstallAttempt ? add.Message : '') || '');
  if (state.lastStatus !== statusText && state.lastStatus != null && state.busy)
    state.busy = null;
  state.lastStatus = statusText;
  const renderKey = JSON.stringify([appId,sig,state.busy,installBusy,statusText]);
  // CDP polls repeatedly; tearing down Steam buttons on every poll loses keyboard
  // and controller focus and can swallow a real click before it reaches our handler.
  if (state.lastRender === renderKey && shadow.children.length > 0) return next;
  const focusedText = shadow.activeElement?.textContent ?? null;
  state.lastRender = renderKey;
  shadow.replaceChildren();
  const style = document.createElement('style');
  style.textContent = `
    /* Steam paints the game artwork's blur above unpositioned content here. */
    :host{display:block;position:relative;z-index:1;max-width:100%;color:#c5ccd4;font-size:13px}
    .lt{margin:0 22px 8px;border-top:1px solid #ffffff14;padding-top:5px}
    .bar{display:flex;gap:2px 4px;align-items:center;flex-wrap:wrap}
    strong{color:#d7e0e9;font-weight:600;margin:0 8px 0 4px;line-height:30px}
    button{font:inherit;color:inherit;border:0;background:transparent;border-radius:3px;
           min-height:30px;padding:4px 8px;cursor:pointer}
    button.primary{color:#def1ff;background:#84b9e127}
    button:hover:not(:disabled),button:focus-visible{background:#ffffff18;color:#fff}
    button:active:not(:disabled){transform:scale(.96)}
    button:focus-visible{outline:1px solid #a4d6ff;outline-offset:-1px}
    button:disabled{opacity:.65;cursor:default}
    button[aria-busy="true"]{background:#ffffff12;color:#d3e0e9;cursor:progress;opacity:1}
    button[aria-busy="true"]::after{content:'';display:inline-block;margin-left:7px;
        width:8px;height:8px;border:1px solid currentColor;border-top-color:transparent;
        border-radius:50%;animation:rotate .7s linear infinite}
    .status{margin:0 4px;color:#accde5;line-height:1.4;overflow-wrap:anywhere}
    .status:not(:empty){padding:2px 0 4px}
    @keyframes rotate{to{transform:rotate(360deg)}}
    @media (prefers-reduced-motion:reduce){button[aria-busy="true"]::after{animation:none}
      button:active:not(:disabled){transform:none}}
  `;
  const panel = document.createElement('div');
  panel.className = 'lt';
  shadow.append(style,panel);
  const bar = document.createElement('div');
  bar.className = 'bar';
  panel.append(bar);
  const header = document.createElement('strong');
  header.textContent = 'LuaTools';
  bar.append(header);

  const command = (title,action) => {
    const button = document.createElement('button');
    button.type = 'button';
    button.textContent = title;
    if (action === 'install-game') button.className = 'primary';
    button.disabled = action === 'install-game' ? installBusy : Boolean(state.busy);
    if (state.busy === action || (action === 'install-game' && installBusy))
      button.setAttribute('aria-busy','true');
    button.addEventListener('click', event => {
      if (!event.isTrusted || button.disabled || !button.isConnected ||
          (action === 'install-game' ? state.installRequest : state.busy)) return;
      globalThis.luatoolsStoreActions ??= [];
      if (globalThis.luatoolsStoreActions.some(x =>
          x.action === action && x.appId === appId)) return;
      globalThis.luatoolsStoreActions.push({action,appId});
      if (action === 'install-game') {
        state.installRequest = {snapshot:installSnapshot,at:Date.now()};
        state.installTimeout = null;
        globalThis.luatoolsLibraryStatus = null;
        globalThis.luatoolsLibraryStatusAction = null;
      } else {
        state.busy = action;
        state.busyAt = Date.now();
      }
      button.disabled = true;
      button.setAttribute('aria-busy','true');
    });
    bar.append(button);
  };
  if (game.LuaImported && game.SteamInstallState !== 'Installed' &&
      !['Downloading','Staging'].includes(game.SteamInstallState))
    command('Install with LuaTools','install-game');
  command('Manage builds','desktop-builds');
  if (game.SteamInstallState === 'Installed')
    command('Launch options','steam-launch-options');
  command('Fixes','fixes');
  command('Downloads','desktop-downloads');
  command('Back up saves','desktop-saves');
  command('Workshop','workshop');
  const status = document.createElement('div');
  status.className = 'status';
  status.setAttribute('role','status');
  status.textContent = statusText;
  panel.append(status);
  if (focusedText) {
    for (const control of bar.querySelectorAll('button')) {
      if (control.textContent === focusedText) {
        control.focus?.({preventScroll:true});
        break;
      }
    }
  }
  return next;
})()
