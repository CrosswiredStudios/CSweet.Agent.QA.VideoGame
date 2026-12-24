'use strict';
// Fixed measurement in the local QA VM. The candidate cannot supply a URL or a browser script.
const fs = require('node:fs/promises');
const path = require('node:path');
const net = require('node:net');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const { setTimeout: delay } = require('node:timers/promises');
const { openBrowser } = require('./qa-local-browser.cjs');
const host = '127.0.0.1';

async function portNumber() {
  const reservation = net.createServer();
  reservation.listen(0, host);
  await once(reservation, 'listening');
  const port = reservation.address().port;
  await new Promise(resolve => reservation.close(resolve));
  return port;
}

async function npm(cwd, args, timeout, use) {
  const env = { PATH: process.env.PATH, HOME: '/tmp/csweet-developer', CI: 'true',
    npm_config_yes: 'true', npm_config_audit: 'false', npm_config_fund: 'false', NO_COLOR: '1',
    npm_config_prefer_offline: 'true', npm_config_fetch_retries: '1', npm_config_fetch_retry_mintimeout: '1000' };
  if (args[0] === 'install' || args[0] === 'create') {
    for (const key of ['HTTP_PROXY','HTTPS_PROXY','ALL_PROXY','NO_PROXY'])
      if (process.env[key]) env[key] = process.env[key];
  }
  const child = spawn('npm', args, { cwd, env, detached: true, stdio: ['ignore','pipe','pipe'] });
  let output = '';
  const append = bytes => { output = (output + bytes.toString()).slice(-3000); };
  child.stdout.on('data', append);
  child.stderr.on('data', append);
  let timer;
  try {
    const closed = once(child, 'exit').then(([code]) => {
      if (use || code !== 0) throw Error('npm ' + args.slice(0,2).join(' ') + ' stopped (' + code + '): ' + output.slice(-420));
    });
    const deadline = new Promise((_, reject) => {
      timer = setTimeout(() => reject(Error('Timeout in npm ' + args.slice(0,2).join(' '))), timeout);
    });
    await Promise.race([closed, deadline, ...(use ? [use(() => output, child)] : [])]);
    return output.trim();
  } finally {
    clearTimeout(timer);
    if (child.pid) {
      try { process.kill(-child.pid, 'SIGKILL'); } catch (e) { if (e.code !== 'ESRCH') throw e; }
    }
  }
}

