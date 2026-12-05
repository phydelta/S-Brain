import { Console } from 'node:console';
import { readFileSync } from 'node:fs';
import { createInterface } from 'node:readline';

const reply = (value) => process.stdout.write(`${JSON.stringify(value)}\n`);
globalThis.console = new Console(process.stderr);

const { JSDOM } = await import('jsdom');
const { mermaidConfig } = await import('./config.mjs');
// jsdom no ejecuta scripts ni carga subrecursos con sus opciones por defecto.
globalThis.window = new JSDOM('').window;
globalThis.document = window.document;
const { default: mermaid } = await import('mermaid');
const version = JSON.parse(readFileSync(new URL(import.meta.resolve('mermaid/package.json')), 'utf8')).version;
const maxTextSize = Number(process.argv[2]);
mermaid.initialize(mermaidConfig(maxTextSize));
reply({ version });

for await (const line of createInterface({ input: process.stdin })) {
  const source = JSON.parse(line);
  let parsed;
  try {
    parsed = await mermaid.parse(source);
  } catch (error) {
    reply({ error: error?.message || String(error) });
    continue;
  }

  const { db } = await mermaid.mermaidAPI.getDiagramFromText(source);
  reply({
    diagramType: parsed.diagramType,
    title: db.getAccTitle?.(),
    description: db.getAccDescription?.(),
  });
}
