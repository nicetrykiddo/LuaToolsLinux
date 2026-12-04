(() => {
  const games = __LUATOOLS_GAMES_JSON__;
  const key = 'luatools-local-overlay';
  let root = document.getElementById(key);
  if (root && root.dataset.luatoolsVersion !== '3') { root.remove(); root = null; }
  if (!root) {
    root = document.createElement('div');
    root.id = key;
    root.dataset.luatoolsVersion = '3';
    root.style.cssText = 'position:fixed;right:20px;bottom:20px;z-index:2147483000;font:14px system-ui,sans-serif;color:#eee;';
    const shadow = root.attachShadow({mode:'open'});
    const style = document.createElement('style');
    style.textContent = `
      *{box-sizing:border-box}button{font:inherit;cursor:pointer}
      .trigger{background:#1b2838;color:#fff;border:1px solid #66c0f4;border-radius:8px;padding:10px 16px;box-shadow:0 8px 24px #0008}
      .trigger:hover,.trigger:focus-visible{background:#26425e;outline:2px solid #66c0f4;outline-offset:2px}
      .panel{display:none;width:min(360px,calc(100vw - 40px));max-height:min(510px,calc(100vh - 100px));margin-bottom:10px;background:#171d25;border:1px solid #354454;border-radius:10px;box-shadow:0 20px 45px #000a;overflow:hidden}
      .panel.open{display:flex;flex-direction:column}.top{display:flex;align-items:center;justify-content:space-between;padding:15px 16px;border-bottom:1px solid #354454}
      .title{font-size:16px;font-weight:650}.close{color:#c5ced7;background:none;border:0;padding:4px 8px;border-radius:4px}.close:hover{background:#354454}
      .intro{color:#aebdcc;font-size:12px;line-height:1.45;padding:12px 16px}.list{overflow:auto;padding:0 10px 12px}
      .game{padding:10px 6px;border-top:1px solid #2b3540}.name{font-weight:550}.id{color:#94a6b5;font-size:11px;margin-top:3px}.empty{color:#aebdcc;padding:18px 8px}
      .flags{display:flex;flex-wrap:wrap;gap:5px;margin-top:8px}.flag{font-size:11px;color:#c9d6e2;background:#293747;border-radius:4px;padding:3px 6px}.flag.warn{color:#f4c78d;background:#463626}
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
    close.addEventListener('click', () => { panel.classList.remove('open'); trigger.setAttribute('aria-expanded','false'); });
    top.append(title, close);
    const intro = document.createElement('div');
    intro.className = 'intro';
    intro.textContent = 'Install status comes from Steam. An imported Lua file shows separately.';
    const list = document.createElement('div');
    list.className = 'list';
    panel.append(top, intro, list);
    const trigger = document.createElement('button');
    trigger.className = 'trigger';
    trigger.type = 'button';
    trigger.textContent = 'LuaTools';
    trigger.setAttribute('aria-expanded', 'false');
    trigger.addEventListener('click', () => { const open = panel.classList.toggle('open'); trigger.setAttribute('aria-expanded', String(open)); });
    shadow.append(style, panel, trigger);
    document.body.append(root);
  }
  const list = root.shadowRoot.querySelector('.list');
  list.replaceChildren();
  if (!games.length) {
    const empty = document.createElement('div');
    empty.className = 'empty';
    empty.textContent = 'No local Steam games or imported Lua files found.';
    list.append(empty);
  } else {
    for (const game of games) {
      const row = document.createElement('div');
      row.className = 'game';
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
      if (game.PinnedManifests)
        flag(`${game.ValidPinnedManifests}/${game.PinnedManifests} valid pinned manifests`,
          game.ValidPinnedManifests !== game.PinnedManifests);
      if (game.FixRecords) flag(`${game.FixRecords} local fix record${game.FixRecords === 1 ? '' : 's'}`);
      row.append(name, id, flags);
      list.append(row);
    }
  }
  return 'ok';
})()
