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

// Use the locked project compiler and its own tsconfig. The disposable
// file is checked alongside the original inputs and is never built or served.
async function checkBrowserTypes(cwd) {
  const dir = await fs.mkdtemp(path.join(cwd, '.qa-types-'));
  const config = path.join(dir, 'tsconfig.json');
  const sample = path.join(dir, 'browser-api.ts');
  try {
    await fs.writeFile(sample, [
      "export const canvas = document.createElement('canvas').getContext('2d');",
      "export const audio: typeof AudioContext = window.AudioContext;",
      "export const offline: typeof OfflineAudioContext = window.OfflineAudioContext;"
    ].join('\n'), { flag:'wx' });
    await fs.writeFile(config, JSON.stringify({ extends:'../tsconfig.json', files:['browser-api.ts'] }), { flag:'wx' });
    const files = await runCommand(cwd, path.join(cwd, 'node_modules', '.bin', 'tsc'),
      ['--project', config, '--noEmit', '--listFiles'], 20000, undefined, 128 * 1024);
    if (!files.split(/\r?\n/).some(line => path.resolve(cwd, line) === sample))
      throw Error('The temporary API check was not compiled.');
    return 'Project tsc --noEmit passed with the delivered tsconfig plus an isolated Canvas 2D, AudioContext and OfflineAudioContext type check. No application behavior was tested by this check.';
  } catch (error) {
    return 'Browser API type check unavailable: ' + error.message.slice(-300);
  } finally {
    await fs.unlink(sample);
    await fs.unlink(config);
    await fs.rmdir(dir);
  }
}

async function npm(cwd, args, timeout, use) {
  return runCommand(cwd, 'npm', args, timeout, use);
}

