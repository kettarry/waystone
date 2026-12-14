// NODE_PATH must include playwright-core. No live profile, game or clipboard.
const {test,before,after} = require('node:test');
const assert = require('node:assert/strict');
const {pathToFileURL} = require('node:url');
const {chromium} = require('playwright-core');
const build = require('../App/data/builds/builtin-infernalist.json');
let browser;
before(async () => {
  browser = await chromium.launch({channel:'msedge'});
  console.log('Edge',browser.version());
});
after(() => browser?.close());

function fixture({build,lang,mode,locationTips}) {
  localStorage.setItem('waystone.lang',lang);
  const steps = build.steps.filter(s => s.id.startsWith('a1.')).map(s => ({
    id:s.id,kind:s.kind,act:1,text:s.text,zone:s.zones?.[0],socketInto:s.socketInto,
    gems:s.gems || [],supports:s.supports || []
  }));
  const step = name => steps.find(s => s.id === 'a1.'+name);
  window.spirit = step('spirits');
  window.support = {...step('lastgasp'),zone:'Freythorn',waitingFor:spirit.id};
  window.base = {status:'ready',now:[],next:[spirit,support],earlier:[step('sniper')],
    untimed:[step('multishot'),step('frostbomb'),step('contagion')]};
  window.data = {builds:[build,{id:'pob',name:'Imported',source:{kind:'pob'}}],
    activeBuild:mode === 'none' ? null : mode === 'pob' ? 'pob' : build.id,
    state:{checked:{}},level:10,levelManual:true,nowSteps:[{text:{en:'Legacy',ru:'Legacy'}}],
    plan:{sections:[{kind:'build',id:'a1',title:'Act 1',items:steps.map(s => ({id:s.id,t:s.text.ru,tEn:s.text.en}))}]}};
  if (mode !== 'legacy') data.gemPlan = base;
  window.calls = [];
  window.area = {...locationTips,zone:'Cemetery of the Eternals',act:1,known:true,activeBuild:build.id};
  window.emit = (gemPlan,extra={}) => zone({...area,nowSteps:[],gemPlan,...extra});
  window.sidekick = {
    boot:() => structuredClone(data),onZone:fn => window.zone = fn,
    copyText:name => calls.push(['copy',name]),setLevel:level => ({level,nowSteps:[],gemPlan:data.gemPlan}),
    check(id,value) {
      calls.push(['check',id,value]);
      if (window.fail) return false;
      data.state.checked[id] = value;
      data.gemPlan = value ? {...base,next:[{...support,waitingFor:undefined}]} : base;
    },
    resetChecks() { data.state.checked = {}; data.gemPlan = base; }
  };
}
async function open(t,mode='plan',lang='ru',width=340,height=420) {
  const p = await browser.newPage({viewport:{width,height}});
  const errors = [];
  p.on('pageerror',e => errors.push(e.message));
  t.after(async () => { await p.context().close(); assert.deepEqual(errors,[]); });
  p.setDefaultTimeout(2500);
  const locationTips = require('../App/data/zones.json')['Cemetery of the Eternals'];
  await p.addInitScript(fixture,{build,mode,lang,locationTips});
  await p.goto(pathToFileURL(require.resolve('../App/renderer/index.html')).href);
  return p;
}
for (const [width,height] of [[340,420],[404,660]]) for (const lang of ['ru','en']) {
  test(`${lang} ${width}x${height}: one tip, copy only, folds, town and focus`,async t => {
    const p = await open(t,'plan',lang,width,height);
    const box = p.locator('#nowRows');
    assert.match(await box.innerText(),/Raging Spirits/);
    await p.evaluate(() => emit(base));
    assert.match(await box.innerText(),lang === 'ru' ? /Дальше · Freythorn/ : /Next · Freythorn/);
    assert.doesNotMatch(await box.innerText(),/Skeletal Sniper|Volcano|Last Gasp|Fire Attunement/);
    assert.equal(await box.locator('article:visible').count(),1);
    if (process.env.GEM_CAPTURE) await p.screenshot({path:`${process.env.GEM_CAPTURE}/gem-${lang}-${width}.png`});
    const heading = await box.locator('h3').boundingBox();
    assert.ok(heading.y + heading.height <= (await p.locator('nav.tabs').boundingBox()).y,JSON.stringify(heading));
    await box.locator('.chips button:visible').first().click();
    assert.deepEqual(await p.evaluate(() => calls),[['copy','Raging Spirits']]);
    const past = box.locator('[data-group=earlier] summary');
    await past.press('Enter');
    assert.match(await box.innerText(),/Skeletal Sniper.*Volcano/s);
    await p.evaluate(() => emit(structuredClone(base)));
    assert.ok(await past.evaluate(n => n === document.activeElement));
    await p.evaluate(() => emit({...base,now:[spirit,support],next:[]},{town:true,zone:'Clearfell Encampment',lastFieldZone:'Freythorn'}));
    assert.match(await box.innerText(),lang === 'ru' ? /Сейчас/ : /Now/);
    assert.ok(await box.locator('[data-group=earlier]').evaluate(n => n.open));
    await box.locator('[data-group=untimed] summary').click();
    assert.ok(await p.evaluate(() => [...document.querySelectorAll('#routeScroll,#now,#nowRows,#now article')].every(n => n.scrollWidth <= n.clientWidth)));
    assert.ok(await box.locator('button:visible,summary').evaluateAll(nodes => nodes.every(n => n.offsetHeight >= 44)));
    await p.evaluate(() => emit({...base,now:[{...support,waitingFor:null}],next:[]},{town:true,zone:'Clearfell Encampment',lastFieldZone:'Freythorn'}));
    assert.match(await box.innerText(),/Last Gasp/);
  });
}
async function assertMark(row,label,title,checkpoint=false) {
  const mark = row.locator('.gemMark');
  assert.equal(await mark.textContent(),label);
  assert.equal(await mark.getAttribute('aria-label'),`${label}: ${title}`);
  assert.equal(await mark.getAttribute('title'),checkpoint ? `${label}: ${title}` : null);
}
for (const lang of ['ru','en']) {
  const ru = lang === 'ru';
  test(`${lang}: route rail shows landmarks without unverified rewards`,async t => {
    const p = await open(t,'plan',lang);
    await p.evaluate(() => emit(base));
    const caption = zone => p.locator('#route .station:visible').filter({hasText:zone}).locator('p').innerText();
    assert.deepEqual(await Promise.all(['The Lost City','Sandswept Marsh'].map(caption)),
      ru ? ['Поищи Golden Tomb','Загляни к Orok Campfire'] : ['Look for the Golden Tomb','Stop by the Orok Campfire']);
  });
  const confirm = ru ? 'Подтвердить' : 'Confirm';
  const taken = ru ? 'Уже взял' : 'Got it';
  const step = id => {
    const s = build.steps.find(s => s.id === id);
    return {id,kind:s.kind,act:2,text:s.text,zone:s.zones?.[0],gems:s.gems || [],supports:s.supports || []};
  };
  const guard = step('a2.armycheck');
  const swap = {...step('a2.arsonists'),zone:guard.zone};
  const defence = step('a2.lightning');
  test(`${lang}: confirm readiness and undo only on host snapshots`,async t => {
    const p = await open(t,'plan',lang);
    await p.evaluate(({guard,swap}) => {
      window.base = {status:'ready',now:[guard,{...swap,waitingFor:guard.id}],next:[],earlier:[],untimed:[]};
      data.gemPlan = base;
      emit(base,{zone:guard.zone,act:2});
      const check = sidekick.check;
      sidekick.check = (id,value) => {
        check(id,value);
        if (value) data.gemPlan = {...base,now:[swap]};
      };
      sidekick.boot = () => new Promise(resolve => window.finish = () => resolve(structuredClone(data)));
    },{guard,swap});
    const hero = p.locator('#nowRows > article');
    const checkGuard = async () => {
      assert.equal(await hero.locator('h3').innerText(),guard.text[lang]);
      assert.equal(await hero.locator('button').count(),1);
      await assertMark(hero,confirm,guard.text[lang],true);
    };
    await checkGuard();
    await hero.locator('.gemMark').click();
    assert.deepEqual(await p.evaluate(() => calls),[['check',guard.id,true]]);
    await checkGuard();
    await p.evaluate(() => finish());
    await assertMark(hero,taken,'Skeletal Arsonist');
    await p.click('#gemUndo');
    assert.deepEqual(await p.evaluate(() => calls),[['check',guard.id,true],['check',guard.id,false]]);
    await assertMark(hero,taken,'Skeletal Arsonist');
    await p.evaluate(() => finish());
    await checkGuard();
    assert.equal(await p.isVisible('#gemUndo'),false);
  });
  test(`${lang}: mixed groups use kind, not text, id or empty names`,async t => {
    const p = await open(t,'plan',lang,404,660);
    const gear = step('a2.sceptre');
    const {kind,...old} = guard;
    await p.evaluate(({defence,gear,old}) => emit({...base,now:[defence],next:[],earlier:[gear,old]}),{defence,gear,old});
    assert.equal(await p.textContent('#nowTitle'),ru ? 'По маршруту' : 'Route tips');
    const hero = p.locator('#nowRows > article');
    await assertMark(hero,confirm,defence.text[lang],true);
    await p.click('[data-group=earlier] summary');
    const rows = p.locator('[data-group=earlier] article');
    await assertMark(rows.first(),confirm,gear.text[lang],true);
    await assertMark(rows.last(),ru ? 'Отметить' : 'Mark',old.text[lang]);
    await p.evaluate(({old,defence}) => emit({...base,now:[old],next:[],earlier:[defence]}),{old,defence});
    await assertMark(hero,taken,old.text[lang]);
    await assertMark(rows,confirm,defence.text[lang],true);
  });
  test(`${lang}: legacy panel title`,async t => {
    const p = await open(t,'legacy',lang);
    assert.equal(await p.textContent('#nowTitle'),ru ? 'Взять сейчас' : 'Take now');
  });
}
test('void check waits for boot, unlocks support, undo, checklist and reset',async t => {
  const p = await open(t);
  const mark = p.locator('#nowRows > article .gemMark');
  const cb = p.locator('#sections input[value="a1.spirits"]');
  await p.evaluate(() => { sidekick.boot = () => new Promise(resolve => window.finish = () => resolve(structuredClone(data))); });
  await mark.click();
  await p.evaluate(() => emit(data.gemPlan));
  assert.equal(await cb.isChecked(),false);
  assert.doesNotMatch(await p.innerText('#nowRows'),/Last Gasp/);
  await p.evaluate(() => { finish(); sidekick.boot = () => structuredClone(data); });
  assert.ok(await cb.isChecked());
  assert.match(await p.innerText('#nowRows'),/Last Gasp.*Fire Attunement/s);
  assert.match(await p.innerText('#nowRows'),/→ Raging Spirits/);
  await p.locator('#nowRows > article .chips button').first().click();
  assert.deepEqual(await p.evaluate(() => calls),[['check','a1.spirits',true],['copy','Last Gasp']]);
  await p.click('#gemUndo');
  assert.equal(await cb.isChecked(),false);
  assert.doesNotMatch(await p.innerText('#nowRows'),/Last Gasp/);
  await cb.evaluate(n => n.click());
  assert.match(await p.innerText('#nowRows'),/Last Gasp/);
  await p.evaluate(() => document.getElementById('reset').click());
  assert.equal(await cb.isChecked(),false);
  assert.match(await p.innerText('#nowRows'),/Raging Spirits/);
});
test('check refusal and unconfirmed snapshot do not advance',async t => {
  const p = await open(t);
  for (const refuse of [true,false]) {
    await p.evaluate(flag => { sidekick.check = () => flag ? false : undefined; },refuse);
    await p.click('#nowRows .gemMark:visible');
    assert.match(await p.innerText('#gemError'),/Не удалось/);
    assert.equal(await p.isChecked('#sections input[value="a1.spirits"]'),false);
    assert.doesNotMatch(await p.innerText('#nowRows'),/Last Gasp/);
  }
});
test('level, blocked first, null waitingFor, other steps, empty, unknown and act only',async t => {
  const p = await open(t);
  await p.evaluate(() => { data.gemPlan = {...base,now:[support,{...spirit,waitingFor:null}],next:base.earlier}; });
  await p.click('#levelUp');
  assert.match(await p.innerText('#nowRows'),/Сейчас.*Raging Spirits/s);
  assert.doesNotMatch(await p.textContent('#nowRows'),/Last Gasp/);
  await p.click('[data-group=next] summary');
  assert.match(await p.innerText('#nowRows'),/The Riverbank/);
  await p.evaluate(() => emit({...base,now:[],next:[]}));
  assert.match(await p.innerText('#nowRows'),/нет новых шагов/i);
  await p.evaluate(() => emit({...base,status:'unknownPosition'}));
  assert.match(await p.innerText('#nowRows'),/Место неизвестно/);
  await p.evaluate(() => emit({...base,status:'noTimedSteps',next:[],earlier:[]}));
  await p.click('[data-group=untimed] summary');
  assert.match(await p.innerText('#nowRows'),/Frost Bomb/);
});
test('no timed or act tips; fresh plain text and remaining now steps',async t => {
  const p = await open(t);
  await p.evaluate(() => emit({status:'noTimedSteps',now:[],next:[],earlier:[],untimed:[]}));
  assert.match(await p.innerText('#nowRows'),/Нет новых шагов/);
  assert.equal(await p.locator('#nowRows button,#nowRows details').count(),0);
  await p.evaluate(() => emit({...base,now:[{...spirit,text:{ru:'<img src=x>'}},...base.earlier],next:[],earlier:[]}));
  assert.match(await p.innerText('#nowRows'),/<img src=x>/);
  assert.equal(await p.locator('#nowRows img').count(),0);
  await p.click('[data-group=now] summary');
  assert.match(await p.innerText('#nowRows'),/Volcano/);
});
test('late check snapshot cannot restore a previous build',async t => {
  const p = await open(t);
  await p.evaluate(() => { sidekick.boot = () => new Promise(resolve => window.finish = resolve); });
  await p.click('#nowRows > article .gemMark');
  await p.evaluate(() => {
    loadPlan({...data,activeBuild:null,state:{checked:{}}});
    finish(data);
  });
  assert.equal(await p.isVisible('#now'),false);
  assert.equal(await p.textContent('#nowRows'),'');
});
test('late zone and pending level from previous profile are ignored',async t => {
  const p = await open(t);
  await p.evaluate(() => { sidekick.setLevel = () => new Promise(resolve => window.finish = resolve); });
  await p.click('#levelUp');
  await p.evaluate(() => {
    loadPlan({...data,activeBuild:'pob',gemPlan:null});
    emit(base); finish({level:20,nowSteps:[],gemPlan:base});
  });
  assert.match(await p.innerText('#nowRows'),/Legacy/);
  assert.match(await p.innerText('#charLevel'),/10/);
});
for (const mode of ['legacy','pob','none']) test(mode,async t => {
  const p = await open(t,mode);
  if (mode === 'none') assert.equal(await p.isVisible('#now'),false);
  else assert.match(await p.innerText('#nowRows'),/Legacy/);
});
