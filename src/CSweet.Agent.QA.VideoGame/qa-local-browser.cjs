const fs = require('node:fs/promises');
const http = require('node:http');
const path = require('node:path');

const types = {
  '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript',
  '.css': 'text/css', '.json': 'application/json', '.wasm': 'application/wasm',
  '.svg': 'image/svg+xml', '.png': 'image/png', '.jpg': 'image/jpeg', '.webp': 'image/webp',
  '.ogg': 'audio/ogg', '.mp3': 'audio/mpeg', '.woff2': 'font/woff2'
};

function serverFor(directory) {
  // Match fs.realpath on requests even when Windows canonicalizes a parent directory's case.
  const root = require('node:fs').realpathSync.native(directory);
  return http.createServer(async (request, response) => {
    try {
      if (request.method !== 'GET' && request.method !== 'HEAD') return response.writeHead(405).end();
      const pathname = decodeURIComponent(new URL(request.url, 'http://127.0.0.1').pathname);
      const relative = pathname.endsWith('/') ? pathname + 'index.html' : pathname;
      const file = await fs.realpath(path.resolve(root, '.' + relative));
      if (!file.startsWith(root + path.sep)) return response.writeHead(404).end();
      const bytes = await fs.readFile(file);
      response.writeHead(200, { 'Content-Type': types[path.extname(file)] || 'application/octet-stream',
        'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' });
      response.end(request.method === 'HEAD' ? undefined : bytes);
    } catch {
      response.writeHead(404).end();
    }
  });
}

async function openBrowser(executablePath) {
  const { chromium } = require('playwright');
  return chromium.launch({ executablePath, headless: true, args: [
    '--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader',
    '--autoplay-policy=no-user-gesture-required', '--no-proxy-server',
    '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1', '--force-webrtc-ip-handling-policy=disable_non_proxied_udp'
  ] });
}

async function blockWebSockets(context, record) {
  await context.routeWebSocket(/.*/, socket => {
    record('Unsupported WebSocket: ' + socket.url());
    return socket.close();
  });
}

async function smoke(request) {
  const directory = process.cwd();
  const server = serverFor(path.join(directory, 'build'));
  let browser;
  const report = { requestId: request.requestId, sourceCommitSha: request.sourceCommitSha,
    buildSha256: request.buildSha256, browserVersion: null, passed: false, viewports: [] };
  try {
    await new Promise((resolve, reject) => server.once('error', reject).listen(0, '127.0.0.1', resolve));
    const origin = 'http://127.0.0.1:' + server.address().port;
    browser = await openBrowser();
    report.browserVersion = browser.version();
    if (request.requireWebGl) {
      const probe = await browser.newPage();
      const webGl = await probe.evaluate(() => {
        const canvas = document.createElement('canvas');
        return Boolean(canvas.getContext('webgl2') || canvas.getContext('webgl'));
      });
      await probe.close();
      if (!webGl) throw new Error('WebGL is unavailable in this QA VM.');
    }
    for (const width of request.viewportWidths) {
      const errors = [];
      const record = value => { if (errors.length < 12) errors.push(String(value).slice(0, 160)); };
      const viewport = { width, height: 720, passed: false, canvas: false, webGl: false, errors };
      const context = await browser.newContext({ viewport: { width, height: 720 }, serviceWorkers: 'block' });
      await context.route('**/*', route => {
        if (new URL(route.request().url()).origin === origin) return route.continue();
        record('External request blocked: ' + route.request().url());
        return route.abort('blockedbyclient');
      });
      await blockWebSockets(context, record);
      await context.tracing.start({ screenshots: false, snapshots: false, sources: false });
      try {
        const page = await context.newPage();
        page.on('pageerror', record);
        page.on('console', message => { if (message.type() === 'error') record(message.text()); });
        page.on('requestfailed', item => record('Request failed: ' + item.url()));
        page.on('response', item => { if (item.status() >= 400) record('HTTP ' + item.status() + ': ' + item.url()); });
        await page.addInitScript(() => {
          window.__csweetWebGlContexts = 0;
          const original = HTMLCanvasElement.prototype.getContext;
          HTMLCanvasElement.prototype.getContext = function(kind, ...args) {
            const value = original.call(this, kind, ...args);
            if (value && ['webgl', 'webgl2', 'experimental-webgl'].includes(kind)) window.__csweetWebGlContexts++;
            return value;
          };
        });
        await page.goto(origin, { waitUntil: 'load', timeout: 5000 });
        await page.waitForTimeout(1000);
        viewport.canvas = await page.locator('canvas').first().isVisible();
        viewport.webGl = await page.evaluate(() => window.__csweetWebGlContexts > 0);
        await page.screenshot({ path: path.join(directory, 'evidence', 'viewport-' + width + '.png'), timeout: 3000 });
        if (request.requireWebGl && (!viewport.canvas || !viewport.webGl))
          record('No visible game canvas with an initialized WebGL context.');
        viewport.passed = errors.length === 0;
      } catch (error) {
        record(error.message);
      } finally {
        await context.tracing.stop({ path: path.join(directory, 'evidence', 'trace-' + width + '.zip') });
        await context.close();
      }
      report.viewports.push(viewport);
    }
    report.passed = report.viewports.every(item => item.passed);
    await fs.writeFile(path.join(directory, 'evidence', 'result.json'), JSON.stringify(report));
  } finally {
    if (browser) await browser.close();
    if (server.listening) await new Promise(resolve => server.close(resolve));
  }
}

module.exports = { serverFor, openBrowser, blockWebSockets };
if (require.main === module) smoke(JSON.parse(process.argv[2])).catch(error => {
  console.error(error.message);
  process.exitCode = 1;
});
