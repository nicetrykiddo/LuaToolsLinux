const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const path=require('node:path');
const source=fs.readFileSync(path.join(__dirname,'../src/LuaToolsGui/Assets/library-native.js'),'utf8');
class Node {
  constructor(tag) {
    this.tagName=tag;this.children=[];this.attrs={};this.dataset={};
    this.parentElement=null;this.events={};this.textContent='';this.id='';
  }
  append(...nodes) {
    for(const node of nodes){if(node.parentElement)node.remove();this.children.push(node);node.parentElement=this;}
  }
  remove(){if(!this.parentElement)return;let i=this.parentElement.children.indexOf(this);
    if(i>=0)this.parentElement.children.splice(i,1);this.parentElement=null;}
  get nextSibling(){if(!this.parentElement)return null;
    return this.parentElement.children[this.parentElement.children.indexOf(this)+1]??null;}
  get isConnected(){return this.tagName==='body'||Boolean(this.parentElement?.isConnected);}
  get firstElementChild(){return this.children[0]??null;}
  insertBefore(node,before){if(node.parentElement)node.remove();
    const i=this.children.indexOf(before);this.children.splice(i<0?this.children.length:i,0,node);node.parentElement=this;}
  attachShadow(){this.shadowRoot=new Node('shadow');this.shadowRoot.parentElement=this;return this.shadowRoot;}
  replaceChildren(...nodes){for(const c of this.children)c.parentElement=null;this.children=[];this.append(...nodes);}
  setAttribute(k,v){this.attrs[k]=v;}
  getAttribute(k){return this.attrs[k]??null;}
  getClientRects(){return this.visible===false?[]:[{}];}
  closest(selector){return selector==='.Panel'?this.panel??null:null;}
  addEventListener(k,v){(this.events[k]??=[]).push(v);}
  click(){for(const h of this.events.click??[])h({isTrusted:true});}
  focus(){
    for(let n=this.parentElement;n;n=n.parentElement) {
      if(n.tagName==='shadow'){n.activeElement=this;break;}
    }
  }
  querySelectorAll(selector){
    if(selector===':scope > .Panel > div > [role="region"]')return this.regions??[];
    return [];
  }
  querySelector(selector){
    if(selector==='[data-appid]')return this.selected??null;
    if(selector==='[role="link"]')return this.link??null;
    if(selector.startsWith('[class*="appdetails_'))return this.header??null;
    return null;
  }
}
function run(url,app,includeDetails=true,selectedAppId=null){
  const body=new Node('body'),details=new Node('div'),header=new Node('div');
  details.header=header;details.selected=new Node('div');
  details.selected.attrs['data-appid']=String(app.AppId);
  details.attrs['data-appid']=String(app.AppId);
  body.append(details);details.append(header);
  const hero=new Node('img');hero.attrs.src=`/assets/${app.AppId}/library_hero.jpg?v=1`;
  hero.panel=details;
  if(new URL(url).pathname==='/index.html')details.append(hero);
  const find=(node,id)=>node.id===id?node:node.children.map(n=>find(n,id)).find(Boolean);
  const doc={createElement:tag=>new Node(tag),getElementById:id=>find(body,id),
    querySelector:sel=>sel.includes('appdetails_')&&includeDetails?details:null,
    querySelectorAll:sel=>sel==='img[src*="library_hero.jpg"]'&&includeDetails?[hero]:[]};
  const context=vm.createContext({location:new URL(url),document:doc});
  const evaluate=(games=[app],storeAdds=[])=>vm.runInContext(
    source.replace('__LUATOOLS_GAMES_JSON__',JSON.stringify(games))
      .replace('__LUATOOLS_SELECTED_APP_ID__',JSON.stringify(selectedAppId))
      .replace('__LUATOOLS_STORE_ADDS_JSON__',JSON.stringify(storeAdds)),context);
  const overlay=()=>find(body,'luatools-library-controls')?.shadowRoot;
  const button=label=>overlay()?.children[1].children[0].children.find(n=>n.textContent===label);
  const status=()=>overlay()?.children[1].children[1].textContent;
  return {context,evaluate,body,details,hero,overlay,button,status};
}
test('Library actions use selected app ID and block repeated clicks',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted'};
  const f=run('https://steamloopback.host/routes/library/home',game);
  assert.equal(f.evaluate(),null);
  const root=f.details.children.find(n=>n.id==='luatools-library-controls');
  assert.ok(root);
  const buttons=root.shadowRoot.children.flatMap(n=>[n,...n.children,...n.children.flatMap(c=>c.children)]);
  const install=buttons.find(n=>n.tagName==='button'&&n.textContent==='Install in Steam');
  assert.ok(install);install.click();install.click();
  const next=f.evaluate();assert.equal(next.action,'install-game');assert.equal(next.appId,105600);
  assert.equal(f.evaluate(),null);
});
test('Library opens Steam Downloads for a game already downloading',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'Downloading'};
  const f=run('https://steamloopback.host/routes/library/home',game);
  assert.equal(f.evaluate(),null);
  assert.equal(f.button('Install in Steam'),undefined);
  f.button('Open Steam Downloads').click();
  assert.equal(f.evaluate()?.action,'open-downloads');
});
test('Library directs an installed version mismatch to the existing build tools',()=>{
  const game={AppId:2406770,Name:'Bodycam',LuaImported:true,SteamInstallState:'Installed',
    SavedBuilds:[{Active:true,BuildId:'26707677'},{Active:false,BuildId:'26975234'}],
    HasVersionMismatch:true};
  const f=run('https://steamloopback.host/routes/library/home',game);
  f.evaluate();
  const root=f.details.children.find(n=>n.id==='luatools-library-controls');
  const [bar,status]=root.shadowRoot.children[1].children;
  assert.match(status.textContent,/Selected build 26707677/);
  assert.match(status.textContent,/different version installed/);
  assert.doesNotMatch(status.textContent,/26975234/);
  assert.ok(!bar.children.some(n=>n.textContent==='Install in Steam'));
  bar.children.find(n=>n.textContent==='Manage builds').click();
  assert.equal(f.evaluate().action,'store-versions');
});

