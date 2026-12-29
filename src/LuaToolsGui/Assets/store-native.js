(() => {
  document.getElementById('luatools-local-overlay')?.remove();
  const match = /^\/app\/([1-9]\d{0,9})(?:\/|$)/.exec(location.pathname);
  const appId = match ? Number(match[1]) : null;
  const games = __LUATOOLS_GAMES_JSON__;
  const settings = __LUATOOLS_SETTINGS_JSON__;
  let root = document.getElementById('luatools-store-controls');
  let state = globalThis.luatoolsStoreNative;
  const purchase = appId && appId <= 4294967295 && (
    document.querySelector('#game_area_purchase') ??
    document.querySelector('#game_area_purchase_section') ??
    document.querySelector('.game_area_purchase_game'));
  // Steam can navigate or replace the purchase section between a click and a poll.
  const hasPurchase = purchase && document.body.contains(purchase);
  if (!hasPurchase || !root || state?.root !== root || state.uiVersion !== 2 ||
      state.appId !== appId || root.dataset.appId !== String(appId)) {
    root?.remove();
    root = null;
    globalThis.luatoolsStoreNative = null;
    globalThis.luatoolsSelectedFile = null;
    if (!hasPurchase) return null;
  }

  const trackedGame = games.find(item => item.AppId === appId);
  let game = trackedGame;
  if (!game) game = {
    AppId: appId,
    Name: document.querySelector('.apphub_AppName')?.textContent?.trim() || 'This game',
    LuaImported: false, SteamInstallState: 'NotStarted',
    Depots: [], Fixes: [], SavedBuilds: [], CanFetchManifests: false,
  };
  const add = (settings.StoreAdds ?? []).find(item => item.AppId === appId) ?? null;
  const job = (settings.ManifestJobs ?? []).find(item => item.AppId === appId) ?? null;
  const history = (settings.BuildHistory ?? []).find(item => item.AppId === appId) ?? null;
  const catalog = (settings.FixCatalog ?? []).find(item => item.AppId === appId) ?? null;
  const recentDownloads = settings.RecentDownloads ?? [];
  const desktopJobs = settings.DesktopJobs ?? [];
  const desktopQueueActive = settings.DesktopQueueActive === true;
  const depotCatalog = (settings.DepotCatalog ?? []).find(item => item.AppId === appId) ?? null;

  if (!root) {
    root = document.createElement('div');
    root.id = 'luatools-store-controls';
    root.dataset.appId = String(appId);
    const shadow = root.attachShadow({mode:'closed'});
    const styles = document.createElement('style');
    styles.textContent = `
      :host{display:block;clear:both;margin:12px 0 20px;color:#c7d5e0;font:13px Arial,Helvetica,sans-serif}
      *{box-sizing:border-box}
      [hidden]{display:none!important}
      button,select,input{font:inherit;min-width:0;max-width:100%}
      button{cursor:pointer}
      button:disabled{opacity:.7;cursor:default}
      .btn{display:inline-flex;align-items:center;justify-content:center;gap:8px;
        transition:transform .13s ease,box-shadow .2s ease,filter .2s ease}
      .btn:hover:not(:disabled){box-shadow:0 2px 10px #0005}
      .btn:active:not(:disabled){transform:scale(.965);filter:brightness(1.12)}
      .btn.loading{background:#253a49;border-color:#506474;color:#d3e0e9;
        cursor:progress;box-shadow:none;opacity:1}
      .spinner{display:inline-block;width:13px;height:13px;flex:none;border:2px solid #ffffff55;
        border-top-color:#fff;border-radius:50%;animation:lt-spin .75s linear infinite}
      .working{height:3px;margin:9px 0 5px;border-radius:3px;overflow:hidden;background:#142838}
      .working::before{content:'';display:block;width:36%;height:100%;
        background:linear-gradient(90deg,transparent,#66c0f4,transparent);
        animation:lt-slide 1.4s ease-in-out infinite}
      @keyframes lt-spin{to{transform:rotate(360deg)}}
      @keyframes lt-slide{from{transform:translateX(-110%)}to{transform:translateX(390%)}}
      @media(prefers-reduced-motion:reduce){.spinner,.working::before,.feedback{animation:none}
        .btn{transition:none}}
      :where(button,select,input,summary):focus-visible{outline:2px solid #66c0f4;outline-offset:2px}
      .card{overflow-wrap:anywhere;background:linear-gradient(100deg,#233b4c,#142331);
        border:1px solid #324b5d;box-shadow:0 2px 6px #0004;padding:9px 14px}
      .card.expanded{padding:12px 16px}
      .quick{display:flex;align-items:center;gap:7px;flex-wrap:wrap;margin-top:7px}
      .quick .btn{padding:5px 12px}
      .heading{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap}
      .brand{font-size:17px;font-weight:bold;color:#e6f5fc}
      .subtitle{font-size:12px;color:#a5c3d7}
      .status{display:inline-block;padding:3px 7px;background:#29475a;color:#c6e1f1;font-size:12px}
      .tabs{display:flex;flex-wrap:wrap;gap:4px;margin:12px 0 10px;
        border-bottom:1px solid #41596b;padding-bottom:7px}
      .tab{padding:7px 10px;color:#b8d2e3;background:transparent;border:1px solid transparent}
      .tab:hover,.tab[aria-selected=true]{color:white;background:#285070;border-color:#3e6c8c}
      .tab:active{transform:scale(.97)}
      @media(prefers-reduced-motion:reduce){.btn:active,.tab:active{transform:none}}
      .content{min-height:34px}
      h3{font-size:14px;color:#e8f4fd;margin:8px 0 6px}
      p{margin:6px 0;color:#c0d1de;line-height:1.45}
      small{font-size:11px;color:#a3bacb}
      .buttons{display:flex;flex-wrap:wrap;gap:7px;margin:9px 0}
      .btn{background:linear-gradient(#345e7b,#234760);color:#dff3ff;
        border:1px solid #46708d;padding:7px 12px;border-radius:2px}
      .btn:hover:not(:disabled){background:#3d7091}
      .primary{background:linear-gradient(#82b635,#567e16);color:white;border-color:#6c9d23}
      .primary:hover:not(:disabled){background:#7fae35}
      .danger{background:#713633;color:#fff4f3;border-color:#ad6861}
      .danger:hover:not(:disabled){background:#8c423e}
      .subtle{background:transparent;border-color:#476074}
      .note{color:#9eb9cd}
      .feedback{background:#1b3345;border-left:3px solid #66c0f4;padding:8px 10px;margin:10px 0;
        white-space:pre-wrap;overflow-wrap:anywhere;animation:lt-appear .2s ease-out}
      .feedback.error{border-left-color:#d37676;color:#f1c8c8}
      .feedback[data-pending=true]::before{content:'';display:inline-block;width:10px;height:10px;
        border:2px solid #ffffff55;border-top-color:#fff;border-radius:50%;margin-right:7px;
        animation:lt-spin .75s linear infinite}
      @media(prefers-reduced-motion:reduce){.feedback[data-pending=true]::before{animation:none}}
      .diagnostics{font:12px ui-monospace,monospace;white-space:pre-wrap;overflow-wrap:anywhere;
        color:#d6e5f3;background:#102335;border:1px solid #355067;padding:10px;
        user-select:text;max-height:260px;overflow:auto}
      .debug-toggle{cursor:pointer;color:#a8cfe8;padding:8px 0}
      @keyframes lt-appear{from{opacity:.4;transform:translateY(3px)}
        to{opacity:1;transform:translateY(0)}}
      .list{display:flex;flex-direction:column;gap:7px;margin:7px 0}
      .row{display:flex;justify-content:space-between;align-items:center;gap:12px;
        flex-wrap:wrap;border-bottom:1px solid #344c60;padding:7px 0}
      .row:last-child{border-bottom:0}
      .row-title{color:#d7edf9;font-weight:600}
      .field{background:#172b3d;color:#e2f0fa;border:1px solid #50728a;
        padding:6px;min-width:0;max-width:100%}
      .progress{height:6px;background:#152839;margin:8px 0}
      .bar{height:100%;background:#66b6e7;width:0}
      .confirm{background:#283a42;border:1px solid #b1814e;padding:10px;margin:9px 0}
      .confirm p{color:#ffe1b7;overflow-wrap:anywhere}
      .sr-only{position:absolute;width:1px;height:1px;padding:0;overflow:hidden;
        clip:rect(0,0,0,0);white-space:nowrap;border:0}
    `;
    const card = document.createElement('section');
    card.className = 'card';
    card.setAttribute('aria-label', 'LuaTools game controls');
    card.addEventListener('pointerdown', () => {
      const current = globalThis.luatoolsStoreNative;
      if (current?.root === root) current.interactingUntil = Date.now() + 450;
    });
    shadow.append(styles, card);
    purchase.parentElement?.insertBefore(root, purchase);
    state = {root, shadow, card, uiVersion:2, tab:'add', expanded:false, previous:'',
      message:'', replacement:null, appId, sourceName:'', lastSource:'',
      filePending:false,filePendingSince:0,luaImportedBefore:game.LuaImported,
      removing:false,confirmRemove:false,confirmDlc:false,selectedBuild:'',
      renameBuild:false,deleteBuildHash:null,statusAt:0,pendingActions:{},
      pendingOnlineFix:null,depotPickerOpen:false,selectedDepotIds:null,confirmSteamImportId:null};
    globalThis.luatoolsStoreNative = state;
  } else {
    if (root.nextSibling !== purchase && root.parentElement !== purchase.parentElement)
      purchase.parentElement?.insertBefore(root, purchase);
  }
  if (state.filePending && Date.now() - state.filePendingSince > 60000) {
    state.filePending = false;
    state.message = 'Import timed out.';
  }
  if (state.message && state.statusAt && Date.now() - state.statusAt > 20000) {
    state.message = '';
    state.statusAt = 0;
  }
  state.pendingActions ??= {};
  const trackedActions = new Set(['lookup-sources','lookup-fixes','download-from-source',
    'generate-dlc','fetch-manifests','load-build-history','sign-in','remove-luatools',
    'save-preset','switch-build','rename-build','delete-build','edit-depot',
    'revert-fix','pause-manifests','resume-manifests','cancel-manifests',
    'remove-manifests','set-overlay-setting','cancel-import-download',
    'desktop-builds','desktop-mode','desktop-plugin','desktop-settings','desktop-saves',
    'desktop-launch-options','desktop-queue-control','desktop-queue-fix',
    'lookup-depot-files','queue-depot-files','import-depot-to-steam']);
  const longActions = new Set(['lookup-sources','lookup-fixes','download-from-source',
    'generate-dlc','fetch-manifests','load-build-history','sign-in','revert-fix','desktop-queue-fix',
    'lookup-depot-files','queue-depot-files','import-depot-to-steam']);
  const signature = action => {
    if (['lookup-sources','download-from-source','generate-dlc','cancel-import-download'].includes(action))
      return JSON.stringify([add?.Phase,add?.Message,add?.Progress,add?.RequestId,game.SteamInstallState]);
    if (action.includes('manifests')) return JSON.stringify([job?.Label,job?.Message]);
    if (action === 'load-build-history') return JSON.stringify([history?.RequestId,history?.Loading,history?.Message]);
    if (action === 'lookup-fixes') return JSON.stringify([catalog?.RequestId,catalog?.Phase,catalog?.Message]);
    if (action === 'lookup-depot-files') return JSON.stringify([depotCatalog?.Phase,depotCatalog?.Message]);
    if (action === 'sign-in') return JSON.stringify([settings.SignInPending,settings.SignInMessage]);
    return null;
  };
  for (const [action,pending] of Object.entries(state.pendingActions)) {
    // Allow for Steam or the desktop to take longer than an ordinary browser poll.
    if (Date.now() - pending.at > (longActions.has(action.split(':',1)[0]) ? 15000 : 7000) ||
        (pending.signature !== null && pending.signature !== signature(action)))
      delete state.pendingActions[action];
  }
  const requestKey = (action, extra = {}) => {
    if (action === 'edit-depot') return action + ':' + extra.depotId + ':' + extra.operation;
    if (action === 'set-overlay-setting') return action + ':' + extra.setting;
    if (action === 'switch-build') return action + ':' + extra.buildHash;
    if (action === 'desktop-queue-control') return action + ':' + extra.itemId + ':' + extra.operation;
    if (action === 'desktop-queue-fix') return action + ':' + extra.fixId + ':' + extra.slot;
    return action;
  };
  const pending = action => Boolean(state.pendingActions[action]);
  if (state.removing && !pending('remove-luatools')) {
    state.removing = false;
    if (game.LuaImported) state.message = 'No response yet. Check the current import status before retrying.';
  }
  const requests = state.requests ??= [];
  const enqueue = (action, extra = {}) => {
    const key = requestKey(action, extra);
    if (pending(key) || requests.some(item => requestKey(item.action,item) === key)) return false;
    if (trackedActions.has(action)) {
      state.pendingActions[key] = {at:Date.now(),signature:signature(action)};
      state.statusAt = Date.now();
    }
    requests.push({action, appId, ...extra});
    return true;
  };
  const steamDownloading = ['Downloading','Staging'].includes(game.SteamInstallState);
  const steamInstallKnown = steamDownloading || game.SteamInstallState === 'Installed';
  const staleAddFailure = game.LuaImported && ['failed','cancelled'].includes(add?.Phase);
  const staleAddResult = add?.Phase === 'completed' &&
    ((!game.LuaImported && !add.ManifestOnly) || (game.LuaImported && add.ManifestOnly));
  const sourcesReady = add?.Phase === 'ready' && !add.Busy;
  const importBusy = () => Boolean(add?.Busy || state.filePending || pending('lookup-sources') ||
    pending('download-from-source') || pending('generate-dlc') ||
    state.removing);
  if (!sourcesReady) state.pendingSource = null;
  if (state.luaImportedBefore === false && game.LuaImported) {
    state.message = '';
    state.pendingSource = null;
  }
  state.luaImportedBefore = game.LuaImported;
  if (!game.LuaImported) {
    state.removing = false;
    state.confirmRemove = false;
  }
  const nextAction = globalThis.luatoolsSelectedFile ? {action:'import-file', appId} : requests.shift() ?? null;

  function element(tag, className, text, parent) {
    const item = document.createElement(tag);
    if (className) item.className = className;
    if (text !== undefined && text !== null) item.textContent = String(text);
    if (parent) parent.append(item);
    return item;
  }
  function buttonRequestKey(action) {
    const aliases = {
      'confirm-source':'download-from-source',
      'confirm-revert':'revert-fix',
      'confirm-rename':'rename-build',
      'confirm-delete-build':'delete-build',
    };
    if (action.startsWith('toggle:'))
      return requestKey('set-overlay-setting',{setting:action.slice(7)});
    if (action.startsWith('depot-')) {
      const [kind,idText] = action.split(':');
      const depotId = Number(idText);
      const depot = (game.Depots ?? []).find(item => item.DepotId === depotId);
      if (!depot) return action;
      const operation = kind === 'depot-enable'
        ? (depot.LuaState === 'Disabled' ? 'enable' : 'disable')
        : (depot.LuaState === 'Pinned' ? 'unpin' : 'pin');
      return requestKey('edit-depot',{depotId,operation});
    }
    return aliases[action] ?? action;
  }
  function markWorking(item) {
    if (item.getAttribute('aria-busy') === 'true') return;
    item.disabled = true;
    item.className += ' loading';
    item.setAttribute('aria-busy','true');
    const spinner = element('span','spinner',null,item);
    spinner.setAttribute('aria-hidden','true');
  }
  function button(label, action, parent, variant = '', key = buttonRequestKey(action)) {
    const item = element('button', 'btn ' + variant, label, parent);
    item.type = 'button';
    item.dataset.action = action;
    item.dataset.focusKey = 'action:' + action;
    if (pending(key)) markWorking(item);
    item.addEventListener('click', event => {
      if (!event.isTrusted || item.disabled || !state.card.contains(item) || pending(key)) return;
      const handler = actionHandlers[action];
      if (!handler) return;
      handler(item);
      if (pending(key)) markWorking(item);
    });
    return item;
  }
  function workingButton(label, action, parent, variant, busy) {
    const item = button(label,action,parent,variant);
    if (busy) markWorking(item);
    return item;
  }
  function activity(parent) {
    const track = element('div','working',null,parent);
    track.setAttribute('role','progressbar');
    track.setAttribute('aria-label','Installation in progress');
    return track;
  }
  function feedback(parent) {
    const message = element('div','feedback',state.message,parent);
    message.hidden = !state.message;
    message.setAttribute('role','status');
    message.dataset.pending = String(state.filePending || Object.keys(state.pendingActions).length > 0);
  }
  const actionHandlers = {
    'lookup-sources':() => {
      if (importBusy() || !enqueue('lookup-sources')) return;
      state.message = '';
      render(true);
    },
    'lookup-fixes':() => { if (enqueue('lookup-fixes')) render(true); },
    'fetch-manifests':() => enqueue('fetch-manifests'),
    'cancel-import-download':() => enqueue('cancel-import-download'),
    'generate-dlc':() => {
      enqueue('generate-dlc');
      state.confirmDlc = false;
      state.message = 'Checking DLC metadata…';
      render(true);
    },
    'pause-manifests':() => enqueue('pause-manifests'),
    'resume-manifests':() => enqueue('resume-manifests'),
    'cancel-manifests':() => enqueue('cancel-manifests'),
    'remove-manifests':() => enqueue('remove-manifests'),
    'desktop-builds':() => enqueue('desktop-builds'),
    'desktop-mode':() => enqueue('desktop-mode'),
    'desktop-plugin':() => enqueue('desktop-plugin'),
    'desktop-settings':() => enqueue('desktop-settings'),
    'desktop-saves':() => enqueue('desktop-saves'),
    'desktop-launch-options':() => enqueue('desktop-launch-options'),
    'remove-luatools':() => {
      if (state.removing || !game.LuaImported) return;
      state.removing = true;
      state.confirmRemove = false;
      state.message = 'Removing LuaTools data…';
      enqueue('remove-luatools');
      render(true);
    },
    'sign-in':() => enqueue('sign-in'),
    'replace-lua':() => {
      if (importBusy() || !enqueue('replace-lua')) return;
      state.filePending = true;
      state.filePendingSince = Date.now();
      state.replacement = null;
      state.message = 'Applying reviewed replacement…';
      render(true);
    },
    'cancel-import':() => { enqueue('cancel-import'); state.replacement = null; state.message = 'Replacement cancelled.'; render(); },
  };

  function row(parent, label, value) {
    const item = element('div','row',null,parent);
    element('span','row-title',label,item);
    element('span','',value,item);
    return item;
  }
  function renderAdd(content) {
    if (game.LuaImported) {
      element('p','note','Lua imported. Manage versions, depots and fixes with LuaTools.',content);

      if (game.HasVersionMismatch)
        element('p','note','Steam has a different version installed. Check the selected and installed manifests in Depots.',content);
      else if (game.SteamInstallState === 'Installed')
        element('p','note','Steam reports the game is installed.',content);
      else if (steamDownloading)
        element('p','note','Steam download started. Track it in Steam Downloads.',content);
      else if (add?.Message && !staleAddFailure && !staleAddResult)
        element('p','note',add.Message,content);
      if (add?.Busy) activity(content);
      const cleanupControls = element('div','buttons',null,content);
      workingButton(state.removing ? 'Removing…' : 'Remove from LuaTools',
        'ask-remove-luatools',cleanupControls,'subtle',importBusy() || steamDownloading);
      actionHandlers['ask-remove-luatools'] = () => {
        if (importBusy() || steamDownloading) return;
        state.confirmRemove = true;
        render(true);
      };
      if (state.confirmRemove) {
        const confirmation = element('div','confirm',null,content);
        element('h3','','Remove LuaTools data?',confirmation);
        element('p','',
          'Deletes the imported Lua and its saved builds. ' +
          'Steam game files are NOT deleted. Installed games can remain in Steam Library.',confirmation);
        const choices = element('div','buttons',null,confirmation);
        workingButton('Confirm removal','remove-luatools',choices,'danger',importBusy() || steamDownloading);
        button('Cancel','cancel-remove-luatools',choices);
        actionHandlers['cancel-remove-luatools'] = () => {
          state.confirmRemove = false;
          render(true);
        };
      }
    } else {

      const controls = element('div','buttons',null,content);
      const checkingSources = add?.Phase === 'checking' || pending('lookup-sources');
      const sourceLabel = checkingSources ? 'Checking available sources…' :
        importBusy() ? 'Import in progress…' : 'Find available sources';
      workingButton(sourceLabel,'lookup-sources',controls,'primary',importBusy());
      if (sourcesReady && add.Sources?.length) {
        const sourceList = element('div','list',null,content);
        for (const source of add.Sources) {
          const sourceRow = element('div','row',null,sourceList);
          const provider = element('div','',null,sourceRow);
          element('span','row-title',source.Label,provider);
          if (!source.CanDownload && source.Hint)
            element('small','', ' · ' + source.Hint,provider);
          const pick = button(source.CanDownload ? 'Add to LuaTools' : 'Unavailable',
            'source:' + source.Name,sourceRow);
          if (importBusy()) markWorking(pick);
          else pick.disabled = !source.CanDownload;
          actionHandlers['source:' + source.Name] = () => {
            state.pendingSource = source;
            render(true);
          };
        }
      }
      if (state.pendingSource) {
        const confirmation = element('div','confirm',null,content);
        element('h3','','Confirm game import',confirmation);
        element('p','', 'Import ' + game.Name + ' from ' + state.pendingSource.Label + '?',confirmation);
        const choices = element('div','buttons',null,confirmation);
        workingButton('Import game','confirm-source',choices,'primary',importBusy());
        button('Cancel','cancel-source',choices);
        actionHandlers['confirm-source'] = () => {
          enqueue('download-from-source',{sourceName:state.pendingSource.Name});
          state.pendingSource = null;
          state.message = 'Requesting manifest bundle…';
          render(true);
        };
        actionHandlers['cancel-source'] = () => {
          state.pendingSource = null;
          render(true);
        };
      }
      if (!staleAddResult && add?.Progress !== null && add?.Progress !== undefined) {
        const progress = element('div','progress',null,content);
        element('div','bar',null,progress).style.width = add.Progress + '%';
      }
      if (add?.Phase === 'downloading')
        button('Cancel download','cancel-import-download',controls);
      if (add?.Message && !staleAddFailure && !staleAddResult)
        element('p','note',add.Message,content);
      if (pending('generate-dlc')) activity(content);
      const dlcActions = element('div','buttons',null,content);
      workingButton('Generate DLC metadata','start-dlc',dlcActions,'subtle',importBusy());
      actionHandlers['start-dlc'] = () => { state.confirmDlc = true; render(true); };
      if (state.confirmDlc) {
        const confirmation = element('div','confirm',null,content);
        element('h3','','Generate DLC Lua metadata?',confirmation);
        element('p','', 'Available for supported DLC Store pages. This imports Lua metadata, not game files.',confirmation);
        const choices = element('div','buttons',null,confirmation);
        workingButton('Confirm DLC generation','generate-dlc',choices,'primary',importBusy());
        button('Cancel','cancel-dlc',choices);
        actionHandlers['cancel-dlc'] = () => { state.confirmDlc = false; render(true); };
      }
    }

    const manual = element('div','row',null,content);
    element('span','row-title','Already have Lua or a manifest?',manual);
    const input = element('input','sr-only',null,manual);
    input.type = 'file';
    input.accept = '.lua,.manifest,.zip';
    const fileButton = workingButton(state.filePending ? 'Importing…' : 'Import a file',
      'select-file',manual,'subtle',importBusy());
    fileButton.addEventListener('click',event => {
      if (event.isTrusted && !fileButton.disabled && state.card.contains(fileButton)) input.click();
    });
    input.addEventListener('change',event => {
      if (!event.isTrusted || !input.files?.length || globalThis.luatoolsStoreNative !== state) return;
      globalThis.luatoolsSelectedFile = input.files[0];
      state.filePending = true;
      state.filePendingSince = Date.now();
      state.message = '';
      render(true);
    });
    if (state.replacement) {
      const confirmBox = element('div','confirm',null,content);
      element('h3','', 'Review replacement',confirmBox);
      const changes = state.replacement;
      element('p','',`App ${changes.AppId}: +${changes.Added.length} depots, ${changes.Removed.length} removed, ${changes.ChangedPins.length} manifest pins changed.`,confirmBox);
      element('p','','A backup of the existing Lua will be saved before replacement.',confirmBox);
      const buttons = element('div','buttons',null,confirmBox);
      workingButton('Replace Lua','replace-lua',buttons,'primary',importBusy());
      button('Keep current Lua','cancel-import',buttons);
    }
  }

  function renderVersions(content) {
    if (game.HasVersionMismatch)
      element('p','note','Steam has a different version installed. Use the desktop Builds page to download the selected depots to a separate folder.',content);
    const builds = game.SavedBuilds ?? [];
    if (state.selectedBuild && !builds.some(v => v.Hash === state.selectedBuild)) {
      state.selectedBuild = '';
      state.renameBuild = false;
    }
    if (state.deleteBuildHash && !builds.some(v => v.Hash === state.deleteBuildHash && !v.Active))
      state.deleteBuildHash = null;
    if (!builds.length) {
      element('p','note','No saved versions.',content);
    } else {
      const select = element('select','field',null,content);
      select.setAttribute('aria-label','Saved game build');
      select.dataset.focusKey = 'select:saved-build';
      for (const build of builds) {
        const option = element('option','',build.Label,select);
        option.value = build.Hash;
        if (build.Hash === state.selectedBuild ||
            (!state.selectedBuild && build.Active)) option.selected = true;
      }
      select.addEventListener('change',event => {
        if (event.isTrusted) {
          state.selectedBuild = select.value;
          state.renameBuild = false;
          state.deleteBuildHash = null;
          render(true);
        }
      });
      const buttons = element('div','buttons',null,content);
      const chosen = builds.find(v => v.Hash === (state.selectedBuild || select.value)) ||
        builds.find(v => v.Active) || builds[0];
      const buildKey = requestKey('switch-build',{buildHash:chosen.Hash});
      const switchButton = button(pending(buildKey) ? 'Applying version…' :
          chosen.Active ? 'Already active' : 'Use selected version',
        'switch-build',buttons,'primary',buildKey);
      if (chosen.Active) switchButton.disabled = true;
      actionHandlers['switch-build'] = () => {
        const hash = chosen.Hash;
        if (!/^[a-fA-F0-9]{64}$/.test(hash)) return;
        enqueue('switch-build',{buildHash:hash});
        state.message = 'Applying saved build…';
        render(true);
      };
      const manage = element('div','buttons',null,content);
      button('Rename selected','start-rename',manage);
      actionHandlers['start-rename'] = () => {
        state.selectedBuild = select.value || chosen.Hash;
        state.renameBuild = true;
        state.renameDraft = chosen.Label || '';
        state.deleteBuildHash = null;
        render(true);
      };
      const remove = button('Delete saved version','start-delete-build',manage,'subtle');
      remove.disabled = Boolean(chosen.Active);
      actionHandlers['start-delete-build'] = () => {
        if (chosen.Active) return;
        state.selectedBuild = select.value || chosen.Hash;
        state.deleteBuildHash = state.selectedBuild;
        state.renameBuild = false;
        render(true);
      };
      if (state.renameBuild) {
        const editor = element('div','confirm',null,content);
        element('h3','','Rename saved version',editor);
        const input = element('input','field',null,editor);
        input.type = 'text';
        input.dataset.focusKey = 'input:build-name';
        input.setAttribute('aria-label','Saved build name');
        input.maxLength = 80;
        input.value = state.renameDraft;
        input.addEventListener('input', () => { state.renameDraft = input.value; });
        const actions = element('div','buttons',null,editor);
        button('Save name','confirm-rename',actions,'primary');
        button('Cancel','cancel-rename',actions);
        actionHandlers['confirm-rename'] = () => {
          if (!input.value.trim()) return;
          enqueue('rename-build',{buildHash:state.selectedBuild,label:input.value.trim()});
          state.renameBuild = false;
          state.message = 'Saving build name…';
          render(true);
        };
        actionHandlers['cancel-rename'] = () => { state.renameBuild = false; render(true); };
      }
      if (state.deleteBuildHash) {
        const confirmation = element('div','confirm',null,content);
        element('p','','Delete “' + chosen.Label + '”? The active Lua is kept.',confirmation);
        const actions = element('div','buttons',null,confirmation);
        button('Confirm delete','confirm-delete-build',actions,'danger');
        button('Cancel','cancel-delete-build',actions);
        actionHandlers['confirm-delete-build'] = () => {
          enqueue('delete-build',{buildHash:state.deleteBuildHash,label:''});
          state.deleteBuildHash = null;
          state.message = 'Deleting saved version…';
          render(true);
        };
        actionHandlers['cancel-delete-build'] = () => { state.deleteBuildHash = null; render(true); };
      }
    }
    if (game.LuaImported) {
      const actions = element('div','buttons',null,content);
      button('Save current as preset','save-preset',actions);
      button('Edit Lua in desktop','desktop-builds',actions,'subtle');
      actionHandlers['save-preset'] = () => {
        enqueue('save-preset',{label:''});
        state.message = 'Saving preset…';
        render(true);
      };
    }
    const catalog = element('section','',null,content);
    element('h3','','Public build history',catalog);
    element('p','note','Browse public patch notes for reference. To download an older build, select its saved Lua version above.',catalog);
    const commands = element('div','buttons',null,catalog);
    const loadingHistory = pending('load-build-history') || Boolean(history?.Loading);
    workingButton(loadingHistory ? 'Loading recent records…' : 'Load recent records',
      'load-build-history',commands,'',loadingHistory);
    actionHandlers['load-build-history'] = () => {
      if (enqueue('load-build-history')) render(true);
    };
    const complete = element('a','btn subtle','Full history on SteamDB',commands);
    complete.href = 'https://steamdb.info/app/' + appId + '/patchnotes/';
    complete.target = '_blank';
    complete.rel = 'noopener noreferrer';
    if (history?.Builds?.length) {
      const records = element('div','list',null,catalog);
      for (const item of history.Builds) {
        const record = element('div','row',null,records);
        const description = element('div','',null,record);
        element('span','row-title','Build ' + item.Id,description);
        element('small','', ' · ' + item.DateLabel,description);
        if (item.Title) element('p','',item.Title,description);
        const link = element('a','btn subtle','Details',record);
        link.href = item.Url;
        link.target = '_blank';
        link.rel = 'noopener noreferrer';
      }
    }
    if (history?.Message)
      element('p','note',history.Message,catalog).setAttribute('role','status');
  }

  function renderDepots(content) {
    const depots = game.Depots ?? [];
    if (!depots.length) element('p','note','No depot metadata.',content);
    else {
      const list = element('div','list',null,content);
      for (const depot of depots) {
        const line = element('div','row',null,list);
        element('span','row-title','Depot ' + depot.DepotId,line);
        const display = depot.LuaState === 'Pinned' ? 'Pinned: ' + depot.LuaManifest :
          depot.InstalledManifest ? 'Installed: ' + depot.InstalledManifest : depot.LuaState;
        element('span','',display,line);
        if (depot.HasVersionMismatch)
          element('small','', 'Installed: ' + depot.InstalledManifest,line);
        if (depot.CacheState && (depot.LuaState === 'Pinned' || depot.InstalledManifest))
          element('small','', 'Cache: ' + depot.CacheState,line);
        else if (depot.LuaState === 'Unpinned')
          element('small','', 'Auto-update',line);
        if (game.LuaImported && depot.DepotId !== appId) {
          const actions = element('div','buttons',null,line);
          if (['Declared','Disabled'].includes(depot.LuaState)) {
            const enabled = depot.LuaState !== 'Disabled';
            button(enabled ? 'Disable depot' : 'Enable depot',
              'depot-enable:' + depot.DepotId,actions,'subtle');
            actionHandlers['depot-enable:' + depot.DepotId] = () => {
              enqueue('edit-depot',{depotId:depot.DepotId,
                operation:enabled ? 'disable' : 'enable'});
              state.message = 'Saving depot change…';
              render(true);
            };
          }
          if (['Pinned','Unpinned'].includes(depot.LuaState)) {
            button(depot.LuaState === 'Pinned' ? 'Unpin manifest' : 'Pin manifest',
              'depot-pin:' + depot.DepotId,actions,'subtle');
            actionHandlers['depot-pin:' + depot.DepotId] = () => {
              enqueue('edit-depot',{depotId:depot.DepotId,
                operation:depot.LuaState === 'Pinned' ? 'unpin' : 'pin'});
              state.message = 'Saving manifest pin…';
              render(true);
            };
          }
        }
      }
    }
    if (game.LuaImported) {
      const advanced = element('details','',null,content);
      advanced.open = state.depotPickerOpen;
      const toggle = element('summary','','Raw depot downloader (advanced)',advanced);
      toggle.addEventListener('click',event => {
        if (!event.isTrusted) return;
        state.depotPickerOpen = !state.depotPickerOpen;
        if (state.depotPickerOpen && (!depotCatalog || depotCatalog.Phase === 'failed'))
          enqueue('lookup-depot-files');
        if (!state.depotPickerOpen) state.selectedDepotIds = null;
        render(true);
      });
      if (state.depotPickerOpen) renderRawDepotPicker(advanced);
    }
    if (game.CanFetchManifests) {
      const actions = element('div','buttons',null,content);
      workingButton(job?.Pending ? 'Syncing…' : 'Sync missing manifests',
        'fetch-manifests',actions,'primary',Boolean(job?.Pending));
    }
  }

  function renderRawDepotPicker(content) {
    const section = element('section','confirm',null,content);
    element('h3','','Download game depots',section);
    element('p','note','Raw Steam CDN files are saved to Downloads/LuaTools Depots/' +
      appId + '. They do not automatically appear in the Steam Library.',section);
    if (!depotCatalog || depotCatalog.Phase === 'loading') {
      element('p','note','Loading depot metadata…',section);
      if (!depotCatalog && !pending('lookup-depot-files'))
        button('Load depots','lookup-depot-files',section);
    } else if (depotCatalog.Phase === 'failed') {
      element('p','note',depotCatalog.Message || 'Depot lookup failed.',section);
      button('Retry','lookup-depot-files',section);
    } else {
      const choices = depotCatalog.Depots ?? [];
      if (!Array.isArray(state.selectedDepotIds))
        state.selectedDepotIds = choices.filter(d => d.Selected).map(d => d.DepotId);
      const available = new Set(choices.filter(d => d.CanDownload).map(d => d.DepotId));
      state.selectedDepotIds = state.selectedDepotIds.filter(id => available.has(id));
      const list = element('div','list',null,section);
      for (const depot of choices) {
        const line = element('div','row',null,list);
        const label = element('label','row-title',null,line);
        const checkbox = element('input','',null,label);
        checkbox.type = 'checkbox';
        checkbox.checked = state.selectedDepotIds.includes(depot.DepotId);
        checkbox.disabled = !depot.CanDownload;
        const size = depot.Size > 0
          ? ' · ' + (depot.Size / (1024 ** 3)).toFixed(2) + ' GiB' : '';
        element('span','', ' ' + depot.Label + size,label);
        const meta = [depot.Os,depot.Language,depot.ManifestId ? 'Manifest ' + depot.ManifestId : null]
          .filter(Boolean).join(' · ');
        if (meta) element('small','',meta,line);
        if (!depot.CanDownload)
          element('small','note',depot.BlockReason || 'Unavailable',line);
        checkbox.addEventListener('change',event => {
          if (!event.isTrusted) return;
          const ids = new Set(state.selectedDepotIds);
          if (checkbox.checked) ids.add(depot.DepotId); else ids.delete(depot.DepotId);
          state.selectedDepotIds = [...ids];
          render(true);
        });
      }
      const selected = choices.filter(d => state.selectedDepotIds.includes(d.DepotId));
      const bytes = selected.reduce((total,d) => total + (d.Size || 0), 0);
      element('p','',selected.length + ' depot(s) · ' +
        (bytes / (1024 ** 3)).toFixed(2) + ' GiB selected',section);
      if (!desktopQueueActive)
        element('p','note','LuaTools will start its hidden download worker automatically.',section);
      const submit = button('Confirm depot download','confirm-depot-files',section,'primary');
      submit.disabled = !selected.length || pending('queue-depot-files');
      actionHandlers['confirm-depot-files'] = () => {
        const depotIds = [...state.selectedDepotIds];
        if (!depotIds.length || !enqueue('queue-depot-files',{depotIds})) return;
        state.depotPickerOpen = false;
        state.tab = 'downloads';
        state.message = 'Queueing selected depots…';
        render(true);
      };
    }
    actionHandlers['lookup-depot-files'] = () => {
      if (enqueue('lookup-depot-files')) render(true);
    };
  }

  function renderFixes(content) {
    const fixes = game.Fixes ?? [];
    if (fixes.length) {
      element('h3','','Installed fixes',content);
      const list = element('div','list',null,content);
      for (const fix of fixes) {
        const item = element('div','row',null,list);
        element('span','row-title',fix.Id,item);
        button(pending('revert-fix') ? 'Reverting…' : 'Revert fix','revert:' + fix.Id,item,'','revert-fix');
        actionHandlers['revert:' + fix.Id] = () => {
          state.pendingRevert = fix.Id;
          render(true);
        };
      }
      if (state.pendingRevert) {
        const confirmation = element('div','confirm',null,content);
        element('h3','','Confirm fix rollback',confirmation);
        element('p','','Close the game first. Restore backups for ' + state.pendingRevert + '?',confirmation);
        const actions = element('div','buttons',null,confirmation);
        workingButton('Restore backup','confirm-revert',actions,'primary',pending('revert-fix'));
        button('Cancel','cancel-revert',actions);
        actionHandlers['confirm-revert'] = () => {
          if (!enqueue('revert-fix',{fixId:state.pendingRevert})) return;
          state.pendingRevert = null;
          state.message = 'Reverting fix…';
          render(true);
        };
        actionHandlers['cancel-revert'] = () => {
          state.pendingRevert = null;
          render(true);
        };
      }
    } else element('p','note','No local fix records for this game.',content);
    const actions = element('div','buttons',null,content);
    const checking = catalog?.Phase === 'checking' || pending('lookup-fixes');
    workingButton(checking ? 'Checking available fixes…' :
      catalog?.Phase === 'ready' ? 'Refresh online fixes' : 'Find online fixes',
      'lookup-fixes',actions,'',checking);
    if (catalog?.Phase === 'ready') {
      if (!catalog.Fixes.length) element('p','note','No online fixes listed for this game.',content);
      for (const fix of catalog.Fixes) {
        const entry = element('div','row',null,content);
        element('span','row-title',fix.Title,entry);
        element('small','',[
          fix.HasManifest ? 'Manifest' : '',
          fix.HasFix ? 'Fix package' : '',
          fix.CreatedAt ?? ''
        ].filter(Boolean).join(' · '),entry);
        if (fix.Description) element('p','note',fix.Description,content);
        const fixActions = element('div','buttons',null,content);
        const chooseFix = (title,slot) => {
          const action = 'online-fix:' + fix.Id + ':' + slot;
          const request = {fixId:fix.Id,slot};
          const busy = pending(requestKey('desktop-queue-fix',request));
          const needsInstall = slot === 'fix' && game.SteamInstallState !== 'Installed';
          const control = workingButton(busy ? 'Queueing…' : needsInstall ? 'Install game to apply fix' : title,
            action,fixActions,'subtle',busy);
          if (needsInstall) control.disabled = true;
          actionHandlers[action] = () => {
            if (busy || needsInstall) return;
            state.pendingOnlineFix = {id:fix.Id,title:fix.Title,slot};
            render(true);
          };
        };
        if (fix.HasManifest) chooseFix('Download manifest','manifest');
        if (fix.HasFix) chooseFix('Download & apply fix','fix');
      }
    }
    if (state.pendingOnlineFix) {
      const confirm = element('div','confirm',null,content);
      element('h3','','Confirm download',confirm);
      element('p','',state.pendingOnlineFix.title + ' · ' +
        (state.pendingOnlineFix.slot === 'fix' ? 'Download and apply the patch automatically' :
         'Download and import the manifest'),confirm);
      const choices = element('div','buttons',null,confirm);
      button('Confirm download','confirm-online-fix',choices,'primary');
      button('Cancel','cancel-online-fix',choices);
      actionHandlers['confirm-online-fix'] = () => {
        if (!enqueue('desktop-queue-fix',{fixId:state.pendingOnlineFix.id,
            slot:state.pendingOnlineFix.slot})) return;
        state.pendingOnlineFix = null;
        state.message = desktopQueueActive ? 'Queueing fix…' : 'Opening the download manager…';
        render(true);
      };
      actionHandlers['cancel-online-fix'] = () => {
        state.pendingOnlineFix = null;
        render(true);
      };
    }
    if (catalog?.Phase === 'failed') element('p','note',catalog.Message ?? 'Fix lookup failed.',content);
  }

  function renderDownloads(content) {
    if (job) {
      row(content,job.Title,job.Label);
      if (job.Message) element('p','note',job.Message,content);
      const actions = element('div','buttons',null,content);
      if (['Queued','Downloading'].includes(job.Label)) button('Pause','pause-manifests',actions);
      if (job.Label === 'Paused') button('Resume','resume-manifests',actions);
      if (job.Pending && job.Label !== 'Cancelling') button('Cancel','cancel-manifests',actions);
      if (!job.Pending) button('Remove','remove-manifests',actions);
    } else element('p','note','No active manifest sync for this game.',content);
    if (desktopJobs.length) {
      const list = element('div','list',null,content);
      element('h3','',desktopQueueActive ? 'LuaTools downloads' : 'LuaTools downloads (worker offline)',list);
      for (const item of desktopJobs) {
        const percent = item.TotalBytes > 0
          ? ' · ' + Math.round(Math.min(100, item.BytesRead / item.TotalBytes * 100)) + '%'
          : '';
        row(list,item.Title + ' · ' + item.Kind,item.Status + percent);
        if (item.Message) element('p','note',item.Message,list);
        if (desktopQueueActive && /^[0-9a-f]{32}$/i.test(item.Id ?? '')) {
          const controls = element('div','buttons',null,list);
          const command = (caption,operation) => {
            const action = 'desktop-' + operation + ':' + item.Id;
            const request = {itemId:item.Id,operation};
            button(caption,action,controls,'subtle',requestKey('desktop-queue-control',request));
            actionHandlers[action] = () => enqueue('desktop-queue-control',request);
          };
          if (item.Kind === 'Depot' && ['Downloading','Verifying'].includes(item.Status))
            command('Pause','pause');
          if (item.Status === 'Paused') command('Resume','resume');
          if (['Queued','Downloading','Installing','Paused','Verifying',
            'AwaitingConfirmation'].includes(item.Status)) command('Cancel','cancel');
          if (['Failed','Cancelled'].includes(item.Status)) command('Retry','retry');
          if (['Completed','Failed','Cancelled'].includes(item.Status))
            command('Remove','remove');
        }
      }
    }
    if (add && !staleAddFailure && !staleAddResult) {
      row(content,'Store import',add.Phase + (add.Progress !== null && add.Progress !== undefined
        ? ' (' + Math.round(add.Progress) + '%)' : ''));
      if (add.Message) element('p','note',add.Message,content);
      if (add.Busy && add.Progress == null) activity(content);
      if (add.Phase === 'downloading')
        button('Cancel manifest download','cancel-import-download',content);
    }
    if (recentDownloads.length) {
      const list = element('div','list',null,content);
      element('h3','','Recent completed LuaTools downloads',list);
      for (const record of recentDownloads) {
        const entry = element('div','row',null,list);
        element('span','row-title',record.Title + ' · ' + record.Kind,entry);
        element('small','','App ' + record.AppId,entry);
        if (record.Message) element('small','note',record.Message,list);
        const eligible = record.AppId === appId && record.Kind === 'Depot' &&
          record.CanImportToSteam && game.SteamInstallState !== 'Installed' &&
          /^[0-9a-f]{32}$/i.test(record.Id ?? '');
        if (!eligible) continue;
        const action = 'ask-steam-import:' + record.Id;
        button('Use files in Steam…',action,list,'subtle');
        actionHandlers[action] = () => {
          state.confirmSteamImportId = record.Id; render(true);
        };
        if (state.confirmSteamImportId === record.Id) {
          const confirm = element('div','confirm',null,list);
          element('p','','Steam must close normally to safely move the completed depot into its registered game folder. Files already in Steam will NOT be overwritten. Steam will restart and must verify the files. Close Steam and continue?',confirm);
          const buttons = element('div','buttons',null,confirm);
          const proceed = 'confirm-steam-import:' + record.Id;
          button('Close Steam and transfer',proceed,buttons,'primary','import-depot-to-steam');
          actionHandlers[proceed] = () => {
            if (!enqueue('import-depot-to-steam',{itemId:record.Id})) return;
            state.confirmSteamImportId = null;
            state.message = 'Sending transfer request to the background worker…';
            render(true);
          };
          button('Cancel','cancel-steam-import',buttons,'subtle');
          actionHandlers['cancel-steam-import'] = () => {
            state.confirmSteamImportId = null; render(true);
          };
        }
      }
    }

  }

  function renderSettings(content) {
    element('p','',settings.HasSavedSession
      ? 'Signed in to lua.tools' : 'Not signed in',content);
    const actions = element('div','buttons',null,content);
    workingButton(settings.SignInPending ? 'Signing in…' :
      settings.HasSavedSession ? 'Sign in again' : 'Sign in',
      'sign-in',actions,'primary',Boolean(settings.SignInPending));
    if (!settings.SignInPending && settings.SignInMessage) {
      const result = element('p','note',settings.SignInMessage,content);
      result.setAttribute('role','status');
    }
    function toggle(label,setting,value) {
      const line = element('div','row',null,content);
      element('span','row-title',label,line);
      const control = button(value ? 'On' : 'Off','toggle:' + setting,line,'subtle');
      control.setAttribute('role','switch');
      control.setAttribute('aria-checked',String(value));
      control.setAttribute('aria-label',label + ': ' + (value ? 'on' : 'off'));
      actionHandlers['toggle:' + setting] = () =>
        enqueue('set-overlay-setting',{setting,value:String(!value)});
    }
    toggle('Leave new Lua imports unpinned','auto-update',settings.AutoUpdateApps !== false);
    toggle('Fast source fetching','fast-fetch',Boolean(settings.FastFetch));
    if (settings.DonationEndpointSecure === true)
      toggle('Donate spare depot keys','donate-keys',Boolean(settings.DonateKeys));
    else
      element('p','note','Depot-key sharing unavailable: the configured backend uses HTTP. No keys will be uploaded.',content);
    const dns = element('div','row',null,content);
    element('span','row-title','DNS resolution',dns);
    const dnsSelect = element('select','field',null,dns);
    dnsSelect.dataset.focusKey = 'select:dns';
    dnsSelect.setAttribute('aria-label','DNS resolution');
    for (const mode of ['Auto','Always','Never']) {
      const option = element('option','',mode,dnsSelect);
      option.value = mode;
      if (settings.DnsMode === mode) option.selected = true;
    }
    dnsSelect.value = settings.DnsMode || 'Auto';
    const dnsKey = requestKey('set-overlay-setting',{setting:'dns'});
    dnsSelect.disabled = pending(dnsKey);
    if (dnsSelect.disabled) {
      dnsSelect.setAttribute('aria-busy','true');
      element('small','note','Saving DNS setting…',dns);
    }
    dnsSelect.addEventListener('change',event => {
      if (event.isTrusted && state.card.contains(dnsSelect) &&
          ['Auto','Always','Never'].includes(dnsSelect.value) &&
          enqueue('set-overlay-setting',{setting:'dns',value:dnsSelect.value})) render(true);
    });
    const advanced = element('div','buttons',null,content);
    button('Mode / runtime','desktop-mode',advanced,'subtle');
    button('Plugin management','desktop-plugin',advanced,'subtle');
    button('Manage save backups','desktop-saves',advanced,'subtle');
    button('Advanced launch editor','desktop-launch-options',advanced,'subtle');
    button('All settings','desktop-settings',advanced,'subtle');
  }

  const renderers = {
    add:renderAdd, versions:renderVersions, depots:renderDepots,
    fixes:renderFixes, downloads:renderDownloads, account:renderSettings,
  };
  if (add && ['ready','downloading','installing','completed','failed','cancelled'].includes(add.Phase) &&
      (state.message === 'Requesting manifest bundle…' ||
       state.message === 'Checking available sources…' ||
       state.message === 'Checking sources…') &&
      !pending('lookup-sources') && !pending('download-from-source'))
    state.message = '';
  const snapshot = JSON.stringify({game,add,job,history,catalog,depotCatalog,recentDownloads,desktopJobs,desktopQueueActive,settings:{
    HasSavedSession:settings.HasSavedSession,SignInPending:settings.SignInPending,
    SignInMessage:settings.SignInMessage,
    AutoUpdateApps:settings.AutoUpdateApps,DnsMode:settings.DnsMode,
    FastFetch:settings.FastFetch,DonateKeys:settings.DonateKeys
  }});
  function render(force = false) {
    const key = state.tab + ':' + state.expanded + ':' + snapshot + ':' + state.message + ':' +
      JSON.stringify(state.pendingActions) + ':' +
      (state.replacement ? JSON.stringify(state.replacement) : '') + ':' +
      state.depotPickerOpen + ':' + JSON.stringify(state.selectedDepotIds) +
      ':' + state.confirmSteamImportId;
    if (!force && state.previous === key) return;
    if (!force && state.previous && Date.now() < (state.interactingUntil ?? 0)) return;
    if (!force && state.renameBuild && state.shadow.activeElement?.type === 'text') return;
    state.previous = key;
    // Steam replaces live Store state frequently. Re-rendering must not steal
    // keyboard focus from a user interacting with a stable action or field.
    const focusKey = state.shadow.activeElement?.dataset?.focusKey;
    const card = state.card;
    card.replaceChildren();
    card.className = state.expanded ? 'card expanded' : 'card';
    const head = element('div','heading',null,card);
    const titles = element('div','',null,head);
    element('div','brand','LuaTools',titles);
    if (state.expanded) element('div','subtitle','Store tools · App ' + appId,titles);
    element('span','status',game.LuaImported ? 'Lua imported' :
      add?.ManifestOnly && add.Phase === 'completed' ? 'Manifests imported' : 'Ready to add',head);
    if (!state.expanded) {
      const quick = element('div','quick',null,card);
      if (!game.LuaImported) {
        const busy = importBusy();
        button(busy ? 'Show import status' : 'Add with LuaTools','expand-add',quick,busy ? 'subtle' : 'primary');
        actionHandlers['expand-add'] = () => {
          state.expanded = true;
          state.tab = 'add';
          if (!add && !importBusy()) enqueue('lookup-sources');
          render(true);
        };
        if (busy) activity(card);
      } else {
        if (game.SteamInstallState !== 'Installed') {
          const build = (game.SavedBuilds ?? []).find(item => item.Active);
          if (build?.BuildId) element('span','note','Selected build ' + build.BuildId,quick);
        }
        button('Manage game','expand-manage',quick);
        actionHandlers['expand-manage'] = () => {
          state.expanded = true;
          state.tab = 'versions';
          render(true);
        };
      }
      if (!game.LuaImported) {
        button('More LuaTools options','expand-options',quick,'subtle');
        actionHandlers['expand-options'] = () => {
          state.expanded = true;
          state.tab = 'account';
          render(true);
        };
      }
      if (!state.message && add?.Message && !staleAddFailure && !staleAddResult &&
          add.Phase !== 'ready' && !steamInstallKnown) {
        const result = element('div','note',add.Message,card);
        result.setAttribute('role','status');
      }
      feedback(card);
      if (focusKey) Array.from(state.shadow.querySelectorAll('[data-focus-key]'))
        .find(node => node.dataset.focusKey === focusKey && !node.disabled)?.focus({preventScroll:true});
      return;
    }
    const close = element('div','buttons',null,card);
    button('Show less','collapse',close,'subtle');
    actionHandlers['collapse'] = () => {
      state.expanded = false;
      render(true);
    };
    const tabs = element('div','tabs',null,card);
    tabs.setAttribute('role','tablist');
    tabs.setAttribute('aria-label','LuaTools sections');
    for (const [id,label] of [
      ['add','Add game'],['versions','Versions'],['depots','Depots'],
      ['fixes','Fixes'],['downloads','Downloads'],['account','Account']
    ]) {
      const item = element('button','tab',label,tabs);
      item.type = 'button';
      item.setAttribute('role','tab');
      item.id = 'luatools-tab-' + appId + '-' + id;
      item.dataset.focusKey = 'tab:' + id;
      item.setAttribute('aria-controls','luatools-panel-' + appId);
      item.setAttribute('aria-selected',String(id === state.tab));
      item.tabIndex = id === state.tab ? 0 : -1;
      const activateTab = targetId => {
        state.tab = targetId;
        if (targetId === 'fixes' && !catalog) enqueue('lookup-fixes');
        render(true);
        Array.from(state.shadow.querySelectorAll('[role=tab]'))
          .find(tab => tab.dataset.focusKey === 'tab:' + targetId)?.focus({preventScroll:true});
      };
      item.addEventListener('click',event => {
        if (event.isTrusted) activateTab(id);
      });
      item.addEventListener('keydown',event => {
        if (!event.isTrusted) return;
        const order = Object.keys(renderers);
        const index = order.indexOf(id);
        const next = event.key === 'ArrowRight' ? (index + 1) % order.length :
          event.key === 'ArrowLeft' ? (index + order.length - 1) % order.length :
          event.key === 'Home' ? 0 : event.key === 'End' ? order.length - 1 : -1;
        if (next < 0) return;
        event.preventDefault();
        activateTab(order[next]);
      });
    }
    const body = element('div','content',null,card);
    body.id = 'luatools-panel-' + appId;
    body.setAttribute('role','tabpanel');
    body.setAttribute('aria-labelledby','luatools-tab-' + appId + '-' + state.tab);
    if (game.LuaImported && game.SteamInstallWarning) {
      const problem = element('div','confirm',null,body);
      element('strong','','Native Steam download failed',problem);
      element('p','note',game.SteamInstallWarning,problem);
      element('p','note','A Library entry, Lua keys or manifest metadata do not prove Steam has a valid depot download plan. Verify account access, Proton selection and SLSsteam runtime before retrying.',problem);
    }
    renderers[state.tab](body);
    feedback(card);
    if (focusKey) Array.from(state.shadow.querySelectorAll('[data-focus-key]'))
      .find(node => node.dataset.focusKey === focusKey && !node.disabled)?.focus({preventScroll:true});
  }
  globalThis.luatoolsShowStatus = (message, action, targetAppId, preferences) => {
    if (globalThis.luatoolsStoreNative?.root !== root || (targetAppId != null && targetAppId !== appId)) return;
    if (preferences && action?.startsWith('set-overlay-setting:')) {
      Object.assign(settings,preferences);
    }
    state.message = message ?? '';
    state.statusAt = Date.now();
    if (action) delete state.pendingActions[action];
    if (action === 'remove-luatools') state.removing = false;
    if (action) {
      render(true);
      return;
    }
    const status = state.card.querySelector('.feedback');
    if (status) {
      status.textContent = state.message;
      status.hidden = !state.message;
      status.dataset.pending = 'false';
    }
  };
  globalThis.luatoolsNavigationFinished = (action, completedAppId) => {
    if (globalThis.luatoolsStoreNative?.root !== root || appId !== completedAppId) return;
    delete state.pendingActions[action];
    render();
  };
  globalThis.luatoolsShowImportStatus = (message,review,targetAppId) => {
    if (globalThis.luatoolsStoreNative?.root !== root || (targetAppId != null && targetAppId !== appId)) return;
    state.filePending = false;
    state.message = message ?? '';
    state.statusAt = Date.now();
    state.replacement = review ?? null;
    if (review) {
      state.tab = 'add';
      state.expanded = true;
    }
    render(true);
  };
  render();
  return nextAction;
})()