async function runCommand(cwd, executable, args, timeout, use, outputLimit = 3000) {
  const env = { PATH: process.env.PATH, HOME: '/tmp/csweet-developer', CI: 'true',
    npm_config_yes: 'true', npm_config_audit: 'false', npm_config_fund: 'false', NO_COLOR: '1',
    npm_config_prefer_offline: 'true', npm_config_fetch_retries: '1', npm_config_fetch_retry_mintimeout: '1000' };
  if (args[0] === 'install' || args[0] === 'create') {
    for (const key of ['HTTP_PROXY','HTTPS_PROXY','ALL_PROXY','NO_PROXY'])
      if (process.env[key]) env[key] = process.env[key];
  }
  if (args[0] === 'install') env.npm_config_ignore_scripts = 'true';
  const child = spawn(executable, args, { cwd, env, detached: true, stdio: ['ignore','pipe','pipe'] });
  let output = '';
  const append = bytes => { output = (output + bytes.toString()).slice(-outputLimit); };
  child.stdout.on('data', append);
  child.stderr.on('data', append);
  let timer;
  try {
    const closed = once(child, 'exit').then(([code]) => {
      if (use || code !== 0) throw Error(executable + ' ' + args.slice(0,2).join(' ') + ' stopped (' + code + '): ' + output.slice(-420));
    });
    const deadline = new Promise((_, reject) => {
      timer = setTimeout(() => reject(Error('Timeout in ' + executable + ' ' + args.slice(0,2).join(' '))), timeout);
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
        if (output().replace(/\x1b\[[0-9;]*m/g, '').includes(origin + '/')) return observe(origin, output());
        await delay(100);
      }
      throw Error('Vite did not announce its assigned loopback address.');
    });
}

async function run(request) {
  const source = path.resolve('candidate');
  let cwd = source;
  const pkg = JSON.parse(await fs.readFile(path.join(cwd,'package.json'), 'utf8'));
  if (pkg.scripts?.dev?.trim() !== 'vite' || pkg.scripts.preview?.trim() !== 'vite preview' ||
      !pkg.scripts.build || !pkg.devDependencies?.vite) throw Error('A standard Vite dev, build and preview setup is required.');
  const report = { requestId: request.requestId, sourceCommitSha: request.sourceCommitSha, sourceSha256: request.buildSha256,
    candidateDigest: request.candidateDigest, node: process.version, steps: [], outputs: [], errors: [], passed: false };
  // Keep bounded terminal excerpts as untrusted evidence. Do not forward environment or cache paths.
  function excerpt(text) {
    return text.replace(/\x1b\[[0-9;]*m/g, '').replaceAll(process.cwd(), '.')
      .replace(/(token|password|authorization|secret)\s*[:=]\s*[^\n]+/gi, '$1=[redacted]')
      .replace(/https?:\/\/[^/\s@]+@/gi, 'https://[redacted]@').trim().slice(-650);
  }
  function output(text) { report.outputs.push(excerpt(text)); }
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
    const lines = text.split(/\r?\n/);
    const scope = lines.filter((line, i) => /scope|non-goals?|shell only/i.test(line) ||
      /scope|non-goals?|shell only/i.test(lines[i+1] || '')).map(line => line.slice(0,180)).join(' ');
    report.setup += name + ' ' + lines.filter(line => /node|npm|dist|chromium|vite|launch/i.test(line))
      .map(line => line.slice(0,180)).join(' ').slice(0,900) + ' ' + scope.slice(0,500) + '\n';
  }
  async function checkSource() {
    for (const [name, hash] of originals) {
      if (await fingerprint(name) !== hash) throw Error('The launch modified a source input: ' + name);
    }
  }
  if (request.scaffold) {
    if (!/^[a-z0-9][a-z0-9._-]{0,100}$/.test(pkg.name)) throw Error('Expected a simple unscoped package name.');
    const scratch = await fs.mkdtemp(path.resolve('scaffold-'));
    output(await npm(scratch, ['create', 'vite@latest', pkg.name, '--', '--template', 'vanilla-ts', '--no-interactive'], 40000));
    // The empty project created by Vite is the only working directory for the rest of
    // this run. Check out the tracked tree there before install. Never edit the input.
    cwd = path.join(scratch, pkg.name);
    if (!(await fs.lstat(cwd)).isDirectory() || await fs.realpath(cwd) !== cwd)
      throw Error('Scaffold must create an ordinary local project directory.');
    const generated = await fs.readdir(cwd, {recursive:true});
    if (!generated.includes('package.json') || !generated.includes('src/main.ts'))
      throw Error('No vanilla TypeScript scaffold was produced.');
    // Reject symlinks and remove only untracked generator files in this private directory.
    for (const name of generated) {
      const entry = path.join(cwd, name);
      const stat = await fs.lstat(entry);
      if (stat.isSymbolicLink() || (!stat.isDirectory() && !stat.isFile()) || name.split('/').includes('node_modules'))
        throw Error('Unexpected generated entry.');
      if (stat.isFile() && !originals.has(name)) await fs.unlink(entry);
    }
    for (const name of originals.keys()) {
      const dest = path.join(cwd, name);
      await fs.mkdir(path.dirname(dest), {recursive:true});
      await fs.copyFile(path.join(source, name), dest);
    }
    await checkSource();
    report.projectDirectory = pkg.name;
    report.verifiedSourceFiles = originals.size;
    report.steps.push('npm create vite@latest ' + pkg.name + ' -- --template vanilla-ts (fresh project directory)');
  }
  output(await npm(cwd, ['install'], 55000));
  await checkSource();
  report.steps.push('npm install (lifecycle scripts disabled, unchanged package-lock.json)');
  output(await npm(cwd, ['run','build'], 30000));
  await checkSource();
  await fs.access(path.join(cwd,'dist','index.html'));
  report.steps.push('npm run build -> dist/index.html');
  if (request.verifySetup === true) {
    // Fixed local check only. Never execute a command line supplied by the plan.
    const script = 'scripts/verify-setup.mjs';
    if (!originals.has(script) || await fs.realpath(path.join(cwd, script)) !== path.join(cwd, script))
      throw Error('The declared setup check is missing from this exact candidate.');
    const text = await runCommand(cwd, process.execPath, [script], 15000);
    await checkSource();
    report.setupCheck = 'node scripts/verify-setup.mjs exited 0 after build, before preview. ' + excerpt(text);
  }
  if (request.scaffold && originals.has('tsconfig.json') && pkg.devDependencies?.typescript) {
    report.typeScriptBrowserCheck = await checkBrowserTypes(cwd);
    await checkSource();
  }
  const browser = await openBrowser();
  try {
    report.browserVersion = browser.version();
    // Probe the clean browser before any candidate code can replace a global.
    // No nodes are connected and no audio is rendered or played.
    const probe = await browser.newContext({ serviceWorkers: 'block' });
    try {
      const blank = await probe.newPage();
      report.browserWebAudioAvailable = await blank.evaluate(() => {
        if (typeof AudioContext !== 'function' || typeof OfflineAudioContext !== 'function') return false;
        try {
          const offline = new OfflineAudioContext(1, 1, 44100);
          return offline.destination.channelCount === 1 && offline.sampleRate === 44100;
        } catch { return false; }
      });
    } finally { await probe.close(); }
    report.mediaRequests = 0;
    for (const script of ['preview','dev']) await serve(cwd, script, async (origin, announcement) => {
      output(announcement);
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
      page.on('request', r => {
        if (['image','media'].includes(r.resourceType()) || /\.(png|webp|jpg|svg|wav|mp3|ogg)(\?|$)/i.test(r.url())) report.mediaRequests++;
      });
      page.on('response', r => {
        if (r.status() >= 400) record('HTTP ' + r.status() + ' on ' + new URL(r.url()).pathname);
        if (script === 'dev' && r.url() === origin + '/@vite/client' && r.ok()) report.viteClient = true;
      });
      page.on('requestfailed', r => record('Failed to load ' + new URL(r.url()).pathname));
      const response = await page.goto(origin + '/', {waitUntil:'load',timeout:12000});
      await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve()))));
      const rendered = await page.evaluate(() => !document.querySelector('vite-error-overlay') &&
        Array.from(document.body.querySelectorAll('*')).some(e => e.getClientRects().length && e.clientWidth && e.clientHeight));
      if (page.url() !== origin + '/' || response?.status() !== 200 || response.request().redirectedFrom() || !rendered)
        throw Error('No direct, rendered Chromium response from ' + script);
      if (script === 'preview') {
        report.previewUrl = page.url();
        report.previewRendered = rendered;
        report.steps.push('npm run preview -> Chromium ' + page.url() + ' HTTP ' + response.status());
        await context.close();
        return;
      }
      report.url = page.url();
      report.status = response.status();
      report.title = (await page.title()).slice(0,140);
      report.rendered = rendered;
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
