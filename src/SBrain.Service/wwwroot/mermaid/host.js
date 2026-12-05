(() => {
  let frame;
  window.sbrainMermaidRender = source => {
    if (!frame) {
      frame = document.createElement('iframe');
      frame.hidden = true;
      frame.src = '/mermaid/render.html';
      document.body.appendChild(frame);
    }
    return new Promise(resolve => {
      const id = crypto.randomUUID();
      const finish = event => {
        if (event.origin !== window.location.origin) return;
        if (event.data?.id !== id) return;
        window.removeEventListener('message', finish);
        resolve(event.data);
      };
      window.addEventListener('message', finish);
      frame.addEventListener('load', () => frame.contentWindow.postMessage({
        type: 'sbrain-render-mermaid', id, source
      }, window.location.origin), { once: true });
      if (frame.contentWindow?.location.pathname === '/mermaid/render.html') {
        frame.contentWindow.postMessage({ type: 'sbrain-render-mermaid', id, source }, window.location.origin);
      }
    });
  };
})();
