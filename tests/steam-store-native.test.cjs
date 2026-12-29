const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');

const source = fs.readFileSync(path.join(__dirname, '..', 'src', 'LuaToolsGui',
  'Assets', 'store-native.js'), 'utf8');

class Node {
  constructor(tag) {
    this.tagName = tag;
    this.children = [];
    this.style = {};
    this.dataset = {};
    this.attrs = {};
    this.events = {};
    this.parentElement = null;
    this.textContent = '';
    this.className = '';
    this.id = '';
    this.hidden = false;
  }
  append(...nodes) {
    for (const node of nodes) {
      if (typeof node !== 'object') continue;
      if (node.parentElement) node.remove();
      this.children.push(node);
      node.parentElement = this;
    }
  }
  insertBefore(node, reference) {
    if (node.parentElement) node.remove();
    const index = this.children.indexOf(reference);
    if (index < 0) throw new Error('Reference node not found');
    this.children.splice(index, 0, node);
    node.parentElement = this;
  }
  remove() {
    if (this.parentElement) {
      const siblings = this.parentElement.children;
      const index = siblings.indexOf(this);
      if (index >= 0) siblings.splice(index, 1);
    }
    this.parentElement = null;
  }
  contains(target) {
    return this === target || this.children.some(child => child.contains(target));
  }
  attachShadow() {
    this.shadow = new Node('shadow');
    return this.shadow;
  }
  addEventListener(type, handler) {
    (this.events[type] ??= []).push(handler);
  }
  click() {
    for (const handler of this.events.click ?? []) handler({isTrusted: true});
  }
  setAttribute(key, value) { this.attrs[key] = value; }
  getAttribute(key) { return this.attrs[key] ?? null; }
  querySelectorAll(selector) {
    const out = [];
    function walk(node) {
      for (const child of node.children) {
        if (selector === '[role=tab]' && child.attrs.role === 'tab') out.push(child);
        else if (selector === '[data-focus-key]' && child.dataset.focusKey) out.push(child);
        else if (selector === '.feedback' && child.className.includes('feedback')) out.push(child);
        walk(child);
      }
    }
    walk(this);
    return out;
  }
  querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }
  replaceChildren(...nodes) {
    for (const child of this.children) child.parentElement = null;
    this.children = [];
    this.append(...nodes);
  }
  get nextSibling() {
    if (!this.parentElement) return null;
    return this.parentElement.children[this.parentElement.children.indexOf(this) + 1] ?? null;
  }
  focus() {
    let root = this;
    while (root.parentElement) root = root.parentElement;
    root.activeElement = this;
  }
}

function fixture(url, games = [], storeAdds = [], history = [], oldNative = []) {
  const body = new Node('body');
  const product = new Node('div');
  body.append(product);
  const purchase = new Node('div');
  purchase.id = 'game_area_purchase';
  product.append(purchase);
  const title = new Node('div');
  title.className = 'apphub_AppName';
  title.textContent = 'Mini Pipes';
  product.append(title);
  const find = (root, id) => root.id === id ? root :
    root.children.map(child => find(child, id)).find(Boolean) ?? null;
  const document = {
    body,
    createElement: tag => new Node(tag),
    getElementById: id => find(body,id),
    querySelector: selector => {
      if (selector === '#game_area_purchase') return purchase;
      if (selector === '.apphub_AppName') return title;
      return null;
    },
  };
  const context = vm.createContext({
    location: new URL(url),
    document,
    confirm: () => true,
  });
  function evaluate(updatedGames = games, updatedAdds = storeAdds, updatedHistory = history,
    updatedSettings = {}) {
    const js = source.replace('__LUATOOLS_GAMES_JSON__', JSON.stringify(updatedGames))
      .replace('__LUATOOLS_SETTINGS_JSON__', JSON.stringify({
        HasSavedSession: false, SignInPending: false, StoreAdds: updatedAdds,
        AutoUpdateApps: true, FastFetch: false, DonateKeys: true, DnsMode: 'Auto',
        ...updatedSettings,
        ManifestJobs: [], BuildHistory: updatedHistory,
        NativeAvailable: true, NativeInstalls: oldNative,
      }));
    return vm.runInContext(js, context);
  }
  return {context, document, product, purchase, evaluate};
}
function children(node) {
  return node.children.flatMap(child => [child,...children(child)]);
}
function findButton(shadow,label) {
  return children(shadow).find(node => node.tagName === 'button' &&
    node.textContent === label);
}
test('adds LuaTools controls before the Steam purchase block only on game pages', () => {
  const f = fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  f.evaluate();
  const control = f.document.getElementById('luatools-store-controls');
  assert.ok(control);
  assert.equal(control.nextSibling, f.purchase);
  assert.equal(children(control.shadow).filter(node => node.tagName === 'button'
    && node.textContent === 'LuaTools').length, 0);
  assert.ok(findButton(control.shadow, 'Add with LuaTools'));
  assert.equal(children(control.shadow).filter(node => node.attrs.role === 'tab').length,0);
  findButton(control.shadow, 'Add with LuaTools').click();
  assert.ok(findButton(control.shadow, 'Checking available sources…'));
  assert.equal(children(control.shadow).filter(node => node.attrs.role === 'tab').length,6);
  f.evaluate();
  assert.equal(f.product.children.filter(node => node.id === 'luatools-store-controls').length,1);
});
test('removes legacy floating button before rendering in-page controls', () => {
  const f = fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  const stale = f.document.createElement('div');
  stale.id = 'luatools-local-overlay';
  f.document.body.append(stale);
  assert.ok(f.document.getElementById('luatools-local-overlay'));
  f.evaluate();
  assert.equal(f.document.getElementById('luatools-local-overlay'),null);
  assert.ok(f.document.getElementById('luatools-store-controls'));
  f.evaluate();
  assert.equal(f.document.getElementById('luatools-local-overlay'),null);
  assert.equal(f.product.children.filter(node => node.id === 'luatools-store-controls').length,1);
});
test('does not inject a floating app into search pages', () => {
  const f = fixture('https://store.steampowered.com/search/?term=game');
  assert.equal(f.evaluate(), null);
  assert.equal(f.document.getElementById('luatools-store-controls'),null);
});
test('trusted click sends source lookup for this app, not another app', () => {
  const f = fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  f.evaluate();
  const control = f.document.getElementById('luatools-store-controls');
  findButton(control.shadow, 'Add with LuaTools').click();
  const next = f.evaluate();
  assert.equal(next.action, 'lookup-sources');
  assert.equal(next.appId, 1888660);
});
test('Store drops unprocessed commands when navigation changes the game', () => {
  const game={AppId:1888660,LuaImported:true,SteamInstallState:'Installed'};
  const f=fixture('https://store.steampowered.com/app/1888660/',[game]);
  f.evaluate();
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'Manage game').click();
  findButton(shadow,'Add game').click();
  findButton(shadow,'Remove from LuaTools').click();
  findButton(shadow,'Confirm removal').click();
  f.context.location.pathname='/app/105600/';
  assert.equal(f.evaluate(),null);
  const current=f.document.getElementById('luatools-store-controls').shadow;
  findButton(current,'Add with LuaTools').click();
  const request=f.evaluate();
  assert.equal(request.action,'lookup-sources');
  assert.equal(request.appId,105600);
  assert.equal(f.evaluate(),null);
});
test('Store drops pending actions if the purchase section disappears before a poll', () => {
  const f=fixture('https://store.steampowered.com/app/1888660/');
  f.evaluate();
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'Add with LuaTools').click();
  f.purchase.remove();
  assert.equal(f.evaluate(),null);
  assert.equal(f.document.getElementById('luatools-store-controls'),null);
  f.product.append(f.purchase);
  assert.equal(f.evaluate(),null);
  assert.ok(findButton(f.document.getElementById('luatools-store-controls').shadow,'Add with LuaTools'));
});
test('Store discards selected files and late file picker results after switching apps', () => {
  const f=fixture('https://store.steampowered.com/app/1888660/');
  f.evaluate();
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'Add with LuaTools').click();
  const input=children(shadow).find(node=>node.type==='file');
  input.files=[{name:'1888660.lua'}];
  input.events.change[0]({isTrusted:true});
  assert.equal(f.context.luatoolsSelectedFile,input.files[0]);
  f.context.location.pathname='/app/105600/';
  assert.equal(f.evaluate(),null);
  assert.equal(f.context.luatoolsSelectedFile,null);
  input.events.change[0]({isTrusted:true});
  assert.equal(f.evaluate(),null);
});
test('imported Lua keeps Steam purchase controls and leaves installation to Steam', () => {
  const game={
    AppId:2406770,Name:'Bodycam',LuaImported:true,SteamInstallState:'NotStarted',
    Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false,
  };
  const f=fixture('https://store.steampowered.com/app/2406770/Bodycam/',[game]);
  f.evaluate();
  const control=f.document.getElementById('luatools-store-controls');
  assert.ok(findButton(control.shadow,'Manage game'));
  assert.equal(findButton(control.shadow,'Install in Steam'),undefined);
  assert.equal(findButton(control.shadow,'Steam install dialog'),undefined);
  findButton(control.shadow,'Manage game').click();
  assert.ok(children(control.shadow).some(node=>node.textContent.includes('Lua imported')));
  const addTab=children(control.shadow).find(node=>
    node.attrs.role==='tab' && node.textContent==='Add game');
  addTab.click();
  assert.equal(findButton(control.shadow,'Uninstall game'),undefined);
  assert.ok(f.product.contains(f.purchase));
});

