const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const output =
  process.env.TEAMTRACE_QA_DIR ||
  path.resolve(__dirname, '../../../../artifacts/teamtrace-workspaces');
const base = process.env.TEAMTRACE_BASE_URL || 'http://127.0.0.1:4300';
fs.mkdirSync(output, { recursive: true });
const report = {
  started: new Date().toISOString(),
  checks: [],
  layouts: [],
  screenshots: [],
  errors: [],
  requests: [],
};
(async () => {
  const edge = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
  const browser = await chromium.launch({
    executablePath: process.env.TEAMTRACE_BROWSER_PATH || (fs.existsSync(edge) ? edge : undefined),
    headless: true,
  });
  const context = await browser.newContext({
    viewport: { width: 1440, height: 1000 },
    permissions: ['clipboard-read', 'clipboard-write'],
  });
  const page = await context.newPage();
  page.on('pageerror', (error) => report.errors.push(error.message));
  page.on('request', (request) => {
    if (!['GET', 'HEAD'].includes(request.method()))
      report.requests.push({ method: request.method(), url: request.url() });
  });
  const pass = (name) => {
    report.checks.push(name);
    console.log('PASS', name);
  };
  const go = async (route) => {
    await page.goto(base + route);
    await page.locator('h1').first().waitFor();
    await page.evaluate(() => document.fonts.ready);
  };
  const state = () =>
    page.evaluate(() => JSON.parse(sessionStorage.getItem('teamtrace-sample-workspace-v3')));
  const snap = async (name) => {
    await page.screenshot({
      path: path.join(output, name + '.png'),
      fullPage: true,
      animations: 'disabled',
    });
    report.screenshots.push(name + '.png');
  };
  const prominent = async () =>
    (await page.locator('dialog[open]').count())
      ? page.locator('dialog[open] .primary, dialog[open] [data-variant="danger"]').count()
      : page.locator('main .primary').count();
  try {
    await go('/workspaces');
    assert.equal(await prominent(), 1);
    await page.getByRole('searchbox', { name: 'Find a workspace' }).fill('missing');
    await page.getByRole('heading', { name: 'No matching workspaces' }).waitFor();
    await page.getByRole('button', { name: 'Clear search', exact: true }).click();
    await page.getByRole('button', { name: 'Create workspace', exact: true }).click();
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Create workspace', exact: true })
      .click();
    await page.getByText('Enter a workspace name.', { exact: true }).waitFor();
    await page.getByLabel('Workspace name', { exact: true }).fill('Research team');
    await snap('create-workspace-desktop');
    assert.equal(await prominent(), 1);
    for (let i = 0; i < 8; i++) {
      await page.keyboard.press('Tab');
      assert.ok(await page.evaluate(() => !!document.activeElement.closest('dialog')));
    }
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Create workspace', exact: true })
      .click();
    await page.waitForURL('**/home');
    const other = new URL(page.url()).pathname.split('/')[2];
    assert.notEqual(other, 'product-team');
    assert.equal((await state()).workspaces.find((w) => w.id === other).meetings.length, 0);
    await page.reload();
    await page.getByRole('heading', { name: 'Research team', exact: true }).waitFor();
    await page.getByRole('button', { name: 'Switch workspace', exact: true }).click();
    await page.getByRole('link', { name: 'Product team', exact: true }).click();
    await page.waitForURL('**/w/product-team/home');
    pass('Create, validate, reload and switch workspace; modal keyboard focus stays inside');

    await go('/w/product-team/settings/general');
    await page.getByLabel('Workspace name', { exact: true }).fill('   ');
    await page.getByRole('button', { name: 'Save changes', exact: true }).click();
    await page.getByText('Enter a workspace name.', { exact: true }).waitFor();
    await page.getByRole('button', { name: 'Cancel', exact: true }).click();
    assert.equal(
      await page.getByLabel('Workspace name', { exact: true }).inputValue(),
      'Product team',
    );
    await page.getByLabel('Description', { exact: false }).fill('Evidence, reviewed together.');
    page.once('dialog', (dialog) => dialog.dismiss());
    await page.getByRole('link', { name: 'Home', exact: true }).click();
    assert.ok(page.url().endsWith('/settings/general'));
    await page.getByRole('button', { name: 'Save changes', exact: true }).click();
    await page.getByText('Workspace details saved.', { exact: true }).waitFor();
    await page.reload();
    assert.equal(
      await page.getByLabel('Description', { exact: false }).inputValue(),
      'Evidence, reviewed together.',
    );
    pass('Workspace settings: whitespace validation, cancel, unsaved navigation and reload');

    await go('/w/product-team/settings/members');
    await page.getByRole('button', { name: 'Invite people', exact: true }).click();
    await page.getByLabel('Email address', { exact: true }).fill('LOC@example.com');
    await page.getByRole('button', { name: 'Create sample invitation', exact: true }).click();
    await page
      .getByText('This person is already a member or has a pending invitation.', { exact: true })
      .waitFor();
    await page.getByLabel('Email address', { exact: true }).fill('guest@example.com');
    await page.getByLabel('Role label', { exact: true }).selectOption('Viewer');
    await page.getByRole('button', { name: 'Create sample invitation', exact: true }).click();
    await page.getByText('guest@example.com', { exact: true }).waitFor();
    assert.equal((await state()).workspaces[0].invitations.length, 1);
    await page
      .getByRole('button', { name: 'Cancel invitation for guest@example.com', exact: true })
      .click();
    assert.equal((await state()).workspaces[0].invitations.length, 0);
    await page.getByRole('button', { name: /^Members/ }).click();
    await page.getByRole('button', { name: 'Actions for Huu Loc', exact: true }).click();
    await page.getByRole('button', { name: 'Change role label', exact: true }).click();
    await page.getByLabel('Role label', { exact: true }).selectOption('Member');
    await page.getByRole('button', { name: 'Save role label', exact: true }).click();
    assert.equal((await state()).workspaces[0].members.find((m) => m.id === 'loc').role, 'Member');
    assert.equal(
      await page.evaluate(() => document.activeElement.getAttribute('aria-label')),
      'Actions for Huu Loc',
    );
    const historyCount = (await state()).workspaces[0].auditEvents.length;
    await page.getByRole('button', { name: 'Actions for An Pham', exact: true }).click();
    await page.getByRole('button', { name: 'Remove member', exact: true }).click();
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Keep member', exact: true })
      .click();
    assert.equal((await state()).workspaces[0].members.length, 4);
    await page.getByRole('button', { name: 'Actions for An Pham', exact: true }).click();
    await page.getByRole('button', { name: 'Remove member', exact: true }).click();
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Remove member', exact: true })
      .click();
    assert.equal((await state()).workspaces[0].members.length, 3);
    assert.equal((await state()).workspaces[0].auditEvents.length, historyCount);
    pass('People: duplicate invitations, cancellation, role labels, removal and focus restoration');

    await go('/w/product-team/settings/integrations');
    await page.getByRole('button', { name: 'Set up Jira preview', exact: false }).click();
    await page
      .getByLabel('Site address', { exact: true })
      .fill('https://user:password@example.com');
    await page.getByLabel('Project key', { exact: true }).fill('TEAM');
    await page.getByRole('button', { name: 'Save preview configuration', exact: true }).click();
    await page
      .getByText('Use an HTTPS address without credentials, query parameters, or fragments.', {
        exact: true,
      })
      .waitFor();
    await page.getByLabel('Site address', { exact: true }).fill('https://teamtrace.atlassian.net');
    await page.getByRole('button', { name: 'Save preview configuration', exact: true }).click();
    await page
      .getByText('Preview configuration saved. No connection was made.', { exact: true })
      .waitFor();
    await snap('jira-preview-desktop');
    await page.getByRole('button', { name: 'Remove preview configuration', exact: true }).click();
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Remove configuration', exact: true })
      .click();
    assert.equal((await state()).workspaces[0].integrations.length, 0);
    pass('Integration preview validates credentials and saves/removes locally without connecting');

    await go('/account/profile');
    await page.getByLabel('Display name', { exact: true }).fill('Khang Nguyen');
    await page.getByRole('button', { name: 'Save changes', exact: true }).click();
    await page.getByText('Profile saved across your sample workspaces.', { exact: true }).waitFor();
    assert.ok(
      (await state()).workspaces.every(
        (w) => w.members.find((m) => m.id === 'self').name === 'Khang Nguyen',
      ),
    );
    await go('/account/notifications');
    await page.getByRole('checkbox', { name: /Review and handoff activity/ }).uncheck();
    await page.getByRole('button', { name: 'Save preferences', exact: true }).click();
    const beforeNotificationCount = (await state()).workspaces[0].notifications.length;
    const task = (await state()).workspaces[0].meetings[0].tasks[0];
    await go('/w/product-team/review/sprint-12/' + task.id);
    await page.getByRole('button', { name: 'Confirm & continue', exact: true }).click();
    let product = (await state()).workspaces[0];
    assert.equal(product.records.find((r) => r.id === task.id).status, 'confirmed');
    assert.equal(product.notifications.length, beforeNotificationCount);
    const quote = product.records.find((r) => r.id === task.id).quote;
    assert.equal(quote, task.quote);
    await go('/w/product-team/handoff/sprint-12');
    await page.getByRole('button', { name: 'Review handoff', exact: true }).click();
    const summary = await page.locator('.summary-text').innerText();
    assert.ok(summary.includes(task.title));
    assert.ok(summary.includes(quote));
    await page.getByRole('button', { name: 'Copy handoff summary', exact: true }).click();
    await page
      .getByText('Summary copied. No tasks were sent to an external tool.', { exact: true })
      .waitFor();
    const clipboard = await page.evaluate(() => navigator.clipboard.readText());
    assert.equal(clipboard.replace(/\r\n/g, '\n'), summary.replace(/\r\n/g, '\n'));
    pass(
      'Profile changes, notification preferences and confirmed-only handoff with real clipboard',
    );

    await go('/w/product-team/notifications');
    await page.getByRole('button', { name: 'Mark all as read', exact: true }).click();
    assert.ok((await state()).workspaces[0].notifications.every((n) => n.read));
    await go('/w/product-team/search?q=Sprint');
    assert.ok(await page.getByRole('link', { name: 'Sprint 12 planning', exact: true }).count());
    await page.getByRole('link', { name: 'Sprint 12 planning', exact: true }).click();
    await page.waitForURL('**/meetings/sprint-12');
    await page.goBack();
    await page.getByRole('heading', { name: 'Find the context', exact: true }).waitFor();
    assert.ok(page.url().includes('q=Sprint'));
    await go('/w/' + other + '/search?q=Sprint');
    await page.getByRole('heading', { name: 'No matching results', exact: true }).waitFor();
    await go('/review/sprint-12');
    assert.ok(page.url().endsWith('/w/product-team/review/sprint-12'));
    await go('/w/not-a-workspace/home');
    await page.getByRole('heading', { name: 'Workspace not found', exact: true }).waitFor();
    pass('Read state, search isolation, browser Back, legacy deep links and invalid workspace');

    await go('/w/' + other + '/meetings/import');
    await page
      .locator('input[type=file]')
      .setInputFiles({
        name: 'qa-notes.vtt',
        mimeType: 'text/vtt',
        buffer: Buffer.from('WEBVTT\n\n00:00.000 --> 00:05.000\nResearch-only transcript fixture.'),
      });
    await page.getByRole('button', { name: /Preview transcript/ }).click();
    await page.waitForURL('**/import-preview/transcript');
    assert.ok(
      (await page.locator('main').innerText()).includes('Research-only transcript fixture.'),
    );
    await page.getByRole('button', { name: 'Switch workspace', exact: true }).click();
    await page.getByRole('link', { name: 'Product team', exact: true }).click();
    await page.getByRole('link', { name: 'Meetings', exact: true }).click();
    assert.equal(await page.getByText('qa-notes.vtt', { exact: true }).count(), 0);
    assert.ok(
      !(
        await page.evaluate(() => sessionStorage.getItem('teamtrace-sample-workspace-v3'))
      ).includes('Research-only transcript fixture.'),
    );
    pass('Imported transcript remains private to its workspace and is not persisted');

    const routes = [
      ['workspaces', '/workspaces'],
      ['home', '/w/product-team/home'],
      ['general', '/w/product-team/settings/general'],
      ['people', '/w/product-team/settings/members'],
      ['integrations', '/w/product-team/settings/integrations'],
      ['profile', '/account/profile'],
      ['preferences', '/account/notifications'],
      ['security', '/account/security'],
      ['notifications', '/w/product-team/notifications'],
      ['search', '/w/product-team/search?q=Sprint'],
      ['help', '/help'],
      ['meetings', '/w/product-team/meetings'],
      ['meeting', '/w/product-team/meetings/sprint-12'],
      ['review', '/w/product-team/review/sprint-12'],
      ['confirmed', '/w/product-team/confirmed'],
      ['history', '/w/product-team/history'],
      ['empty-home', '/w/' + other + '/home'],
      ['empty-meetings', '/w/' + other + '/meetings'],
    ];
    for (const width of [375, 768, 1024, 1440]) {
      await page.setViewportSize({ width, height: 1000 });
      for (const [name, route] of routes) {
        await go(route);
        const layout = await page.evaluate(() => {
          const displayed = (e) =>
            e.getClientRects().length &&
            getComputedStyle(e).visibility !== 'hidden' &&
            !e.closest('[inert]');
          const unnamed = [
            ...document.querySelectorAll('button,input:not([type=hidden]),select,textarea,a[href]'),
          ]
            .filter(displayed)
            .filter((e) => {
              const labels = e.labels ? [...e.labels].map((l) => l.innerText).join(' ') : '';
              return !(
                e.getAttribute('aria-label') ||
                e.getAttribute('aria-labelledby') ||
                labels ||
                e.innerText ||
                e.getAttribute('title') ||
                e.getAttribute('alt')
              )?.trim();
            })
            .map((e) => e.outerHTML.slice(0, 200));
          return {
            viewport: innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            unnamed,
            primary: document.querySelectorAll('main .primary').length,
          };
        });
        report.layouts.push({ name, width, ...layout });
        assert.ok(layout.scrollWidth <= width + 1, name + ' overflows at ' + width);
        assert.deepEqual(layout.unnamed, [], name + ' has unnamed controls');
        assert.ok(layout.primary <= 1, name + ' has competing primary actions');
        if (
          ['workspaces', 'people', 'general', 'profile', 'search', 'help'].includes(name) &&
          [375, 1440].includes(width)
        )
          await snap(name + '-' + width);
      }
      console.log('PASS layouts', width);
    }
    await page.setViewportSize({ width: 375, height: 850 });
    await go('/w/product-team/settings/members');
    assert.equal(
      await page.getByLabel('Settings section', { exact: true }).inputValue(),
      '/w/product-team/settings/members',
    );
    await page
      .getByLabel('Settings section', { exact: true })
      .selectOption('/w/product-team/settings/general');
    await page.getByRole('heading', { name: 'Workspace details', exact: true }).waitFor();
    await page.getByRole('button', { name: 'Open navigation', exact: true }).click();
    assert.equal(await page.locator('.shell').getAttribute('inert'), '');
    for (let i = 0; i < 18; i++) {
      await page.keyboard.press('Tab');
      assert.ok(await page.evaluate(() => !!document.activeElement.closest('aside')));
    }
    await page.keyboard.press('Escape');
    assert.equal(
      await page
        .getByRole('button', { name: 'Open navigation', exact: true })
        .getAttribute('aria-expanded'),
      'false',
    );
    await page.emulateMedia({ reducedMotion: 'reduce' });
    assert.equal(
      await page.locator('.sidebar').evaluate((e) => getComputedStyle(e).transitionDuration),
      '0s',
    );
    pass(
      '72 route/viewport checks; mobile settings selection, drawer focus trap and reduced motion',
    );
    assert.deepEqual(report.errors, []);
    assert.deepEqual(report.requests, []);
    pass('No browser runtime errors and no data-submission requests');
    report.passed = true;
  } catch (error) {
    report.passed = false;
    report.failure = error.stack;
    await snap('failure');
    console.error(error);
    process.exitCode = 1;
  } finally {
    report.finished = new Date().toISOString();
    fs.writeFileSync(path.join(output, 'verification.json'), JSON.stringify(report, null, 2));
    await browser.close();
  }
})().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
