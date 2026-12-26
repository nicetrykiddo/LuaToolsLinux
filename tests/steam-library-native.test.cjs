const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const path=require('node:path');
const source=fs.readFileSync(path.join(__dirname,'../src/LuaToolsGui/Assets/library-native.js'),'utf8');

for (const origin of ['https://steamloopback.host','https://steamloopback.host.example']) {
  test('Library migration only removes obsolete LuaTools panels on Steam at '+origin,()=>{
    const ids=new Set(['luatools-local-collection','luatools-library-controls','native-list','native-install']);
    const context=vm.createContext({location:{origin},luatoolsLibraryState:{appId:960990},
      document:{getElementById:id=>ids.has(id)?{remove:()=>ids.delete(id)}:null}});
    for(let i=0;i<2;i++) assert.equal(vm.runInContext(source,context),null);
    const steam=origin==='https://steamloopback.host';
    assert.equal(ids.size,steam?2:4);
    assert.ok(ids.has('native-list') && ids.has('native-install'));
    assert.equal(context.luatoolsLibraryState===undefined,steam);
  });
}