test('Store surfaces an actual zero-depot install failure instead of pretending import means download works', () => {
  const game={AppId:960990,Name:'Beyond: Two Souls',LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],
    SteamInstallWarning:'Steam\'s last recorded update mounted 0 game depots. Steam also logged an ownership-ticket Access Denied error.'};
  const f=fixture('https://store.steampowered.com/app/960990/Beyond_Two_Souls/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  const visible=children(root.shadow).map(node => node.textContent).join(' ');
  assert.match(visible,/Native Steam download failed/);
  assert.match(visible,/0 game depots/);
  assert.match(visible,/Access Denied/);
  assert.equal(findButton(root.shadow,'Install in Steam'),undefined);
});

test('completed raw depot can be transferred to Steam only after an explicit confirmation', () => {
  const appId=960990;
  const game={AppId:appId,LuaImported:true,SteamInstallState:'Incomplete',
    Depots:[],Fixes:[],SavedBuilds:[]};
  const downloads=[{Id:'a'.repeat(32),AppId:appId,Title:'Beyond: Two Souls',
    Kind:'Depot',CompletedAtMs:1,CanImportToSteam:true}];
  const settings={RecentDownloads:downloads};
  const f=fixture('https://store.steampowered.com/app/960990/Beyond_Two_Souls/',[game]);
  assert.equal(f.evaluate([game],[],[],settings),null);
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  children(root.shadow).find(node=>node.attrs.role==='tab' && node.textContent==='Downloads').click();
  assert.ok(findButton(root.shadow,'Use files in Steam…'));
  findButton(root.shadow,'Use files in Steam…').click();
  assert.ok(findButton(root.shadow,'Close Steam and transfer'));
  assert.equal(f.evaluate([game],[],[],settings),null);
  findButton(root.shadow,'Close Steam and transfer').click();
  const request=f.evaluate([game],[],[],settings);
  assert.equal(request.action,'import-depot-to-steam');
  assert.equal(request.itemId,'a'.repeat(32));
  assert.equal(request.appId,appId);
});

test('completed raw depots cannot overwrite a game Steam already installed', () => {
  const appId=960990;
  const game={AppId:appId,LuaImported:true,SteamInstallState:'Installed',
    Depots:[],Fixes:[],SavedBuilds:[]};
  const downloads=[{Id:'b'.repeat(32),AppId:appId,Title:'Beyond: Two Souls',
    Kind:'Depot',CompletedAtMs:1,CanImportToSteam:true}];
  const f=fixture('https://store.steampowered.com/app/960990/Beyond_Two_Souls/',[game]);
  f.evaluate([game],[],[],{RecentDownloads:downloads});
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  children(root.shadow).find(node=>node.attrs.role==='tab' && node.textContent==='Downloads').click();
  assert.equal(findButton(root.shadow,'Use files in Steam…'),undefined);
});

