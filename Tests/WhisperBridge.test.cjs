const assert = require('node:assert/strict');
const test = require('node:test');
const vm = require('node:vm');
const fs = require('node:fs');

test('inbox events and explicit actions never send game commands', async () => {
  const sent = [];
  let receive;
  const webview = {
    postMessage: m => sent.push(structuredClone(m)),
    addEventListener: (_, fn) => { receive = fn; }
  };
  const window = {};
  vm.runInNewContext(fs.readFileSync(require.resolve('../App/Bridge.js'), 'utf8'),
    {window, top: window, chrome: {webview}, addEventListener() {}});
  const api = window.sidekick;
  const boot = api.boot();
  const payload = {whispers: [{name: 'Alice 42', inviteCommand: '/invite Alice 42'}], whisperUnread: 1};
  receive({data: {event: 'boot', payload}});
  assert.equal(await boot, payload);
  let update;
  api.onWhispers(value => { update = value; });
  receive({data: {event: 'whispers', payload}});
  assert.equal(update, payload);
  api.markWhisperRead(0);
  api.clearWhispers();
  assert.deepEqual(sent, [{method: 'boot', args: []}, {method: 'markWhisperRead', args: [0]}, {method: 'clearWhispers', args: []}]);
});
