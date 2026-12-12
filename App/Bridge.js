(() => {
  if (window !== top) return;
  const host = chrome.webview;
  const send = (method, ...args) => host.postMessage({method, args});
  const listeners = new Map();
  let requestId = 0;
  const profileRequest = (method, value) => new Promise(resolve => {
    const event = 'profile:' + ++requestId;
    listeners.set(event, result => {
      listeners.delete(event);
      resolve(result);
    });
    send(method, event, value);
  });
  const api = {};
  const postTool = host.postMessage.bind(host);
  const clickKey = '__WAYSTONE_CLICK_KEY__';
  function validToolInput(value, depth = 0) {
    if (depth > 8 || value == null) return false;
    return typeof value !== 'object' || Object.values(value).every(x => validToolInput(x, depth + 1));
  }
  let click;
  addEventListener('click', e => { click = e.isTrusted ? e : null; }, true);
  const external = ['watchOpen','lootFollow','lootExport','lootOpenFolder','lootProfile','lootRelease',
    'passiveSelectSlot','passiveDownload','passiveSetTaken'];
  for (const command of [...external,'passiveSnapshot','watchList','watchBackup','watchAdd','watchBind','watchUnbind',
      'watchRemove','watchMark','watchSummary','watchPause','watchTarget','watchAck','watchRearm','lootInfo']) {
    const needsClick = external.includes(command);
    api[command] = (input = {}) => new Promise(resolve => {
      if (needsClick) {
        if (!click?.eventPhase) return resolve({ok:false,error:'clickRequired'});
        click = null;
      }
      const method = command.startsWith('passive') ? 'passives' : 'tools';
      const event = method + ':' + ++requestId;
      listeners.set(event, result => { listeners.delete(event); resolve(result); });
      try {
        const json = JSON.stringify(input);
        if (json.length > 32768) throw new RangeError();
        const value = JSON.parse(json);
        if (!validToolInput(value)) throw new TypeError();
        postTool({method,args:[event,command,value,needsClick ? clickKey : '']});
      } catch {
        listeners.delete(event);
        resolve({ok:false,error:'invalidRequest'});
      }
    });
  }
  api.setLevel = n => profileRequest('setLevel', Math.max(1, Math.min(100, Math.trunc(n) || 1)));
  api.clearLevelOverride = () => profileRequest('clearLevelOverride', null);
  api.setSettings = patch => send('setSettings', patch);
  api.onMissedRewards = callback => listeners.set('missedRewards', callback);
  api.onWhispers = callback => listeners.set('whispers', callback);
  api.markWhisperRead = index => send('markWhisperRead', index);
  api.clearWhispers = () => send('clearWhispers');
  api.importBuild = code => profileRequest('importBuild', code);
  api.deleteBuild = id => profileRequest('deleteBuild', id);
  for (const method of ['check','resetChecks','hide','quit','pin','openLogFolder','priceCheck','copyText'])
    api[method] = (...args) => send(method, ...args);
  for (const event of ['Zone','Price','Pinned','Settings'])
    api['on' + event] = callback => listeners.set(event.toLowerCase(), callback);
  api.boot = () => new Promise(resolve => { listeners.set('boot',resolve); send('boot'); });
  host.addEventListener('message', ({data}) => listeners.get(data.event)?.(data.payload));
  Object.defineProperty(window, 'sidekick', {value:Object.freeze(api)});

  function edge(e) {
    const x = e.clientX < 5 ? 1 : e.clientX >= innerWidth - 5 ? 2 : 0;
    return e.clientY < 5 ? 3+x : e.clientY >= innerHeight - 5 ? 6+x : x;
  }
  const cursors = ['', 'ew', 'ew', 'ns', 'nwse', 'nesw', 'ns', 'nesw', 'nwse'];
  addEventListener('mousemove', e => {
    const c = cursors[edge(e)];
    document.documentElement.style.cursor = c ? c + '-resize' : '';
  });
  addEventListener('mousedown', e => {
    if (!e.isTrusted || e.button !== 0) return;
    const dir = edge(e);
    if (dir || (e.target.closest('.bar') && !e.target.closest('button'))) {
      e.preventDefault(); send('drag', dir);
    }
  }, true);
})();
