import mermaid from './node_modules/mermaid/dist/mermaid.esm.min.mjs';
import { mermaidConfig } from './config.mjs';

let pending = Promise.resolve();

export function renderDiagram(source, maxTextSize) {
  const result = pending.then(() => render(source, maxTextSize));
  pending = result.catch(() => {});
  return result;
}

async function render(source, maxTextSize) {
  const config = mermaidConfig(maxTextSize);
  if (source.length > config.maxTextSize) {
    throw new RangeError('El bloque Mermaid supera el tamaño máximo configurado.');
  }

  mermaid.initialize(config);
  const host = document.body.appendChild(document.createElement('div'));
  host.style.position = 'absolute';
  host.style.visibility = 'hidden';
  try {
    const { svg } = await mermaid.render(`sbrain-${crypto.randomUUID()}`, source, host);
    // Consumir en un <img>, nunca como HTML/SVG activo, ni invocar bindFunctions.
    return new Blob([svg], { type: 'image/svg+xml' });
  } finally {
    host.remove();
  }
}
