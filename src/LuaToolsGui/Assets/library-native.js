(() => {
  'use strict';
  const shell = location.pathname === '/index.html';
  if (location.origin !== 'https://steamloopback.host' ||
      !(shell || location.pathname.startsWith('/routes/library/') ||
        location.pathname === '/routes/')) return null;
  const games = __LUATOOLS_GAMES_JSON__;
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
  const anchor = shell ? details.firstElementChild :
    details.querySelector('[class*="appdetails_Header"]') ||
    details.querySelector('[class*="appdetails_PlayBar"]') ||
    details.querySelector('[class*="appdetails_Gamelogo"]');
  if (!anchor) { removeStalePanel(); return null; }

  let root = document.getElementById('luatools-library-controls');
  if (!root) {
    root = document.createElement('section');
    root.id = 'luatools-library-controls';
    root.attachShadow({mode:'open'});
  }
  if (root.parentElement !== details) details.insertBefore(root,anchor.nextSibling);
  const sig = JSON.stringify([game.LuaImported,game.SteamInstallState,game.Name]);
  if (state.appId !== appId) {
    state.busy = null;
    state.appId = appId;
    state.lastRender = null;
    globalThis.luatoolsLibraryStatus = null;
  } else if (state.lastState && state.lastState !== sig) {
    state.busy = null;
  }
  state.lastState = sig;
  if (Date.now() - state.busyAt > (state.busy === 'install-game' ? 25000 : 5000))
    state.busy = null;
  const next = globalThis.luatoolsStoreActions?.shift() ?? null;
  const shadow = root.shadowRoot;
  const statusText = globalThis.luatoolsLibraryStatus ??
    (game.SteamInstallState === 'Installed' ? 'Installed in Steam' :
     game.LuaImported ? 'Lua imported' : 'Not imported');
  if (state.lastStatus !== statusText && state.lastStatus != null && state.busy)
    state.busy = null;
  state.lastStatus = statusText;
  const renderKey = JSON.stringify([appId,sig,state.busy,statusText]);
  // CDP polls repeatedly; tearing down Steam buttons on every poll loses keyboard
  // and controller focus and can swallow a real click before it reaches our handler.
  if (state.lastRender === renderKey && shadow.children.length > 0) return next;
  const focusedText = shadow.activeElement?.textContent ?? null;
  state.lastRender = renderKey;
  shadow.replaceChildren();
  const style = document.createElement('style');
  style.textContent = `
    :host{display:block;max-width:100%}
    .lt{padding:10px 12px;margin:8px 0;background:#202b37;color:#eee;
        font:13px system-ui,sans-serif;border-radius:8px;border:1px solid #455d76}
    .bar{display:flex;gap:8px;align-items:center;flex-wrap:wrap}
    button{padding:7px 10px;background:#344d64;border:1px solid #6a8097;
        border-radius:4px;color:#eee;cursor:pointer}
    button:hover{background:#42637f}
    button:disabled{opacity:.7;cursor:wait}
    .spin{width:12px;height:12px;border:2px solid #a7cce4;
        border-top-color:transparent;border-radius:50%;display:inline-block;
        margin-left:6px;animation:rotate .7s linear infinite}
    .status{margin-top:6px;opacity:.9}
    @keyframes rotate{to{transform:rotate(360deg)}}
  `;
  const panel = document.createElement('div');
  panel.className = 'lt';
  shadow.append(style,panel);
  const bar = document.createElement('div');
  bar.className = 'bar';
  panel.append(bar);
  const header = document.createElement('strong');
  header.textContent = 'LuaTools · ' + game.Name;
  bar.append(header);

  const command = (title,action) => {
    const button = document.createElement('button');
    button.type = 'button';
    button.textContent = title;
    const isBusy = state.busy === action;
    button.disabled = Boolean(state.busy);
    if (isBusy) {
      button.setAttribute('aria-busy','true');
      const spinner = document.createElement('span');
      spinner.className = 'spin';
      spinner.setAttribute('aria-hidden','true');
      button.append(spinner);
    }
    button.addEventListener('click', event => {
      if (!event.isTrusted || state.busy) return;
      globalThis.luatoolsStoreActions ??= [];
      if (globalThis.luatoolsStoreActions.some(x =>
          x.action === action && x.appId === appId)) return;
      globalThis.luatoolsStoreActions.push({action,appId});
      state.busy = action;
      state.busyAt = Date.now();
      button.disabled = true;
      button.setAttribute('aria-busy','true');
      const spinner = document.createElement('span');
      spinner.className = 'spin';
      spinner.setAttribute('aria-hidden','true');
      button.append(spinner);
    });
    bar.append(button);
  };
  if (game.LuaImported && game.SteamInstallState !== 'Installed' &&
      !['Downloading','Staging'].includes(game.SteamInstallState))
    command('Install with LuaTools','install-game');
  command('Manage','desktop-builds');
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
