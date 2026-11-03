// Run against the test-only IntakeBrowserHarness after building the production frontend.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
(async () => {
  const browser = await chromium.launch({ executablePath: process.env.CHROME_BIN || '/usr/bin/chromium', headless: true, args: ['--no-sandbox'] });
  try {
    const page = await browser.newPage();
    const errors = []; page.on('pageerror', e => errors.push(e.message));
    await page.goto('http://localhost:18899/app/workspaces');
    await page.getByRole('button', { name: 'Browser integration', exact: true }).last().click();
    const title = `Browser meeting ${Date.now()}`;
    await page.getByLabel('Meeting title').fill(title);
    await page.getByRole('button', { name: 'Create meeting', exact: true }).click();
    await page.getByRole('heading', { name: title }).waitFor();
    await page.getByLabel('VTT file').setInputFiles({ name: 'meeting.vtt', mimeType: 'text/vtt', buffer: Buffer.from('WEBVTT\n\n00:00.000 --> 00:01.000\n<v Khang>Browser source\n') });
    await page.getByRole('button', { name: 'Save transcript revision' }).click();
    await page.getByRole('button', { name: 'Revision 1', exact: true }).click();
    await page.getByText('Browser source', { exact: true }).waitFor();
    await page.reload();
    await page.getByRole('button', { name: 'Browser integration', exact: true }).last().click();
    await page.getByRole('button', { name: title, exact: true }).click();
    await page.getByRole('button', { name: 'Revision 1', exact: true }).click();
    await page.getByText('Browser source', { exact: true }).waitFor();
    for (const width of [320, 768, 1440]) { await page.setViewportSize({ width, height: 900 }); assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth), false, `overflow at ${width}`); }
    assert.deepEqual(errors, []);
    console.log('PASS: real API/PostgreSQL browser create/upload/read/reload; 320/768/1440px; no runtime errors.');
  } finally { await browser.close(); await fetch('http://localhost:18899/__stop', { method: 'POST' }); }
})().catch(e => { console.error(e); process.exitCode = 1; });