async function serve(cwd, script, observe) {
  const port = await portNumber();
  const origin = 'http://' + host + ':' + port;
  await npm(cwd, ['run', script, '--', '--host', host, '--port', String(port), '--strictPort'], 30000,
    async (output, child) => {
      // Never attach to a pre-existing service, a fallback port or a redirect target.
      for (let attempt = 0; attempt < 120; attempt++) {
        if (child.exitCode !== null || child.signalCode !== null) throw Error('Vite exited before launch.');
        if (output().replace(/\x1b\[[0-9;]*m/g, '').includes(origin + '/')) return observe(origin);
        await delay(100);
      }
      throw Error('Vite did not announce its assigned loopback address.');
    });
}

async function run(request) {
  const cwd = path.resolve('candidate');
  const pkg = JSON.parse(await fs.readFile(path.join(cwd,'package.json'), 'utf8'));
  if (pkg.scripts?.dev?.trim() !== 'vite' || pkg.scripts.preview?.trim() !== 'vite preview' ||
      !pkg.scripts.build || !pkg.devDependencies?.vite) throw Error('A standard Vite dev, build and preview setup is required.');
  const report = { requestId: request.requestId, sourceCommitSha: request.sourceCommitSha, sourceSha256: request.buildSha256,
    node: process.version, steps: [], errors: [], passed: false };
  const originals = new Map();
  async function fingerprint(name) {
    const file = path.join(cwd, name);
    if (!(await fs.lstat(file)).isFile()) throw Error('The candidate source must contain ordinary files.');
    return require('node:crypto').createHash('sha256').update(await fs.readFile(file)).digest('hex');
  }
  for (const name of await fs.readdir(cwd, {recursive:true})) {
    if (!(await fs.lstat(path.join(cwd, name))).isDirectory()) originals.set(name, await fingerprint(name));
  }
  if (!originals.has('package-lock.json') || originals.has('dist/index.html') ||
      [...originals.keys()].some(name => name.startsWith('node_modules/')))
    throw Error('A locked checkout without prebuilt output or installed dependencies is required.');
  report.npm = await npm(cwd, ['--version'], 5000);
  report.lockSha256 = originals.get('package-lock.json');
  report.runtimeDependencies = [...new Set([...Object.keys(pkg.dependencies || {}), ...Object.keys(pkg.optionalDependencies || {}),
    ...Object.keys(pkg.peerDependencies || {})])].length;
  report.setup = '';
  for (const name of ['SETUP.md', 'README.md']) {
    if (!originals.has(name)) continue;
    const text = await fs.readFile(path.join(cwd, name), 'utf8');
    report.setup += name + ' ' + text.split(/\r?\n/).filter(line => /node|npm|dist|chromium|vite|launch/i.test(line))
      .map(line => line.slice(0,180)).join(' ').slice(0,900) + '\n';
  }
  async function checkSource() {
    for (const [name, hash] of originals) {
      if (await fingerprint(name) !== hash) throw Error('The launch modified a source input: ' + name);
    }
  }
  if (request.scaffold) {
    if (!/^[a-z0-9][a-z0-9._-]{0,100}$/.test(pkg.name)) throw Error('Expected a simple unscoped package name.');
    const scratch = await fs.mkdtemp(path.resolve('scaffold-'));
    await npm(scratch, ['create', 'vite@latest', pkg.name, '--', '--template', 'vanilla-ts', '--no-interactive'], 40000);
    await fs.access(path.join(scratch,pkg.name,'package.json'));
    report.steps.push('npm create vite@latest ' + pkg.name + ' -- --template vanilla-ts (separate empty directory)');
  }
  await npm(cwd, ['install','--ignore-scripts'], 55000);
  await checkSource();
  report.steps.push('npm install --ignore-scripts (clean source, unchanged package-lock.json)');
  await npm(cwd, ['run','build'], 30000);
  await checkSource();
  await fs.access(path.join(cwd,'dist','index.html'));
  report.steps.push('npm run build -> dist/index.html');
  await serve(cwd,'preview', async origin => {
    const response = await fetch(origin + '/', { redirect:'error', signal:AbortSignal.timeout(5000) });
    if (response.status !== 200) throw Error('Preview HTTP ' + response.status);
    await response.text();
    report.steps.push('npm run preview ' + origin + '/ HTTP 200');
  });
  const browser = await openBrowser();
  try {
    report.browserVersion = browser.version();
    await serve(cwd,'dev', async origin => {
      const context = await browser.newContext({ serviceWorkers:'block', viewport:{width:1280,height:720} });
      const record = message => { if (report.errors.length < 8) report.errors.push(String(message).slice(0,180)); };
      await context.route('**/*', route => {
        if (new URL(route.request().url()).origin === origin) return route.continue();
        record('Out-of-scope request blocked');
        return route.abort('blockedbyclient');
      });
      await context.routeWebSocket(/.*/, socket => {
        if (new URL(socket.url()).origin === origin.replace('http:', 'ws:')) return socket.connectToServer();
        record('Out-of-scope WebSocket blocked');
        return socket.close();
      });
      const page = await context.newPage();
      page.on('pageerror', record);
      report.mediaRequests = 0;
      page.on('request', r => {
        if (['image','media'].includes(r.resourceType()) || /\.(png|webp|jpg|svg|wav|mp3|ogg)(\?|$)/i.test(r.url())) report.mediaRequests++;
      });
      page.on('response', r => {
        if (r.status() >= 400) record('HTTP ' + r.status() + ' on ' + new URL(r.url()).pathname);
        if (r.url() === origin + '/@vite/client' && r.ok()) report.viteClient = true;
      });
      page.on('requestfailed', r => record('Failed to load ' + new URL(r.url()).pathname));
      const response = await page.goto(origin + '/', {waitUntil:'load',timeout:12000});
      await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve()))));
      report.url = page.url();
      report.status = response?.status();
      report.title = (await page.title()).slice(0,140);
      report.rendered = await page.evaluate(() => !document.querySelector('vite-error-overlay') &&
        Array.from(document.body.querySelectorAll('*')).some(e => e.getClientRects().length && e.clientWidth && e.clientHeight));
      report.visibleCanvases = await page.locator('canvas:visible').count();
      report.mediaElements = await page.locator('img,video,audio,picture').count();
      await page.screenshot({path:'evidence/dev.png',timeout:5000});
      report.steps.push('npm run dev -> Chromium ' + report.url + ' HTTP ' + report.status);
      report.passed = report.url === origin + '/' && report.status === 200 && report.viteClient === true &&
        report.rendered && report.errors.length === 0;
      await context.close();
    });
  } finally { await browser.close(); }
  await checkSource();
  report.restoredLockSha256 = await fingerprint('package-lock.json');
  await fs.writeFile('evidence/result.json', JSON.stringify(report));
}
if (require.main === module) run(JSON.parse(process.argv[2])).catch(error => { console.error(error.message); process.exitCode = 1; });
