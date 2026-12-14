// Same isolated Edge harness as LayoutB.edge.cjs; no native storage or network.
const {test,before,after} = require('node:test');
const assert = require('node:assert/strict');
const {pathToFileURL} = require('node:url');
const {chromium} = require('playwright-core');
let browser;
before(async () => { browser = await chromium.launch({channel:'msedge'}); console.log('Edge',browser.version()); });
after(() => browser?.close());
function fixture(lang) {
  localStorage.setItem('waystone.lang',lang);
  window.calls = [];
  window.items = [];
  window.fail = {};
  let click;
  addEventListener('click', e => click = e, true);
  const api = window.sidekick = {boot:async () => ({version:'0.4.0',settings:{opacity:1,scale:1},character:{name:'Alice',class:'Witch',level:2},activeBuild:'a',builds:[{id:'a',name:'Minion Army Infernalist'}],plan:{sections:[{id:'act1',title:'Act 1',items:[]}]}})};
  for (const cmd of 'watchList watchAdd watchBind watchRemove watchMark watchSummary watchTarget watchPause watchAck watchRearm watchOpen'.split(' ')) {
    api[cmd] = async arg => {
      calls.push([cmd,arg,!!(click?.isTrusted && click.eventPhase)]);
      if (fail[cmd]) return {ok:false,error:fail[cmd]};
      let value = items.find(i=>i.id===arg?.id);
      switch(cmd) {
        case 'watchList': value=items; break;
        case 'watchAdd': value={...arg,id:crypto.randomUUID(),paused:false,state:'new',history:[]}; items.push(value); break;
        case 'watchBind': value.searchUrl=arg.searchUrl; break;
        case 'watchRemove': items.splice(items.indexOf(value),1); value=undefined; break;
        case 'watchTarget': value.alert={...arg,unread:false,fired:false}; break;
        case 'watchPause': value.paused=arg.paused; break;
        case 'watchAck': value.alert.unread=false; break;
        case 'watchRearm': value.alert.fired=false; break;
        case 'watchMark': {
          value.checkedAt=new Date().toISOString();
          const sellers=arg.prices.length;
          value.state=sellers>=3?'ok':sellers?'thin':'empty';
          if (sellers>=3) value.history.push({at:value.checkedAt,price:3,sellers,source:'manual'});
          break;
        }
        case 'watchSummary': value={last:value.history.at(-1),current:value.state==='ok'?value.history.at(-1):null,deltaPercent:null}; break;
        default: value=undefined;
      }
      return structuredClone({ok:true,value});
    };
  }
}
async function setup(t,width,height,lang) {
  const p=await browser.newPage({viewport:{width,height}});
  const errors=[];
  p.on('pageerror',e=>errors.push(e.message));
  t.after(async()=>{ await p.context().close(); assert.deepEqual(errors,[]); });
  p.setDefaultTimeout(3000);
  await p.addInitScript(fixture,lang);
  await p.goto(pathToFileURL(require.resolve('../App/renderer/index.html')).href);
  assert.deepEqual(await p.evaluate(()=>calls),[]);
  await p.click('[data-tab=trade]');
  assert.equal(await p.locator('[data-page=watchlist]').count(),1);
  await p.locator('[data-page=watchlist]').press('Enter');
  return p;
}
async function fits(p) {
  assert.ok(await p.evaluate(()=>[...document.querySelectorAll('body,main,nav')].every(n=>n.scrollWidth<=n.clientWidth) && document.body.scrollHeight<=innerHeight && [...document.querySelectorAll('.tools :is(button,input,summary)')].every(n=>!n.offsetWidth || n.offsetHeight>=44 && n.offsetWidth>=44)));
}
const url='https://www.pathofexile.com/trade2/search/poe2/Hard%20Core/a_B-2';
for(const [width,height] of [[340,420],[404,660]]) for(const lang of ['ru','en']) {
  test(`${lang} ${width}x${height}: manual watchlist`,async t=>{
    const p=await setup(t,width,height,lang), ru=lang==='ru';
    const click=k=>p.click(`[data-tool=${k}]`), focus=()=>p.evaluate(()=>document.activeElement.name || document.activeElement.dataset.tool);
    const text=()=>p.innerText('main:visible');
    const capture=async name=>{ if(process.env.LAYOUT_CAPTURE) await p.screenshot({path:`${process.env.LAYOUT_CAPTURE}/${name}-${lang}-${width}.png`}); };
    assert.match(await text(),ru?/Нет поисков/:/No searches/);
    await click('add'); assert.equal(await focus(),'searchUrl');
    await p.fill('[name=searchUrl]',url);
    assert.equal(await p.inputValue('[name=league]'),'Hard Core');
    await p.fill('[name=item]','<img src=x>'); await p.fill('[name=currency]','ex');
    await p.fill('[name=league]','Other'); await click('save');
    assert.equal(await focus(),'searchUrl');
    await p.fill('[name=league]','Hard Core'); await click('save');
    assert.deepEqual(await p.evaluate(()=>calls[1].slice(0,2)),['watchAdd',{query:{name:'<img src=x>',league:'Hard Core',currency:'ex',stats:[]},searchUrl:url}]);
    assert.equal(await p.locator('.tools img').count(),0);
    await fits(p); await capture('watch'); await click('open'); await click('mark');
    await fits(p);
    for(const bad of ['','-1','1 2 3 4 5 6','0','1e9']) {
      await p.fill('[name=prices]',bad); await click('save'); assert.equal(await focus(),'prices');
    }
    assert.equal(await p.evaluate(()=>calls.some(c=>c[0]==='watchMark')),false);
    await p.fill('[name=prices]','1,5 2 3 4 5'); await click('save');
    assert.deepEqual(await p.evaluate(()=>calls.at(-1)[1].prices),[1.5,2,3,4,5]);
    assert.match(await text(),/3 ex/);
    await p.click('.tools summary'); await p.waitForFunction(()=>calls.some(c=>c[0]==='watchSummary'));
    await click('target'); await p.fill('[name=target]','0'); await click('save'); assert.equal(await focus(),'target');
    await p.fill('[name=target]','4'); await click('save'); await click('pause');
    await click('bind'); await p.fill('[name=searchUrl]',url+'2'); await click('save');
    await click('mark'); await p.fill('[name=prices]','1'); await click('save');
    assert.match(await text(),ru?/Мало цен/:/Too few/);
    await click('mark'); await click('empty'); assert.match(await text(),ru?/Нет предложений/:/No listings/);
    await p.click('.tools summary');
    await click('remove'); await click('cancel'); assert.equal(await focus(),'remove');
    assert.equal(await p.evaluate(()=>items.length),1);
    await click('remove'); await click('confirm'); assert.equal(await focus(),'add');
    assert.deepEqual(await p.evaluate(()=>calls.filter(c=>c[0]==='watchOpen').map(c=>c[2])),[true]);
    await fits(p);
  });
}
for (const lang of ['ru','en']) test(`${lang}: More has no filter menu or page`,async t=>{
  const p=await setup(t,340,420,lang);
  await p.click('[data-tab=more]');
  assert.deepEqual(await p.locator('#tab-more button').evaluateAll(bs=>bs.map(b=>b.dataset.text)),['info','updates']);
  assert.equal(await p.locator('#tab-filters,[data-page=filters]').count(),0);
  assert.doesNotMatch(await p.innerText('#tab-more'),/Фильтры добычи|Loot filters|NeverSink/i);
});

