const { test } = require('node:test');
const assert = require('node:assert/strict');
const { execFile } = require('node:child_process');
const { promisify } = require('node:util');
const { mkdtemp, mkdir, readFile, rm, writeFile } = require('node:fs/promises');
const { createHash } = require('node:crypto');
const os = require('node:os');
const path = require('node:path');

const runner = path.resolve(__dirname, '../../src/CSweet.Agent.QA.VideoGame/qa-interactions.cjs');
const execute = promisify(execFile);

for (const mode of ['detected', 'undetected', 'duplicate', 'application-error']) {
  test('console control in Chromium: ' + mode, async () => {
    const root = await mkdtemp(path.join(os.tmpdir(), 'qa-control-'));
    try {
      await mkdir(path.join(root, 'build'));
      await mkdir(path.join(root, 'evidence'));
      const detector = mode === 'undetected' ? '' : `<script>
        const original = console.error.bind(console);
        console.error = value => { window.detected = value; original(value); };
      </script>`;
      await writeFile(path.join(root, 'build', 'index.html'), '<html><link rel="icon" href="data:,">' + detector + '</html>');
      const script = `await page.goto(origin);
        const marker = await emitControlConsoleError();
        const detected = await page.evaluate(() => window.detected);
        check('detector rejects the injected error', detected === marker, String(detected), { criterion: 0 });
        ${mode === 'duplicate' ? 'await page.evaluate(value => console.error(value), marker);' : ''}
        ${mode === 'application-error' ? "await page.evaluate(() => console.error('unexpected application error'));" : ''}`;
      await writeFile(path.join(root, 'test.cjs'), script);
      await execute(process.execPath, [runner, JSON.stringify({
        scriptSha256: createHash('sha256').update(script).digest('hex'), criteriaCount: 1
      })], { cwd: root, env: { ...process.env, CSWEET_QA_LOCAL_BROWSER: '1' }, timeout: 30000 });
      const result = JSON.parse(await readFile(path.join(root, 'evidence', 'result.json')));
      assert.match(result.consoleErrorControl, /^csweet-qa-control-/);
      assert.equal(result.scriptError, undefined);
      assert.equal(result.passed, mode === 'detected');
      assert.equal(result.checks[0].satisfied, mode !== 'undetected');
      const errors = mode === 'duplicate' ? [result.consoleErrorControl] :
        mode === 'application-error' ? ['unexpected application error'] : [];
      assert.deepEqual(result.errors, errors);
    } finally {
      await rm(root, { recursive: true, force: true });
    }
  });
}
