'use strict';
// Readiness of this runtime only. Never load a project, use an external URL, or assert product behavior.
const { openBrowser } = require('./qa-local-browser.cjs');
const { once } = require('node:events');
const { randomUUID } = require('node:crypto');
const http = require('node:http');

async function check() {
  const nonce = randomUUID();
  const server = http.createServer((req, res) => {
    if (req.method !== 'GET' || req.url !== '/' + nonce) return res.writeHead(404).end();
    res.writeHead(200, { 'content-type': 'text/html', 'cache-control': 'no-store' });
    res.end('<html><title>' + nonce + '</title></html>');
  });
  let browser;
  try {
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    const url = 'http://127.0.0.1:' + server.address().port + '/' + nonce;
    browser = await openBrowser(process.argv[2] || undefined);
    const page = await browser.newPage();
    const response = await page.goto(url, { timeout: 5000 });
    if (response?.status() !== 200 || page.url() !== url || await page.title() !== nonce)
      throw Error('Could not verify Chromium loopback.');
  } finally {
    server.close();
    server.closeAllConnections();
    if (browser) await browser.close();
  }
}
check().catch(error => { console.error(error.message); process.exitCode = 1; });
