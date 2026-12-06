import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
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

// ---------------------------------------------------------------------------------------------------------------------
// Integración web del render (#42; DIAG-015 a DIAG-018): host.js y render.mjs de wwwroot/mermaid, servidos como los sirve
// la web, con Mermaid desde node_modules (la misma versión fijada que copia el build).
// ---------------------------------------------------------------------------------------------------------------------

const webOrigin = 'https://web.test';
const wwwroot = fileURLToPath(new URL('../../../SBrain.Service/wwwroot/', import.meta.url));
const mermaidDist = fileURLToPath(new URL('./node_modules/mermaid/dist/', import.meta.url));
// Copia literal de CspPolicy.Build(nonce) de SBrain.Service: la web la añade a TODAS sus respuestas, también a los
// ficheros estáticos como /mermaid/render.html (Program.cs). Si cambia allí, esta cadena debe cambiar aquí.
const appCsp = nonce => `default-src 'self'; script-src 'self' 'nonce-${nonce}'; script-src-elem 'self' 'nonce-${nonce}'; ` +
  `style-src 'self' 'nonce-${nonce}'; style-src-attr 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; ` +
  `frame-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'`;
// Copia literal de CspPolicy.MermaidRender (ADR-0120): la política propia que sustituye a la general solo en la
// respuesta de /mermaid/render.html.
const mermaidRenderCsp = "default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; img-src 'self' data:; font-src 'self'; " +
  "connect-src 'none'; base-uri 'none'; form-action 'none'; object-src 'none'; frame-ancestors 'self'";

/**
 * Abre una página de la web con host.js. `appHeaders: true` añade a todas las respuestas la política de la web tal como
 * la envía el servidor; con `false` solo la lleva el documento principal (para aislar el comportamiento de host.js y
 * render.mjs del de la cabecera).
 */
async function withWeb({ theme = 'light', appHeaders = false }, body) {
  const context = await browser.newContext({ offline: true });
  const unexpected = [];
  const console = [];
  try {
    await context.route('**/*', async route => {
      const url = new URL(route.request().url());
      const headers = appHeaders ? { 'content-security-policy': appCsp('AAAAAAAAAAAAAAAAAAAAAA==') } : {};
      const serve = (file, contentType) => route.fulfill({ path: file, contentType, headers });
      if (url.origin !== webOrigin) {
        unexpected.push(url.href);
        await route.abort();
      } else if (url.pathname === '/') {
        await route.fulfill({
          contentType: 'text/html',
          headers: { 'content-security-policy': appCsp('AAAAAAAAAAAAAAAAAAAAAA==') },
          body: `<!doctype html><html lang="es" data-bs-theme="${theme}"><head><title>Web</title>` +
            '<link rel="stylesheet" href="/sbrain.css"></head><body></body></html>',
        });
      } else if (url.pathname === '/sbrain.css') {
        await serve(path.join(wwwroot, 'sbrain.css'), 'text/css');
      } else if (url.pathname === '/mermaid/host.js') {
        await serve(path.join(wwwroot, 'mermaid/host.js'), 'text/javascript');
      } else if (url.pathname === '/mermaid/render.html') {
        await route.fulfill({
          path: path.join(wwwroot, 'mermaid/render.html'),
          contentType: 'text/html',
          headers: appHeaders ? { 'content-security-policy': mermaidRenderCsp } : {},
        });
      } else if (url.pathname === '/mermaid/render.mjs') {
        await serve(path.join(wwwroot, 'mermaid/render.mjs'), 'text/javascript');
      } else if (url.pathname.startsWith('/mermaid/mermaid/') &&
        fs.existsSync(path.join(mermaidDist, url.pathname.slice('/mermaid/mermaid/'.length)))) {
        await serve(path.join(mermaidDist, url.pathname.slice('/mermaid/mermaid/'.length)), 'text/javascript');
      } else {
        unexpected.push(url.href);
        await route.abort();
      }
    });
    const page = await context.newPage();
    page.on('console', message => console.push(`${message.type()}: ${message.text()}`));
    await page.goto(webOrigin);
    await page.addScriptTag({ url: `${webOrigin}/mermaid/host.js` });
    const result = await body(page);
    return { result, unexpected, console };
  } finally {
    await context.close();
  }
}

const decodeSvg = dataUrl => Buffer.from(dataUrl.split(',')[1], 'base64').toString('utf8');
const flow = 'flowchart TD\naccTitle: Titulo\naccDescr: Descripcion\nA[Inicio de la secuencia] --> B[Fin]';
const renderOnPage = (page, source, theme) =>
  page.evaluate(([source, theme]) => window.sbrainMermaidRender(source, theme), [source, theme]);

