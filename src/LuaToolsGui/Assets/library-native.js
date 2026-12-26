(() => {
  'use strict';
  const shell = location.pathname === '/index.html';
  if (location.origin !== 'https://steamloopback.host' ||
      !(shell || location.pathname.startsWith('/routes/library/') ||
        location.pathname === '/routes/')) return null;
  const games = __LUATOOLS_GAMES_JSON__;
  const storeAdds = __LUATOOLS_STORE_ADDS_JSON__;
  const selectedAppId = __LUATOOLS_SELECTED_APP_ID__;
  const state = globalThis.luatoolsLibraryState ??= {appId:0,busy:null,busyAt:0};
  // Mount alongside Library search, independently of Steam's selected game and list.
  // Only the separate LuaTools collection can navigate to a different app.
  function collection() {
    let shelf = document.getElementById('luatools-local-collection');
    const input = document.querySelector('[class*="LibraryDisplaySize"] > :first-child > :first-child > div > div > .DialogInput_Wrapper > input[placeholder]');
    const row = input?.parentElement?.parentElement?.parentElement;
    const imports = games.filter(g => g.LuaImported && Number.isInteger(g.AppId) &&
      g.AppId > 0 && g.AppId <= 0xffffffff);
    if (!row?.parentElement || !input.getClientRects().length || !imports.length) {
      shelf?.remove();
      return null;
    }
    if (!shelf) {
      shelf = document.createElement('section');
      shelf.id = 'luatools-local-collection';
      shelf.setAttribute('aria-label','LuaTools local collection');
      const shadow = shelf.attachShadow({mode:'open'});
      const style = document.createElement('style');
      style.textContent = `
        :host{display:block;flex:none;margin:4px 7px;color:#c7d5e0;font:14px Arial,sans-serif}
        summary{padding:6px 8px;background:#25394b;cursor:pointer;color:#9ad7ff}
        div{max-height:22vh;overflow:auto;background:#19232e}
        button{display:block;box-sizing:border-box;width:100%;padding:6px 10px;
          font:inherit;color:inherit;text-align:left;background:none;border:none;
          cursor:pointer;white-space:nowrap;text-overflow:ellipsis;overflow:hidden}
        button:hover,button:focus-visible,summary:hover{background:#365b77;color:white}
      `;
      const group = document.createElement('details');
      group.open = state.collectionOpen ?? true;
      group.addEventListener('toggle',()=>{state.collectionOpen=group.open;});
      group.append(document.createElement('summary'),document.createElement('div'));
      shadow.append(style,group);
    }
    if (row.nextSibling !== shelf) row.parentElement.insertBefore(shelf,row.nextSibling);
    const [summary,list] = shelf.shadowRoot.children[1].children;
    const filter = input.value?.trim().toLowerCase() || '';
    const matches = imports.filter(g => (g.Name + ' ' + g.AppId).toLowerCase().includes(filter));
    const key = JSON.stringify([imports.length,matches.map(g=>[g.AppId,g.Name])]);
    if (shelf.dataset.snapshot !== key) {
      shelf.dataset.snapshot = key;
      shelf.hidden = matches.length === 0;
      summary.textContent = 'LuaTools · Local (' + matches.length + ')';
      list.replaceChildren();
      for (const game of matches) {
        const item = document.createElement('button');
        item.type = 'button';
        item.textContent = game.Name && game.Name !== String(game.AppId) ? game.Name : 'App ' + game.AppId;
        item.title = 'Manage in LuaTools · App ' + game.AppId;
        item.addEventListener('click', event => {
          if (event.isTrusted && item.isConnected) shelf.dataset.selection = String(game.AppId);
        });
        list.append(item);
      }
    }
    const id = Number(shelf.dataset.selection);
    delete shelf.dataset.selection;
    return matches.some(g=>g.AppId===id) ? {action:'store-versions',appId:id} : null;
  }
  const selectedImport = collection();
  if (selectedImport) return selectedImport;

  const parseId = text => {
    const match = String(text ?? '').match(/(?:^|\/)(?:app|game|details)\/(\d{1,10})(?:\/|$)/);
    if (!match) return null;
    const parsed = Number(match[1]);
    return parsed > 0 && parsed <= 0xffffffff ? parsed : null;
  };
  const resetSelection = appId => {
    state.appId = appId;
    state.busy = null;
    state.installRequest = null;
    state.installTimeout = null;
    state.lastRender = null;
    state.requests = [];
    globalThis.luatoolsLibraryStatus = null;
    globalThis.luatoolsLibraryStatusAction = null;
  };
  const removeStalePanel = () => {
    if (state.appId) resetSelection(0);
    document.getElementById('luatools-library-controls')?.remove();
  };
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
  if (!details?.getClientRects().length) { removeStalePanel(); return null; }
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
  if (state.appId !== appId) resetSelection(appId);
  const requests = state.requests ??= [];
  if (Date.now() - state.busyAt > 7000)
    state.busy = null;
  globalThis.luatoolsNavigationFinished = (action, completedAppId) => {
    if (state.appId === completedAppId && state.busy === action) state.busy = null;
  };
  const next = requests.shift() ?? null;
  const shadow = root.shadowRoot;
  const serviceStatus = globalThis.luatoolsLibraryStatus;
  const statusAction = globalThis.luatoolsLibraryStatusAction;
  if (state.installRequest) {
    if ((serviceStatus && statusAction === 'install-game') ||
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
  const installStatus = steamDownloading ? 'Steam download in progress.' :
    game.SteamInstallState === 'Installed' && (add?.SteamInstallAttempt ||
      statusAction === 'install-game' || state.installTimeout) ? 'Steam reports the game is installed.' :
    state.installRequest ? 'Requesting Steam installation…' :
    state.installTimeout ? 'No update from the overlay service. Check Steam Downloads before retrying.' :
    statusAction === 'install-game' ? serviceStatus :
    add?.SteamInstallAttempt && add.Phase !== 'completed' ? add.Message : '';
  const activeBuild = game.SavedBuilds?.find(build => build.Active);
  const statusText = [
    statusAction !== 'install-game' ? serviceStatus : null,
    installStatus,
    activeBuild?.BuildId ? 'Selected build ' + activeBuild.BuildId + '.' : null,
    game.HasVersionMismatch ?
      'Steam has a different version installed. Open Manage builds to review the selected depots.' : null
  ].filter(Boolean).join(' ');
  const renderKey = JSON.stringify([appId,game.LuaImported,game.SteamInstallState,state.busy,installBusy,statusText]);
  // CDP polls repeatedly; tearing down Steam buttons on every poll loses keyboard
  // and controller focus and can swallow a real click before it reaches our handler.
  if (state.lastRender === renderKey && shadow.children.length > 0) return next;
  const focusedAction = shadow.activeElement?.dataset?.action;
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
    button.dataset.action = action;
    if (action === 'install-game') button.className = 'primary';
    button.disabled = action === 'install-game' ? installBusy : Boolean(state.busy);
    if (state.busy === action || (action === 'install-game' && installBusy))
      button.setAttribute('aria-busy','true');
    button.addEventListener('click', event => {
      if (!event.isTrusted || button.disabled || !button.isConnected || state.appId !== appId ||
          (action === 'install-game' ? state.installRequest : state.busy)) return;
      if (requests.some(request => request.action === action)) return;
      requests.push({action,appId});
      if (action === 'install-game') {
        state.installRequest = {snapshot:installSnapshot,at:Date.now()};
        state.installTimeout = null;
        globalThis.luatoolsLibraryStatus = null;
        globalThis.luatoolsLibraryStatusAction = null;
      } else {
        state.busy = action;
        state.busyAt = Date.now();
        if (globalThis.luatoolsLibraryStatusAction !== 'install-game') {
          globalThis.luatoolsLibraryStatus = null;
          globalThis.luatoolsLibraryStatusAction = null;
        }
      }
      button.disabled = true;
      button.setAttribute('aria-busy','true');
    });
    bar.append(button);
  };
  if (game.LuaImported && game.SteamInstallState !== 'Installed' &&
      !steamDownloading)
    command('Install in Steam','install-game');
  if (steamDownloading) command('Open Steam Downloads','open-downloads');
  command('Manage builds','store-versions');
  if (game.SteamInstallState === 'Installed')
    command('Launch options','steam-launch-options');
  command('Depots','store-depots');
  command('Fixes','store-fixes');
  command('LuaTools downloads','store-downloads');
  command('Back up saves','backup-local');
  command('Workshop','workshop');
  const status = document.createElement('div');
  status.className = 'status';
  status.setAttribute('role','status');
  status.textContent = statusText;
  panel.append(status);
  if (focusedAction) {
    const available = [...bar.children].filter(control => control.dataset.action && !control.disabled);
    const nextFocus = available.find(control => control.dataset.action === focusedAction) ?? available[0];
    nextFocus?.focus({preventScroll:true});
  }
  return next;
})()
