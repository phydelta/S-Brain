import mermaid from './mermaid/mermaid.esm.min.mjs';

mermaid.initialize({
  startOnLoad: false,
  securityLevel: 'strict',
  htmlLabels: false,
  suppressErrorRendering: true,
  logLevel: 'fatal'
});

window.addEventListener('message', async event => {
  if (event.origin !== window.location.origin) return;
  if (event.data?.type !== 'sbrain-render-mermaid') return;
  try {
    const { svg } = await mermaid.render(`sbrain-${crypto.randomUUID()}`, event.data.source);
    const encoded = btoa(String.fromCharCode(...new TextEncoder().encode(svg)));
    parent.postMessage({ type: 'sbrain-mermaid-svg', id: event.data.id, svg: `data:image/svg+xml;base64,${encoded}` }, window.location.origin);
  } catch (error) {
    parent.postMessage({ type: 'sbrain-mermaid-error', id: event.data.id, message: String(error.message || error) }, window.location.origin);
  }
});
