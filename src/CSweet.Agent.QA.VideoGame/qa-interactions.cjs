const fs = require('node:fs/promises');
const crypto = require('node:crypto');
const path = require('node:path');
const local = process.env.CSWEET_QA_LOCAL_BROWSER === '1';
const buildRoot = local ? path.join(process.cwd(), 'build') : '/tmp/build';
const evidenceRoot = local ? path.join(process.cwd(), 'evidence') : '/evidence';
const { serverFor, openBrowser, blockWebSockets } = local ? require('./qa-local-browser.cjs') : require('/opt/browser/runner.cjs');
const { allowedRequest } = require('./qa-request-policy.cjs');

// The runner serves only the exact static build extracted by the QA harness or compute worker.
async function run(request) {
  const script = await fs.readFile(local ? path.join(process.cwd(), 'test.cjs') : '/checks/test.cjs', 'utf8');
  if (crypto.createHash('sha256').update(script).digest('hex') !== request.scriptSha256)
    throw Error('QA test script digest mismatch');
  const server = serverFor(buildRoot);
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const origin = `http://127.0.0.1:${server.address().port}`;
  let browser;
  const checks = [], errors = [];
  const report = { ...request, browserVersion: '', passed: false, checks, errors };
  const recordError = value => { if (errors.length < 12) errors.push(String(value).slice(0, 300)); };
  try {
    browser = local ? await openBrowser() : await require('/opt/browser/node_modules/playwright').chromium.launch({ headless: true, args: ['--no-sandbox', '--use-gl=angle',
      '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--autoplay-policy=no-user-gesture-required'] });
    report.browserVersion = browser.version();
    const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
    await context.route('**/*', route => {
      if (allowedRequest(route.request().url(), origin, buildRoot)) return route.continue();
      recordError('External request blocked: ' + route.request().url());
      return route.abort('blockedbyclient');
    });
    if (local) await blockWebSockets(context, recordError);
    await context.tracing.start({ screenshots: true, snapshots: true, sources: false });
    const page = await context.newPage();
    page.setDefaultTimeout(3000);
    page.on('pageerror', error => recordError(error.message));
    let pendingControl;
    page.on('console', message => {
      if (message.type() !== 'error') return;
      if (pendingControl && message.text() === pendingControl) {
        report.consoleErrorControl = pendingControl;
        pendingControl = undefined;
      } else {
        recordError(message.text());
      }
    });
    // Only the single event issued by the runner can satisfy this control. A second
    // event, an ordinary console error, or an exception still fails the candidate.
    const emitControlConsoleError = async () => {
      if (pendingControl || report.consoleErrorControl) throw Error('Use one console error control per probe.');
      const marker = 'csweet-qa-control-' + crypto.randomUUID();
      pendingControl = marker;
      try {
        await Promise.all([
          page.waitForEvent('console', { predicate: m => m.type() === 'error' && m.text() === marker, timeout: 3000 }),
          page.evaluate(value => console.error(value), marker)
        ]);
        return marker;
      } finally {
        pendingControl = undefined;
      }
    };
    page.on('requestfailed', request => recordError('Request failed: ' + request.url()));
    // This route never overlaps a candidate URL from the original measurement. It serves one
    // request in this isolated browser context and never changes the archived build.
    let fixturePath, fixtureRequest;
    const provideTestImage = async (pathname = '/__csweet_qa/' + crypto.randomUUID().replaceAll('-', '') + '/probe.png') => {
      if (fixturePath || !/^\/__csweet_qa\/[a-f0-9]{32}\/[a-zA-Z0-9_-]{1,80}\.png$/.test(pathname))
        throw Error('Use one runner-owned test image per check.');
      fixturePath = pathname;
      const url = origin + pathname;
      await page.route(url, async route => {
        if (route.request().resourceType() !== 'image') return route.fallback();
        fixtureRequest = route.request();
        await route.fulfill({status: 200, contentType: 'image/png',
          body: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNgYGAAAAAEAAH2FzhVAAAAAElFTkSuQmCC', 'base64')});
      }, {times: 1});
      return url;
    };
    page.on('response', response => {
      if (fixtureRequest && response.request() === fixtureRequest && response.url() === origin + fixturePath && response.status() === 200 &&
          response.request().resourceType() === 'image' && response.headers()['content-type'] === 'image/png')
        report.testImagePath = fixturePath;
    });
    page.on('response', response => { if (response.status() >= 400) recordError(`HTTP ${response.status()}: ${response.url()}`); });
    page.on('websocket', socket => recordError('Unsupported WebSocket: ' + socket.url()));
    // check(name, satisfied, evidence, { criterion, kind }): criterion is the zero-based acceptance criterion the
    // check serves. An inconclusive probe records which prerequisite it never
    // reached, without changing the criterion verdict.
    const criteriaCount = Number.isInteger(request.criteriaCount) && request.criteriaCount > 0 ? request.criteriaCount : 64;
    const check = (name, satisfied, evidence, options) => {
      const criterion = options?.criterion, kind = options?.kind ?? 'assertion';
      if (checks.length >= 24 || typeof name !== 'string' || !name.trim() || name.length > 160 ||
          checks.some(item => item.name === name) || typeof satisfied !== 'boolean' ||
          typeof evidence !== 'string' || !evidence.trim() || evidence.length > 1000)
        throw Error('Use at most 24 uniquely named boolean checks with concrete evidence (up to 1000 characters).');
      if ((criterion !== undefined && (!Number.isInteger(criterion) || criterion < 0 || criterion >= criteriaCount)) ||
          !['assertion', 'observation', 'inconclusive'].includes(kind) ||
          (kind === 'inconclusive' && (criterion === undefined || satisfied)))
        throw Error(`check options: use a criterion index below ${criteriaCount}. Use 'inconclusive' with a criterion, satisfied=false, and the observed missing precondition.`);
      checks.push(criterion === undefined && kind === 'assertion' ? { name, satisfied, evidence } : { name, satisfied, evidence, criterion, kind });
    };
    // attach('scenarios', value): the shared browser scenario evaluation (CSweet.Agent.SDK BrowserScenarios), kept whole
    // in the evidence archive so QA can compare it with the author's generated observation records.
    const attach = async (name, value) => {
      const text = JSON.stringify(value);
      if (name !== 'scenarios' || typeof text !== 'string' || text.length > 2 * 1024 * 1024)
        throw Error("attach accepts only 'scenarios' with up to 2 MiB of JSON.");
      await fs.writeFile(path.join(evidenceRoot, 'scenarios.json'), text);
    };
    try {
      // QA may inspect and drive Playwright in this container. It must load the
      // production bundle from origin; scripts are retained for independent review.
      // A fresh QA VM may have a different checkout path. Legacy probes that inspect
      // the committed detector can locate it using process.cwd() on remeasurement.
      if (local && process.env.CSWEET_QA_PROBE_CWD) process.chdir(process.env.CSWEET_QA_PROBE_CWD);
      const AsyncFunction = Object.getPrototypeOf(async function() {}).constructor;
      await new AsyncFunction('page', 'context', 'origin', 'check', 'attach', 'buildFileUrl', 'emitControlConsoleError', 'provideTestImage', script)(
        page, context, origin, check, attach, new URL('./', require('node:url').pathToFileURL(path.join(buildRoot, 'index.html'))).href, emitControlConsoleError, provideTestImage);
    } catch (error) {
      // The authored test failing is a harness problem, not an application defect; page errors stay in errors.
      report.scriptError = String(error?.message ?? error).slice(0, 600);
    }
    finally {
      try { await page.screenshot({ path: path.join(evidenceRoot, 'final.png'), timeout: 2000 }); }
      catch (error) {
        report.omittedEvidence = ['final.png'];
        report.captureWarning = String(error?.message ?? error).slice(0, 300);
      }
      await context.tracing.stop({ path: path.join(evidenceRoot, 'trace.zip') });
      await context.close();
    }
    if (!checks.length && !report.scriptError) report.scriptError = 'The test recorded no checks.';
    // Observations and inconclusive probes leave existing criterion evidence unchanged.
    report.passed = checks.length > 0 && !report.scriptError && errors.length === 0 &&
      checks.every(check => check.kind === 'observation' || check.kind === 'inconclusive' || check.satisfied);
  } finally {
    if (browser) await browser.close();
    await new Promise(resolve => server.close(resolve));
  }
  await fs.writeFile(path.join(evidenceRoot, 'test.cjs'), script);
  await fs.writeFile(path.join(evidenceRoot, 'result.json'), JSON.stringify(report));
}

if (require.main === module) run(JSON.parse(process.argv[2])).catch(error => {
  console.error(error.message); process.exitCode = 1;
});
