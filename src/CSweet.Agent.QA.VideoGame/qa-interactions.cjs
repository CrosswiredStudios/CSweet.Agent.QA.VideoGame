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
      // Keep the receipt bounded without discarding a measured result over a long
      // display label. The stable suffix distinguishes checks with the same prefix.
      if (typeof name === 'string' && name.trim() && name.length > 160)
        name = name.slice(0, 125).replace(/[\uD800-\uDBFF]$/, '') + '…#' + crypto.createHash('sha256').update(name).digest('hex').slice(0, 32);
      if (checks.length >= 24 || typeof name !== 'string' || !name.trim() ||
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
    // Capture values in the browser before crossing back to Node. Sampling after
    // a Playwright round trip can miss a one-tick transition. The test supplies
    // its own observation and action, and still has to assert the result.
    const observeInput = async (type, action, read, frameCount = 3) => {
      if (!['pointerdown', 'pointermove', 'pointerup', 'keydown', 'keyup', 'click'].includes(type) ||
          typeof action !== 'function' || typeof read !== 'function' ||
          !Number.isInteger(frameCount) || frameCount < 1 || frameCount > 60)
        throw Error('Use observeInput(eventType, action, read, frameCount=3) with 1-60 frames.');
      const key = '__qa_' + crypto.randomUUID().replaceAll('-', '');
      // Playwright evaluates the same self-contained reader the test would pass
      // to page.evaluate. A private key links registration to the result.
      await page.evaluate(`((key, type, count, sample) => {
        const snapshot = () => structuredClone(sample());
        const before = snapshot();
        const frames = [];
        const controller = new AbortController();
        const result = new Promise(resolve => {
          const timeout = setTimeout(() => {
            controller.abort();
            resolve({error: 'Trusted input or subsequent animation frames were not observed'});
          }, 4000);
          const finish = value => {
            controller.abort();
            clearTimeout(timeout);
            resolve(value);
          };
          window.addEventListener(type, event => {
            if (!event.isTrusted) return;
            controller.abort();
            queueMicrotask(() => {
              try {
                const boundary = snapshot();
                const record = () => {
                  try {
                    frames.push(snapshot());
                    if (frames.length === count) finish({before, boundary, frames});
                    else requestAnimationFrame(record);
                  } catch (error) { finish({error: String(error)}); }
                };
                requestAnimationFrame(record);
              } catch (error) { finish({error: String(error)}); }
            });
          }, {signal: controller.signal});
        });
        window[key] = result;
      })('${key}', '${type}', ${frameCount}, (${read.toString()}))`);
      await action();
      const result = await page.evaluate(async key => {
        try { return await window[key]; } finally { delete window[key]; }
      }, key);
      if (!result || result.error) throw Error(result?.error || 'Input observation lost on navigation');
      return result;
    };
    try {
      // QA may inspect and drive Playwright in this container. It must load the
      // production bundle from origin; scripts are retained for independent review.
      // A fresh QA VM may have a different checkout path. Legacy probes that inspect
      // the committed detector can locate it using process.cwd() on remeasurement.
      if (local && process.env.CSWEET_QA_PROBE_CWD) process.chdir(process.env.CSWEET_QA_PROBE_CWD);
      const AsyncFunction = Object.getPrototypeOf(async function() {}).constructor;
      await new AsyncFunction('page', 'context', 'origin', 'check', 'attach', 'buildFileUrl', 'emitControlConsoleError', 'provideTestImage', 'observeInput', script)(
        page, context, origin, check, attach, new URL('./', require('node:url').pathToFileURL(path.join(buildRoot, 'index.html'))).href, emitControlConsoleError, provideTestImage, observeInput);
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