test('Library clears previous download success when Steam cancels the install',()=>{
  const game={AppId:2406770,Name:'Bodycam',LuaImported:true,SteamInstallState:'Downloading',
    SavedBuilds:[{Active:true,BuildId:'26707677'}]};
  const result={AppId:2406770,Phase:'completed',SteamInstallAttempt:true,Message:'Steam download started.'};
  const f=run('https://steamloopback.host/routes/library/home',game);
  f.evaluate([game],[result]);
  const root=f.details.children.find(n=>n.id==='luatools-library-controls');
  assert.match(root.shadowRoot.children[1].children[1].textContent,/download in progress/i);
  f.evaluate([{...game,SteamInstallState:'NotStarted'}],[result]);
  assert.equal(root.shadowRoot.children[1].children[1].textContent,'Selected build 26707677.');
  assert.ok(root.shadowRoot.children[1].children[0].children.some(x=>x.textContent==='Install in Steam'));
});

test('Steam shared route can show selected game without touching unrelated views',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'Installed'};
  const f=run('https://steamloopback.host/routes/',game);
  assert.equal(f.evaluate(),null);
  assert.ok(f.details.children.some(n=>n.id==='luatools-library-controls'));
});
test('Library injection rejects untracked, external and non-details pages',()=>{
  const g={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted'};
  const off=run('https://evil.example/routes/library/home',g);
  assert.equal(off.evaluate(),null);
  const empty=run('https://steamloopback.host/routes/library/home',g,false);
  assert.equal(empty.evaluate(),null);
  const untracked=run('https://steamloopback.host/routes/library/home',g);
  assert.equal(untracked.evaluate([]),null);
});
test('repeated Library snapshots preserve button nodes so clicks and focus survive',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted'};
  const f=run('https://steamloopback.host/routes/library/home',game);
  f.evaluate();
  const root=f.details.children.find(n=>n.id==='luatools-library-controls');
  const oldBar=root.shadowRoot.children[1].children[0];
  assert.ok(oldBar);
  f.evaluate();
  assert.equal(root.shadowRoot.children[1].children[0],oldBar);
  const install=oldBar.children.find(n=>n.tagName==='button'&&n.textContent==='Install in Steam');
  assert.ok(install);
  install.click();
  assert.equal(f.evaluate().action,'install-game');
  assert.equal(f.evaluate(),null);
});