test('Steam overlay selects and confirms raw depots without opening desktop', () => {
  const appId=960990;
  const game={AppId:appId,Name:'Beyond: Two Souls',LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[{DepotId:960991,LuaState:'Unpinned'}],
    Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/960990/Beyond_Two_Souls/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  assert.equal(findButton(root.shadow,'Download game files…'),undefined);
  children(root.shadow).find(node => node.attrs.role === 'tab' &&
    node.textContent === 'Depots').click();
  assert.equal(findButton(root.shadow,'Advanced: raw depot download…'),undefined);
  const advanced = children(root.shadow).find(node=>node.tagName==='summary' &&
    node.textContent==='Raw depot downloader (advanced)');
  assert.ok(advanced);
  advanced.click();
  let command=f.evaluate();
  assert.equal(command.action,'lookup-depot-files');
  assert.equal(command.appId,appId);
  assert.equal(findButton(root.shadow,'Confirm depot download'),undefined);

  const options=[{DepotId:960991,Size:46331916288,Os:'windows',Language:null,
    ManifestId:'1913757105463724521',CanDownload:true,Selected:true,Label:'Depot 960991'}];
  f.evaluate([game],[],[],{DepotCatalog:[{AppId:appId,Phase:'ready',Depots:options}],
    DesktopQueueActive:true});
  assert.ok(findButton(root.shadow,'Confirm depot download'));
  findButton(root.shadow,'Confirm depot download').click();
  command=f.evaluate([game],[],[],{DepotCatalog:[{AppId:appId,Phase:'ready',Depots:options}],
    DesktopQueueActive:true});
  assert.equal(command.action,'queue-depot-files');
  assert.equal(command.appId,appId);
  assert.equal(Array.from(command.depotIds).join(','),'960991');
  assert.ok(f.product.contains(f.purchase));
});

test('a completed source import never sends a Steam install request', () => {
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted',
    Depots:[],Fixes:[],SavedBuilds:[]};
  const imported={AppId:105600,Phase:'completed',Message:'Lua and 1 depot manifest imported.',
    Sources:[]};
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',[game]);
  assert.equal(f.evaluate([game],[imported]),null);
  const root=f.document.getElementById('luatools-store-controls');
  assert.equal(findButton(root.shadow,'Install in Steam'),undefined);
  assert.equal(f.evaluate([game],[imported]),null);
});

test('Store reports a manifest-only import without offering to install the game', () => {
  const game={AppId:105600,Name:'Terraria',LuaImported:false,SteamInstallState:'NotStarted',
    Depots:[],Fixes:[],SavedBuilds:[]};
  const result={AppId:105600,Phase:'completed',Message:'Imported 2 depot manifests.',
    ManifestOnly:true,Sources:[]};
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',[game]);
  assert.equal(f.evaluate([game],[result]),null);
  const root=f.document.getElementById('luatools-store-controls');
  assert.ok(children(root.shadow).some(node=>node.textContent==='Manifests imported'));
  assert.ok(children(root.shadow).some(node=>node.textContent===result.Message));
  findButton(root.shadow,'Add with LuaTools').click();
  assert.ok(children(root.shadow).some(node=>node.textContent==='Imported 2 depot manifests.'));
  assert.equal(findButton(root.shadow,'Install in Steam'),undefined);
});

