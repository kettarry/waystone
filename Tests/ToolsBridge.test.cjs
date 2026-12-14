const assert = require('node:assert/strict');
const test = require('node:test');
const vm = require('node:vm');
const fs = require('node:fs');

function setup(frame = false) {
  const sent = [], events = {}, window = {};
  let receive;
  const webview = {postMessage: m => sent.push(structuredClone(m)), addEventListener: (_, fn) => { receive = fn; }};
  vm.runInNewContext(fs.readFileSync(require.resolve('../App/Bridge.js'), 'utf8'), {
    window, top: frame ? {} : window, chrome: {webview}, addEventListener: (key, fn) => events[key] = fn
  });
  return {api: window.sidekick, sent, events, reply: (i, payload) => receive({data:{event:sent[i].args[0], payload}})};
}

test('named requests resolve independently, no generic launch or path API', async () => {
  const {api, sent, reply} = setup();
  assert.equal(setup(true).api, undefined);
  assert.equal(api.tools, undefined);
  assert.equal(api.priceCheck, undefined);
  const a = api.watchList(), b = api.watchAdd({query:{name:'Ring'}, searchUrl:'bad'});
  assert.deepEqual(sent.map(x => [x.method,...x.args.slice(1,3)]), [
    ['tools','watchList',{}], ['tools','watchAdd',{query:{name:'Ring'},searchUrl:'bad'}]]);
  reply(1,{ok:false,error:'invalidData'}); reply(0,{ok:true,value:[]});
  assert.deepEqual(await a, {ok:true,value:[]}); assert.equal((await b).error,'invalidData');
});

test('oversized and excessively nested requests fail locally without a pending reply', async () => {
  const {api,sent} = setup();
  let deep = {};
  for (let i=0; i<70; i++) deep = {deep};
  const big = api.watchAdd({query:{name:'x'.repeat(32769)}}), nested = api.watchAdd(deep);
  assert.equal(sent.length,0);
  assert.equal((await big).error,'invalidRequest');
  assert.equal((await nested).error,'invalidRequest');
});

test('removed commands are absent even during a trusted click', () => {
  const {api,sent,events} = setup();
  events.click({isTrusted:true,eventPhase:2});
  assert.deepEqual(Object.keys(api).filter(key=>key.startsWith('loot')),[]);
  assert.deepEqual(sent,[]);
});

test('external actions require a live trusted click, one per click', async () => {
  const {api,sent,events,reply} = setup();
  for (const key of ['tradeOpen','watchOpen']) {
    events.click({isTrusted:false,eventPhase:2});
    assert.equal((await api[key]({})).error,'clickRequired');
  }
  assert.equal(sent.length,0);
  events.click({isTrusted:true,eventPhase:2});
  const p = api.watchOpen({id:'saved'});
  assert.equal((await api.tradeOpen()).error,'clickRequired');
  assert.equal(sent[0].args[1],'watchOpen'); reply(0,{ok:true}); assert.ok((await p).ok);
  const stale = {isTrusted:true,eventPhase:1}; events.click(stale); stale.eventPhase=0;
  assert.equal((await api.watchOpen({id:'saved'})).error,'clickRequired');
});
test('passives share the click budget, snapshot is read only', async () => {
  const {api,sent,events,reply} = setup();
  for (const key of ['passiveDownload','passiveSelectSlot','passiveSetTaken'])
    assert.equal((await api[key]()).error,'clickRequired');
  assert.equal(sent.length,0);
  const read = api.passiveSnapshot({offset:5});
  assert.equal(sent[0].method,'passives');
  assert.deepEqual(sent[0].args.slice(1),['passiveSnapshot',{offset:5},'']);
  reply(0,{ok:true}); await read;
  events.click({isTrusted:true,eventPhase:2});
  const download = api.passiveDownload();
  assert.equal((await api.tradeOpen()).error,'clickRequired');
  assert.ok(sent[1].args[3]); reply(1,{ok:true}); await download;
});