test('Library refuses a nested DLC app id when the selected details container has no id',()=>{
  const g={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted'};
  const f=run('https://steamloopback.host/routes/library/home',g);
  delete f.details.attrs['data-appid'];
  // Mock still exposes a nested tile, but the selected game is unverified.
  assert.equal(f.evaluate(),null);
  assert.equal(f.details.children.some(n=>n.id==='luatools-library-controls'),false);
});

test('Library removes outdated action buttons on an unrecognized game switch',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted'};
  const f=run('https://steamloopback.host/routes/library/home',game);
  f.evaluate();
  assert.ok(f.details.children.some(n=>n.id==='luatools-library-controls'));
  f.details.attrs['data-appid']='480';
  assert.equal(f.evaluate(),null);
  assert.equal(f.details.children.some(n=>n.id==='luatools-library-controls'),false);
});

test('Steam shell shows controls only when selected tracker matches visible hero',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted'};
  const f=run('https://steamloopback.host/index.html?x=1',game,true,105600);
  assert.equal(f.evaluate(),null);
  assert.ok(f.details.children.some(n=>n.id==='luatools-library-controls'));
  f.hero.attrs.src='/assets/480/library_hero.jpg';
  assert.equal(f.evaluate(),null);
  assert.equal(f.details.children.some(n=>n.id==='luatools-library-controls'),false);
});

test('Steam shell rejects missing tracker or hidden details',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted'};
  assert.equal(run('https://steamloopback.host/index.html',game).evaluate(),null);
  const hidden=run('https://steamloopback.host/index.html',game,true,105600);
  hidden.hero.visible=false;
  assert.equal(hidden.evaluate(),null);
  assert.equal(hidden.details.children.some(n=>n.id==='luatools-library-controls'),false);
});

test('Library tools sit immediately below the visible Steam links and keep their actions',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'Installed'};
  const f=run('https://steamloopback.host/index.html',game,true,105600);
  const content=new Node('div'), links=new Node('div'), activity=new Node('div');
  links.link=new Node('a');
  f.details.regions=[links];
  f.details.append(content);
  content.append(links,activity);
  f.evaluate();
  const root=links.nextSibling;
  assert.equal(root.id,'luatools-library-controls');
  assert.equal(root.nextSibling,activity);
  assert.equal(root.getAttribute('aria-label'),'LuaTools');
  const bar=root.shadowRoot.children[1].children[0];
  const buttons=bar.children.filter(n=>n.tagName==='button');
  assert.deepEqual(buttons.map(b=>b.textContent),
    ['Manage builds','Launch options','Depots','Fixes','LuaTools downloads','Back up saves','Workshop']);
  buttons[1].click();
  const action=f.evaluate();
  assert.equal(action.action,'steam-launch-options');
  assert.equal(action.appId,105600);
  assert.equal(links.nextSibling,root);

  links.visible=false;
  assert.equal(f.evaluate(),null);
  assert.equal(root.parentElement,f.details);
});

test('Library install reports service progress and errors without disabling other tools',()=>{
  const game={AppId:105600,Name:'Terraria',LuaImported:true,SteamInstallState:'NotStarted'};
  const f=run('https://steamloopback.host/routes/library/home',game);
  const buttons=()=>f.details.children.find(n=>n.shadowRoot).shadowRoot.children[1].children[0].children;
  const status=()=>f.details.children.find(n=>n.shadowRoot).shadowRoot.children[1].children[1].textContent;
  f.evaluate();
  buttons().find(n=>n.textContent==='Install in Steam').click();
  assert.equal(f.evaluate().action,'install-game');
  assert.match(status(),/Requesting/);
  f.evaluate([game],[{AppId:105600,Busy:true,SteamInstallAttempt:true,Message:'Registering with Steam'}]);
  assert.equal(status(),'Registering with Steam');
  assert.equal(buttons().find(n=>n.textContent==='Install in Steam').disabled,true);
  assert.equal(buttons().find(n=>n.textContent==='Manage builds').disabled,false);
  f.evaluate([game],[{AppId:105600,Busy:false,SteamInstallAttempt:true,Message:'No download progress'}]);
  assert.equal(status(),'No download progress');
  assert.equal(buttons().find(n=>n.textContent==='Install in Steam').disabled,false);
});

