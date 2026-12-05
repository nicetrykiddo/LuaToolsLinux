(() => {
  const games = __LUATOOLS_GAMES_JSON__;
  const overlaySettings = __LUATOOLS_SETTINGS_JSON__;
  const settingChanges = globalThis.luatoolsSettingChanges ??= new Map();
  const downloadActions = globalThis.luatoolsDownloadActions ??= new Map();
  let nextAction = globalThis.luatoolsReviewChoice ?? null;
  globalThis.luatoolsReviewChoice = null;
  if (!nextAction && globalThis.luatoolsFixAction) {
    nextAction = globalThis.luatoolsFixAction;
    globalThis.luatoolsFixAction = null;
  }
  if (!nextAction) {
    if (globalThis.luatoolsSelectedFile) nextAction = { action: 'import-file' };
    else {
      nextAction = globalThis.luatoolsNextSteamAction ?? null;
      globalThis.luatoolsNextSteamAction = null;
    }
  }
  if (!nextAction && settingChanges.size) {
    const [setting, value] = settingChanges.entries().next().value;
    settingChanges.delete(setting);
    nextAction = { action: 'set-overlay-setting', setting, value };
  }
  if (!nextAction && downloadActions.size) {
    const [appId, action] = downloadActions.entries().next().value;
    downloadActions.delete(appId);
    nextAction = { action, appId };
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
  if (root && (root.dataset.luatoolsVersion !== '20' || root !== globalThis.luatoolsOverlayRoot)) {
    root.remove();
    root = null;
  }
  if (!root) {
    root = document.createElement('div');
    root.id = key;
    root.dataset.luatoolsVersion = '20';
    root.style.cssText = 'position:fixed;right:20px;bottom:20px;z-index:2147483000;font:14px system-ui,sans-serif;color:#eee;';
    const shadow = root.attachShadow({mode:'closed'});
    const style = document.createElement('style');
    style.textContent = `
      *{box-sizing:border-box}[hidden]{display:none!important}
      button,select{font:inherit}button{cursor:pointer}
      :where(button,a,input,select,summary,textarea):focus-visible{outline:2px solid #7ed3fa;outline-offset:2px}
      ::selection{background:#87cdeb;color:#101b24}
      .trigger{background:#1b2838;color:#fff;border:1px solid #66c0f4;border-radius:8px;padding:10px 16px;box-shadow:0 8px 24px #0008}
      .trigger:hover,.trigger:focus-visible{background:#26425e;outline:2px solid #66c0f4;outline-offset:2px}
      .panel{display:none;width:min(460px,calc(100vw - 40px));max-height:min(600px,calc(100dvh - 90px));margin-bottom:10px;background:#171d25;border:1px solid #354454;border-radius:12px;overflow:hidden}
      .panel.open{display:flex;flex-direction:column}.top{display:flex;align-items:center;justify-content:space-between;padding:15px 16px;border-bottom:1px solid #354454}
      .title{font-size:16px;font-weight:650}.header-actions{display:flex;flex-wrap:wrap;justify-content:flex-end;gap:4px}
      .overlay-settings{margin:0 16px 12px;padding:8px 0;border-block:1px solid #2b3540;color:#d5e3f0}
      .overlay-settings label{display:flex;align-items:center;gap:8px;margin:5px 0}
      .overlay-settings .filter{margin-left:auto}.settings-note{margin:0 0 8px;color:#b7c7d7;font-size:12px}
      .account{display:flex;flex-wrap:wrap;gap:8px;align-items:center;margin-top:10px}.account p{margin:0;flex:1 1 160px}
      .saved-builds{display:flex;align-items:center;flex-wrap:wrap;gap:8px;margin:6px 0 10px}
      .saved-builds .filter{max-width:100%}
      .close{color:#c5ced7;background:none;border:0;padding:4px 8px;border-radius:4px}.close:hover,.close[aria-expanded=true]{background:#354454}
      .intro,.help{color:#b7c7d7;font-size:12px;line-height:1.5;margin:0 16px 12px}
      .intro{background:#253548;color:#e1efff;border-radius:5px;padding:8px 10px}
      .help summary{cursor:pointer;color:#b9d9f3}.help p{margin:4px 0 0}
      .scroll{overflow:auto;overscroll-behavior:contain;padding:0 16px 12px;scrollbar-color:#586c82 transparent}
      .panel.show-downloads .tools,.panel.show-downloads .help,.panel.show-downloads .game-list{display:none}
      .downloads-panel{padding-top:12px}.downloads-panel h2{font-size:15px;margin:0}
      .downloads-head{display:flex;gap:8px;flex-wrap:wrap;justify-content:space-between;align-items:center}
      .download-job{padding:10px 0;border-bottom:1px solid #2b3540}.download-job p{margin:4px 0;color:#b7c7d7}
      .download-job .import{margin:4px 6px 0 0}
      .store-results{padding:8px 0 12px;border-top:1px solid #2b3540}
      .store-results h3{font:inherit;font-weight:650;margin:0 0 6px}
      .store-results p{color:#b7c7d7;margin:6px 0}
      .store-results a{display:block;padding:6px 0;color:#b9d9f3;overflow-wrap:anywhere}
      .game{padding:12px 0;border-top:1px solid #2b3540}.name{font-weight:650}.empty{color:#b7c7d7;padding:16px 0}
      .game-head{display:flex;align-items:center;justify-content:space-between;gap:12px}.game-head>div{min-width:0}
      .game-head .name{overflow-wrap:anywhere}.game-head .flags{margin-top:4px}
      .game-head .primary{flex:none;color:#0e202d;background:#a3d7f4;text-decoration:none;border-radius:4px;padding:7px 10px;font-weight:650}
      .game-head .primary:hover{background:#cbecff}
      .flags{display:flex;flex-wrap:wrap;gap:5px;margin-top:8px}.flag{font-size:11px;color:#c9d6e2;background:#293747;border-radius:4px;padding:3px 6px}.flag.warn{color:#f4c78d;background:#463626}
      .tools{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:8px;padding:12px 16px}
      .tools .import{grid-column:2;grid-row:1}
      .filter{min-width:0;color:#e0ebf7;background:#202d3c;border:1px solid #43556b;border-radius:5px;padding:6px}
      .tools .search{grid-column:1;grid-row:1}
      .tools .filter{grid-column:1/-1}
      @media (max-width:400px){.tools{grid-template-columns:1fr}.tools .import,.tools .search,.tools .filter{grid-column:1;grid-row:auto}.game-head{align-items:flex-start;flex-direction:column}}
      .import{padding:6px 10px;color:#a8d8fa;background:#23374a;border:1px solid #43556b;border-radius:5px;white-space:nowrap}
      .import:hover{background:#354f66}.import:disabled{opacity:.7}
      .review{margin:0 16px 10px;padding:10px;background:#202d3c;border:1px solid #43556b;border-radius:5px}
      .review p{margin:0 0 6px;color:#c9d6e2}.review[hidden]{display:none}
      .fix-review{margin:8px 0;padding:8px;border:1px solid #43556b;border-radius:5px}
      .fix-review p{margin:0 0 8px;color:#c9d6e2}
      .details li>.import{margin-top:6px}
      .review .import{margin-right:8px}
      .search{min-width:0;flex:1;padding:8px 10px;color:#eee;background:#101720;border:1px solid #43556b;border-radius:5px;font:inherit}
      .search:focus-visible,.import:focus-visible,.actions a:focus-visible{outline:2px solid #66c0f4;outline-offset:2px}
      .actions{display:flex;flex-wrap:wrap;gap:8px;margin-top:10px}
      .actions a{color:#a8d8fa;background:#23374a;border-radius:4px;padding:5px 9px;text-decoration:none}
      .actions a:hover{background:#354f66}.empty[hidden],.game[hidden]{display:none}
      .details{margin-top:10px;color:#c9d6e2}.details summary{cursor:pointer;color:#9fd1f4;padding:3px 0}
      .report-text{width:100%;min-height:84px;margin-top:8px;color:#e0ebf7;background:#101720;border:1px solid #43556b;border-radius:5px;padding:8px;font:12px ui-monospace,monospace}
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
    const headerActions = document.createElement('div');
    headerActions.className = 'header-actions';
    const settingsButton = document.createElement('button');
    settingsButton.type = 'button';
    settingsButton.className = 'close';
    settingsButton.textContent = 'Settings';
    settingsButton.setAttribute('aria-expanded', 'false');
    const downloads = document.createElement('button');
    downloads.type = 'button';
    downloads.className = 'close';
    downloads.textContent = 'Downloads';
    downloads.setAttribute('aria-expanded', 'false');
    downloads.setAttribute('aria-controls', 'luatools-downloads');
    headerActions.append(downloads, settingsButton, close);
    top.append(title, headerActions);
    const intro = document.createElement('div');
    intro.setAttribute('role', 'status');
    intro.className = 'intro';
    intro.hidden = true;
    function showStatus(message) {
      intro.textContent = message ?? '';
      intro.hidden = !message;
    }
    globalThis.luatoolsShowStatus = showStatus;
    const settingsPanel = document.createElement('section');
    settingsPanel.className = 'overlay-settings';
    settingsPanel.hidden = true;
    settingsPanel.setAttribute('aria-label', 'LuaTools settings');
    settingsButton.setAttribute('aria-controls', 'luatools-settings');
    settingsPanel.id = 'luatools-settings';
    settingsButton.addEventListener('click', () => {
      settingsPanel.hidden = !settingsPanel.hidden;
      settingsButton.setAttribute('aria-expanded', String(!settingsPanel.hidden));
      if (!settingsPanel.hidden) showDownloads(false);
    });
    const updateLabel = document.createElement('label');
    const autoUpdate = document.createElement('input');
    autoUpdate.type = 'checkbox';
    updateLabel.append(autoUpdate, 'Use current Steam versions for new imports');
    const updateHelp = document.createElement('p');
    updateHelp.className = 'settings-note';
    updateHelp.textContent = 'Build-specific files keep their version pins.';
    const dnsLabel = document.createElement('label');
    dnsLabel.textContent = 'DNS mode';
    const dnsMode = document.createElement('select');
    dnsMode.className = 'filter';
    for (const [value, label] of [['Auto', 'Automatic'], ['Always', 'Always use secure DNS'], ['Never', 'Use system DNS']]) {
      const option = document.createElement('option');
      option.value = value;
      option.textContent = label;
      dnsMode.append(option);
    }
    dnsLabel.append(dnsMode);
    const account = document.createElement('div');
    account.className = 'account';
    const accountStatus = document.createElement('p');
    accountStatus.className = 'settings-note';
    accountStatus.setAttribute('role', 'status');
    const signInButton = document.createElement('button');
    signInButton.type = 'button';
    signInButton.className = 'import';
    signInButton.addEventListener('click', event => {
      if (!event.isTrusted) return;
      const action = signInButton.dataset.action;
      globalThis.luatoolsNextSteamAction = { action };
      signInButton.disabled = true;
      accountStatus.textContent = action === 'sign-in' ? 'Opening your browser…' : 'Cancelling sign-in…';
    });
    account.append(accountStatus, signInButton);
    settingsPanel.append(updateLabel, updateHelp, dnsLabel, account);
    autoUpdate.addEventListener('change', event => {
      if (!event.isTrusted) return;
      settingChanges.set('auto-update', String(autoUpdate.checked));
      showStatus('Saving setting…');
    });
    dnsMode.addEventListener('change', event => {
      if (!event.isTrusted) return;
      settingChanges.set('dns', dnsMode.value);
      showStatus('Saving setting…');
    });
    globalThis.luatoolsSyncSettings = (values, inFlight) => {
      if (inFlight !== 'auto-update' && !settingChanges.has('auto-update'))
        autoUpdate.checked = values.AutoUpdateApps;
      if (inFlight !== 'dns' && !settingChanges.has('dns'))
        dnsMode.value = values.DnsMode;
      if (inFlight === 'sign-in' || inFlight === 'cancel-sign-in') return;
      const message = values.SignInPending ? 'Finish signing in with Discord in your browser.' :
        values.SignInMessage ?? (values.HasSavedSession ? 'A lua.tools sign-in is saved on this computer.' :
          'Sign in to lua.tools to sync missing manifests.');
      if (accountStatus.textContent !== message) accountStatus.textContent = message;
      signInButton.dataset.action = values.SignInPending ? 'cancel-sign-in' : 'sign-in';
      signInButton.textContent = values.SignInPending ? 'Cancel sign-in' :
        values.HasSavedSession ? 'Sign in again' : 'Sign in';
      signInButton.disabled = false;
    };
    globalThis.luatoolsBuildSelections = new Map();
    const search = document.createElement('input');
    search.type = 'search';
    search.className = 'search';
    search.placeholder = 'Search by name or App ID';
    search.maxLength = 100;
    search.setAttribute('aria-label', 'Find a game by name or App ID');
    const filter = document.createElement('select');
    filter.className = 'filter';
    filter.setAttribute('aria-label', 'Filter games');
    for (const [value, label] of [
      ['all', 'All local games'], ['installed', 'Installed'], ['imported', 'Imported files'],
      ['missing', 'Missing manifests']
    ]) {
      const option = document.createElement('option');
      option.value = value;
      option.textContent = label;
      filter.append(option);
    }
    const updateFilter = () => filterRows(list, search.value, filter.value);
    const updateSearch = () => { updateFilter(); scheduleStoreSearch(); };
    search.addEventListener('input', updateSearch);
    filter.addEventListener('change', updateSearch);
    const picker = document.createElement('input');
    picker.type = 'file';
    picker.accept = '.lua,.manifest,.zip';
    picker.hidden = true;
    const importButton = document.createElement('button');
    importButton.type = 'button';
    importButton.className = 'import';
    importButton.textContent = 'Add files';
    importButton.setAttribute('aria-label', 'Import a Lua file, depot manifest, or ZIP bundle');
    importButton.addEventListener('click', event => {
      if (event.isTrusted) picker.click();
    });
    picker.addEventListener('change', event => {
      if (!event.isTrusted || !picker.files?.length) return;
      globalThis.luatoolsSelectedFile = picker.files[0];
      picker.value = '';
      importButton.disabled = true;
      showStatus('Checking the selected file…');
    });
    const review = document.createElement('section');
    review.className = 'review';
    review.hidden = true;
    review.setAttribute('aria-label', 'Review Lua replacement');
    function sendReviewChoice(action, message) {
      globalThis.luatoolsReviewChoice = { action };
      review.hidden = true;
      showStatus(message);
    }
    globalThis.luatoolsShowImportStatus = (message, preview) => {
      showStatus(message);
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
    tools.append(search, importButton, filter, picker);
    const help = document.createElement('details');
    help.className = 'help';
    const helpLabel = document.createElement('summary');
    helpLabel.textContent = 'What can I add?';
    const helpCopy = document.createElement('p');
    helpCopy.textContent = 'Choose Add files if you have a Lua file, a .manifest file, or a ZIP bundle. Steam handles game installs. Open Game details to see the files LuaTools manages.';
    help.append(helpLabel, helpCopy);
    const list = document.createElement('div');
    list.className = 'list';
    const results = document.createElement('section');
    results.className = 'store-results';
    results.hidden = true;
    results.setAttribute('aria-label', 'Steam Store results');
    const scroll = document.createElement('div');
    scroll.className = 'scroll';
    const gameList = document.createElement('div');
    gameList.className = 'game-list';
    gameList.append(list, results);
    const downloadsPanel = document.createElement('section');
    downloadsPanel.className = 'downloads-panel';
    downloadsPanel.id = 'luatools-downloads';
    downloadsPanel.setAttribute('aria-label', 'LuaTools manifest downloads');
    downloadsPanel.hidden = true;
    const downloadsHeader = document.createElement('div');
    downloadsHeader.className = 'downloads-head';
    const downloadsTitle = document.createElement('h2');
    downloadsTitle.textContent = 'Manifest downloads';
    const nativeDownloads = document.createElement('button');
    nativeDownloads.type = 'button';
    nativeDownloads.className = 'import';
    nativeDownloads.textContent = 'Open Steam Downloads';
    nativeDownloads.addEventListener('click', event => {
      if (event.isTrusted) globalThis.luatoolsNextSteamAction = { action: 'open-downloads' };
    });
    downloadsHeader.append(downloadsTitle, nativeDownloads);
    const downloadList = document.createElement('div');
    downloadsPanel.append(downloadsHeader, downloadList);
    function showDownloads(open) {
      panel.classList.toggle('show-downloads', open);
      downloadsPanel.hidden = !open;
      downloads.setAttribute('aria-expanded', String(open));
      if (open) {
        settingsPanel.hidden = true;
        settingsButton.setAttribute('aria-expanded', 'false');
      }
      scroll.scrollTop = 0;
    }
    downloads.addEventListener('click', () => showDownloads(downloadsPanel.hidden));
    scroll.append(gameList, downloadsPanel);
    globalThis.luatoolsRenderDownloads = (jobs, eligibleIds) => {
      const snapshot = JSON.stringify([jobs, eligibleIds]);
      if (downloadList.dataset.snapshot === snapshot) return;
      downloadList.dataset.snapshot = snapshot;
      const focused = shadow.activeElement;
      const focusedId = focused?.closest('.download-job')?.dataset.appId;
      const focusedAction = focused?.dataset.action;
      const rows = [];
      for (const job of jobs) {
        const row = document.createElement('div');
        row.className = 'download-job';
        row.dataset.appId = String(job.AppId);
        const title = document.createElement('strong');
        title.textContent = job.Title;
        const status = document.createElement('p');
        status.setAttribute('role', 'status');
        status.textContent = job.Message ? job.Label + ' · ' + job.Message : job.Label;
        row.append(title, status);
        const add = (label, action) => {
          const button = document.createElement('button');
          button.type = 'button';
          button.className = 'import';
          button.dataset.action = action;
          button.textContent = label;
          button.addEventListener('click', event => {
            if (event.isTrusted) downloadActions.set(job.AppId, action);
          });
          row.append(button);
        };
        if (job.Label === 'Queued' || job.Label === 'Downloading') add('Pause', 'pause-manifests');
        if (job.Label === 'Paused') add('Resume', 'resume-manifests');
        if (job.Pending && job.Label !== 'Cancelling') add('Cancel', 'cancel-manifests');
        if (!job.Pending) {
          if (eligibleIds.includes(job.AppId)) add('Retry', 'fetch-manifests');
          add('Remove', 'remove-manifests');
        }
        rows.push(row);
      }
      if (!rows.length) {
        const empty = document.createElement('p');
        empty.className = 'empty';
        empty.textContent = 'No manifest downloads yet. Import game files or open Game details to sync.';
        rows.push(empty);
      }
      downloadList.replaceChildren(...rows);
      if (focusedId) {
        const row = rows.find(element => element.dataset.appId === focusedId);
        const action = Array.from(row?.querySelectorAll('button') ?? []).find(item => item.dataset.action === focusedAction);
        (action ?? row?.querySelector('button') ?? downloads).focus({preventScroll: true});
      }
    };
    let searchDelay;
    let storeRequest;

    function scheduleStoreSearch() {
      clearTimeout(searchDelay);
      storeRequest?.abort();
      const term = search.value.trim();
      results.hidden = true;
      results.replaceChildren();
      if (term.length < 2 || filter.value !== 'all') return;
      searchDelay = setTimeout(() => searchStore(term), 350);
    }

    async function searchStore(term) {
      const heading = document.createElement('h3');
      heading.textContent = 'Steam Store';
      const status = document.createElement('p');
      status.setAttribute('role', 'status');
      results.append(heading, status);
      results.hidden = false;
      const link = (title, href) => {
        const item = document.createElement('a');
        item.textContent = title;
        item.href = href;
        results.append(item);
      };
      const isLocal = id => Array.from(list.querySelectorAll('.game'))
        .some(row => row.dataset.appId === String(id));
      if (/^[1-9][0-9]{0,9}$/.test(term) && Number(term) <= 4294967295) {
        if (isLocal(term)) { results.hidden = true; return; }
        status.textContent = 'Open this App ID in Steam.';
        link('View App ID ' + term, '/app/' + term + '/');
        return;
      }

      const request = new AbortController();
      storeRequest = request;
      status.textContent = 'Searching Steam…';
      try {
        const endpoint = new URL('/api/storesearch/', location.origin);
        endpoint.searchParams.set('term', term);
        endpoint.searchParams.set('l', 'english');
        endpoint.searchParams.set('cc', 'US');
        const response = await fetch(endpoint, { signal: request.signal, credentials: 'omit' });
        if (!response.ok) throw new Error('Steam search failed');
        const data = await response.json();
        if (request.signal.aborted || search.value.trim() !== term || filter.value !== 'all') return;
        const matches = (Array.isArray(data.items) ? data.items : [])
          .filter(item => Number.isInteger(item.id) && item.id > 0 && item.id <= 4294967295 &&
            typeof item.name === 'string' && !isLocal(item.id)).slice(0, 6);
        for (const game of matches) link(game.name, '/app/' + game.id + '/');
        status.textContent = matches.length ? '' : 'No additional Store matches.';
        status.hidden = matches.length > 0;
      } catch {
        if (request.signal.aborted) return;
        status.textContent = 'Steam search is unavailable here.';
        link('Search in the Store', '/search/?term=' + encodeURIComponent(term));
      }
    }
    panel.append(top, tools, settingsPanel, help, intro, review, scroll);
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
      if (open) (downloadsPanel.hidden ? search : downloads).focus();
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
  globalThis.luatoolsSyncSettings(overlaySettings, nextAction?.setting ?? nextAction?.action);
  globalThis.luatoolsRenderDownloads(overlaySettings.ManifestJobs ?? [],
    games.filter(game => game.CanFetchManifests).map(game => game.AppId));
  const shadow = globalThis.luatoolsOverlayShadow;
  const list = shadow.querySelector('.list');
  const scroll = shadow.querySelector('.scroll');
  const snapshot = JSON.stringify(games);
  if (list.dataset.snapshot === snapshot) return nextAction;
  list.dataset.snapshot = snapshot;
  const openRows = new Set(Array.from(list.querySelectorAll('details[open]'), el => el.dataset.appId));
  const scrollTop = scroll.scrollTop;
  const active = shadow.activeElement;
  const focusedRow = active?.closest('.game')?.dataset.appId;
  const focusedAction = active?.dataset.overlayControl;
  list.replaceChildren();

  function filterRows(container, value, mode) {
    const query = value.trim().toLocaleLowerCase();
    const rows = [...container.querySelectorAll('.game')];
    for (const row of rows)
      row.hidden = !row.dataset.search.includes(query) ||
        (mode !== 'all' && row.dataset[mode] !== 'true');
    const empty = container.querySelector('.no-matches');
    if (empty) empty.hidden = rows.some(row => !row.hidden);
  }

  function gameActions(game, primary) {
    const actions = document.createElement('div');
    actions.className = 'actions';
    const id = String(game.AppId);
    if (!/^[1-9][0-9]{0,9}$/.test(id) || Number(id) > 4294967295) return actions;
    function add(label, href, action) {
      const link = document.createElement('a');
      if (primary) link.className = 'primary';
      link.textContent = label;
      link.href = href;
      link.dataset.overlayControl = action ?? 'store';
      if (action) link.addEventListener('click', event => {
        event.preventDefault();
        if (!event.isTrusted) return;
        globalThis.luatoolsNextSteamAction = { action, appId: Number(id) };
        const message = action === 'fixes' ? 'Opening Fixes in LuaTools…' : 'Opening Steam…';
        globalThis.luatoolsShowStatus(message);
        setTimeout(() => {
          if (shadow.querySelector('.intro').textContent === message) globalThis.luatoolsShowStatus(null);
        }, 4000);
      });
      actions.append(link);
    }
    if (primary) {
      if (game.SteamInstallState === 'Installed') add('Play', 'steam://rungameid/' + id, 'play');
      else if (game.SteamInstallState === 'NotStarted') add('Install in Steam', 'steam://install/' + id, 'install');
      else add('Open Library', 'steam://nav/games/details/' + id, 'library');
    } else {
      if (game.SteamInstallState === 'Installed' || game.SteamInstallState === 'NotStarted')
        add('Library', 'steam://nav/games/details/' + id, 'library');
      add('Store page', 'https://store.steampowered.com/app/' + id + '/');
      add('Fixes', 'luatools://fix/' + id, 'fixes');
      if (game.CanFetchManifests || game.ManifestFetchRunning) {
        const fetch = document.createElement('button');
        fetch.className = 'import';
        fetch.type = 'button';
        fetch.dataset.overlayControl = 'fetch-manifests';
        fetch.disabled = game.ManifestFetchRunning;
        fetch.textContent = game.ManifestFetchRunning ? 'See Downloads' : game.ManifestFetchStatus ? 'Retry manifest sync' : 'Fetch manifests';
        fetch.addEventListener('click', event => {
          if (!event.isTrusted) return;
          globalThis.luatoolsNextSteamAction = { action: 'fetch-manifests', appId: game.AppId };
          fetch.disabled = true;
          fetch.textContent = 'Fetching…';
        });
        actions.append(fetch);
      }
    }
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
    summary.textContent = 'Game details';
    summary.dataset.overlayControl = 'details';
    details.append(summary);

    const appId = document.createElement('p');
    appId.textContent = 'Steam App ID: ' + game.AppId;
    const actions = gameActions(game, false);
    const report = document.createElement('button');
    report.type = 'button';
    report.className = 'import';
    report.dataset.overlayControl = 'copy-report';
    report.textContent = 'Copy report';
    report.addEventListener('click', async event => {
      if (!event.isTrusted) return;
      const text = [
        game.Name + ' (' + game.AppId + ')',
        'Steam install: ' + game.SteamInstallState,
        'Lua file: ' + (game.LuaFile ?? 'None'),
        ...game.Depots.map(depot => 'Depot ' + depot.DepotId + ': installed ' + (depot.InstalledManifest ?? '—') +
          ', Lua ' + (depot.LuaManifest ?? '—') + ' (' + depot.LuaState + '), cache ' + (depot.CacheState ?? '—')),
        ...game.Fixes.map(fix => 'Fix record: ' + fix.Id + ', ' + fix.FileCount + ' file(s)'),
      ].join('\n');
      try {
        await navigator.clipboard.writeText(text);
        globalThis.luatoolsShowStatus('Game report copied.');
      } catch {
        let field = details.querySelector('.report-text');
        if (!field) {
          field = document.createElement('textarea');
          field.className = 'report-text';
          field.readOnly = true;
          field.setAttribute('aria-label', 'Game report');
          actions.after(field);
        }
        field.value = text;
        field.select();
        globalThis.luatoolsShowStatus('Select and copy the report with Ctrl+C.');
      }
    });
    actions.append(report);
    details.append(appId, actions);

    if (game.SavedBuilds?.length) {
      const label = document.createElement('h3');
      label.textContent = 'Saved Lua builds';
      const controls = document.createElement('div');
      controls.className = 'saved-builds';
      const picker = document.createElement('select');
      picker.className = 'filter';
      picker.dataset.overlayControl = 'build-select';
      picker.setAttribute('aria-label', 'Saved build for ' + game.Name);
      const active = game.SavedBuilds.find(build => build.Active);
      for (const build of game.SavedBuilds) {
        const option = document.createElement('option');
        option.value = build.Hash;
        option.textContent = build.Label + (build.Active ? ' (active)' : '') + (build.Pinned ? ' · pinned' : '');
        picker.append(option);
      }
      const requested = globalThis.luatoolsBuildSelections.get(game.AppId);
      picker.value = game.SavedBuilds.some(build => build.Hash === requested)
        ? requested : active?.Hash ?? game.SavedBuilds[0].Hash;
      const apply = document.createElement('button');
      apply.type = 'button';
      apply.className = 'import';
      apply.dataset.overlayControl = 'switch-build';
      apply.textContent = 'Switch build';
      apply.disabled = picker.value === active?.Hash;
      picker.addEventListener('change', () => {
        globalThis.luatoolsBuildSelections.set(game.AppId, picker.value);
        apply.disabled = picker.value === active?.Hash;
      });
      apply.addEventListener('click', event => {
        if (!event.isTrusted || picker.value === active?.Hash) return;
        globalThis.luatoolsNextSteamAction = { action: 'switch-build', appId: game.AppId, buildHash: picker.value };
        globalThis.luatoolsShowStatus('Switching saved build…');
      });
      controls.append(picker, apply);
      const help = document.createElement('p');
      help.className = 'settings-note';
      help.textContent = 'Switching keeps your current Lua in the vault.';
      details.append(label, controls, help);
    }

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
      if (!fix.Id || fix.Id.length > 256) return;
      const open = document.createElement('button');
      open.type = 'button';
      open.className = 'import';
      open.textContent = 'Revert fix';
      open.dataset.overlayControl = 'revert-fix-' + fix.Id;
      const review = document.createElement('div');
      review.className = 'fix-review';
      const note = document.createElement('p');
      note.textContent = 'Close the game first. Revert restores backed-up files and removes files this fix added.';
      const choices = document.createElement('div');
      choices.className = 'actions';
      const confirm = document.createElement('button');
      confirm.type = 'button';
      confirm.className = 'import';
      confirm.textContent = 'Confirm revert';
      const cancel = document.createElement('button');
      cancel.type = 'button';
      cancel.className = 'import';
      cancel.textContent = 'Cancel';
      choices.append(confirm, cancel);
      review.append(note, choices);
      const updateReview = () => {
        const selected = globalThis.luatoolsFixReview;
        const reviewing = selected?.appId === game.AppId && selected.fixId === fix.Id;
        review.hidden = !reviewing;
        open.setAttribute('aria-expanded', String(reviewing));
      };
      updateReview();
      open.addEventListener('click', () => {
        const previous = shadow.querySelector('.fix-review:not([hidden])');
        if (previous && previous !== review) {
          previous.hidden = true;
          previous.previousElementSibling?.setAttribute('aria-expanded', 'false');
        }
        globalThis.luatoolsFixReview = { appId: game.AppId, fixId: fix.Id };
        updateReview();
        cancel.focus();
      });
      cancel.addEventListener('click', () => {
        globalThis.luatoolsFixReview = null;
        updateReview();
        open.focus();
      });
      confirm.addEventListener('click', event => {
        if (!event.isTrusted || review.hidden) return;
        globalThis.luatoolsFixAction = { action: 'revert-fix', appId: game.AppId, fixId: fix.Id };
        globalThis.luatoolsFixReview = null;
        updateReview();
        globalThis.luatoolsShowStatus('Reverting fix…');
      });
      item.append(open, review);
    }, 'No local fix records');
    return details;
  }
  if (!games.length) {
    const empty = document.createElement('div');
    empty.className = 'empty';
    empty.textContent = 'No games yet. Install a game in Steam or use Add files to import game files you already have.';
    list.append(empty);
  } else {
    for (const game of games) {
      const row = document.createElement('div');
      row.className = 'game';
      row.dataset.appId = String(game.AppId);
      row.dataset.search = (game.Name + ' ' + game.AppId).toLocaleLowerCase();
      row.dataset.installed = String(game.SteamInstallState === 'Installed');
      row.dataset.imported = String(game.LuaImported);
      row.dataset.missing = String(game.Depots.some(depot => ['Missing', 'Invalid'].includes(depot.CacheState)));
      const name = document.createElement('div');
      name.className = 'name';
      name.textContent = game.Name;
      const flags = document.createElement('div');
      flags.className = 'flags';
      const flag = (label, warn = false) => {
        const el = document.createElement('span');
        el.className = 'flag' + (warn ? ' warn' : '');
        el.textContent = label;
        flags.append(el);
      };
      if (game.LuaImported) flag('Files imported');
      const install = game.SteamInstallState;
      if (install === 'Downloading') {
        const percent = Math.floor(100 * game.BytesDownloaded / game.BytesToDownload);
        flag(`Download ${percent}%`, true);
      } else if (install === 'Staging') {
        flag('Steam is staging files', true);
      } else if (install === 'Installed') {
        flag('Installed');
      } else if (install === 'Incomplete') {
        flag('Install incomplete', true);
      } else {
        flag('Not installed');
      }
      if (game.ManifestFetchStatus) flag(game.ManifestFetchStatus);
      const header = document.createElement('div');
      header.className = 'game-head';
      const info = document.createElement('div');
      info.append(name, flags);
      const primary = gameActions(game, true).firstElementChild;
      header.append(info);
      if (primary) header.append(primary);
      row.append(header, gameFiles(game));
      list.append(row);
    }
  }
  if (games.length) {
    const empty = document.createElement('div');
    empty.className = 'empty no-matches';
    empty.textContent = 'No matches. Try another name or change the filter.';
    empty.setAttribute('role', 'status');
    list.append(empty);
  }
  filterRows(list, shadow.querySelector('.search').value, shadow.querySelector('.filter').value);
  if (focusedRow && focusedAction) {
    const row = Array.from(list.querySelectorAll('.game')).find(item => item.dataset.appId === focusedRow);
    if (row && !row.hidden) {
      const action = Array.from(row.querySelectorAll('[data-overlay-control]'))
        .find(item => item.dataset.overlayControl === focusedAction && !item.disabled);
      (action ?? row.querySelector('summary'))?.focus({preventScroll: true});
    }
  }
  scroll.scrollTop = scrollTop;
  return nextAction;
})()
