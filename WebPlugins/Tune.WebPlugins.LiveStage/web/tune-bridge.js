(function () {
  const listeners = new Set();
  let currentState = null;

  window.TuneBridge = {
    get state() {
      return currentState;
    },
    subscribe(listener) {
      listeners.add(listener);
      if (currentState) listener(currentState);
      return () => listeners.delete(listener);
    },
    navigate(pageId) {
      window.tuneHost.navigate(pageId);
    },
    exit() {
      window.tuneHost.exit();
    },
    refresh() {
      window.tuneHost.requestState();
    }
  };

  window.chrome.webview.addEventListener('message', event => {
    const message = event.data;
    if (!message || message.source !== 'tune-host' || message.type !== 'state') return;
    currentState = message.payload;
    for (const listener of listeners) listener(currentState);
  });

  window.tuneHost.requestState();
})();
