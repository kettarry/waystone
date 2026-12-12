// NODE_PATH must include playwright-core. Run explicitly with node --test Tests/LayoutB.edge.cjs.
const {test, before, after} = require('node:test');
const assert = require('node:assert/strict');
const {pathToFileURL} = require('node:url');
const {chromium} = require('playwright-core');
let browser;
before(async () => {
  browser = await chromium.launch({channel:'msedge'});
  console.log('Edge', browser.version());
});
after(() => browser?.close());

// Isolated renderer fixture, no real game, settings, clipboard or update requests.
function fixture(lang) {
  localStorage.setItem('waystone.lang', lang);
  window.events = {};
  window.calls = [];
  const boot = {version:'0.4.0', settings:{opacity:1, scale:1}, activeBuild:'a',
    character:{name:'Alice',class:'Witch',level:2}, levelManual:true,
    builds:[{id:'a',name:'Minion Army Infernalist'}], nowSteps:[{text:{en:'Raise Zombie', ru:'Поднять зомби'}}],
    plan:{sections:[{id:'act1', title:'Act 1', items:[{id:'rw.beira',t:'Beira',tEn:'Beira'}]}]}};
  const api = window.sidekick = {boot:async () => boot};
  api.setBuild = id => ({...boot, activeBuild:id});
  api.importBuild = () => ({ok:false,error:'invalid'});
  for (const key of ['Zone','Price','Update','Whispers','Settings','Pinned','MissedRewards']) api['on'+key] = fn => events[key] = fn;
  api.tradeOpen = (...args) => { calls.push(['tradeOpen',...args]); return {ok:true}; };
  for (const key of ['check','checkForUpdates','applyUpdate','setAutoUpdate','setLevel','pin','hide','quit','markWhisperRead','copyText','setSettings','clearWhispers'])
    api[key] = (...args) => { calls.push([key,...args]); };
}
for (const [width,height] of [[340,420],[404,660]]) for (const lang of ['ru','en']) {
  test(`${lang} ${width}x${height}: navigation, route, trade and updates`, async t => {
    const page = await browser.newPage({viewport:{width,height}});
    t.after(() => page.context().close());
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    page.setDefaultTimeout(2500);
    await page.addInitScript(fixture, lang);
    await page.goto(pathToFileURL(require.resolve('../App/renderer/index.html')).href);
    const ru = lang === 'ru';
    const nav = page.locator('nav.tabs button');
    assert.deepEqual(await nav.allTextContents(), ru ? ['Маршрут','Трейд','Ещё'] : ['Route','Trade','More']);
    const emit = (key,data) => page.evaluate(([k,d]) => events[k](d), [key,data]);
    const check = async id => {
      assert.equal(await page.locator('main:visible').getAttribute('id'), 'tab-'+id);
      assert.equal(await page.locator('nav.tabs [aria-pressed=true]').getAttribute('data-tab'), ({price:'trade',info:'more'})[id] || id);
      const box = await nav.first().boundingBox();
      assert.ok(box.height >= 44 && box.y + box.height <= height && box.y >= height-56);
      assert.ok(await page.evaluate(() => [...document.querySelectorAll('html,body,main,.bar,nav,#routeScroll,#whisperList')].every(n => n.scrollWidth <= n.clientWidth) && document.body.scrollHeight <= innerHeight));
      assert.deepEqual(errors, []);
    };
    await emit('Zone',{zone:'Clearfell',known:true,act:1, nowSteps:[{text:{en:'Raise Zombie',ru:'Поднять зомби'}}]});
    await check('plan');
    assert.match(await page.textContent('.nextStop'), /Mud Burrow/);
    if (process.env.LAYOUT_CAPTURE) await page.screenshot({path:`${process.env.LAYOUT_CAPTURE}/route-${lang}-${width}.png`});
    await page.locator('#routeScroll').press('End');
    await page.waitForFunction(() => document.getElementById('routeScroll').scrollTop > 150);
    await nav.first().click();
    await emit('MissedRewards',[{id:'rw.beira',zone:'Clearfell',act:1,text:{en:'Beira'}}]);
    await page.click('#missed summary');
    await page.click('#rewardList button');
    assert.equal(await page.isChecked('.current input'),true);
    await emit('MissedRewards',[]);
    await page.click('.current label');
    assert.deepEqual(await page.evaluate(() => calls.filter(c => c[0]==='check')), [['check','rw.beira',true],['check','rw.beira',false]]);
    await page.click('#levelUp');
    await page.click('#switchView');
    await page.click('#sections summary');
    await page.click('#switchView');
    await page.click('#profile');
    await page.click('#openImport');
    await page.locator('#pobCode').waitFor();
    await page.fill('#pobCode','invalid');
    await page.click('#choose');
    await page.locator('#pickError').waitFor();
    await page.click('#cancel');
    if (await page.isVisible('#picker')) await page.click('#cancel');
    await page.click('#profile');
    await page.click('#choices input:not(:checked)');
    await page.click('#choose');
    await page.locator('#picker').waitFor({state:'hidden'});
    assert.equal(await page.isVisible('#now'),false);
    await emit('Whispers',{whispers:[{name:'Alice',text:'Hi',direction:'in'}]});
    assert.equal(await page.textContent('#whisperBadge'),'1');
    await nav.nth(1).press('Enter');
    await check('trade');
    if (process.env.LAYOUT_CAPTURE) await page.screenshot({path:`${process.env.LAYOUT_CAPTURE}/trade-${lang}-${width}.png`});
    await page.keyboard.press('Tab');
    assert.equal(await page.evaluate(() => document.activeElement.dataset.page),'price');
    await page.keyboard.press('Space');
    await check('price');
    await page.click('[data-page=trade]');
    await page.click('.whisperActions button:first-child');
    await page.click('[data-page=price]');
    await emit('Price',{status:'ok',item:{name:'<b>Storm</b>',type:'Gold Ring',rarity:'Rare'}});
    await check('price');
    assert.equal(await page.locator('#itemName b').count(),0);
    assert.match(await page.textContent('#itemName'), /<b>Storm<\/b>/);
    await page.click('#copyName');
    await page.click('#copyBase');
    assert.deepEqual(await page.evaluate(() => calls.slice(-2)),[['copyText','<b>Storm</b>'],['copyText','Gold Ring']]);
    assert.equal(await page.evaluate(() => calls.some(c=>c[0]==='tradeOpen')),false);
    await page.click('#tradeOpen');
    assert.deepEqual(await page.evaluate(() => calls.at(-1)),['tradeOpen']);
    await nav.first().press('Enter');
    await check('plan');
    await emit('Price',{status:'error'});
    assert.equal(await page.isVisible('#copyName'),false);
    assert.equal(await page.textContent('#itemName'),'');
    assert.match(await page.textContent('#priceStatus'), /Ctrl\+C/);
    await check('price');
    await nav.last().press('Enter');
    await check('more');
    await page.keyboard.press('Tab');
    assert.equal(await page.evaluate(() => document.activeElement.dataset.page),'info');
    await page.keyboard.press('Enter');
    await check('info');
    await nav.last().click();
    await page.click('[data-jump=updateHeading]');
    assert.equal(await page.evaluate(() => document.activeElement.id),'updateHeading');
    const status = async (data, expected) => {
      await emit('Update',data);
      assert.equal(await page.textContent('#updateStatus'), expected);
      await check('info');
    };
    await status({state:'idle'},ru?'Не проверено':'Not checked');
    await page.click('#checkUpdates');
    await emit('Update',{state:'checking'});
    await status({state:'idle',version:'0.4.0'},ru?'Обновлений нет':'Up to date');
    for (const [error,en] of [['Некорректная контрольная сумма SHA-256.','Invalid SHA-256 checksum.'],['Перенеси Waystone из временной папки обновления в отдельную папку.','Move Waystone out of the temporary update folder into a separate folder.']])
      await status({state:'error',error},ru?error:en);
    await emit('Update',{state:'available',version:'0.4.1'});
    await page.click('#applyUpdate');
    await emit('Update',{state:'downloading',progress:47});
    assert.equal(await page.locator('#updateProgress').getAttribute('value'),'47');
    await page.click('#language');
    await page.click('#pin');
    await page.click('#min');
    await page.click('#close');
    const actions = await page.evaluate(() => calls.map(c => c[0]));
    for (const key of ['setLevel','copyText','tradeOpen','checkForUpdates','applyUpdate','pin','hide','quit']) assert.ok(actions.includes(key),key);
    await check('info');
  });
}