test('Library drops queued actions when selection moves to another tracked game',()=>{
  const previous={AppId:105600,LuaImported:true,SteamInstallState:'NotStarted'};
  const current={AppId:480,LuaImported:true,SteamInstallState:'NotStarted'};
  const f=run('https://steamloopback.host/routes/library/home',previous);
  f.evaluate([previous,current]);
  const install=f.button('Install in Steam');
  install.click();
  f.details.attrs['data-appid']=String(current.AppId);

  assert.equal(f.evaluate([previous,current]),null);
  install.click();
  f.button('Manage builds').click();
  const request=f.evaluate([previous,current]);
  assert.equal(request.appId,current.AppId);
  assert.equal(request.action,'store-versions');
});

test('Library discards queued actions when details disappear before a poll',()=>{
  const game={AppId:105600,LuaImported:true,SteamInstallState:'NotStarted'};
  const f=run('https://steamloopback.host/routes/library/home',game);
  f.evaluate();
  f.button('Install in Steam').click();
  f.details.visible=false;
  assert.equal(f.evaluate(),null);
  assert.equal(f.overlay(),undefined);

  f.details.visible=true;
  assert.equal(f.evaluate(),null);
  assert.equal(f.button('Install in Steam').disabled,false);
});

test('Library keeps navigation pending across install status updates',()=>{
  const game={AppId:105600,LuaImported:true,SteamInstallState:'NotStarted'};
  const f=run('https://steamloopback.host/routes/library/home',game);
  f.evaluate();
  f.button('Manage builds').click();
  const registering={AppId:game.AppId,Busy:true,SteamInstallAttempt:true,Message:'Registering with Steam'};
  assert.equal(f.evaluate([game],[registering]).action,'store-versions');
  assert.equal(f.button('Manage builds').getAttribute('aria-busy'),'true');
  assert.equal(f.button('Manage builds').disabled,true);
  f.button('Manage builds').click();

  f.context.luatoolsNavigationFinished('store-versions',480);
  assert.equal(f.evaluate([game],[registering]),null);
  assert.equal(f.button('Manage builds').disabled,true);
  f.context.luatoolsNavigationFinished('store-versions',game.AppId);
  assert.equal(f.evaluate([game],[registering]),null);
  assert.equal(f.button('Manage builds').disabled,false);
});

test('Library keeps keyboard focus and reports native errors with the selected version',()=>{
  const game={AppId:2406770,LuaImported:true,SteamInstallState:'Installed',HasVersionMismatch:true,
    SavedBuilds:[{Active:true,BuildId:'26707677'}]};
  const f=run('https://steamloopback.host/routes/library/home',game);
  f.evaluate();
  const launch=f.button('Launch options');
  launch.focus();

  f.context.luatoolsLibraryStatus='Steam did not accept that request.';
  f.evaluate();
  assert.notEqual(launch,f.button('Launch options'));
  assert.equal(f.overlay().activeElement,f.button('Launch options'));
  assert.match(f.status(),/Steam did not accept that request/);
  assert.match(f.status(),/Selected build 26707677/);
  assert.match(f.status(),/different version installed/);
});

test('local collection works without a Steam details page and follows Library search',()=>{
  const game={AppId:960990,Name:'Beyond: Two Souls',LuaImported:true,SteamInstallState:'NotStarted'};
  const f=run('https://steamloopback.host/index.html',game,false);
  const row=new Node('div'),outer=new Node('div'),wrap=new Node('div'),input=new Node('input');
  f.body.append(row);row.append(outer);outer.append(wrap);wrap.append(input);
  f.context.document.querySelector=s=>s.includes('LibraryDisplaySize')?input:null;
  const games=[game,{AppId:480,Name:'Other',LuaImported:false}];
  assert.equal(f.evaluate(games),null);
  const shelf=f.context.document.getElementById('luatools-local-collection');
  const list=shelf.shadowRoot.children[1].children[1];
  assert.equal(list.children.length,1);
  assert.equal(list.children[0].textContent,game.Name);
  list.children[0].click();
  const request=f.evaluate(games);
  assert.equal(request.action,'store-versions');
  assert.equal(request.appId,960990);
  assert.equal(f.evaluate(games),null);
  input.value='other';f.evaluate(games);
  assert.equal(shelf.hidden,true);
  input.value='BEYOND';f.evaluate(games);
  assert.equal(shelf.hidden,false);
  list.children[0].click();
  assert.equal(f.evaluate([]),null);
  assert.equal(shelf.isConnected,false);
});