test('web: DIAG-015 el render funciona con las cabeceras de seguridad que envía el servidor, también la propia de render.html', async () => {
  // Reproduce el servidor real (ADR-0120): la página y host.js llevan la política general y /mermaid/render.html la suya.
  // host.js incrusta ese documento en un iframe del mismo origen: con frame-ancestors 'none' no cargaría.
  const { result, console, unexpected } = await withWeb({ appHeaders: true }, page => renderOnPage(page, flow, 'default'));
  assert.equal(result.type, 'sbrain-mermaid-svg', `${JSON.stringify(result)} ${console.join(' | ')}`);
  assert.deepEqual(console.filter(message => /Content Security Policy/i.test(message)), [], 'sin infracciones de CSP');
  assert.deepEqual(unexpected, [], 'sin peticiones fuera del origen de la web');
});

test('web: el tema claro y el oscuro producen diagramas distintos, cada uno con los colores de su tema', async () => {
  const { result } = await withWeb({}, async page => ({
    light: await renderOnPage(page, flow, 'default'),
    dark: await renderOnPage(page, flow, 'dark'),
  }));
  assert.equal(result.light.type, 'sbrain-mermaid-svg');
  assert.equal(result.dark.type, 'sbrain-mermaid-svg');
  const light = decodeSvg(result.light.svg);
  const dark = decodeSvg(result.dark.svg);
  assert.notEqual(light, dark);
  assert.ok(light.includes('#ECECFF') && !light.includes('#1f2020'), 'el tema claro usa el fondo de nodo por defecto');
  assert.ok(dark.includes('#1f2020') && !dark.includes('#ECECFF'), 'el tema oscuro usa el fondo de nodo oscuro');
  // Control positivo de la comprobación: un tema desconocido cae al claro, no al oscuro.
  const { result: unknown } = await withWeb({}, page => renderOnPage(page, flow, 'otro'));
  assert.ok(decodeSvg(unknown.svg).includes('#ECECFF'));
});

