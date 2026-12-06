// Integración de Blazor con el render aislado de Mermaid (DIAG-015, DIAG-016). Este fichero solo habla con el
// iframe de /mermaid/render.html por mensajes; Mermaid y el código del diagrama nunca se ejecutan en la página.
(() => {
  const RENDER_TIMEOUT_MS = 15000;
  let ready;
  let renderUrl = '/mermaid/render.html';

  // URL con huella de render.html, que da el servidor (Assets): cambia cuando cambia el contenido y evita cachés antiguas.
  window.sbrainMermaidConfigure = url => { renderUrl = url; };

  // El iframe no usa display:none: Mermaid mide el texto de los diagramas y, sin maquetación, las medidas salen a cero.
  // Su posición y su ocultación van en la clase sb-render-frame (CSS, sin estilos en línea).
  function frameReady() {
    if (!ready) {
      const frame = document.createElement('iframe');
      frame.className = 'sb-render-frame';
      frame.tabIndex = -1;
      frame.setAttribute('aria-hidden', 'true');
      frame.src = renderUrl;
      ready = new Promise(resolve => frame.addEventListener('load', () => resolve(frame), { once: true }));
      document.body.appendChild(frame);
    }
    return ready;
  }

  window.sbrainMermaidRender = async (source, theme) => {
    const frame = await frameReady();
    return new Promise(resolve => {
      const id = crypto.randomUUID();
      const timer = setTimeout(() => finish({ data: { id, message: 'El render del diagrama ha tardado demasiado.' } }), RENDER_TIMEOUT_MS);
      const finish = event => {
        if (event.origin !== undefined && event.origin !== window.location.origin) return;
        if (event.source !== undefined && event.source !== frame.contentWindow) return;
        if (event.data?.id !== id) return;
        clearTimeout(timer);
        window.removeEventListener('message', finish);
        resolve(event.data);
      };
      window.addEventListener('message', finish);
      frame.contentWindow.postMessage({ type: 'sbrain-render-mermaid', id, source, theme }, window.location.origin);
    });
  };

  // Tema de la web (lo fija Ph4Blazor en data-bs-theme) para que los diagramas sean coherentes con él.
  const currentTheme = () => document.documentElement.getAttribute('data-bs-theme') === 'dark' ? 'dark' : 'default';
  const watchers = new Map();
  let nextWatcher = 1;
  let observer;

  window.sbrainMermaidTheme = currentTheme;

  window.sbrainWatchTheme = reference => {
    if (!observer) {
      observer = new MutationObserver(() => {
        const theme = currentTheme();
        watchers.forEach(callback => callback.invokeMethodAsync('OnThemeChanged', theme).catch(() => {}));
      });
      observer.observe(document.documentElement, { attributes: true, attributeFilter: ['data-bs-theme'] });
    }
    const token = nextWatcher++;
    watchers.set(token, reference);
    return token;
  };

  window.sbrainUnwatchTheme = token => {
    watchers.delete(token);
    if (watchers.size === 0 && observer) {
      observer.disconnect();
      observer = undefined;
    }
  };
})();
