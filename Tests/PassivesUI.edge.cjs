// NODE_PATH must include playwright-core. Real Edge, fixture host (not WebView2).
const {test,before,after} = require('node:test');
const assert = require('node:assert/strict');
const {pathToFileURL} = require('node:url');
const {chromium} = require('playwright-core');
let browser;
before(async () => {
  browser = await chromium.launch({channel:'msedge'});
  console.log('Edge',browser.version());
});
after(() => browser?.close());

function fixture(lang) {
  localStorage.setItem('waystone.lang',lang);
  const boot = {activeBuild:null,builds:[],settings:{scale:1,opacity:1},character:{name:'Alice'},
    plan:{sections:[{id:'act1',title:'Act 1',items:[{id:'rw.beira',t:'Beira',tEn:'Beira'}]}]}};
  const api = window.sidekick = {boot:() => boot, onZone:f => window.zone = f};
  api.onPrice = f => window.showPrice = f;
  api.importBuild = () => {
    boot.builds = ['a','b'].map(id => ({id,name:id,source:{kind:'pob'}}));
    return {ok:true,id:'a'};
  };
  api.setBuild = id => { boot.activeBuild = id; confirmed = false; return boot; };
  let slot = 2, confirmed = false, click;
  const records = new Map();
  window.logCalls = [];
  window.graph = 'MissingGraph';
  addEventListener('click',e => click = e.isTrusted && e,true);
  for (const method of ['passiveSnapshot','passiveSelectSlot','passiveDownload','passiveSetTaken']) {
    api[method] = (...args) => {
      logCalls.push([method,...args]);
      if (method !== 'passiveSnapshot' && !click?.eventPhase) return {ok:false,error:'clickRequired'};
      click = null;
      if (window.failure) return {ok:false,error:failure};
      const input = args[0] || {};
      if (method === 'passiveSelectSlot') { slot = input.slot; confirmed = true; }
      if (method === 'passiveDownload') window.graph = null;
      const key = boot.activeBuild.repeat(63) + slot;
      if (!records.has(key)) records.set(key,{taken:[],revision:0});
      const record = records.get(key);
      if (method === 'passiveSetTaken' && !window.block) {
        if (input.revision !== record.revision || input.key !== key) throw Error('stale input');
        record.revision++;
        record.taken = input.desiredState ? [...record.taken,input.skill] : record.taken.filter(x => x !== input.skill);
      }
      const reason = window.block || (!confirmed ? 'SelectSlot' : graph);
      const blocked = reason && reason !== 'Dependent';
      const plan = window.planRows || [10,11,12,13,14,15].map(skill => ({skill,anchorSkill:7,manualChoice:skill===10,
        cost:1,name:'<img src=x onerror=alert(1)>',stat:'+5 Power',step:{dx:skill,dy:0}}));
      const skills = (window.emptyTree ? [] : plan).filter(x => !record.taken.includes(x.skill) &&
        (!window.chain || x === plan[0] || record.taken.includes(x.anchorSkill)));
      const offset = input.offset || 0;
      const options = skills.slice(offset,offset+5);
      const snapshot = {key,...record,reason,offendingIds:window.block?[71,72]:[],excluded:3,total:window.emptyTree?0:plan.length,
        status:blocked?'Unavailable':window.emptyTree?'NoOrdinaryTargets':skills.length?'Ready':'Complete',options,available:skills.length};
      const reply = window.lastReply = structuredClone({ok:true,value:{snapshot,slot,confirmed}});
      if (window.delayReply) return new Promise(resolve => window.finish = () => resolve(reply));
      return reply;
    };
  }
}
const pick = id => `[data-step="${id}"]`;
async function closed(p, unavailable=false) {
  assert.equal(await p.locator('#passives svg, #passives article [aria-expanded=true]').count(),0);
  if (unavailable) assert.equal(await p.locator('[data-step]:enabled').count(),0);
}
async function checkStep(p,{skill,anchorSkill,step:{dx,dy}},key='Enter') {
  const state = () => p.evaluate(() => [logCalls,lastReply,{...localStorage}]);
  const before = await state();
  const control = p.locator(pick(skill));
  assert.equal(await control.count(),1);
  assert.equal(await control.getAttribute('aria-expanded'),'false');
  await control.press(key);
  assert.deepEqual(await state(),before);
  assert.equal(await control.getAttribute('aria-expanded'),'true');
  assert.equal(await control.evaluate(n => n===document.activeElement),true);
  assert.equal(await p.locator('#passives svg').count(),1);
  const diagram = p.locator(`#${await control.getAttribute('aria-controls')}`);
  assert.equal(await diagram.isVisible(),true);
  assert.ok(await diagram.evaluate(n => {
    const box=n.getBoundingClientRect(), pane=document.querySelector('#routeScroll').getBoundingClientRect();
    return box.top>=pane.top-1 && box.bottom<=pane.bottom+1;
  }),'diagram fits in the visible route pane');
  assert.equal(await diagram.evaluate(n => n.nextElementSibling.dataset.skill),String(skill));
  for (const id of [skill,anchorSkill]) assert.ok((await diagram.innerText()).includes(String(id)));
  const svg = diagram.locator('svg');
  assert.equal(await svg.locator('line').count(),1);
  assert.ok(await svg.evaluate(n => {
    const [line,anchor,target] = n.children;
    const a=anchor.getCTM(), b=target.getCTM(), m=line.getCTM();
    const from=new DOMPoint(line.x1.baseVal.value,line.y1.baseVal.value).matrixTransform(m);
    const to=new DOMPoint(line.x2.baseVal.value,line.y2.baseVal.value).matrixTransform(m);
    return m.a===m.d && Math.hypot(a.e-from.x,a.f-from.y,b.e-to.x,b.f-to.y)<0.01;
  }));
  const [x,y] = await svg.locator('line').evaluate(l => [l.x2.baseVal.value-l.x1.baseVal.value,l.y2.baseVal.value-l.y1.baseVal.value]);
  assert.ok(Math.hypot(x,y)>30 && x*dx+y*dy>0 && Math.abs(x*dy-y*dx)<0.01);
  assert.ok(await p.evaluate(() => ['#passives','#routeScroll'].every(sel => {
    const n = document.querySelector(sel);
    return n.scrollWidth<=n.clientWidth;
  }) && [...document.querySelectorAll('#passives button,#passives select')].every(b => b.offsetHeight>=44 && b.offsetWidth>=44)));
}

