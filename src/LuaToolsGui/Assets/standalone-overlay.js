(() => {
  const games = __LUATOOLS_GAMES_JSON__;
  let nextAction = globalThis.luatoolsReviewChoice ?? null;
  globalThis.luatoolsReviewChoice = null;
  if (!nextAction) {
    if (globalThis.luatoolsSelectedFile) nextAction = { action: 'import-file' };
    else {
      nextAction = globalThis.luatoolsNextSteamAction ?? null;
      globalThis.luatoolsNextSteamAction = null;
    }
  }
  const key = 'luatools-local-overlay';
  const openKey = 'luatools.overlay.open';
  function wasOpen() {
    try { return sessionStorage.getItem(openKey) === '1'; }
    catch { return false; }
  }
  function rememberOpen(open) {
    try {
      if (open) sessionStorage.setItem(openKey, '1');
      else sessionStorage.removeItem(openKey);
    } catch { /* Steam may block storage; the panel still works in this document. */ }
  }
  let root = document.getElementById(key);
  if (root && (root.dataset.luatoolsVersion !== '13' || root !== globalThis.luatoolsOverlayRoot)) {
    root.remove();
    root = null;
  }
  if (!root) {
    root = document.createElement('div');
    root.id = key;
    root.dataset.luatoolsVersion = '13';
    root.style.cssText = 'position:fixed;right:20px;bottom:20px;z-index:2147483000;font:14px system-ui,sans-serif;color:#eee;';
    const shadow = root.attachShadow({mode:'closed'});
    const style = document.createElement('style');
    style.textContent = `
      *{box-sizing:border-box}button{font:inherit;cursor:pointer}
      .trigger{background:#1b2838;color:#fff;border:1px solid #66c0f4;border-radius:8px;padding:10px 16px;box-shadow:0 8px 24px #0008}
      .trigger:hover,.trigger:focus-visible{background:#26425e;outline:2px solid #66c0f4;outline-offset:2px}
      .panel{display:none;width:min(440px,calc(100vw - 40px));max-height:min(510px,calc(100vh - 100px));margin-bottom:10px;background:#171d25;border:1px solid #354454;border-radius:10px;box-shadow:0 20px 45px #000a;overflow:hidden}
      .panel.open{display:flex;flex-direction:column}.top{display:flex;align-items:center;justify-content:space-between;padding:15px 16px;border-bottom:1px solid #354454}
      .title{font-size:16px;font-weight:650}.close{color:#c5ced7;background:none;border:0;padding:4px 8px;border-radius:4px}.close:hover{background:#354454}
      .intro{color:#aebdcc;font-size:12px;line-height:1.45;padding:12px 16px}.list{overflow:auto;padding:0 10px 12px}
      .game{padding:10px 6px;border-top:1px solid #2b3540}.name{font-weight:550}.id{color:#94a6b5;font-size:11px;margin-top:3px}.empty{color:#aebdcc;padding:18px 8px}
      .flags{display:flex;flex-wrap:wrap;gap:5px;margin-top:8px}.flag{font-size:11px;color:#c9d6e2;background:#293747;border-radius:4px;padding:3px 6px}.flag.warn{color:#f4c78d;background:#463626}
      .tools{display:flex;gap:8px;padding:0 16px 10px}
      .import{padding:6px 10px;color:#a8d8fa;background:#23374a;border:1px solid #43556b;border-radius:5px;white-space:nowrap}
      .import:hover{background:#354f66}.import:disabled{opacity:.7}
      .review{margin:0 16px 10px;padding:10px;background:#202d3c;border:1px solid #43556b;border-radius:5px}
      .review p{margin:0 0 6px;color:#c9d6e2}.review[hidden]{display:none}
      .review .import{margin-right:8px}
      .search{min-width:0;flex:1;padding:8px 10px;color:#eee;background:#101720;border:1px solid #43556b;border-radius:5px;font:inherit}
      .search:focus-visible,.import:focus-visible,.actions a:focus-visible{outline:2px solid #66c0f4;outline-offset:2px}
      .actions{display:flex;flex-wrap:wrap;gap:8px;margin-top:10px}
      .actions a{color:#a8d8fa;background:#23374a;border-radius:4px;padding:5px 9px;text-decoration:none}
      .actions a:hover{background:#354f66}.empty[hidden],.game[hidden]{display:none}
      .details{margin-top:10px;color:#c9d6e2}.details summary{cursor:pointer;color:#9fd1f4;padding:3px 0}
      .details h3{font:inherit;font-weight:650;margin:10px 0 4px}.details ul{margin:0;padding-left:20px}
      .details li{margin:6px 0;overflow-wrap:anywhere}.details p{margin:4px 0}
      .detail-line{display:block;color:#aebdcc;font-size:12px}
    `;
    const panel = document.createElement('section');
    panel.className = 'panel';
    panel.setAttribute('aria-label', 'LuaTools local game status');
    const top = document.createElement('div');
    top.className = 'top';
    const title = document.createElement('span');
    title.className = 'title';
    title.textContent = 'LuaTools';
    const close = document.createElement('button');
    close.className = 'close';
    close.type = 'button';
    close.textContent = 'Close';
    close.addEventListener('click', () => setOpen(false));
    top.append(title, close);
    const intro = document.createElement('div');
    intro.setAttribute('role', 'status');
    intro.className = 'intro';
    intro.textContent = 'Install status comes from Steam. An imported Lua file shows separately.';
    const search = document.createElement('input');
    search.type = 'search';
    search.className = 'search';
    search.placeholder = 'Search local games';
    search.setAttribute('aria-label', 'Search local games by name or app ID');
    search.addEventListener('input', () => filterRows(list, search.value));
    const picker = document.createElement('input');
    picker.type = 'file';
    picker.accept = '.lua,.manifest,.zip';
    picker.hidden = true;
    const importButton = document.createElement('button');
    importButton.type = 'button';
    importButton.className = 'import';
    importButton.textContent = 'Import file';
    importButton.setAttribute('aria-label', 'Import a Lua file, depot manifest, or ZIP bundle');
    importButton.addEventListener('click', event => {
      if (event.isTrusted) picker.click();
    });
    picker.addEventListener('change', event => {
      if (!event.isTrusted || !picker.files?.length) return;
      globalThis.luatoolsSelectedFile = picker.files[0];
      picker.value = '';
      importButton.disabled = true;
      intro.textContent = 'Checking file…';
    });
    const review = document.createElement('section');
    review.className = 'review';
    review.hidden = true;
    review.setAttribute('aria-label', 'Review Lua replacement');
    function sendReviewChoice(action, message) {
      globalThis.luatoolsReviewChoice = { action };
      review.hidden = true;
      intro.textContent = message;
    }
    globalThis.luatoolsShowImportStatus = (message, preview) => {
      intro.textContent = message;
      importButton.disabled = Boolean(preview);
      review.replaceChildren();
      review.hidden = !preview;
      if (!preview) return;

      function describe(label, ids) {
        if (!ids.length) return;
        const line = document.createElement('p');
        const extra = ids.length > 12 ? ` (+${ids.length - 12} more)` : '';
        line.textContent = label + ': ' + ids.slice(0, 12).join(', ') + extra;
        review.append(line);
      }
      describe('Added app or depot IDs', preview.Added);
      describe('Removed app or depot IDs', preview.Removed);
      describe('Changed manifest pins', preview.ChangedPins);
      const note = document.createElement('p');
      note.textContent = 'A copy of your current Lua file will be saved. Other changes may be present.';
      const replace = document.createElement('button');
      replace.type = 'button';
      replace.className = 'import confirm-replace';
      replace.textContent = 'Replace Lua';
      replace.addEventListener('click', e => {
        if (e.isTrusted) sendReviewChoice('replace-lua', 'Saving backup and replacing Lua…');
      });
      const cancel = document.createElement('button');
      cancel.type = 'button';
      cancel.className = 'import cancel-import';
      cancel.textContent = 'Cancel';
      cancel.addEventListener('click', e => {
        if (e.isTrusted) sendReviewChoice('cancel-import', 'Canceling import…');
      });
      review.append(note, replace, cancel);
      if (panel.classList.contains('open')) cancel.focus();
    };
    const tools = document.createElement('div');
    tools.className = 'tools';
    tools.append(search, importButton, picker);
    const list = document.createElement('div');
    list.className = 'list';
    panel.append(top, intro, tools, review, list);
    const trigger = document.createElement('button');
    trigger.className = 'trigger';
    trigger.type = 'button';
    trigger.textContent = 'LuaTools';
    const startOpen = wasOpen();
    panel.classList.toggle('open', startOpen);
    trigger.setAttribute('aria-expanded', String(startOpen));
    function setOpen(open) {
      panel.classList.toggle('open', open);
      rememberOpen(open);
      trigger.setAttribute('aria-expanded', String(open));
      if (open) search.focus();
      else trigger.focus();
    }
    trigger.addEventListener('click', () => setOpen(!panel.classList.contains('open')));
    panel.addEventListener('keydown', event => {
      if (event.key === 'Escape') { event.stopPropagation(); setOpen(false); }
    });
    shadow.append(style, panel, trigger);
    document.body.append(root);
    globalThis.luatoolsOverlayRoot = root;
    globalThis.luatoolsOverlayShadow = shadow;
  }
  const shadow = globalThis.luatoolsOverlayShadow;
  const list = shadow.querySelector('.list');
  const snapshot = JSON.stringify(games);
  if (list.dataset.snapshot === snapshot) return nextAction;
  list.dataset.snapshot = snapshot;
  const openRows = new Set(Array.from(list.querySelectorAll('details[open]'), el => el.dataset.appId));
  const scrollTop = list.scrollTop;
  const active = shadow.activeElement;
  const focusedRow = active?.closest('.game')?.dataset.appId;
  const focusedAction = active?.dataset.overlayControl;
  list.replaceChildren();

  function filterRows(container, value) {
    const query = value.trim().toLocaleLowerCase();
    const rows = [...container.querySelectorAll('.game')];
    for (const row of rows)
      row.hidden = !row.dataset.search.includes(query);
    const empty = container.querySelector('.no-matches');
    if (empty) empty.hidden = rows.some(row => !row.hidden);
  }

  function gameActions(game) {
    const actions = document.createElement('div');
    actions.className = 'actions';
    const id = String(game.AppId);
    if (!/^[1-9][0-9]{0,9}$/.test(id) || Number(id) > 4294967295) return actions;
    function add(label, href, action) {
      const link = document.createElement('a');
      link.textContent = label;
      link.href = href;
      link.dataset.overlayControl = action ?? 'store';
      if (action) link.addEventListener('click', event => {
        event.preventDefault();
        if (!event.isTrusted) return;
        globalThis.luatoolsNextSteamAction = { action, appId: Number(id) };
        const status = shadow.querySelector('.intro');
        const message = action === 'fixes' ? 'Opening Fixes in LuaTools…' : 'Opening Steam…';
        status.textContent = message;
        setTimeout(() => {
          if (status.textContent === message)
            status.textContent = 'Install status comes from Steam. An imported Lua file shows separately.';
        }, 4000);
      });
      actions.append(link);
    }
    if (game.SteamInstallState === 'Installed') add('Play in Steam', 'steam://rungameid/' + id, 'play');
    else if (game.SteamInstallState === 'NotStarted') add('Install in Steam', 'steam://install/' + id, 'install');
    add('Library', 'steam://nav/games/details/' + id, 'library');
    add('Store', 'https://store.steampowered.com/app/' + id + '/');
    add('Fixes', 'luatools://fix/' + id, 'fixes');
    return actions;
  }

  function detailLine(container, message) {
    const line = document.createElement('span');
    line.className = 'detail-line';
    line.textContent = message;
    container.append(line);
  }

  function addSection(details, title, records, render, empty) {
    const heading = document.createElement('h3');
    heading.textContent = title;
    details.append(heading);
    if (!records.length) {
      const paragraph = document.createElement('p');
      paragraph.textContent = empty;
      details.append(paragraph);
      return;
    }
    const entries = document.createElement('ul');
    for (const record of records) {
      const item = document.createElement('li');
      render(item, record);
      entries.append(item);
    }
    details.append(entries);
  }

  function gameFiles(game) {
    const details = document.createElement('details');
    details.className = 'details';
    details.dataset.appId = String(game.AppId);
    details.open = openRows.has(details.dataset.appId);
    const summary = document.createElement('summary');
    summary.textContent = 'Lua, depots and fixes';
    summary.dataset.overlayControl = 'details';
    details.append(summary);

    addSection(details, 'Lua file', game.LuaFile ? [game.LuaFile] : [], (item, file) => {
      item.textContent = file;
      detailLine(item, game.LuaParsed ? 'Read by LuaTools' : 'Could not read this file');
    }, 'No Lua file imported');

    addSection(details, 'Depots and manifests', game.Depots, (item, depot) => {
      item.textContent = 'Depot ' + depot.DepotId;
      if (depot.InstalledManifest) detailLine(item, 'Steam installed manifest ' + depot.InstalledManifest);
      if (depot.LuaState === 'Pinned') detailLine(item, 'Lua pinned manifest ' + depot.LuaManifest);
      if (depot.LuaState === 'Unpinned') detailLine(item, 'Lua pin disabled (' + depot.LuaManifest + ')');
      if (depot.LuaState === 'Declared') detailLine(item, 'Declared in Lua without a version pin');
      if (depot.LuaState === 'Disabled') detailLine(item, 'Depot disabled in Lua');
      if (depot.CacheState) {
        const message = { Valid: 'Valid', Missing: 'Missing', Invalid: 'Invalid' }[depot.CacheState];
        detailLine(item, message + ' in cache: ' + depot.CacheManifest);
      }
    }, 'No depots found in the Steam manifest or Lua file');

    addSection(details, 'Fix history', game.Fixes, (item, fix) => {
      item.textContent = fix.Id || 'Recorded fix';
      detailLine(item, fix.FileCount + ' file' + (fix.FileCount === 1 ? '' : 's') + ' in the revert record');
      const applied = new Date(fix.AppliedAt);
      if (Number.isFinite(applied.getTime())) detailLine(item, 'Recorded ' + applied.toLocaleString());
    }, 'No local fix records');
    return details;
  }
  if (!games.length) {
    const empty = document.createElement('div');
    empty.className = 'empty';
    empty.textContent = 'No local Steam games or imported Lua files found.';
    list.append(empty);
  } else {
    for (const game of games) {
      const row = document.createElement('div');
      row.className = 'game';
      row.dataset.appId = String(game.AppId);
      row.dataset.search = (game.Name + ' ' + game.AppId).toLocaleLowerCase();
      const name = document.createElement('div');
      name.className = 'name';
      name.textContent = game.Name;
      const id = document.createElement('div');
      id.className = 'id';
      id.textContent = 'App ID ' + game.AppId;
      const flags = document.createElement('div');
      flags.className = 'flags';
      const flag = (label, warn = false) => {
        const el = document.createElement('span');
        el.className = 'flag' + (warn ? ' warn' : '');
        el.textContent = label;
        flags.append(el);
      };
      flag(game.LuaImported ? 'Lua imported' : 'No Lua imported', !game.LuaImported);
      const install = game.SteamInstallState;
      if (install === 'Downloading') {
        const percent = Math.floor(100 * game.BytesDownloaded / game.BytesToDownload);
        flag(`Download ${percent}%`, true);
      } else if (install === 'Staging') {
        flag('Steam is staging files', true);
      } else if (install === 'Installed') {
        flag('Steam reports installed');
      } else if (install === 'Incomplete') {
        flag('Install incomplete', true);
      } else {
        flag('No Steam install', true);
      }
      if (game.ManifestFetchStatus) flag(game.ManifestFetchStatus);
      if (game.PinnedManifests)
        flag(`${game.ValidPinnedManifests}/${game.PinnedManifests} valid pinned manifests`,
          game.ValidPinnedManifests !== game.PinnedManifests);
      const actions = gameActions(game);
      if (game.CanFetchManifests || game.ManifestFetchRunning) {
        const fetch = document.createElement('button');
        fetch.className = 'import';
        fetch.type = 'button';
        fetch.dataset.overlayControl = 'fetch-manifests';
        fetch.disabled = game.ManifestFetchRunning;
        fetch.textContent = game.ManifestFetchRunning ? 'Fetching…' : 'Fetch manifests';
        fetch.addEventListener('click', event => {
          if (!event.isTrusted) return;
          globalThis.luatoolsNextSteamAction = { action: 'fetch-manifests', appId: game.AppId };
          fetch.disabled = true;
          fetch.textContent = 'Fetching…';
        });
        actions.append(fetch);
      }
      row.append(name, id, flags, actions, gameFiles(game));
      list.append(row);
    }
  }
  if (games.length) {
    const empty = document.createElement('div');
    empty.className = 'empty no-matches';
    empty.textContent = 'No games match your search.';
    empty.setAttribute('role', 'status');
    list.append(empty);
  }
  filterRows(list, shadow.querySelector('.search').value);
  if (focusedRow && focusedAction) {
    const row = Array.from(list.querySelectorAll('.game')).find(item => item.dataset.appId === focusedRow);
    if (row && !row.hidden) {
      const action = Array.from(row.querySelectorAll('[data-overlay-control]'))
        .find(item => item.dataset.overlayControl === focusedAction && !item.disabled);
      (action ?? row.querySelector('summary'))?.focus({preventScroll: true});
    }
  }
  list.scrollTop = scrollTop;
  return nextAction;
})()
