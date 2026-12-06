// Real Angular/API/PostgreSQL with the ReviewBrowserHarness's test-only OIDC and Graph.
const { chromium, expect } = require('playwright/test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const base = process.env.REVIEW_BROWSER_ORIGIN || 'http://localhost:18900';

async function ready() {
  for (let i = 0; i < 50; i++) {
    try {
      const response = await fetch(base + '/__fixture');
      if (response.ok) return await response.json();
    } catch {}
    await new Promise((resolve) => setTimeout(resolve, 400));
  }
  throw new Error('Outlook browser fixture did not start.');
}

(async () => {
  const fixture = await ready();
  assert.ok(fixture.outlookMeeting);
  const browser = await chromium.launch({
    executablePath: process.env.CHROME_BIN ||
      (fs.existsSync('/usr/bin/chromium') ? '/usr/bin/chromium' : chromium.executablePath()),
    headless: true,
    args: ['--no-sandbox'],
  });
  const page = await browser.newPage({ viewport: { width: 1440, height: 950 } });
  const external = [];
  const errors = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await page.route('**/*', async (route) => {
    if (new URL(route.request().url()).origin === base) return route.continue();
    external.push(route.request().url());
    return route.abort();
  });

  try {
    const workspace = base + '/app/workspaces/' + fixture.workspace;
    await page.goto(workspace + '/meetings');
    await page.getByRole('button', { name: 'Import from Outlook' }).click();
    await page.getByRole('link', { name: 'Open account panel' }).click();
    for (const capability of ['Read calendar events', 'Save Outlook email drafts', 'Create calendar follow-ups']) {
      const granted = page.getByRole('listitem').filter({ hasText: capability }).getByText('Granted', { exact: true });
      const authorization = page.waitForResponse((response) =>
        response.url().startsWith(base + '/api/auth/microsoft-graph/authorize?') && response.status() === 302);
      await page.getByRole('button', { name: 'Allow: ' + capability }).click();
      await authorization;
      await expect(granted).toBeVisible({ timeout: 15000 });
      await expect(page.getByText('Outlook permission saved.')).toBeVisible();
      await expect(page.getByText('outlook@example.test')).toBeVisible();
    }

    await page.goto(workspace + '/meetings');
    const importButton = page.getByRole('button', { name: 'Import from Outlook' });
    await importButton.click();
    await expect(page.getByRole('dialog', { name: 'Import from Outlook' })).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(importButton).toBeFocused();
    await importButton.click();
    const picker = page.getByRole('dialog', { name: 'Import from Outlook' });
    await picker.getByLabel('From', { exact: true }).fill('2026-12-01');
    await picker.getByLabel('Through', { exact: true }).fill('2026-12-14');
    await picker.getByRole('button', { name: 'Find events' }).click();
    await picker.getByRole('button', { name: /Calendar fixture/ }).click();
    await expect(picker.getByText(/Share these meeting details with Review integration/)).toBeVisible();
    await picker.getByRole('button', { name: 'Import meeting' }).click();
    await page.waitForURL(/\/meetings\/.+\/transcript$/);
    await expect(page.getByRole('heading', { name: 'Calendar fixture' })).toBeVisible();
    await expect(page.getByRole('link', { name: 'Open in Teams' })).toHaveAttribute('href', /^https:\/\/teams\.microsoft\.com\//);
    await expect(page.getByRole('heading', { name: /Add transcript/ })).toBeVisible();

    await page.goto(workspace + '/meetings/' + fixture.outlookMeeting);
    await page.getByRole('button', { name: 'Create Outlook email draft' }).click();
    let dialog = page.getByRole('dialog', { name: 'Export to Outlook' });
    await expect(dialog.getByText('Review integration → Drafts')).toBeVisible();
    await expect(dialog.getByLabel(/Recipients/)).toHaveValue('');
    await expect(dialog.getByLabel('Draft body')).toHaveValue(/Reviewed meeting results/);
    await dialog.getByLabel('Title').fill('Browser-edited subject');
    await dialog.getByRole('button', { name: 'Save draft' }).click();
    await expect(dialog.getByText('Saved to your Outlook Drafts.')).toBeVisible();
    await page.keyboard.press('Escape');

    await page.setViewportSize({ width: 390, height: 844 });
    await page.getByRole('button', { name: 'Create Outlook follow-up event' }).click();
    dialog = page.getByRole('dialog', { name: 'Export to Outlook' });
    await expect(dialog.getByText('Review integration → Calendar')).toBeVisible();
    await dialog.getByLabel('Start', { exact: true }).fill('2026-12-09T09:00');
    await dialog.getByLabel('End', { exact: true }).fill('2026-12-09T09:30');
    await expect(dialog.getByLabel('Time zone')).toHaveValue('UTC');
    assert.ok(await dialog.evaluate((element) => element.scrollWidth <= element.clientWidth + 1));
    await dialog.getByRole('button', { name: 'Create personal event' }).click();
    await expect(dialog.getByText('Added to your personal Outlook calendar.')).toBeVisible();

    const end = await ready();
    assert.equal(end.outlookWrites, 2);
    assert.deepEqual(external, []);
    assert.deepEqual(errors, []);
    console.log('Outlook browser verified: consent, private calendar, selected import, Teams link, edited draft and mobile follow-up.');
  } finally {
    await browser.close();
  }
})().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