test('the Store displays a selected version without an extra install action', () => {
  const game={AppId:2406770,Name:'Bodycam',LuaImported:true,SteamInstallState:'NotStarted',
    Depots:[],Fixes:[],SavedBuilds:[{BuildId:'26707677',Active:true,Label:'Build 26707677'}]};
  const f=fixture('https://store.steampowered.com/app/2406770/Bodycam/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  assert.ok(children(root.shadow).some(node=>node.textContent === 'Selected build 26707677'));
  assert.equal(findButton(root.shadow,'Install in Steam'),undefined);
  assert.equal(f.evaluate(),null);
});

test('an installed build mismatch displays both manifest IDs and leaves native install alone', () => {
  const game={AppId:2406770,Name:'Bodycam',LuaImported:true,SteamInstallState:'Installed',
    HasVersionMismatch:true,Depots:[{DepotId:2406771,LuaState:'Pinned',LuaManifest:'111',
      InstalledManifest:'222',HasVersionMismatch:true,CacheState:'Missing'}],Fixes:[],SavedBuilds:[]};
  const f=fixture('https://store.steampowered.com/app/2406770/Bodycam/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  findButton(root.shadow,'Add game').click();
  assert.ok(children(root.shadow).some(n=>n.textContent.includes('different version installed')));
  assert.equal(findButton(root.shadow,'Install in Steam'),undefined);
  findButton(root.shadow,'Depots').click();
  assert.ok(children(root.shadow).some(n=>n.textContent === 'Pinned: 111'));
  assert.ok(children(root.shadow).some(n=>n.textContent.trim() === 'Installed: 222'));
  assert.equal(f.evaluate(),null);
});

test('file import keeps a spinner until the import callback finishes', () => {
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Add with LuaTools').click();
  const input=children(root.shadow).find(node=>node.tagName==='input' && node.type==='file');
  assert.ok(input);
  input.files=[{name:'1888660.lua'}];
  input.events.change[0]({isTrusted:true});
  const button=findButton(root.shadow,'Importing…');
  assert.ok(button);
  assert.equal(button.disabled,true);
  const action=f.evaluate();
  assert.equal(action.action,'import-file');
  f.context.luatoolsSelectedFile=null;
  f.context.luatoolsShowImportStatus('Different game.',null,105600);
  assert.equal(findButton(root.shadow,'Importing…').disabled,true);
  f.context.luatoolsShowImportStatus('Lua metadata imported.',null,1888660);
  assert.ok(findButton(root.shadow,'Import a file'));
});

test('source buttons use checked server availability before queuing a download', () => {
  const f = fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  const sources=[{AppId:1888660,Phase:'ready',Message:'Select a source.',Busy:false,
    Sources:[{Name:'source-one',Label:'Source One',CanDownload:true},
      {Name:'nope',Label:'Not available',CanDownload:false,Hint:'unavailable'}]}];
  f.evaluate([],sources);
  const control=f.document.getElementById('luatools-store-controls');
  findButton(control.shadow, 'Add with LuaTools').click();
  const unavailable=findButton(control.shadow,'Unavailable');
  assert.ok(unavailable);
  assert.equal(unavailable.disabled,true);
  findButton(control.shadow,'Add to LuaTools').click();
  assert.ok(findButton(control.shadow,'Import game'));
  findButton(control.shadow,'Import game').click();
  const action=f.evaluate([],sources);
  assert.equal(action.action,'download-from-source');
  assert.equal(action.appId,1888660);
  assert.equal(action.sourceName,'source-one');
});

test('removal hides stale import sources until they are checked again', () => {
  const game={AppId:1888660,Name:'Mini Pipes',LuaImported:true,
    SteamInstallState:'Installed',Depots:[],Fixes:[],SavedBuilds:[]};
  const source={Name:'source-one',Label:'Source One',CanDownload:true};
  const completed={AppId:1888660,Phase:'completed',Message:'Steam download started.',
    Busy:false,Progress:100,Sources:[source]};
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/',
    [game],[completed]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  findButton(root.shadow,'Add game').click();
  f.evaluate([{...game,LuaImported:false}],[completed]);
  assert.equal(findButton(root.shadow,'Add to LuaTools'),undefined);
  assert.ok(findButton(root.shadow,'Find available sources'));
  assert.equal(children(root.shadow).some(node=>
    node.textContent.includes('Steam download started.')),false);
  f.evaluate([{...game,LuaImported:false}],[{...completed,Phase:'ready',Message:null}]);
  assert.ok(findButton(root.shadow,'Add to LuaTools'));
});

test('outdated source confirmation disappears when import state changes', () => {
  const source={Name:'source-one',Label:'Source One',CanDownload:true};
  const ready={AppId:1888660,Phase:'ready',Busy:false,Sources:[source]};
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/',[],[ready]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Add with LuaTools').click();
  findButton(root.shadow,'Add to LuaTools').click();
  assert.ok(findButton(root.shadow,'Import game'));
  f.evaluate([], [{...ready,Phase:'failed',Message:'Import failed.'}]);
  assert.equal(findButton(root.shadow,'Import game'),undefined);
  assert.equal(findButton(root.shadow,'Add to LuaTools'),undefined);
  assert.ok(findButton(root.shadow,'Find available sources'));
});

test('Steam and desktop versions use dated history without treating Build IDs as manifests', () => {
  const game={AppId:2406770,Name:'Bodycam',LuaImported:true,
    SteamInstallState:'Installed',SavedBuilds:[],Depots:[],Fixes:[],
    CanFetchManifests:false};
  const record={AppId:2406770,Loading:false,Message:'SteamDB feed may omit older builds.',
    Builds:[{Id:'26707677',DateLabel:'2026-11-16 16:55 UTC',
      Title:'Bodycam V0.9.1',Url:'https://steamdb.info/patchnotes/26707677/'}]};
  const f=fixture('https://store.steampowered.com/app/2406770/Bodycam/',[game],[],[record]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  const all=children(root.shadow);
  assert.ok(all.some(node=>node.textContent==='Build 26707677'));
  assert.ok(all.some(node=>node.textContent.includes('2026-11-16 16:55 UTC')));
  assert.ok(all.some(node=>node.tagName==='a' &&
    node.href==='https://steamdb.info/patchnotes/26707677/'));
  assert.equal(findButton(root.shadow,'Download Build 26707677'),undefined);
});
test('history lookup requests only the selected Steam App ID',()=>{
  const game={AppId:2406770,Name:'Bodycam',LuaImported:true,SteamInstallState:'Installed',
    SavedBuilds:[],Depots:[],Fixes:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/2406770/Bodycam/',[game]);
  f.evaluate();
  findButton(f.document.getElementById('luatools-store-controls').shadow,'Manage game').click();
  findButton(f.document.getElementById('luatools-store-controls').shadow,'Load recent records').click();
  const action=f.evaluate();
  assert.equal(action.action,'load-build-history');
  assert.equal(action.appId,2406770);
});

test('public history lookup shows progress and unlocks after a cached failure completes',()=>{
  const game={AppId:2406770,Name:'Bodycam',LuaImported:true,SteamInstallState:'Installed',
    SavedBuilds:[{Hash:'a'.repeat(64),BuildId:'26707677',Active:true,Label:'Bodycam v0.9.1'}],
    Depots:[],Fixes:[],CanFetchManifests:false};
  const blocked={AppId:2406770,RequestId:11,Loading:false,Builds:[],
    Message:"SteamDB's feed is unavailable (HTTP 403). Open full history in your browser."};
  const f=fixture('https://store.steampowered.com/app/2406770/Bodycam/',[game],[],[blocked]);
  f.evaluate();
  const {shadow}=f.document.getElementById('luatools-store-controls');
  findButton(shadow,'Manage game').click();
  assert.ok(children(shadow).some(node=>node.textContent==='Public build history'));
  assert.ok(children(shadow).some(node=>node.textContent==='Bodycam v0.9.1'));
  assert.ok(children(shadow).some(node=>node.tagName==='a'&&
    node.href==='https://steamdb.info/app/2406770/patchnotes/'));
  const load=findButton(shadow,'Load recent records');
  load.click();
  load.click();
  assert.equal(findButton(shadow,'Loading recent records…').disabled,true);
  assert.equal(f.evaluate().action,'load-build-history');
  assert.equal(f.evaluate([game],[],[{...blocked,RequestId:12}]),null);
  assert.notEqual(findButton(shadow,'Load recent records').disabled,true);
  assert.ok(children(shadow).some(node=>node.textContent.includes('HTTP 403')));
});

test('source response clears stale request message and preserves failed status', () => {
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Add with LuaTools').click();
  assert.ok(children(root.shadow).some(node => node.textContent==='Checking available sources…'));
  f.evaluate([], [{AppId:1888660,Phase:'failed',Message:'Network error',Busy:false,Sources:[]}]);
  assert.equal(children(root.shadow).filter(node => node.textContent==='Checking available sources…').length,0);
  assert.ok(children(root.shadow).some(node => node.textContent==='Network error'));
});

test('downloads panel retains manifest operations without duplicate install controls', () => {
  const game={AppId:105600,Name:'Terraria',LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  const downloadsTab=children(root.shadow).find(node=>
    node.attrs.role==='tab' && node.textContent==='Downloads');
  downloadsTab.click();
  assert.ok(children(root.shadow).some(node=>
    node.textContent==='No active manifest sync for this game.'));
  assert.equal(findButton(root.shadow,'Clear install status'),undefined);
  assert.equal(findButton(root.shadow,'Install in Steam'),undefined);
});

test('current Steam download state replaces old import errors', () => {
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'Downloading',
    Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const add={AppId:105600,Phase:'failed',Busy:false,
    Message:'Steam has not reported download progress yet.',Sources:[]};
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',[game],[add]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  children(root.shadow).find(node=>node.attrs.role==='tab' && node.textContent==='Add game').click();
  const text=children(root.shadow).map(node=>node.textContent).join(' ');
  assert.ok(text.includes('Steam download started.'));
  assert.ok(!text.includes(add.Message));
  assert.equal(findButton(root.shadow,'Remove from LuaTools').disabled,true);
});

test('old native installation failures never return to the Store panel', () => {
  const game={AppId:105600,Name:'Terraria',LuaImported:true,
    SteamInstallState:'Installed',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const oldNative=[{AppId:105600,Phase:'failed',Busy:false,
    Message:'Steam error: No subscription',
    Diagnostics:'Steam result: No subscription'}];
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',
    [game],[],[],oldNative);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  const downloads=children(root.shadow).find(node=>
    node.attrs.role==='tab' && node.textContent==='Downloads');
  downloads.click();
  const content=children(root.shadow).map(node=>node.textContent).join(' ');
  assert.ok(!content.includes('No subscription'));
  assert.ok(!content.includes('Native Steam installation'));
  assert.equal(findButton(root.shadow,'Clear install status'),undefined);
});

test('old Store import errors disappear after Lua is successfully imported', () => {
  const before={AppId:1888660,Name:'Mini Pipes',LuaImported:false,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const after={...before,LuaImported:true};
  const previous=[{AppId:1888660,Phase:'failed',Busy:false,
    Message:'Previous source failed',Sources:[]}];
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/',
    [before],previous);
  f.evaluate();
  let root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Add with LuaTools').click();
  assert.ok(children(root.shadow).some(node=>
    node.textContent==='Previous source failed'));
  f.context.luatoolsShowStatus('Previous source failed');
  f.evaluate([after],previous);
  root=f.document.getElementById('luatools-store-controls');
  assert.ok(!children(root.shadow).some(node=>
    node.textContent==='Previous source failed'));
  const downloads=children(root.shadow).find(node=>
    node.attrs.role==='tab' && node.textContent==='Downloads');
  downloads.click();
  assert.ok(!children(root.shadow).some(node=>
    node.textContent==='Previous source failed'));
  assert.ok(children(root.shadow).some(node=>
    node.textContent==='No active manifest sync for this game.'));
});

test('Store removal requires confirmation and preserves Steam purchase controls', () => {
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'Installed',
    Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  const add=children(root.shadow).find(node=>
    node.attrs.role==='tab' && node.textContent==='Add game');
  add.click();
  assert.ok(findButton(root.shadow,'Remove from LuaTools'));
  assert.equal(findButton(root.shadow,'Confirm removal'),undefined);
  findButton(root.shadow,'Remove from LuaTools').click();
  assert.ok(findButton(root.shadow,'Confirm removal'));
  assert.ok(children(root.shadow).some(node=>
    node.textContent.includes('Steam game files are NOT deleted')));
  findButton(root.shadow,'Cancel').click();
  assert.equal(findButton(root.shadow,'Confirm removal'),undefined);
  findButton(root.shadow,'Remove from LuaTools').click();
  findButton(root.shadow,'Confirm removal').click();
  const request=f.evaluate();
  assert.equal(request.action,'remove-luatools');
  assert.equal(request.appId,105600);
  assert.ok(f.product.contains(f.purchase));
  assert.equal(findButton(root.shadow,'Confirm removal'),undefined);
});

test('overlay saves a current Lua as a preset and opens the desktop editor', () => {
  const game={AppId:105600,Name:'Terraria',LuaImported:true,
    SteamInstallState:'Installed',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  findButton(root.shadow,'Save current as preset').click();
  assert.equal(f.evaluate().action,'save-preset');
  findButton(root.shadow,'Edit Lua in desktop').click();
  assert.equal(f.evaluate().action,'desktop-builds');
});

test('depot controls send only selected App ID and depot ID', () => {
  const game={AppId:105600,Name:'Terraria',LuaImported:true,
    SteamInstallState:'Installed',Fixes:[],SavedBuilds:[],CanFetchManifests:false,
    Depots:[{DepotId:105601,LuaState:'Unpinned',LuaManifest:'999'},
      {DepotId:105602,LuaState:'Disabled'}]};
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  findButton(root.shadow,'Depots').click();
  findButton(root.shadow,'Pin manifest').click();
  let command=f.evaluate();
  assert.equal(command.action,'edit-depot');
  assert.equal(command.appId,105600);
  assert.equal(command.depotId,105601);
  assert.equal(command.operation,'pin');
  findButton(root.shadow,'Enable depot').click();
  command=f.evaluate();
  assert.equal(command.action,'edit-depot');
  assert.equal(command.depotId,105602);
  assert.equal(command.operation,'enable');
});

test('advanced overlay settings are exposed without displaying secrets', () => {
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/');
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'More LuaTools options').click();
  const tab=children(root.shadow).find(n=>n.attrs.role==='tab' && n.textContent==='Account');
  tab.click();
  findButton(root.shadow,'Off').click();
  const command=f.evaluate();
  assert.equal(command.action,'set-overlay-setting');
  assert.equal(command.setting,'fast-fetch');
  assert.equal(command.value,'true');
  assert.ok(findButton(root.shadow,'Plugin management'));
  assert.ok(findButton(root.shadow,'All settings'));
});

test('DLC metadata generation requires confirmation and sends the Store App ID', () => {
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Add with LuaTools').click();
  assert.equal(f.evaluate().action,'lookup-sources');
  assert.equal(findButton(root.shadow,'Confirm DLC generation'),undefined);
  assert.equal(findButton(root.shadow,'Generate DLC metadata').disabled,true);
  f.evaluate([],[{AppId:1888660,Phase:'ready',Busy:false,Sources:[]}]);
  findButton(root.shadow,'Generate DLC metadata').click();
  assert.ok(findButton(root.shadow,'Confirm DLC generation'));
  findButton(root.shadow,'Cancel').click();
  assert.equal(findButton(root.shadow,'Confirm DLC generation'),undefined);
  findButton(root.shadow,'Generate DLC metadata').click();
  findButton(root.shadow,'Confirm DLC generation').click();
  const request=f.evaluate();
  assert.equal(request.action,'generate-dlc');
  assert.equal(request.appId,1888660);
});

test('Store downloads show completed desktop history without stale failures', () => {
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/');
  f.evaluate([],[],[],{RecentDownloads:[{AppId:105600,Title:'Terraria',Kind:'Manifest',
    CompletedAtMs:1796580000000}]});
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'More LuaTools options').click();
  const tab=children(root.shadow).find(n=>n.attrs.role==='tab'&&n.textContent==='Downloads');
  tab.click();
  assert.ok(children(root.shadow).some(n=>n.textContent==='Recent completed LuaTools downloads'));
  assert.ok(children(root.shadow).some(n=>n.textContent==='Terraria · Manifest'));
  assert.equal(findButton(root.shadow,'Open Steam Downloads'),undefined);
  assert.equal(findButton(root.shadow,'Full download manager'),undefined);
});

test('source lookup immediately disables its button until the service acknowledges it', () => {
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Add with LuaTools').click();
  const lookup=findButton(root.shadow,'Checking available sources…');
  assert.equal(lookup.disabled,true);
  assert.equal(lookup.attrs['aria-busy'],'true');
  assert.ok(lookup.children.some(child=>child.className==='spinner'));
  lookup.click();
  assert.equal(f.evaluate().action,'lookup-sources');
  assert.equal(f.evaluate(),null);
  const result={AppId:1888660,Phase:'ready',Busy:false,
    Message:'Choose a source',Sources:[]};
  f.evaluate([],[result]);
  assert.notEqual(findButton(root.shadow,'Find available sources').disabled,true);
});

test('Steam Store redraw does not destroy a button between pointerdown and click', () => {
  const game={AppId:2406770,Name:'Bodycam',LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/2406770/Bodycam/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  const button=findButton(root.shadow,'Save current as preset');
  const card=f.context.luatoolsStoreNative.card;
  card.events.pointerdown[0]({isTrusted:true});
  f.evaluate([{...game,Name:'Bodycam refreshed'}]);
  assert.equal(findButton(root.shadow,'Save current as preset'),button);
  button.click();
  assert.equal(f.evaluate().action,'save-preset');
});

test('Steam overlay displays desktop downloads without claiming control',()=>{
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/');
  f.evaluate([],[],[],{DesktopJobs:[{AppId:105600,Title:'Terraria depot',Kind:'Depot',
    Status:'Downloading',BytesRead:512,TotalBytes:1024,Message:'Receiving chunks'}]});
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'More LuaTools options').click();
  children(root.shadow).find(node=>node.attrs.role==='tab' &&
    node.textContent==='Downloads').click();
  assert.ok(children(root.shadow).some(node=>node.textContent.includes('LuaTools downloads')));
  assert.ok(children(root.shadow).some(node=>node.textContent.includes('Downloading · 50%')));
  assert.ok(children(root.shadow).some(node=>node.textContent==='Receiving chunks'));
  assert.equal(findButton(root.shadow,'Cancel desktop job'),undefined);
});

test('in-Steam fix catalog loads per game and renders titles without risky install actions',()=>{
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/');
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'More LuaTools options').click();
  children(root.shadow).find(node=>node.attrs.role==='tab' &&
    node.textContent==='Fixes').click();
  const lookup = findButton(root.shadow,'Checking available fixes…');
  assert.equal(lookup.disabled,true);
  assert.equal(lookup.attrs['aria-busy'],'true');
  lookup.click();
  assert.equal(f.evaluate().action,'lookup-fixes');
  assert.equal(f.evaluate(),null);
  const catalog=[{AppId:105600,Phase:'ready',Message:null,
    Fixes:[{Id:'x',Title:'Community patch',Description:'Optional patch',
      HasManifest:true,HasFix:false,CreatedAt:'2026-12-01'}]}];
  f.evaluate([],[],[],{FixCatalog:catalog});
  assert.ok(children(root.shadow).some(node=>node.textContent==='Community patch'));
  assert.ok(children(root.shadow).some(node=>node.textContent==='Optional patch'));
  assert.equal(findButton(root.shadow,'Download & apply fix'),undefined);
});

test('Workshop and save-backup links are safe explicit game actions',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,
    SteamInstallState:'Installed',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  assert.equal(findButton(root.shadow,'Open in Steam Library'),undefined);
  assert.equal(findButton(root.shadow,'Browse Steam Workshop'),undefined);
  assert.equal(findButton(root.shadow,'Back up saves locally'),undefined);
  children(root.shadow).find(node=>node.attrs.role==='tab' &&
    node.textContent==='Account').click();
  findButton(root.shadow,'Manage save backups').click();
  assert.equal(f.evaluate().action,'desktop-saves');
});

test('native Steam launch settings are not duplicated; advanced editor stays under LuaTools tools', () => {
  const game = {AppId:105600, Name:'Terraria', LuaImported:true, SteamInstallState:'Installed'};
  const f = fixture('https://store.steampowered.com/app/105600/', [game]);
  f.evaluate();
  const shadow = f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow, 'Manage game').click();
  assert.equal(findButton(shadow,'Launch options in Steam'),undefined);
  assert.equal(findButton(shadow,'Advanced launch editor'),undefined);
  children(shadow).find(node=>node.attrs.role==='tab' &&
    node.textContent==='Account').click();
  findButton(shadow,'Advanced launch editor').click();
  assert.equal(f.evaluate().action,'desktop-launch-options');
});

