(() => {
  if (window !== top) return;
  const host = chrome.webview;
  const send = (method, ...args) => host.postMessage({method, args});
  const listeners = new Map();
  const api = {};
  for (const method of ['check','resetChecks','hide','quit','pin','openLogFolder','priceCheck','copyText'])
    api[method] = (...args) => send(method, ...args);
  for (const event of ['Zone','Price','Pinned'])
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
