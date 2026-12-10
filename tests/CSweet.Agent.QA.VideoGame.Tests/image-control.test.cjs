const {test} = require('node:test');
const assert = require('node:assert/strict');
const {mkdtemp, mkdir, writeFile, readFile, rm} = require('node:fs/promises');
const {createHash} = require('node:crypto');
const path = require('node:path');
const os = require('node:os');
const execute = require('node:util').promisify(require('node:child_process').execFile);
const runner = path.resolve(__dirname, '../../src/CSweet.Agent.QA.VideoGame/qa-interactions.cjs');

for (const mode of ['legacy', 'recovered', 'detector-missed', 'product-404']) {
  test('image control in Chromium: ' + mode, async () => {
    const root = await mkdtemp(path.join(os.tmpdir(), 'qa-image-'));
    try {
      await mkdir(path.join(root, 'build'));
      await mkdir(path.join(root, 'evidence'));
      const original = '/qa-card.png';
      const fixture = '/__csweet_qa/0123456789abcdef0123456789abcdef/qa-card.png';
      await writeFile(path.join(root, 'build/index.html'), `<html><link rel="icon" href="data:,">
        <script>window.detectImage = () => performance.getEntriesByType('resource')
          .find(r => r.initiatorType === '${mode === 'detector-missed' ? 'never' : 'img'}')?.name;</script>
        ${mode === 'product-404' ? '<img src="/qa-card.png">' : ''}</html>`);
      const url = mode === 'legacy' ? original : fixture;
      const script = (mode === 'legacy' ? '' : `await provideTestImage('${fixture}');\n`) + `
        await page.goto(origin);
        const clean = await page.evaluate(() => !window.detectImage());
        check('clean load', clean, 'candidate reported clean=' + clean, {criterion:0});
        const width = await page.evaluate(async () => {
          const img = document.createElement('img'); img.src = '${url}';
          document.body.appendChild(img);
          try { await img.decode(); } catch {}
          return img.naturalWidth;
        });
        const seen = await page.evaluate(() => window.detectImage());
        check('detects image', seen === origin + '${url}', JSON.stringify({seen, width}), {criterion:0});`;
      await writeFile(path.join(root, 'test.cjs'), script);
      await execute(process.execPath, [runner, JSON.stringify({
        scriptSha256: createHash('sha256').update(script).digest('hex'), criteriaCount: 1
      })], {cwd: root, env: {...process.env, CSWEET_QA_LOCAL_BROWSER: '1'}, timeout: 30000});
      const result = JSON.parse(await readFile(path.join(root, 'evidence/result.json')));
      assert.equal(result.scriptError, undefined);
      assert.equal(result.passed, mode === 'recovered');
      assert.equal(result.testImagePath, mode === 'legacy' ? undefined : fixture);
      assert.equal(JSON.parse(result.checks[1].evidence).width, mode === 'legacy' ? 0 : 1);
      if (mode === 'legacy' || mode === 'product-404') assert.ok(result.errors.some(e => /^HTTP 404: .*\/qa-card\.png$/.test(e)));
      else assert.deepEqual(result.errors, []);
      if (mode === 'legacy') assert.ok(result.checks.every(c => c.satisfied));
      if (mode === 'detector-missed') assert.equal(result.checks[1].satisfied, false);
    } finally {
      await rm(root, {recursive:true, force:true});
    }
  });
}