test('online fix actions require confirmation and send explicit fix id and slot',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,
    SteamInstallState:'Installed',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const catalog=[{AppId:105600,Phase:'ready',Message:null,
    Fixes:[{Id:'safe-id',Title:'Patch title',Description:'details',
      HasManifest:true,HasFix:true,CreatedAt:'2026-12-01'}]}];
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',[game]);
  f.evaluate([game],[],[],{FixCatalog:catalog});
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  children(root.shadow).find(node=>node.attrs.role==='tab' &&
    node.textContent==='Fixes').click();
  findButton(root.shadow,'Download & apply fix').click();
  assert.equal(f.evaluate([game],[],[],{FixCatalog:catalog}),null);
  findButton(root.shadow,'Confirm download').click();
  const action=f.evaluate([game],[],[],{FixCatalog:catalog});
  assert.equal(action.action,'desktop-queue-fix');
  assert.equal(action.fixId,'safe-id');
  assert.equal(action.slot,'fix');
  assert.equal(findButton(root.shadow,'Queueing…').attrs['aria-busy'],'true');
  assert.notEqual(findButton(root.shadow,'Download manifest').disabled,true);
  f.context.luatoolsShowStatus('Unrelated reply','desktop-queue-fix:safe-id:fix',2406770);
  assert.equal(findButton(root.shadow,'Queueing…').disabled,true);
  f.context.luatoolsShowStatus('Fix queued.','desktop-queue-fix:safe-id:fix',105600);
  assert.notEqual(findButton(root.shadow,'Download & apply fix').disabled,true);
  assert.ok(children(root.shadow).some(node=>node.attrs.role==='status' && node.textContent==='Fix queued.'));
});

