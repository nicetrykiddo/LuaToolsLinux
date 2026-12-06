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
  querySelectorAll(selector) {
    const out = [];
    function walk(node) {
      for (const child of node.children) {
        if (selector === '[role=tab]' && child.attrs.role === 'tab') out.push(child);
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
  focus() {}
}

function fixture(url, games = [], storeAdds = [], history = [], steamAccess = [],
    nativeAvailable = false, nativeInstalls = []) {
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
    updatedAccess = steamAccess, available = nativeAvailable, installs = nativeInstalls) {
    const js = source.replace('__LUATOOLS_GAMES_JSON__', JSON.stringify(updatedGames))
      .replace('__LUATOOLS_SETTINGS_JSON__', JSON.stringify({
        HasSavedSession: false, SignInPending: false, StoreAdds: updatedAdds,
        ManifestJobs: [], BuildHistory: updatedHistory, SteamAccess: updatedAccess,
        NativeAvailable: available, NativeInstalls: installs,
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
test('adds native controls before the Steam purchase block only on game pages', () => {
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
  assert.ok(findButton(control.shadow, 'Find available sources'));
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
test('imported Lua exposes Steam install without an unverified license gate', () => {
  const game={
    AppId:2406770,Name:'Bodycam',LuaImported:true,SteamInstallState:'NotStarted',
    Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false,
  };
  const f = fixture('https://store.steampowered.com/app/2406770/Bodycam/',[game]);
  f.evaluate();
  const control = f.document.getElementById('luatools-store-controls');
  assert.ok(findButton(control.shadow,'Steam install dialog'));
  findButton(control.shadow,'Steam install dialog').click();
  const action=f.evaluate();
  assert.equal(action.action,'install');
  assert.equal(action.appId,2406770);
  assert.ok(f.product.contains(f.purchase));
  assert.ok(f.product.contains(control));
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
  f.context.luatoolsShowImportStatus('Lua metadata imported.',null);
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
  findButton(f.document.getElementById('luatools-store-controls').shadow,'Find older builds').click();
  const action=f.evaluate();
  assert.equal(action.action,'load-build-history');
  assert.equal(action.appId,2406770);
});

test('Steam status is informational and never hides normal install action', () => {
  const game={AppId:1888660,Name:'Mini Pipes',LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const unlicensed={AppId:1888660,Phase:'unlicensed',Allowed:false,Message:'No active license.'};
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/',[game],[],[],[unlicensed]);
  f.evaluate();
  let root=f.document.getElementById('luatools-store-controls');
  assert.ok(findButton(root.shadow,'Steam install dialog'));
  findButton(root.shadow,'Manage game').click();
  const addTab=children(root.shadow).find(node=>node.attrs.role==='tab' && node.textContent==='Add game');
  assert.ok(addTab);
  addTab.click();
  assert.ok(findButton(root.shadow,'Check Steam status'));
  assert.ok(findButton(root.shadow,'Steam install dialog'));
  findButton(root.shadow,'Check Steam status').click();
  const action=f.evaluate();
  assert.equal(action.action,'check-steam-license');
  assert.equal(action.appId,1888660);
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

test('LuaTools native install appears in Store and submits one request per game', () => {
  const game = { AppId:2406770, Name:'Bodycam', LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false };
  const f = fixture('https://store.steampowered.com/app/2406770/Bodycam/',
    [game], [], [], [], true, []);
  f.evaluate();
  const root = f.document.getElementById('luatools-store-controls');
  assert.ok(findButton(root.shadow, 'Install with LuaTools'));
  findButton(root.shadow, 'Install with LuaTools').click();
  const request = f.evaluate();
  assert.equal(request.action, 'native-install');
  assert.equal(request.appId, 2406770);
});

test('install spinner starts immediately and stays until backend resolves', () => {
  const game={AppId:2406770,Name:'Bodycam',LuaImported:true,SteamInstallState:'NotStarted',
    Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/2406770/Bodycam/',
    [game],[],[],[],true,[]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Install with LuaTools').click();
  let working=findButton(root.shadow,'Installing…');
  assert.ok(working);
  assert.equal(working.disabled,true);
  assert.ok(children(root.shadow).some(node=>node.className==='working'));
  working.click();
  assert.equal(f.evaluate()?.action,'native-install');
  assert.equal(f.evaluate(),null);
  const native={AppId:2406770,Phase:'running',Busy:true,
    UpdatedUtc:new Date().toISOString(),Message:'Checking Steam session…'};
  f.evaluate([game],[],[],[],true,[native]);
  assert.ok(findButton(root.shadow,'Installing…'));
  const settled={...native,Phase:'failed',Busy:false,Message:'Steam rejected the install: No subscription',
    UpdatedUtc:new Date(Date.now()+1000).toISOString()};
  f.evaluate([game],[],[],[],true,[settled]);
  assert.ok(findButton(root.shadow,'Install with LuaTools'));
  assert.equal(children(root.shadow).some(node=>node.textContent===settled.Message),false);
  assert.ok(findButton(root.shadow,'Install failed'));
  findButton(root.shadow,'Install failed').click();
  assert.ok(children(root.shadow).some(node=>node.textContent===settled.Message));
  assert.equal(children(root.shadow).some(node=>node.className==='working'),false);
});

test('active native install disables duplicate native install requests and reports status in Downloads', () => {
  const game = { AppId:2406770, Name:'Bodycam', LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false };
  const native = { AppId:2406770, Phase:'running',Busy:true,
    Message:'Preparing depots with SLSsteam…' };
  const f = fixture('https://store.steampowered.com/app/2406770/Bodycam/',
    [game], [], [], [], true, [native]);
  f.evaluate();
  const root = f.document.getElementById('luatools-store-controls');
  const button = findButton(root.shadow, 'Installing…');
  assert.ok(button);
  assert.equal(button.disabled,true);
  findButton(root.shadow,'Manage game').click();
  const downloadsTab = children(root.shadow).find(node =>
    node.attrs.role==='tab' && node.textContent==='Downloads');
  downloadsTab.click();
  assert.ok(children(root.shadow).some(node =>
    node.textContent==='Preparing depots with SLSsteam…'));
});

test('collapsed Store shows final native status instead of the stale click acknowledgement', () => {
  const game = { AppId:1888660, Name:'Mini Pipes', LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false };
  const f = fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/',
    [game], [], [], [], true, []);
  f.evaluate();
  const root = f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Install with LuaTools').click();
  f.evaluate();
  f.context.luatoolsShowStatus('LuaTools is preparing the SLSsteam install. See Downloads for progress.');
  const native = { AppId:1888660, Phase:'unconfirmed',Busy:false,
    UpdatedUtc:new Date().toISOString(),Message:'No Steam download detected.' };
  f.evaluate([game],[],[],[],true,[native]);
  const texts = children(root.shadow).map(node => node.textContent);
  assert.equal(texts.includes(native.Message), false);
  assert.ok(!texts.includes('LuaTools is preparing the SLSsteam install. See Downloads for progress.'));
  assert.ok(findButton(root.shadow,'Installation details'));
  findButton(root.shadow,'Installation details').click();
  assert.ok(children(root.shadow).some(node=>node.textContent===native.Message));
});

test('failed Steam install is quiet on purchase page but visible under details', () => {
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted',
    Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const native={AppId:105600,Phase:'failed',Busy:false,UpdatedUtc:new Date().toISOString(),
    Message:'Steam error: No subscription',
    Diagnostics:'AppID: 105600\\nSteam result: No subscription\\nRegistered depots: 2\\nSteam appmanifest: absent'};
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',
    [game],[],[],[],true,[native]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  assert.equal(children(root.shadow).some(node=>node.textContent===native.Message),false);
  assert.ok(findButton(root.shadow,'Install failed'));
  findButton(root.shadow,'Install failed').click();
  assert.ok(children(root.shadow).some(node=>node.textContent===native.Message));
  const diagnostic = children(root.shadow).find(node => node.tagName==='pre' &&
    node.className==='diagnostics');
  assert.ok(diagnostic);
  assert.ok(diagnostic.textContent.includes('Steam result: No subscription'));
  assert.ok(diagnostic.textContent.includes('Registered depots: 2'));
});

test('expanded add panel shows real Steam error and technical diagnostics', () => {
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted',
    Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const native={AppId:105600,Phase:'failed',Busy:false,
    UpdatedUtc:new Date().toISOString(),Message:'Steam error: No subscription',
    Diagnostics:'AppID: 105600; Steam result: No subscription; manifest: absent'};
  const f=fixture('https://store.steampowered.com/app/105600/Terraria/',
    [game],[],[],[],true,[native]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'More LuaTools options').click();
  const tab=children(root.shadow).find(node=>
    node.attrs.role==='tab' && node.textContent==='Add game');
  tab.click();
  assert.ok(children(root.shadow).some(node=>node.textContent===native.Message));
  assert.ok(children(root.shadow).some(node=>node.tagName==='pre' &&
    node.textContent===native.Diagnostics));
});

test('native install in progress is visible and its action cannot be pressed twice', () => {
  const game = { AppId:1888660, Name:'Mini Pipes', LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false };
  const native = {AppId:1888660,Phase:'running',Busy:true,Message:'Checking the Steam session…'};
  const f = fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/',
    [game],[],[],[],true,[native]);
  f.evaluate();
  const root = f.document.getElementById('luatools-store-controls');
  const control = findButton(root.shadow,'Installing…');
  assert.ok(control);
  assert.equal(control.disabled,true);
  assert.ok(findButton(root.shadow,'Installing…'));
  assert.ok(children(root.shadow).some(node=>node.className==='working'));
});

test('old native failure can be dismissed in Store without deleting an imported Lua', () => {
  const game={AppId:1888660,Name:'Mini Pipes',LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const native={AppId:1888660,Phase:'failed',Busy:false,
    Message:'SLSsteam returned an error (exit 2).'};
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/',
    [game],[],[],[],true,[native]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  const addTab=children(root.shadow).find(node =>
    node.attrs.role==='tab' && node.textContent==='Add game');
  assert.ok(addTab);
  addTab.click();
  const clear=findButton(root.shadow,'Clear install status');
  assert.ok(clear);
  clear.click();
  const action=f.evaluate([game],[],[],[],true,[native]);
  assert.equal(action.action,'clear-native-status');
  assert.equal(action.appId,1888660);
  f.context.luatoolsShowStatus('Previous native install status cleared.');
  f.evaluate([game],[],[],[],true,[]);
  assert.ok(!children(root.shadow).some(node => node.textContent===native.Message));
  assert.equal(findButton(root.shadow,'Clear install status'),undefined);
  assert.ok(findButton(root.shadow,'Install with LuaTools'));
  assert.ok(children(root.shadow).some(node => node.textContent==='Lua imported'));
});

test('uninstall requires two explicit clicks and preserves imported Lua in the Store UI', () => {
  const game = {AppId:1888660,Name:'Mini Pipes',LuaImported:true,
    SteamInstallState:'Installed',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  const addTab=children(root.shadow).find(node =>
    node.attrs.role==='tab' && node.textContent==='Add game');
  assert.ok(addTab);
  addTab.click();
  assert.ok(findButton(root.shadow,'Uninstall game'));
  assert.equal(findButton(root.shadow,'Confirm uninstall'), undefined);
  findButton(root.shadow,'Uninstall game').click();
  assert.ok(findButton(root.shadow,'Confirm uninstall'));
  findButton(root.shadow,'Cancel').click();
  assert.equal(findButton(root.shadow,'Confirm uninstall'), undefined);
  findButton(root.shadow,'Uninstall game').click();
  findButton(root.shadow,'Confirm uninstall').click();
  const action=f.evaluate();
  assert.equal(action.action,'uninstall');
  assert.equal(action.appId,1888660);
  assert.ok(children(root.shadow).some(node => node.textContent==='Lua imported'));
});

test('no uninstall button is offered when the Steam install is absent', () => {
  const game={AppId:1888660,Name:'Mini Pipes',LuaImported:true,
    SteamInstallState:'NotStarted',Depots:[],Fixes:[],SavedBuilds:[],CanFetchManifests:false};
  const f=fixture('https://store.steampowered.com/app/1888660/Mini_Pipes/',[game]);
  f.evaluate();
  const root=f.document.getElementById('luatools-store-controls');
  findButton(root.shadow,'Manage game').click();
  const addTab=children(root.shadow).find(node =>
    node.attrs.role==='tab' && node.textContent==='Add game');
  addTab.click();
  assert.equal(findButton(root.shadow,'Uninstall game'),undefined);
});