test('web: el SVG lleva width y height explícitos iguales a su viewBox y se devuelven al llamador', async () => {
  const { result } = await withWeb({}, page => renderOnPage(page, flow, 'default'));
  assert.equal(result.type, 'sbrain-mermaid-svg');
  const svg = decodeSvg(result.svg);
  const root = svg.match(/<svg\b[^>]*>/)[0];
  const [, , boxWidth, boxHeight] = root.match(/viewBox="([^"]+)"/)[1].split(/[\s,]+/).map(Number);
  assert.equal(Number(root.match(/\swidth="([^"]+)"/)[1]), Math.ceil(boxWidth));
  assert.equal(Number(root.match(/\sheight="([^"]+)"/)[1]), Math.ceil(boxHeight));
  assert.equal(result.width, Math.ceil(boxWidth));
  assert.equal(result.height, Math.ceil(boxHeight));
  assert.ok(result.width > 0 && result.height > 0);
});

test('web: el iframe del render se oculta con una clase, sin atributo hidden ni estilo en línea (CSP)', async () => {
  const { result } = await withWeb({}, async page => {
    await renderOnPage(page, flow, 'default');
    return page.evaluate(() => {
      const frame = document.querySelector('iframe');
      return {
        count: document.querySelectorAll('iframe').length,
        className: frame.className,
        hidden: frame.hasAttribute('hidden'),
        style: frame.getAttribute('style'),
        ariaHidden: frame.getAttribute('aria-hidden'),
        tabIndex: frame.tabIndex,
        src: frame.getAttribute('src'),
        visibility: getComputedStyle(frame).visibility,
        display: getComputedStyle(frame).display,
        width: frame.getBoundingClientRect().width,
      };
    });
  });
  assert.equal(result.count, 1);
  assert.equal(result.className, 'sb-render-frame');
  assert.equal(result.hidden, false);
  assert.equal(result.style, null);
  assert.equal(result.ariaHidden, 'true');
  assert.equal(result.tabIndex, -1);
  assert.equal(result.src, '/mermaid/render.html');
  // Con maquetación (Mermaid mide el texto) pero invisible: no display:none.
  assert.notEqual(result.display, 'none');
  assert.equal(result.visibility, 'hidden');
  assert.ok(result.width > 0);
});

test('web: DIAG-016 ni el frontmatter ni las directivas del bloque relajan el render estricto', async () => {
  const hostile = `---
config:
  securityLevel: loose
  htmlLabels: true
  flowchart:
    htmlLabels: true
---
%%{init: {"securityLevel": "loose", "htmlLabels": true, "flowchart": {"htmlLabels": true}}}%%
flowchart TD
A["<b>Uno</b>"] --> B[Dos]
click A call ejemplo()
`;
  const { result } = await withWeb({}, page => renderOnPage(page, hostile, 'default'));
  assert.equal(result.type, 'sbrain-mermaid-svg', JSON.stringify(result));
  const svg = decodeSvg(result.svg);
  assert.equal((svg.match(/<foreignObject/g) ?? []).length, 0, 'sin HTML en las etiquetas (foreignObject)');
  assert.equal((svg.match(/<a[\s>]/g) ?? []).length, 0);
  assert.equal((svg.match(/onclick/g) ?? []).length, 0);
  assert.ok(!svg.includes('<b>'), 'el marcado de la etiqueta no llega como HTML');
});

test('web: un bloque inválido devuelve el error del parser y el render sigue usable', async () => {
  const { result } = await withWeb({}, async page => ({
    invalid: await renderOnPage(page, 'flowchart TD\nA -->', 'default'),
    after: await renderOnPage(page, flow, 'default'),
  }));
  assert.equal(result.invalid.type, 'sbrain-mermaid-error');
  assert.match(result.invalid.message, /Parse error/);
  assert.equal(result.after.type, 'sbrain-mermaid-svg');
});

test('web: varios diagramas a la vez devuelven cada uno su propio resultado', async () => {
  const sources = Array.from({ length: 5 }, (_, index) => `flowchart TD\nN${index}[Etiqueta${index}] --> M${index}[Otra${index}]`);
  const { result } = await withWeb({}, page => page.evaluate(
    async sources => Promise.all(sources.map(source => window.sbrainMermaidRender(source, 'default'))), sources));
  assert.equal(result.length, 5);
  assert.equal(new Set(result.map(item => item.id)).size, 5);
  result.forEach((item, index) => {
    assert.equal(item.type, 'sbrain-mermaid-svg');
    assert.match(decodeSvg(item.svg), new RegExp(`Etiqueta${index}`));
  });
});

test('web: el observador de tema avisa al cambiar data-bs-theme y deja de avisar al retirarlo', async () => {
  const { result } = await withWeb({ theme: 'light' }, page => page.evaluate(async () => {
    const calls = [];
    const reference = { invokeMethodAsync: (name, theme) => { calls.push([name, theme]); return Promise.resolve(); } };
    const initial = window.sbrainMermaidTheme();
    const token = window.sbrainWatchTheme(reference);
    const tick = () => new Promise(resolve => setTimeout(resolve, 50));
    document.documentElement.setAttribute('data-bs-theme', 'dark');
    await tick();
    const afterDark = calls.slice();
    document.documentElement.setAttribute('data-bs-theme', 'light');
    await tick();
    const afterLight = calls.slice();
    window.sbrainUnwatchTheme(token);
    document.documentElement.setAttribute('data-bs-theme', 'dark');
    await tick();
    return { initial, afterDark, afterLight, final: calls.slice(), themeNow: window.sbrainMermaidTheme() };
  }));
  assert.equal(result.initial, 'default');
  assert.deepEqual(result.afterDark, [['OnThemeChanged', 'dark']]);
  assert.deepEqual(result.afterLight, [['OnThemeChanged', 'dark'], ['OnThemeChanged', 'default']]);
  assert.deepEqual(result.final, result.afterLight, 'tras retirar el observador no hay más avisos');
  assert.equal(result.themeNow, 'dark');
});

test('web: SEC-037 ni themeCSS ni fontFamily del bloque meten recursos externos en el SVG', async () => {
  const source = `---
config:
  themeCSS: '@import "https://external.invalid/theme.css"; .node rect { fill: url(https://external.invalid/x.svg#a) }'
  fontFamily: 'x; background: url(https://external.invalid/f.svg)'
---
flowchart TD
A[Uno] --> B[Dos]
`;
  const { result } = await withWeb({}, page => renderOnPage(page, source, 'default'));
  assert.equal(result.type, 'sbrain-mermaid-svg', JSON.stringify(result));
  assert.ok(!decodeSvg(result.svg).includes('external.invalid'), 'el SVG no debe referenciar recursos externos');
});