test('online fixes distinguish a missing installation from work in progress',()=>{
  const game={AppId:105600,LuaImported:true,SteamInstallState:'Downloading'};
  const catalog=[{AppId:105600,Phase:'ready',Fixes:[{Id:'safe-id',Title:'Patch',HasFix:true,HasManifest:true}]}];
  const f=fixture('https://store.steampowered.com/app/105600/',[game]);
  f.evaluate([game],[],[],{FixCatalog:catalog});
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'Manage game').click();
  findButton(shadow,'Fixes').click();
  const apply=findButton(shadow,'Install game to apply fix');
  assert.equal(apply.disabled,true);
  assert.equal(apply.attrs['aria-busy'],undefined);
  assert.notEqual(findButton(shadow,'Download manifest').disabled,true);
  f.evaluate([{...game,SteamInstallState:'Installed'}],[],[],{FixCatalog:catalog});
  assert.notEqual(findButton(shadow,'Download & apply fix').disabled,true);
});

test('revert requires confirmation and blocks repeats until the service responds',()=>{
  const game={AppId:105600,LuaImported:true,SteamInstallState:'Installed',Fixes:[{Id:'safe-id'}]};
  const settings={FixCatalog:[{AppId:105600,Phase:'ready',Fixes:[]}]};
  const f=fixture('https://store.steampowered.com/app/105600/',[game]);
  f.evaluate([game],[],[],settings);
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'Manage game').click();
  findButton(shadow,'Fixes').click();
  findButton(shadow,'Revert fix').click();
  assert.equal(f.evaluate([game],[],[],settings),null);
  findButton(shadow,'Restore backup').click();
  findButton(shadow,'Reverting…').click();
  const request=f.evaluate([game],[],[],settings);
  assert.equal(request.action,'revert-fix');
  assert.equal(request.fixId,'safe-id');
  assert.equal(f.evaluate([game],[],[],settings),null);
  f.context.luatoolsShowStatus('Reverted.','revert-fix',105600);
  f.evaluate([{...game,Fixes:[]}],[],[],settings);
  assert.equal(findButton(shadow,'Revert fix'),undefined);
  assert.ok(children(shadow).some(node=>node.attrs.role==='status' && node.textContent==='Reverted.'));
});

