const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const output =
  process.env.TEAMTRACE_QA_DIR ||
  path.resolve(__dirname, '../../../../artifacts/teamtrace-component-standardization/forms');
const base = process.env.TEAMTRACE_BASE_URL || 'http://127.0.0.1:4300';
const report = { checks: [], screenshots: [], errors: [], requests: [] };
fs.mkdirSync(output, { recursive: true });

(async () => {
  const edge = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
  const browser = await chromium.launch({
    headless: true,
    executablePath: process.env.TEAMTRACE_BROWSER_PATH || (fs.existsSync(edge) ? edge : undefined),
  });
  // A fresh context keeps preview edits separate from the user's browser session.
  const page = await browser.newPage({ viewport: { width: 375, height: 960 } });
  page.setDefaultTimeout(10000);
  page.on('pageerror', (error) => report.errors.push(error.message));
  page.on('request', (request) => {
    if (!['GET', 'HEAD'].includes(request.method())) report.requests.push(request.url());
  });
  const pass = (name) => {
    report.checks.push(name);
    console.log('PASS', name);
  };
  const go = async (route) => {
    await page.goto(base + route);
    await page.locator('h1').first().waitFor();
  };
  const snap = async (name) => {
    await page.evaluate(() => window.scrollTo({ top: 0, behavior: 'instant' }));
    await page.screenshot({
      path: path.join(output, name + '.png'),
      fullPage: true,
      animations: 'disabled',
    });
    report.screenshots.push(name + '.png');
  };
  const state = () =>
    page.evaluate(() => JSON.parse(sessionStorage.getItem('teamtrace-sample-workspace-v3')));
  const described = async () => {
    const missing = await page
      .locator('input[aria-describedby],textarea[aria-describedby]')
      .evaluateAll((controls) =>
        controls.flatMap((control) =>
          control
            .getAttribute('aria-describedby')
            .trim()
            .split(/\s+/)
            .filter((id) => id && !document.getElementById(id)),
        ),
      );
    assert.deepEqual(missing, []);
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1));
  };
  try {
    await go('/signup');
    await page.getByRole('button', { name: 'Create account', exact: true }).click();
    await page.waitForFunction(() => document.activeElement.matches('.auth-error-summary'));
    assert.equal(await page.locator('.auth-error-summary [role=alert] a').count(), 3);
    assert.equal(
      await page.getByLabel('Full name', { exact: true }).getAttribute('aria-describedby'),
      'auth-name-error',
    );
    await described();
    await snap('signup-errors-375');
    await page.getByLabel('Full name', { exact: true }).fill('Preview Tester');
    await page.getByLabel('Email address', { exact: true }).fill('preview@example.com');
    await page.getByLabel('Password', { exact: true }).fill('preview-only-123');
    await page.getByRole('button', { name: 'Show password', exact: true }).click();
    await page.waitForFunction(() => document.getElementById('auth-password').type === 'text');
    assert.equal(await page.getByLabel('Password', { exact: true }).getAttribute('type'), 'text');
    await page.getByRole('button', { name: 'Hide password', exact: true }).click();
    await page.getByRole('button', { name: 'Create account', exact: true }).click();
    await page.waitForURL('**/signup-ready');
    assert.ok((await page.locator('main').innerText()).includes('No account was created'));
    pass(
      'Signup labels, error descriptions, summary focus, password toggle and valid preview submit',
    );

    await go('/login');
    assert.equal(
      await page
        .locator('app-form-field .field-heading')
        .getByRole('link', { name: 'Forgot password?' })
        .count(),
      1,
    );
    await page.getByRole('link', { name: 'Forgot password?' }).click();
    await page.waitForURL('**/forgot-password');
    await page.getByRole('button', { name: 'Preview reset link', exact: true }).click();
    await page.waitForFunction(() => document.activeElement.id === 'auth-email');
    await described();
    await page.getByLabel('Email address', { exact: true }).fill('preview@example.com');
    await page.getByRole('button', { name: 'Preview reset link', exact: true }).click();
    await page.waitForURL('**/reset-ready');
    pass('Projected password action and single-field reset validation retain navigation and focus');

    await go('/w/product-team/review/sprint-12/s12-1');
    const before = (await state()).workspaces[0].meetings[0].tasks[0];
    await page.getByRole('button', { name: 'Edit draft', exact: true }).click();
    await page.getByLabel('Description', { exact: true }).fill('');
    await page.getByRole('button', { name: 'Save draft', exact: true }).click();
    await page
      .getByText('Add a clear description before saving this draft.', { exact: true })
      .waitFor();
    assert.equal(
      await page.locator('#outcome-edit-error [role=alert]').innerText(),
      'Add a clear description before saving this draft.',
    );
    assert.ok(
      await page
        .getByLabel('Description', { exact: true })
        .evaluate((e) => e === document.activeElement),
    );
    await described();
    await snap('draft-errors-375');
    await page
      .getByLabel('Description', { exact: true })
      .fill('Review the shared form presentation');
    await page.getByLabel('Owner', { exact: true }).fill('Preview Tester');
    await page.locator('#outcome-due').fill('2026-10-01');
    await page.getByRole('button', { name: 'Save draft', exact: true }).click();
    await page
      .getByRole('heading', { name: 'Review the shared form presentation', exact: true })
      .waitFor();
    const saved = (await state()).workspaces[0].meetings[0].tasks[0];
    assert.equal(saved.status, 'pending');
    assert.equal(saved.owner, 'Preview Tester');
    assert.equal(saved.due, '2026-10-01');
    assert.equal(saved.quote, before.quote);
    assert.deepEqual(saved.original, before.original);
    pass(
      'Projected task fields retain validation, focus, saved values and unchanged source evidence',
    );

    await go('/w/product-team/review/sprint-12/s12-summary');
    await page.getByRole('button', { name: 'Edit draft', exact: true }).click();
    await page.getByLabel('Description', { exact: true }).fill('Summary preview edit');
    await page.getByRole('button', { name: 'Save draft', exact: true }).click();
    await page.getByRole('heading', { name: 'Summary preview edit', exact: true }).waitFor();
    assert.equal((await state()).workspaces[0].meetings[0].summaryOutcome.status, 'pending');
    pass('Non-task editor retains hidden owner/date references and saves its draft');

    await go('/w/product-team/meetings/import');
    assert.equal(
      await page.getByRole('button', { name: 'Preview transcript', exact: true }).count(),
      0,
    );
    await page.getByLabel('Meeting transcript', { exact: true }).setInputFiles({
      name: 'wrong.pdf',
      mimeType: 'application/pdf',
      buffer: Buffer.from('unsupported'),
    });
    await page.getByText('Choose a supported file: TXT, VTT, or SRT.', { exact: true }).waitFor();
    await described();
    await page.getByLabel('Meeting transcript', { exact: true }).setInputFiles({
      name: 'preview.txt',
      mimeType: 'text/plain',
      buffer: Buffer.from('00:01 Preview Tester: A local presentation check.'),
    });
    await page.getByRole('button', { name: 'Preview transcript', exact: true }).click();
    await page.waitForURL('**/meetings/import-preview/transcript');
    assert.equal(
      await page.locator('pre').innerText(),
      '00:01 Preview Tester: A local presentation check.',
    );
    await page.getByRole('link', { name: 'Return to meeting', exact: true }).click();
    await page.getByRole('heading', { name: 'preview.txt', exact: true }).waitFor();
    pass(
      'File input remains labelled, announces errors, previews original text and retains header action',
    );

    await go('/w/product-team/review/sprint-12/s12-1');
    await page.getByRole('button', { name: 'Confirm & continue', exact: true }).click();
    await page.waitForURL('**/s12-summary');
    await go('/w/product-team/handoff/sprint-12');
    const boxes = page.getByRole('checkbox');
    for (const checkbox of await boxes.all()) await checkbox.uncheck();
    await page.getByRole('button', { name: 'Review handoff', exact: true }).click();
    await page
      .getByText('Select at least one confirmed task to continue.', { exact: true })
      .waitFor();
    assert.equal(
      await page.locator('app-feedback [role=status]').innerText(),
      'Select at least one confirmed task to continue.',
    );
    await boxes.first().check();
    await page.getByRole('button', { name: 'Review handoff', exact: true }).click();
    await page.getByRole('heading', { name: 'Review the handoff summary', exact: true }).waitFor();
    assert.ok(
      (await page.locator('pre').innerText()).includes('Review the shared form presentation'),
    );
    await snap('handoff-375');
    await page.getByRole('button', { name: 'Edit selection', exact: true }).click();
    await page.getByRole('heading', { name: 'Choose confirmed tasks', exact: true }).waitFor();
    pass(
      'Shared actions retain confirmation, handoff selection, summary preview and status feedback',
    );
    assert.deepEqual(report.errors, []);
    assert.deepEqual(report.requests, []);
    report.passed = true;
  } catch (error) {
    report.passed = false;
    report.failure = error.stack;
    console.error(error);
    await snap('failure');
    process.exitCode = 1;
  } finally {
    fs.writeFileSync(path.join(output, 'verification.json'), JSON.stringify(report, null, 2));
    await browser.close();
  }
})().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
