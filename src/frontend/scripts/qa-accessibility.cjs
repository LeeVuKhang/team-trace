const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const output =
  process.env.TEAMTRACE_QA_DIR ||
  path.resolve(__dirname, '../../../../artifacts/teamtrace-ui-accessibility');
const base = process.env.TEAMTRACE_BASE_URL || 'http://127.0.0.1:4300';
const report = { checks: [], layouts: [], contrast: [], screenshots: [], errors: [], requests: [] };
fs.mkdirSync(output, { recursive: true });

(async () => {
  const edge = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
  const browser = await chromium.launch({
    headless: true,
    executablePath: process.env.TEAMTRACE_BROWSER_PATH || (fs.existsSync(edge) ? edge : undefined),
  });
  const page = await browser.newPage({ viewport: { width: 1440, height: 960 } });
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
    await page.evaluate(() => document.fonts.ready);
  };
  const active = () =>
    page.evaluate(
      () =>
        document.activeElement.getAttribute('aria-label') ||
        document.activeElement.id ||
        document.activeElement.textContent.trim(),
    );
  const waitFocus = (selector) =>
    page.waitForFunction((value) => document.activeElement.matches(value), selector);
  const snap = async (name) => {
    await page.screenshot({
      path: path.join(output, name + '.png'),
      fullPage: true,
      animations: 'disabled',
    });
    report.screenshots.push(name + '.png');
  };
  try {
    await go('/w/product-team/settings/members');
    const stateBefore = await page.evaluate(() =>
      sessionStorage.getItem('teamtrace-sample-workspace-v3'),
    );
    const actions = page.getByRole('button', { name: 'Actions for Huu Loc', exact: true });
    await actions.focus();
    await page.keyboard.press('Enter');
    await waitFocus('.menu-panel button');
    assert.equal(await active(), 'Change role label');
    await page.keyboard.press('Tab');
    assert.equal(await active(), 'Remove member');
    await page.keyboard.press('Tab');
    assert.equal(await active(), 'Actions for Mai Nguyen');
    await page.waitForFunction(
      () =>
        document
          .querySelector('[aria-label="Actions for Huu Loc"]')
          .getAttribute('aria-expanded') === 'false',
    );
    await actions.click();
    await page.getByRole('searchbox', { name: 'Find a person' }).click();
    assert.equal(await active(), 'people-search');
    await actions.click();
    await page.keyboard.press('Escape');
    await waitFocus('[aria-label="Actions for Huu Loc"]');
    pass(
      'Menu opens with focus, Tab exits forward, outside clicks retain focus, Escape restores trigger',
    );

    await actions.click();
    await page.getByRole('button', { name: 'Change role label', exact: true }).click();
    const dialog = page.getByRole('dialog', { name: 'Change role label', exact: true });
    await dialog.waitFor();
    const descriptionId = await dialog.getAttribute('aria-describedby');
    assert.ok(descriptionId && (await page.locator('[id="' + descriptionId + '"]').innerText()));
    for (const key of ['Tab', 'Shift+Tab']) {
      for (let i = 0; i < 8; i++) {
        await page.keyboard.press(key);
        assert.ok(await page.evaluate(() => !!document.activeElement.closest('dialog')));
      }
    }
    await page.keyboard.press('Escape');
    await waitFocus('[aria-label="Actions for Huu Loc"]');
    await page.getByRole('button', { name: 'Invite people', exact: true }).focus();
    await page.keyboard.press('Enter');
    await waitFocus('#invite-email');
    await page.keyboard.press('Tab');
    await waitFocus('#invite-role');
    assert.ok(
      await page
        .locator('#invite-role')
        .evaluate((e) => parseFloat(getComputedStyle(e).outlineWidth) >= 3),
    );
    await page.keyboard.press('Escape');
    await page.waitForFunction(() => document.activeElement.textContent.trim() === 'Invite people');
    pass(
      'Dialogs expose descriptions, contain forward/backward Tab, and restore their initiating control',
    );

    await page.locator('.skip-link').focus();
    await page.keyboard.press('Enter');
    await waitFocus('#main');
    await page.getByRole('link', { name: 'Home', exact: true }).focus();
    await page.keyboard.press('Enter');
    await page.waitForURL('**/home');
    await waitFocus('#main');
    assert.equal(
      await page.getByRole('link', { name: 'Home', exact: true }).getAttribute('aria-current'),
      'page',
    );
    await page.getByRole('button', { name: 'Switch workspace', exact: true }).click();
    const bounds = await page.locator('.workspace-switcher .menu-panel').boundingBox();
    const sidebar = await page.locator('.sidebar').boundingBox();
    assert.ok(bounds.x >= sidebar.x && bounds.x + bounds.width <= sidebar.x + sidebar.width);
    await page.keyboard.press('Escape');
    pass(
      'Skip link and route changes focus content; active navigation is announced; workspace menu stays inside sidebar',
    );

    await go('/w/product-team/search');
    await page.getByRole('searchbox').fill('Sprint');
    assert.ok(await page.getByRole('searchbox').evaluate((e) => e === document.activeElement));
    pass('Search keeps focus while its query changes');

    for (const width of [320, 768]) {
      await page.setViewportSize({ width, height: 900 });
      await go('/w/product-team/settings/general');
      const trigger = page.getByRole('button', { name: 'Open navigation', exact: true });
      await trigger.focus();
      await page.keyboard.press('Enter');
      await waitFocus('.sidebar-close');
      assert.equal(await page.locator('.sidebar').getAttribute('aria-modal'), 'true');
      for (const key of ['Tab', 'Shift+Tab']) {
        for (let i = 0; i < 16; i++) {
          await page.keyboard.press(key);
          assert.ok(await page.evaluate(() => !!document.activeElement.closest('aside')));
        }
      }
      await page.getByRole('button', { name: 'Switch workspace', exact: true }).click();
      await page.keyboard.press('Escape');
      assert.ok(await page.locator('.layout').evaluate((e) => e.classList.contains('menu-open')));
      await page.keyboard.press('Escape');
      await waitFocus('.mobile-menu');
      await trigger.click();
      await page.getByRole('button', { name: 'Close navigation', exact: true }).first().click();
      await waitFocus('.mobile-menu');
      await trigger.click();
      await page.getByRole('link', { name: 'Meetings', exact: true }).click();
      await page.waitForURL('**/meetings');
      await waitFocus('#main');
      pass('Drawer focus, nested Escape, visible close button and navigation at ' + width + 'px');
    }
    await page.getByRole('button', { name: 'Open navigation', exact: true }).click();
    await page.setViewportSize({ width: 1440, height: 960 });
    await waitFocus('#main');
    assert.equal(
      await page.locator('.layout').evaluate((e) => e.classList.contains('menu-open')),
      false,
    );
    await page.getByRole('button', { name: 'Switch workspace', exact: true }).focus();
    await page.setViewportSize({ width: 375, height: 900 });
    await waitFocus('.mobile-menu');
    await page.emulateMedia({ reducedMotion: 'reduce' });
    assert.equal(
      await page.locator('.sidebar').evaluate((e) => getComputedStyle(e).transitionDuration),
      '0s',
    );
    pass('Breakpoint changes keep focus visible; reduced motion disables drawer transitions');

    const routes = [
      ['landing', '/'],
      ['login', '/login'],
      ['workspaces', '/workspaces'],
      ['home', '/w/product-team/home'],
      ['meetings', '/w/product-team/meetings'],
      ['meeting', '/w/product-team/meetings/sprint-12'],
      ['import', '/w/product-team/meetings/import'],
      ['transcript', '/w/product-team/meetings/sprint-12/transcript'],
      ['review-queue', '/w/product-team/review'],
      ['review', '/w/product-team/review/sprint-12'],
      [
        'outcome',
        '/w/product-team/review/sprint-12/' +
          JSON.parse(stateBefore).workspaces[0].meetings[0].tasks[0].id,
      ],
      ['confirmed', '/w/product-team/confirmed'],
      ['handoff', '/w/product-team/handoff/sprint-12'],
      ['history', '/w/product-team/history'],
      ['general', '/w/product-team/settings/general'],
      ['people', '/w/product-team/settings/members'],
      ['integrations', '/w/product-team/settings/integrations'],
      ['profile', '/account/profile'],
      ['preferences', '/account/notifications'],
      ['security', '/account/security'],
      ['search', '/w/product-team/search?q=Sprint'],
      ['notifications', '/w/product-team/notifications'],
      ['help', '/help'],
    ];
    for (const width of [320, 375, 768, 1024, 1440]) {
      await page.setViewportSize({ width, height: 960 });
      for (const [name, route] of routes) {
        await go(route);
        const layout = await page.evaluate(() => {
          const shown = (e) =>
            e.getClientRects().length &&
            getComputedStyle(e).visibility !== 'hidden' &&
            !e.closest('[inert]');
          const unnamed = [
            ...document.querySelectorAll('a[href],button,input:not([type=hidden]),textarea,select'),
          ]
            .filter(shown)
            .filter(
              (e) =>
                !(
                  e.getAttribute('aria-label') ||
                  e.getAttribute('aria-labelledby') ||
                  (e.labels && [...e.labels].map((l) => l.textContent).join(' ')) ||
                  e.textContent ||
                  e.getAttribute('title')
                )?.trim(),
            )
            .map((e) => e.outerHTML.slice(0, 180));
          return {
            scrollWidth: document.documentElement.scrollWidth,
            unnamed,
            primary: [...document.querySelectorAll('main .primary')].filter(shown).length,
          };
        });
        report.layouts.push({ name, width, ...layout });
        assert.ok(layout.scrollWidth <= width + 1, name + ' overflows at ' + width);
        assert.deepEqual(layout.unnamed, [], name + ' has unnamed controls');
        assert.ok(layout.primary <= 1, name + ' has competing primary actions');
        if (['home', 'people'].includes(name) && [375, 768, 1440].includes(width))
          await snap(name + '-' + width);
        if (name === 'outcome' && width === 375) await snap('outcome-375');
      }
      pass('23 routes: reflow, named controls, single primary action at ' + width + 'px');
    }
    const palette = await page.evaluate(() =>
      Object.fromEntries(
        ['muted', 'control-line', 'teal', 'canvas', 'surface', 'wash', 'tint'].map((key) => [
          key,
          getComputedStyle(document.documentElement)
            .getPropertyValue('--' + key)
            .trim(),
        ]),
      ),
    );
    const luminance = (hex) =>
      hex
        .replace('#', '')
        .match(/../g)
        .map((v) => parseInt(v, 16) / 255)
        .map((v) => (v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4))
        .reduce((sum, v, i) => sum + v * [0.2126, 0.7152, 0.0722][i], 0);
    const contrast = (a, b) =>
      (Math.max(luminance(a), luminance(b)) + 0.05) / (Math.min(luminance(a), luminance(b)) + 0.05);
    for (const background of ['canvas', 'surface', 'wash', 'tint']) {
      const ratio = contrast(palette.muted, palette[background]);
      report.contrast.push({ foreground: 'muted', background, ratio });
      assert.ok(ratio >= 4.5);
    }
    const borderRatio = contrast(palette['control-line'], palette.surface);
    report.contrast.push({ foreground: 'control-line', background: 'surface', ratio: borderRatio });
    assert.ok(borderRatio >= 3);
    pass('Muted text and input borders meet their contrast thresholds on the shared surfaces');
    const stateAfter = await page.evaluate(() =>
      sessionStorage.getItem('teamtrace-sample-workspace-v3'),
    );
    assert.equal(stateAfter, stateBefore);
    assert.deepEqual(report.errors, []);
    assert.deepEqual(report.requests, []);
    pass('UI checks leave sample data unchanged; no browser errors or data-submission requests');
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