test('Store shows a sign-in failure received from the service',()=>{
  const f=fixture('https://store.steampowered.com/app/105600/');
  f.evaluate();
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'More LuaTools options').click();
  findButton(shadow,'Account').click();
  const failure='Could not complete lua.tools sign-in. Try again.';
  f.evaluate([],[],[],{SignInMessage:failure});
  assert.ok(children(shadow).some(n=>n.attrs.role==='status' && n.textContent===failure));
});

test('Store preserves a draft build name across download updates',()=>{
  const game={AppId:105600,LuaImported:true,SavedBuilds:[{Label:'Original',Hash:'a'.repeat(64),Active:true}]};
  const f=fixture('https://store.steampowered.com/app/105600/',[game]);
  f.evaluate();
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'Manage game').click();
  findButton(shadow,'Rename selected').click();
  const field=()=>children(shadow).find(n=>n.type==='text');
  field().value='New name';
  for(const handler of field().events.input) handler({isTrusted:true});
  f.evaluate([game],[],[],{DesktopJobs:[{AppId:105600,Title:'Download',BytesRead:500}]});
  assert.equal(field().value,'New name');
  findButton(shadow,'Save name').click();
  assert.equal(f.evaluate().label,'New name');
});

test('Store delete confirmation belongs only to the selected inactive build',()=>{
  const active={Hash:'a'.repeat(64),Label:'Current',Active:true};
  const older={Hash:'b'.repeat(64),Label:'Old version',Active:false};
  const game={AppId:1888660,LuaImported:true,SavedBuilds:[active,older]};
  const f=fixture('https://store.steampowered.com/app/1888660/',[game]);
  f.evaluate();
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'Manage game').click();
  const select=build=>{
    const picker=children(shadow).find(n=>n.tagName==='select');
    picker.value=build.Hash;
    picker.events.change[0]({isTrusted:true});
  };
  select(older);
  findButton(shadow,'Delete saved version').click();
  const stale=findButton(shadow,'Confirm delete');
  assert.ok(stale);
  assert.ok(children(shadow).some(n=>n.textContent.includes('Delete “Old version”')));
  select(active);
  assert.equal(findButton(shadow,'Confirm delete'),undefined);
  stale.click();
  assert.equal(f.evaluate(),null);

  select(older);
  findButton(shadow,'Delete saved version').click();
  f.evaluate([{...game,SavedBuilds:[{...older,Active:true}]}]);
  assert.equal(findButton(shadow,'Confirm delete'),undefined);
  f.evaluate();
  assert.equal(findButton(shadow,'Confirm delete'),undefined);
  findButton(shadow,'Delete saved version').click();
  f.evaluate([{...game,SavedBuilds:[active]}]);
  assert.equal(findButton(shadow,'Confirm delete'),undefined);
  assert.equal(findButton(shadow,'Delete saved version').disabled,true);
  f.evaluate();
  select(older);
  findButton(shadow,'Delete saved version').click();
  findButton(shadow,'Confirm delete').click();
  const request=f.evaluate();
  assert.equal(request.action,'delete-build');
  assert.equal(request.buildHash,older.Hash);
});

test('Store keeps working desktop shortcuts but omits Library navigation for an untracked app',()=>{
  const f=fixture('https://store.steampowered.com/app/105600/');
  f.evaluate();
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'More LuaTools options').click();
  assert.equal(findButton(shadow,'Open in Steam Library'),undefined);
  assert.equal(findButton(shadow,'Open save backup manager'),undefined);
  findButton(shadow,'Manage save backups').click();
  assert.equal(f.evaluate().action,'desktop-saves');
  findButton(shadow,'Fixes').click();
  assert.equal(f.evaluate().action,'lookup-fixes');
  assert.equal(findButton(shadow,'Open full Fixes catalog in desktop'),undefined);
});

test('desktop queue controls show pending feedback for the specific operation',()=>{
  const f=fixture('https://store.steampowered.com/app/105600/');
  const settings={DesktopQueueActive:true,DesktopJobs:[
    {AppId:105600,Id:'a'.repeat(32),Title:'Depot',Kind:'Depot',Status:'Downloading'}
  ]};
  f.evaluate([],[],[],settings);
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'More LuaTools options').click();
  findButton(shadow,'Downloads').click();
  const pause=findButton(shadow,'Pause');
  pause.click();
  pause.click();
  assert.equal(pause.disabled,true);
  assert.equal(pause.attrs['aria-busy'],'true');
  const request=f.evaluate([],[],[],settings);
  assert.equal(request.action,'desktop-queue-control');
  assert.equal(request.operation,'pause');
  assert.equal(request.itemId,'a'.repeat(32));
  assert.equal(f.evaluate([],[],[],settings),null);
  f.context.luatoolsShowStatus('Unavailable.','desktop-queue-control:'+request.itemId+':pause',105600);
  assert.notEqual(findButton(shadow,'Pause').disabled,true);
});

test('the Store unlocks a navigation button only for the matching handoff',()=>{
  const f=fixture('https://store.steampowered.com/app/105600/');
  f.evaluate();
  const shadow=f.document.getElementById('luatools-store-controls').shadow;
  findButton(shadow,'More LuaTools options').click();
  findButton(shadow,'Account').click();
  findButton(shadow,'All settings').click();
  assert.equal(f.evaluate().action,'desktop-settings');
  f.context.luatoolsNavigationFinished('desktop-settings',2406770);
  assert.equal(findButton(shadow,'All settings').disabled,true);
  f.context.luatoolsNavigationFinished('desktop-settings',105600);
  assert.notEqual(findButton(shadow,'All settings').disabled,true);
});

test('fast duplicate Fixes and source results end the right spinner without waiting for a timeout', () => {
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  const poll=(sources,fixes)=>f.evaluate([],[
    {AppId:1888660,RequestId:sources,Phase:'failed',Busy:false,Message:'Offline',Sources:[]}
  ],[],{FixCatalog:[{AppId:1888660,RequestId:fixes,Phase:'ready',Fixes:[]}]});
  poll(1,1);
  const {shadow}=f.document.getElementById('luatools-store-controls');
  findButton(shadow,'Add with LuaTools').click();
  findButton(shadow,'Find available sources').click();
  assert.equal(poll(1,1).action,'lookup-sources');
  assert.equal(findButton(shadow,'Checking available sources…').disabled,true);
  findButton(shadow,'Fixes').click();
  findButton(shadow,'Refresh online fixes').click();
  assert.equal(poll(1,1).action,'lookup-fixes');
  poll(1,2);
  assert.notEqual(findButton(shadow,'Refresh online fixes').disabled,true);
  findButton(shadow,'Add game').click();
  assert.equal(findButton(shadow,'Checking available sources…').disabled,true);
  poll(2,2);
  assert.notEqual(findButton(shadow,'Find available sources').disabled,true);
});

