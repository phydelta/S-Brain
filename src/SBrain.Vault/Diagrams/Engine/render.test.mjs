import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { after, before, test } from 'node:test';
import { chromium } from 'playwright';
import { rendererCsp } from './config.mjs';

const origin = 'https://render.test';
let browser;
before(async () => { browser = await chromium.launch(); });
after(async () => { await browser?.close(); });

async function renderInBrowser(source, limit = 50_000, expectViolation = false) {
  const context = await browser.newContext({ offline: true });
  const unexpected = [];
  try {
    await context.route('**/*', async (route) => {
      const url = new URL(route.request().url());
      if (url.origin === origin && url.pathname === '/') {
        await route.fulfill({
          contentType: 'text/html',
          headers: { 'content-security-policy': rendererCsp },
          body: '<!doctype html><title>Fixture Mermaid</title>',
        });
      } else if (url.origin === origin && url.pathname.endsWith('.mjs')) {
        await route.fulfill({
          contentType: 'text/javascript',
          path: fileURLToPath(new URL(`.${url.pathname}`, import.meta.url)),
        });
      } else {
        unexpected.push(url.href);
        await route.abort();
      }
    });

    const page = await context.newPage();
    await page.goto(origin);
    const result = await page.evaluate(async ({ source, limit, expectViolation }) => {
      const violations = [];
      document.addEventListener('securitypolicyviolation', event => violations.push(event.effectiveDirective));
      const violation = expectViolation && new Promise(resolve => {
        document.addEventListener('securitypolicyviolation', resolve, { once: true });
        setTimeout(resolve, 1_000);
      });
      const { renderDiagram } = await import('/render.mjs');
      try {
        const blob = await renderDiagram(source, limit);
        const svg = new DOMParser().parseFromString(await blob.text(), blob.type).documentElement;
        return {
          tag: svg.localName,
          viewBox: svg.getAttribute('viewBox'),
          text: svg.textContent,
          foreignObjects: svg.querySelectorAll('foreignObject').length,
          links: svg.querySelectorAll('a').length,
          interactive: svg.querySelectorAll('[onclick]').length,
          temporaryNodes: document.body.childElementCount,
          violations,
        };
      } catch (error) {
        await violation;
        return { error: error.message, temporaryNodes: document.body.childElementCount, violations };
      }
    }, { source, limit, expectViolation });
    assert.deepEqual(unexpected, []);
    return result;
  } finally {
    await context.close();
  }
}

test('renderiza SVG real con geometría, etiquetas y metadatos accesibles', async () => {
  const result = await renderInBrowser('flowchart TD\naccTitle: Conexiones\naccDescr: Ruta de ejemplo\nA[Inicio] --> B[Fin]');
  assert.equal(result.tag, 'svg');
  const [, , width, height] = result.viewBox.split(/\s+/).map(Number);
  assert.ok(width > 0 && height > 0);
  assert.match(result.text, /Conexiones.*Ruta de ejemplo/s);
  assert.match(result.text, /Inicio.*Fin/s);
  assert.equal(result.temporaryNodes, 0);
});

test('ni frontmatter ni directivas habilitan HTML, click o CSS de terceros', async () => {
  const result = await renderInBrowser(`---
config:
  securityLevel: loose
  htmlLabels: true
  flowchart:
    htmlLabels: true
  themeCSS: '@import "https://external.invalid/theme.css";'
---
%%{init: {"securityLevel": "loose", "secure": []}}%%
flowchart TD
A["<b>Uno</b>"] --> B[Dos]
click A call ejemplo()
`);
  assert.equal(result.tag, 'svg');
  assert.match(result.text, /Uno/);
  assert.equal(result.foreignObjects, 0);
  assert.equal(result.links, 0);
  assert.equal(result.interactive, 0);
  assert.equal(result.temporaryNodes, 0);
});

test('la CSP del render impide que una imagen solicitada por el diagrama salga del documento', async () => {
  const result = await renderInBrowser(`flowchart TD
A@{ img: "https://external.invalid/image.svg", label: "Imagen" }
A --> B[Destino]`, 50_000, true);
  assert.ok(result.violations.some(directive => directive === 'img-src' || directive === 'connect-src'), JSON.stringify(result));
  assert.equal(result.temporaryNodes, 0);
});

test('rechaza el exceso de tamaño y propaga el error real del parser sin dejar DOM', async () => {
  const oversized = await renderInBrowser('flowchart TD\nA --> B', 10);
  assert.match(oversized.error, /tamaño máximo/);
  const invalid = await renderInBrowser('flowchart TD\nA -->');
  assert.match(invalid.error, /Parse error/);
  assert.equal(invalid.temporaryNodes, 0);
});