test('legacy undefined, error, retry and 20-item cap',async t=>{
  const p=await setup(t,340,420,'en');
  await p.evaluate(()=>fail.watchList='storage');
  await p.click('[data-page=price]'); await p.click('[data-page=watchlist]');
  assert.match(await p.innerText('main:visible'),/file/i);
  await p.evaluate(()=>{delete fail.watchList; items=Array.from({length:20},()=>({id:crypto.randomUUID(),query:{base:'x'.repeat(160),league:'L',currency:'ex',stats:[]},history:[],state:'new',paused:false}));});
  await p.click('[data-tool=retry]'); await fits(p);
  assert.ok(await p.isDisabled('[data-tool=add]'));
  await p.evaluate(()=>{sidekick.watchList=()=>undefined;});
  await p.click('[data-page=price]'); await p.click('[data-page=watchlist]');
  assert.match(await p.innerText('main:visible'),/unavailable/i);
});
test('draft translation, invalid link, failed write, stale history and alerts',async t=>{
  const p=await setup(t,340,420,'ru');
  const click=k=>p.click(`[data-tool=${k}]`);
  await click('add'); await p.fill('[name=searchUrl]',url); await p.fill('[name=item]','Ring');
  await p.click('#language'); assert.equal(await p.inputValue('[name=item]'),'Ring');
  await p.fill('[name=currency]','ex');
  for(const link of [url+'?x',url.replace('.com','.com.evil'),url+'a'.repeat(2048),url.replace('Hard%20Core','%FF')]) {
    await p.fill('[name=searchUrl]',link); await click('save');
  }
  await p.fill('[name=searchUrl]',url); await p.fill('[name=item]','a'.repeat(161)); await click('save');
  assert.equal(await p.evaluate(()=>calls.length),1);
  await p.fill('[name=item]','Ring'); await p.evaluate(()=>fail.watchAdd='invalidData'); await click('save');
  assert.match(await p.innerText('.tools [role=alert]'),/duplicate/);
  await p.evaluate(()=>delete fail.watchAdd); await click('save');
  await p.evaluate(()=>{
    const at='2020-01-02T03:04:00Z';
    Object.assign(items[0],{checkedAt:at,state:'ok',history:[{at,price:8,sellers:4,source:'manual'}],alert:{enabled:true,target:9,unread:true,fired:true}});
    sidekick.watchSummary=async()=>({ok:true,value:{current:null,last:items[0].history[0],deltaPercent:null}});
  });
  await p.click('[data-page=trade]'); await p.click('[data-page=watchlist]');
  assert.match(await p.innerText('main:visible'),/stale/); await click('ack');
  await p.click('.tools summary'); await p.getByText('No recent median',{exact:true}).waitFor();
  await click('rearm'); await click('toggle');
  assert.deepEqual(await p.evaluate(()=>calls.at(-1)[1]),{id:await p.evaluate(()=>items[0].id),target:9,enabled:false});
  await click('remove'); assert.equal(await p.evaluate(()=>document.activeElement.dataset.tool),'cancel');
  await p.keyboard.press('Escape'); assert.equal(await p.evaluate(()=>items.length),1);
});
test('real Bridge.js in Edge: pending boot, synthetic click rejected, trusted keyboard action',async t=>{
  const p=await browser.newPage({viewport:{width:340,height:420}});
  t.after(()=>p.context().close()); p.setDefaultTimeout(3000);
  function installHost(){
    window.sent=[];
    window.chrome.webview={addEventListener(_,fn){window.receive=fn;},postMessage(m){
      sent.push(m.method==='tools'?m.args[1]:m.method);
      if(m.method==='tools') {
        const value=m.args[1]==='watchList' ? [{id:crypto.randomUUID(),query:{name:'Ring',league:'Standard',currency:'ex',stats:[]},
          searchUrl:'https://www.pathofexile.com/trade2/search/poe2/Standard/abc',history:[],state:'new',paused:false}] : undefined;
        queueMicrotask(()=>receive({data:{event:m.args[0],payload:{ok:true,value}}}));
      }
    }};
  }
  // Playwright does not guarantee ordering between separate init scripts.
  const bridge=require('node:fs').readFileSync(require.resolve('../App/Bridge.js'),'utf8');
  await p.addInitScript({content:`(${installHost})();\n${bridge}`});
  await p.goto(pathToFileURL(require.resolve('../App/renderer/index.html')).href);
  await p.click('[data-tab=trade]'); await p.click('[data-page=watchlist]');
  assert.deepEqual(await p.evaluate(()=>sent),['boot']);
  await p.evaluate(()=>receive({data:{event:'boot',payload:{settings:{}}}}));
  const open=p.locator('[data-tool=open]'); await open.evaluate(b=>b.click());
  assert.deepEqual(await p.evaluate(()=>sent),['boot','watchList']);
  await open.press('Space'); assert.deepEqual(await p.evaluate(()=>sent),['boot','watchList','watchOpen']);
  await p.click('[data-page=price]');
  const trade=p.locator('#tradeOpen');
  await trade.evaluate(b=>b.click());
  assert.deepEqual(await p.evaluate(()=>sent),['boot','watchList','watchOpen']);
  await trade.press('Enter');
  assert.deepEqual(await p.evaluate(()=>sent),['boot','watchList','watchOpen','tradeOpen']);
});