test('Store acknowledgements unlock only the matching setting on the originating game',()=>{
  const f=fixture('https://store.steampowered.com/app/105600/');
  f.evaluate();
  const {shadow}=f.document.getElementById('luatools-store-controls');
  const toggle=key=>children(shadow).find(n=>n.dataset.action==='toggle:'+key);
  findButton(shadow,'More LuaTools options').click();
  findButton(shadow,'Account').click();
  toggle('fast-fetch').click();
  toggle('auto-update').click();
  assert.equal(f.evaluate().setting,'fast-fetch');
  f.context.luatoolsShowStatus('Saved.','set-overlay-setting:fast-fetch',1888660,{FastFetch:true});
  assert.equal(toggle('fast-fetch').disabled,true);
  assert.equal(toggle('fast-fetch').textContent,'Off');
  f.context.luatoolsShowStatus('Could not save.','set-overlay-setting:fast-fetch',105600);
  assert.notEqual(toggle('fast-fetch').disabled,true);
  assert.equal(toggle('auto-update').disabled,true);
  assert.equal(f.evaluate().setting,'auto-update');
  f.context.luatoolsShowStatus('Saved.','set-overlay-setting:auto-update',105600,{AutoUpdateApps:false});
  assert.notEqual(toggle('auto-update').disabled,true);
  assert.equal(toggle('auto-update').textContent,'Off');
  assert.equal(shadow.querySelector('.feedback').dataset.pending,'false');
  toggle('auto-update').click();
  assert.equal(f.evaluate([],[],[],{AutoUpdateApps:false}).value,'true');
});

test('a failed preset save can be retried immediately',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'Installed',
    SavedBuilds:[],Depots:[],Fixes:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/105600/',[game]);
  f.evaluate();
  const {shadow}=f.document.getElementById('luatools-store-controls');
  findButton(shadow,'Manage game').click();
  const save=()=>findButton(shadow,'Save current as preset');
  save().click();
  assert.equal(f.evaluate().action,'save-preset');
  assert.equal(save().disabled,true);
  f.context.luatoolsShowStatus('Could not save changes.','save-preset',105600);
  assert.notEqual(save().disabled,true);
  save().click();
  assert.equal(f.evaluate().action,'save-preset');
});

test('compact Store keeps Fetch source visible and drops superseded manifest-only results',()=>{
  const game={AppId:1888660,LuaImported:true,SteamInstallState:'NotStarted'};
  const f=fixture('https://store.steampowered.com/app/1888660/');
  const result={AppId:1888660,Phase:'completed',Message:'Lua imported. · via Example'};
  f.evaluate([game],[result]);
  const card=f.context.luatoolsStoreNative.card;
  assert.ok(children(card).some(n=>n.textContent===result.Message));
  f.evaluate([game],[{...result,ManifestOnly:true,Message:'Old result'}]);
  assert.ok(!children(card).some(n=>n.textContent==='Old result'));
});

test('upgrading an open Store page discards old install buttons and pending requests',()=>{
  const game={AppId:960990,Name:'Beyond: Two Souls',LuaImported:true,SteamInstallState:'NotStarted'};
  const f=fixture('https://store.steampowered.com/app/960990/',[game]);
  f.evaluate();
  const old=f.context.luatoolsStoreNative;
  delete old.uiVersion;
  old.requests=[{action:'install-game',appId:960990}];
  assert.equal(f.evaluate(),null);
  assert.notEqual(f.context.luatoolsStoreNative.root,old.root);
  assert.equal(findButton(f.context.luatoolsStoreNative.shadow,'Install in Steam'),undefined);
  assert.ok(f.product.contains(f.purchase));
});

test('Store tabs are keyboard-operable and expose panel relationships', () => {
  const f = fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  f.evaluate();
  const root = f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'More LuaTools options').click();
  let tabs = children(root.shadow).filter(node => node.attrs.role === 'tab');
  assert.equal(tabs.length,6);
  assert.equal(tabs.filter(node => node.tabIndex === 0).length,1);
  assert.equal(tabs[5].attrs['aria-selected'],'true');
  let prevented = false;
  tabs[5].events.keydown[0]({isTrusted:true,key:'ArrowRight',
    preventDefault() { prevented = true; }});
  assert.equal(prevented,true);
  tabs = children(root.shadow).filter(node => node.attrs.role === 'tab');
  assert.equal(tabs[0].attrs['aria-selected'],'true');
  assert.equal(tabs[0].tabIndex,0);
  assert.equal(root.shadow.activeElement,tabs[0]);
  const panel = children(root.shadow).find(node => node.attrs.role === 'tabpanel');
  assert.equal(panel.attrs['aria-labelledby'],tabs[0].id);
  tabs[0].events.keydown[0]({isTrusted:true,key:'End',preventDefault() {}});
  assert.equal(children(root.shadow).filter(node => node.attrs.role === 'tab')[5]
    .attrs['aria-selected'],'true');
});

test('Store polling preserves focused controls and settings switches have names', () => {
  const f = fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/');
  f.evaluate();
  const root = f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'More LuaTools options').click();
  const controls = children(root.shadow).filter(node => node.attrs.role === 'switch');
  assert.ok(controls.some(node => node.attrs['aria-label'].includes('Fast source fetching')));
  assert.ok(controls.every(node => node.attrs['aria-checked'] === 'true' ||
    node.attrs['aria-checked'] === 'false'));
  const selectedTab = children(root.shadow).find(node => node.attrs.role === 'tab'
    && node.attrs['aria-selected'] === 'true');
  selectedTab.focus();
  f.evaluate([],[],[],{FastFetch:true});
  const after = children(root.shadow).find(node => node.attrs.role === 'tab'
    && node.attrs['aria-selected'] === 'true');
  assert.equal(root.shadow.activeElement,after);
});

test('active saved version cannot be applied again and destructive actions look destructive', () => {
  const game={AppId:1888660,Name:'Mini Pipes',LuaImported:true,SteamInstallState:'NotStarted',
    SavedBuilds:[{Hash:'a'.repeat(64),Label:'Current',Active:true}],
    Depots:[],Fixes:[]};
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  assert.equal(findButton(root.shadow,'Already active').disabled,true);
  findButton(root.shadow,'Add game').click();
  findButton(root.shadow,'Remove from LuaTools').click();
  assert.ok(findButton(root.shadow,'Confirm removal').className.includes('danger'));
});