for (const [width,height] of [[340,420],[404,660]]) for (const lang of ['ru','en']) {
  test(`${lang} ${width}x${height}: inline step 2715, equal names and fallback`,async t => {
    const p = await browser.newPage({viewport:{width,height}});
    t.after(() => p.context().close());
    p.setDefaultTimeout(2500);
    const errors = [];
    p.on('pageerror',e => errors.push(e.message));
    p.on('request',r => { if (!r.isNavigationRequest()) errors.push(r.url()); });
    await p.addInitScript(fixture,lang);
    await p.goto(pathToFileURL(require.resolve('../App/renderer/index.html')).href);
    const first = {skill:59779,anchorSkill:50986,name:'Armour and Evasion',stat:'+10 to [Armour]\n+8 to [Evasion] Rating',cost:1,manualChoice:false,step:{dx:-135.1,dy:220.59000000000015}};
    const second = {skill:42350,anchorSkill:59779,name:'Attribute',stat:'+5 to any [Attributes|Attribute]',cost:1,manualChoice:true,step:{dx:-483.64700000000005,dy:705.6400000000001}};
    await p.evaluate(rows => {
      zone({zone:'Clearfell',known:true,act:1});
      window.graph = null; window.chain = true; window.planRows = rows;
    },[first,second]);
    const click = s => p.click(s), open = '#passiveToggle';
    await click('#profile'); await click('#openImport'); await p.fill('#pobCode','fixture');
    await click('#choose'); await click('#cancel'); await click(open);
    await p.selectOption('#passiveSlot','1'); await click('#passiveConfirm');
    await closed(p);
    await checkStep(p,first);
    assert.match(await p.innerText('#passives article'),lang==='ru'?/Опора/:/Anchor/);
    await p.press(pick(first.skill),'Space'); await closed(p);
    await checkStep(p,first,'Space');
    const key = 'a'.repeat(63)+'1';
    await click('[data-skill="59779"]'); await closed(p);
    assert.deepEqual(await p.evaluate(() => logCalls.at(-1)),['passiveSetTaken',{key,revision:0,skill:59779,desiredState:true}]);
    assert.match(await p.innerText('#passives'),/выбери вручную|choose manually/);
    await checkStep(p,second);
    const calls = await p.evaluate(() => logCalls);
    for (const [leave,focus,subpage] of [
      ['[data-tab=trade]','[data-page=trade]','[data-page=watchlist]'],
      ['#switchView','#switchView'],
      ['[data-tab=more]','#tab-more','[data-page=info]:not([data-jump])'],
      [null,'#tab-price']
    ]) {
      const state = await p.evaluate(([leave,focus]) => {
        const control = document.querySelector('#passives [data-step]');
        const panel = document.getElementById(control.getAttribute('aria-controls'));
        if (leave) {
          const button = document.querySelector(leave);
          button.focus();
          button.click();
        } else showPrice({status:'error'});
        return [control.ariaExpanded,panel.hidden,panel.childElementCount,document.activeElement.matches(focus)];
      },[leave,focus]);
      assert.deepEqual(state,['false',true,0,true],`synchronous close: ${focus}`);
      await closed(p);
      if (subpage) await click(subpage);
      await click(leave==='#switchView' ? leave : '[data-tab=plan]');
      await closed(p);
      await p.evaluate(() => zone({zone:'Clearfell',known:true,act:1}));
      await closed(p);
      assert.equal(await p.getAttribute('#passiveToggle','aria-expanded'),'true');
      assert.equal(await p.inputValue('#passiveSlot'),'1');
      assert.equal(await p.inputValue('#passiveTaken'),String(first.skill));
      assert.match(await p.getAttribute(pick(second.skill),'aria-label'),lang==='ru'?/Схема \+$/:/Map \+$/);
      assert.deepEqual(await p.evaluate(() => logCalls),calls);
      await checkStep(p,second);
    }
    await click('#passiveUndo'); await closed(p);
    assert.deepEqual(await p.evaluate(() => logCalls.at(-1)),['passiveSetTaken',{key,revision:1,skill:59779,desiredState:false}]);
    assert.equal(await p.evaluate(() => lastReply.value.snapshot.revision),2);
    await checkStep(p,first);
    await click(open); await closed(p,true);
    const twins = [14254,52442].map((skill,i) => ({...first,name:'Attack Speed',anchorSkill:97,skill,step:{dx:i?-142.028:142.028,dy:82}}));
    await p.evaluate(rows => { window.chain=false; window.planRows=rows; },twins);
    await click(open); await closed(p);
    for (const option of twins) await checkStep(p,option);
    await p.evaluate(() => window.failure='cancelled');
    await click('[data-skill="52442"]'); await closed(p,true);
    assert.equal(await p.locator('[data-skill]').count(),2);
    await p.evaluate(() => window.failure=null);
    await click('#passiveRetry'); await closed(p);
    await checkStep(p,twins[0]);
    await p.selectOption('#passiveSlot','3'); await closed(p,true);
    await p.selectOption('#passiveSlot','1'); await closed(p,true);
    await p.selectOption('#passiveSlot','3');
    await p.evaluate(() => {
      const {step,...base}=planRows[0];
      window.planRows=[{}, {step:null},{step:{dx:'1',dy:2}},{step:{dx:0,dy:0}},{step:{dx:Infinity,dy:2}},
        {step:{dx:0,dy:-4}},{step:{dx:3,dy:0}},{step:{dx:NaN,dy:1}},{step:{dx:1}},{step:[]}]
        .map((fields,i) => ({...base,...fields,skill:i+1}));
    });
    await click('#passiveConfirm'); await closed(p,true);
    assert.equal(await p.locator('[data-skill]').count(),5);
    assert.match(await p.innerText('#passives'),lang==='ru'?/координат/:/coordinates/);
    await click('#passiveNext');
    assert.equal(await p.locator('[data-step]').count(),2);
    for (const option of await p.evaluate(() => planRows.slice(5,7))) await checkStep(p,option);
    assert.deepEqual(errors,[]);
  });
  test(`${lang} ${width}x${height}: PoB, slot, graph, alternatives, ledger and stale replies`,async t => {
    const p = await browser.newPage({viewport:{width,height}});
    t.after(() => p.context().close());
    const errors = [];
    p.on('pageerror',e => errors.push(e.message));
    p.setDefaultTimeout(2500);
    await p.addInitScript(fixture,lang);
    await p.goto(pathToFileURL(require.resolve('../App/renderer/index.html')).href);
    await p.evaluate(() => zone({zone:'Clearfell',known:true,act:1}));
    const click = s => p.click(s), tree = p.locator('#passives');
    const text = () => tree.innerText();
    const open = '#passiveToggle', slot = '#passiveSlot', confirm = '#passiveConfirm';
    const calls = () => p.evaluate(() => logCalls);
    await click('#profile'); await click('#openImport'); await p.fill('#pobCode','fixture');
    await click('#choose'); await click('#cancel');
    assert.deepEqual(await calls(),[]);
    assert.equal(await p.locator('.current label + #passives').count(),1);
    await p.press(open,'Enter');
    assert.equal(await p.inputValue(slot),'2');
    await p.selectOption(slot,'3');
    await p.evaluate(() => document.querySelector('#passiveConfirm').click());
    assert.deepEqual(await calls(),[['passiveSnapshot',{offset:0}]]);
    await p.press(confirm,'Space');
    assert.deepEqual((await calls()).at(-1),['passiveSelectSlot',{slot:3}]);
    assert.match(await text(),/5[.,]33/);
    await p.evaluate(() => window.failure = 'demoDisabled');
    await click('#passiveDownload');
    assert.match(await p.innerText('#passives [role=alert]'),/деморежиме|demo mode/);
    await p.evaluate(() => window.failure = 'integrity');
    await click('#passiveDownload');
    assert.match(await p.innerText('#passives [role=alert]'),/SHA/);
    await p.evaluate(() => { window.failure = null; window.graph = 'InvalidGraph'; });
    await click(open); await click(open);
    assert.match(await text(),/проверку|invalid/i);
    await click('#passiveDownload');
    assert.deepEqual((await calls()).at(-1),['passiveDownload']);
    assert.equal(await tree.locator('img').count(),0);
    assert.match(await text(),/<img src=x/);
    assert.match(await text(),lang==='ru'?/Атрибут, выбери вручную/:/Attribute/);
    assert.match(await text(),/0 \/ 6/);
    assert.equal(await tree.locator('[data-skill]').count(),5);
    assert.ok(await tree.evaluate(n => n.scrollWidth <= n.clientWidth && document.querySelector('#routeScroll').scrollWidth <= document.querySelector('#routeScroll').clientWidth && [...n.querySelectorAll('button,select')].every(b => b.offsetHeight>=44 && b.offsetWidth>=44)));
    await click(pick(10));
    await p.evaluate(() => window.delayReply=true);
    await click('#passiveNext'); await closed(p,true);
    await click('[data-tab=more]');
    await p.evaluate(() => { window.delayReply=false; finish(); }); await closed(p);
    assert.equal(await p.evaluate(() => document.activeElement.id),'tab-more');
    await click('[data-tab=plan]'); await closed(p);
    assert.deepEqual((await calls()).at(-1),['passiveSnapshot',{offset:5}]);
    assert.equal(await tree.locator('[data-skill]').count(),1);
    await p.evaluate(() => window.delayReply = true);
    await click(pick(15));
    await click('[data-skill="15"]');
    await closed(p,true);
    assert.match(await text(),/0 \/ 6/);
    assert.equal(await p.isDisabled('#passiveSlot'),true);
    assert.deepEqual((await calls()).at(-1),['passiveSetTaken',{key:'a'.repeat(63)+'3',revision:0,skill:15,desiredState:true}]);
    await p.evaluate(() => { window.delayReply = false; finish(); });
    assert.match(await text(),/1 \/ 6/);
    await click(open);
    assert.match(await text(),/10/); assert.match(await text(),/\+5 Power/);
    assert.equal(await tree.locator('[data-skill]').count(),0);
    await click(open);
    assert.match(await text(),/1 \/ 6/);
    await p.evaluate(() => window.block = 'Dependent');
    await click(pick(10));
    await click('#passiveUndo');
    await closed(p,true);
    assert.match(await text(),/71, 72/); assert.match(await text(),/1 \/ 6/);
    await p.evaluate(() => window.block = null);
    await click('#passiveUndo');
    assert.equal((await calls()).at(-1)[1].desiredState,false);
    assert.match(await text(),/0 \/ 6/);
    await p.selectOption(slot,'4');
    assert.equal(await tree.locator('[data-skill]').count(),0);
    await click(confirm);
    for (let skill = 10; skill <= 15; skill++) await click(`[data-skill="${skill}"]`);
    assert.match(await text(),/6 \/ 6/);
    assert.match(await text(),/Все узлы отмечены|All nodes marked/);
    await p.selectOption(slot,'3');
    await p.evaluate(() => window.emptyTree = true);
    await click(confirm);
    assert.match(await text(),/Нет обычных целей|No ordinary targets/);
    assert.equal(await p.isVisible('#passiveUndo'),false);
    await p.evaluate(() => window.emptyTree = false);
    for (const [reason,re] of [['Disconnected',/71, 72/],['Reimport',/PoB2/],['Version',/1_0/]]) {
      await p.evaluate(r => window.block = r,reason);
      await click(open); await click(open);
      assert.match(await text(),re); assert.doesNotMatch(await text(),/0 \/ 6|Power/);
    }
    await click(open);
    await p.evaluate(() => { window.block = null; });
    await click(open); await click(pick(10));
    await p.evaluate(() => window.delayReply = true);
    await click('#passiveNext'); await closed(p,true);
    await click('#profile'); await click('#choices input[value=b]'); await click('#choose');
    await p.evaluate(() => { window.delayReply = false; finish(); });
    await closed(p,true);
    assert.doesNotMatch(await text(),/Power/);
    await click(open);
    assert.equal(await p.isVisible(confirm),true);
    await p.evaluate(() => { delete sidekick.passiveDownload; zone({zone:'Mud Burrow',known:true,act:1}); });
    assert.equal(await tree.count(),0);
    await click('[data-tab=trade]');
    assert.equal(await p.isVisible('#tab-trade'),true);
    assert.deepEqual(errors,[]);
  });
}
