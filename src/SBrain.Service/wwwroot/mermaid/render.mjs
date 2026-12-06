import mermaid from './mermaid/mermaid.esm.min.mjs';

// Seguridad (DIAG-016, SEC-037): la misma configuración que mermaidConfig() de Diagrams/Engine/config.mjs (mantenerlas
// iguales). La lista `secure` impide que el frontmatter o las directivas %%{init}%% del bloque relajen estos valores.
// 50000 es el límite de texto por defecto de Mermaid. El tema es lo único que cambia entre renders.
const secure = {
  startOnLoad: false,
  securityLevel: 'strict',
  htmlLabels: false,
  maxTextSize: 50000,
  suppressErrorRendering: true,
  logLevel: 'fatal',
  secure: [
    'secure', 'securityLevel', 'startOnLoad', 'maxTextSize', 'maxEdges',
    'htmlLabels', 'flowchart.htmlLabels', 'suppressErrorRendering', 'logLevel',
    'dompurifyConfig', 'themeCSS', 'fontFamily', 'altFontFamily'
  ]
};

mermaid.initialize({ ...secure, theme: 'default' });

// Mermaid dibuja en "100 %" con el tamaño solo en el viewBox; con un tamaño explícito, el visor con zoom y el <img>
// pueden calcular su caja sin esperar a la maquetación.
function withExplicitSize(svg) {
  const root = new DOMParser().parseFromString(svg, 'image/svg+xml').documentElement;
  const box = root.getAttribute('viewBox')?.split(/[\s,]+/).map(Number);
  if (root.localName !== 'svg' || box?.length !== 4 || !box.every(Number.isFinite)) {
    return { svg };
  }
  const width = Math.ceil(box[2]);
  const height = Math.ceil(box[3]);
  root.setAttribute('width', String(width));
  root.setAttribute('height', String(height));
  return { svg: new XMLSerializer().serializeToString(root), width, height };
}

function toBase64(text) {
  const bytes = new TextEncoder().encode(text);
  let binary = '';
  for (let index = 0; index < bytes.length; index += 0x8000) {
    binary += String.fromCharCode(...bytes.subarray(index, index + 0x8000));
  }
  return btoa(binary);
}

window.addEventListener('message', async event => {
  if (event.origin !== window.location.origin) return;
  if (event.data?.type !== 'sbrain-render-mermaid') return;
  try {
    mermaid.initialize({ ...secure, theme: event.data.theme === 'dark' ? 'dark' : 'default' });
    const { svg } = await mermaid.render(`sbrain-${crypto.randomUUID()}`, event.data.source);
    const sized = withExplicitSize(svg);
    parent.postMessage({
      type: 'sbrain-mermaid-svg',
      id: event.data.id,
      svg: `data:image/svg+xml;base64,${toBase64(sized.svg)}`,
      width: sized.width,
      height: sized.height
    }, window.location.origin);
  } catch (error) {
    parent.postMessage({ type: 'sbrain-mermaid-error', id: event.data.id, message: String(error.message || error) }, window.location.origin);
  }
});
