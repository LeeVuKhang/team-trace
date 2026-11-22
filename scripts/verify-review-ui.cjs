// Production frontend + real API/PostgreSQL/RabbitMQ/worker, with test-only OIDC/model fixtures.
const { chromium } = require("playwright/test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const base = process.env.REVIEW_BROWSER_ORIGIN || "http://localhost:18899";
const artifacts =
  process.env.REVIEW_BROWSER_ARTIFACTS || "/tmp/teamtrace-review-ui";
fs.mkdirSync(artifacts, { recursive: true });
async function fixtureReady() {
  for (let i = 0; i < 60; i++) {
    try {
      const r = await fetch(base + "/__fixture");
      if (r.ok) return await r.json();
    } catch {}
    await new Promise((r) => setTimeout(r, 1000));
  }
  throw new Error("Review browser harness did not become ready.");
}
(async () => {
  const fixture = await fixtureReady();
  const browser = await chromium.launch({
    executablePath:
      process.env.CHROME_BIN ||
      (fs.existsSync("/usr/bin/chromium")
        ? "/usr/bin/chromium"
        : chromium.executablePath()),
    headless: true,
    args: ["--no-sandbox"],
  });
  const context = await browser.newContext({
    viewport: { width: 1440, height: 1000 },
  });
  const page = await context.newPage();
  const errors = [];
  const consoleError = (message) => {
    if (
      message.type() === "error" &&
      !message.text().startsWith("Failed to load resource:") &&
      !message.text().includes("net::ERR_FAILED")
    )
      errors.push(message.text());
  };
  page.on("console", consoleError);
  page.on("pageerror", (e) => errors.push(e.message));
  const control = async (values) => {
    const r = await page.request.post(
      base + "/__control?" + new URLSearchParams(values),
    );
    assert.equal(r.status(), 204);
  };
  try {
    await page.goto(base + "/app/workspaces");
    await page
      .getByRole("button", { name: "Review integration", exact: true })
      .last()
      .click();
    const meetingTitle = `Review browser ${Date.now()}`;
    await page.getByLabel("Meeting title", { exact: true }).fill(meetingTitle);
    await page
      .getByRole("button", { name: "Create meeting", exact: true })
      .click();
    await page
      .getByRole("heading", { name: meetingTitle, exact: true })
      .waitFor();
    const vtt =
      "WEBVTT\n\n" +
      Array.from(
        { length: 201 },
        (_, i) =>
          `00:00.000 --> 00:01.000\n<v Speaker>Segment ${i + 1}: check fixtures &lt;img src=x onerror=window.__fixtureInjection=true&gt;\n\n`,
      ).join("");
    await page.getByLabel("VTT file").setInputFiles({
      name: "synthetic.vtt",
      mimeType: "text/vtt",
      buffer: Buffer.from(vtt),
    });
    await page
      .getByRole("button", { name: "Save transcript revision", exact: true })
      .click();
    await page
      .getByRole("button", { name: "Revision 1", exact: true })
      .waitFor();
    await page
      .getByRole("link", { name: "Open analysis and review", exact: true })
      .click();
    await page
      .getByRole("button", { name: "Request analysis", exact: true })
      .waitFor();
    const meetingUrl = page.url();
    const meetingId = new URL(meetingUrl).pathname.split("/").at(-1);
    const requestBodies = [];
    let lost = false,
      receivedRun;
    await page.route("**/analysis-runs", async (route) => {
      if (route.request().method() !== "POST") return route.continue();
      requestBodies.push(route.request().postDataJSON());
      if (!lost) {
        lost = true;
        const response = await route.fetch();
        receivedRun = (await response.json()).id;
        return route.abort("failed");
      }
      return route.continue();
    });
    await page
      .getByRole("button", { name: "Request analysis", exact: true })
      .click();
    await page
      .getByRole("button", { name: "Retry same analysis request", exact: true })
      .click();
    await page
      .getByRole("link", { name: "Synthetic follow-up", exact: true })
      .waitFor();
    assert.equal(new URL(page.url()).pathname.split("/").at(-1), receivedRun);
    assert.equal(requestBodies.length, 2);
    assert.deepEqual(requestBodies[0], requestBodies[1]);
    await page.unroute("**/analysis-runs");
    const runUrl = page.url();
    await page
      .getByRole("link", { name: "Synthetic follow-up", exact: true })
      .click();
    await page
      .getByRole("heading", { name: "Synthetic follow-up", exact: true })
      .waitFor();
    await page.waitForURL(/\/outcomes\/[0-9a-f-]+$/);
    const outcomeUrl = page.url();
    await page.getByRole("button", { name: /Content · segment 201/ }).click();
    await page
      .getByRole("heading", {
        name: "Exact evidence · segment 201",
        exact: true,
      })
      .waitFor();
    assert.equal(
      await page.locator("app-persisted-outcome-page img").count(),
      0,
    );
    assert.equal(
      await page.evaluate(() => window.__fixtureInjection),
      undefined,
    );
    await page.getByRole("button", { name: "Edit draft", exact: true }).click();
    await page
      .getByRole("button", { name: "Load more members", exact: true })
      .click();
    await page
      .getByRole("combobox", { name: "Assigned workspace member", exact: true })
      .selectOption(fixture.lateMember);
    await page
      .getByLabel("Reason for correction", { exact: true })
      .fill("Reviewer assigns Member 55; no due date inferred.");
    await page
      .getByRole("button", { name: "Save new revision", exact: true })
      .click();
    await page
      .getByText("Record refreshed from the server.", { exact: true })
      .waitFor();
    await page
      .getByText(/Assigned member:/)
      .filter({ hasText: "Member 55" })
      .waitFor();
    const tab = await context.newPage();
    tab.on("console", consoleError);
    tab.on("pageerror", (e) => errors.push(e.message));
    await page.getByRole("button", { name: "Edit draft", exact: true }).click();
    await page
      .getByLabel("Title", { exact: true })
      .fill("My retained browser edit");
    await page
      .getByLabel("Reason for correction", { exact: true })
      .fill("Keep this input on conflict.");
    await tab.goto(outcomeUrl);
    await tab.getByRole("button", { name: "Edit draft", exact: true }).click();
    await tab
      .getByLabel("Title", { exact: true })
      .fill("Concurrent browser edit");
    await tab
      .getByLabel("Reason for correction", { exact: true })
      .fill("Other tab correction.");
    await tab
      .getByRole("button", { name: "Save new revision", exact: true })
      .click();
    await tab
      .getByText("Record refreshed from the server.", { exact: true })
      .waitFor();
    await page
      .getByRole("button", { name: "Save new revision", exact: true })
      .click();
    await page
      .getByRole("heading", { name: "This record changed", exact: true })
      .waitFor();
    assert.equal(
      await page.getByLabel("Title", { exact: true }).inputValue(),
      "My retained browser edit",
    );
    await page
      .getByRole("button", {
        name: "Load current record for comparison",
        exact: true,
      })
      .click();
    await page
      .getByRole("heading", { name: "Current revision 3 · Draft", exact: true })
      .waitFor();
    await page
      .getByRole("button", { name: "Keep my text on revision 3", exact: true })
      .click();
    assert.equal(
      await page.getByLabel("Title", { exact: true }).inputValue(),
      "My retained browser edit",
    );
    await page
      .getByRole("button", { name: "Save new revision", exact: true })
      .click();
    await page
      .getByText("Record refreshed from the server.", { exact: true })
      .waitFor();
    await tab.close();
    const preview = page.getByRole("button", {
      name: "Preview confirmation",
      exact: true,
    });
    await preview.focus();
    await page.keyboard.press("Enter");
    const region = page.locator('[aria-labelledby="confirm-heading"]');
    await region.waitFor();
    assert.equal(
      await region.evaluate((el) => el === document.activeElement),
      true,
    );
    await page
      .getByRole("button", { name: "Cancel confirmation", exact: true })
      .click();
    assert.equal(
      await preview.evaluate((el) => el === document.activeElement),
      true,
    );
    await preview.click();
    await page
      .getByRole("button", { name: "Confirm revision 4", exact: true })
      .click();
    await page
      .getByText("Reviewed outcome · read-only.", { exact: false })
      .waitFor();
    await page.reload();
    await page
      .getByRole("heading", { name: "My retained browser edit", exact: true })
      .waitFor();
    await page.getByText(/OutcomeConfirmed by/).waitFor();
    // Real API/DB/broker/handoff worker; the provider is explicitly synthetic.
    const handoff = page.locator('app-handoff-panel');
    await handoff.getByLabel('Destination', { exact: true }).selectOption(fixture.connectionId);
    await handoff.getByRole('button', { name: 'Preview exact handoff', exact: true }).click();
    await handoff.getByText('Unassigned in Jira (explicitly allowed)', { exact: false }).waitFor();
    await handoff.getByRole('button', { name: 'Request Jira handoff', exact: true }).click();
    await handoff.getByText('Delivery Unknown', { exact: true }).waitFor();
    assert.equal(await handoff.getByRole('button', { name: 'Retry same delivery', exact: true }).count(), 0);
    await page.reload();
    await handoff.getByText('Delivery Unknown', { exact: true }).waitFor();
    await handoff.getByLabel('Candidate Jira issue key (optional)').fill('TEST-1');
    await handoff.getByRole('button', { name: 'Verify with Jira', exact: true }).click();
    await handoff.getByText('Delivery Succeeded', { exact: true }).waitFor();
    assert.equal(await handoff.getByRole('link', { name: 'Open verified Jira issue 10001' }).getAttribute('href'), 'https://fixture.atlassian.net/browse/TEST-1');
    await page.reload(); await handoff.getByText('Delivery Succeeded', { exact: true }).waitFor();
    assert.equal((await (await page.request.get(base + '/__fixture')).json()).handoffCreates, 1);
    const confirmedUrl = page.url();
    const apiOutcomePath = new URL(confirmedUrl).pathname.replace('/app/workspaces/', '/api/workspaces/');
    const stored = await (await page.request.get(base + apiOutcomePath)).json();
    const apiMeetingPath = apiOutcomePath.split('/outcomes/')[0];
    const meetingForHandoff = await (await page.request.get(base + apiMeetingPath)).json();
    const handoffCsrf = await (await page.request.get(base + '/api/auth/csrf')).json();
    const fixtureHeaders = { [handoffCsrf.headerName]: handoffCsrf.token };
    const failureDraftResponse = await page.request.post(base + apiMeetingPath + '/outcomes', { headers: fixtureHeaders, data: {
      transcriptRevisionId: stored.transcriptRevisionId, expectedMeetingVersion: meetingForHandoff.version, kind: 'Task', reason: 'Synthetic handoff failure fixture',
      content: { title: 'Handoff failure fixture', body: 'Synthetic provider retry and reconciliation.', proposedOwnerText: null, proposedDueText: null,
        ownerMemberId: stored.latestRevision.ownerMemberId, dueDate: null,
        evidence: stored.latestRevision.evidence.map(e => ({ segmentId: e.segmentId, purpose: e.purpose })) }
    } });
    assert.equal(failureDraftResponse.status(), 201); const failureDraft = await failureDraftResponse.json();
    assert.equal((await page.request.post(base + apiMeetingPath + '/outcomes/' + failureDraft.id + '/confirm', { headers: fixtureHeaders, data: {
      expectedVersion: failureDraft.version, expectedRevisionId: failureDraft.revisionId, expectedTranscriptRevisionId: stored.transcriptRevisionId
    } })).status(), 200);
    await control({ handoff: 'failed' });
    await page.goto(base + apiMeetingPath.replace('/api/workspaces/', '/app/workspaces/') + '/outcomes/' + failureDraft.id);
    await handoff.getByLabel('Destination', { exact: true }).selectOption(fixture.connectionId);
    await handoff.getByRole('button', { name: 'Preview exact handoff', exact: true }).click();
    await handoff.getByRole('button', { name: 'Request Jira handoff', exact: true }).click();
    await handoff.getByText('Delivery Failed', { exact: true }).waitFor();
    await handoff.getByLabel('Retry reason', { exact: true }).fill('Fixed synthetic provider configuration');
    await control({ handoff: 'unknown' });
    await handoff.getByRole('button', { name: 'Retry same delivery', exact: true }).click();
    await handoff.getByText('Delivery Unknown', { exact: true }).waitFor();
    for (const width of [320, 768, 1440]) {
      await page.setViewportSize({ width, height: 1000 });
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), true);
      await page.screenshot({ path: `${artifacts}/handoff-${width}.png`, fullPage: true });
    }
    await handoff.getByRole('button', { name: 'Verify with Jira', exact: true }).click();
    await handoff.getByText('Delivery Succeeded', { exact: true }).waitFor();
    assert.equal((await (await page.request.get(base + '/__fixture')).json()).handoffCreates, 3);
    await page.goto(confirmedUrl); await page.getByText(/OutcomeConfirmed by/).waitFor();
    await page
      .getByRole("button", { name: "View revision 1", exact: true })
      .click();
    await page
      .getByText("Historical snapshot, read-only.", { exact: false })
      .waitFor();
    await page.reload();
    await page
      .getByRole("heading", { name: "Synthetic follow-up", exact: true })
      .waitFor();
    assert.equal(
      await page
        .getByRole("button", { name: "Preview confirmation", exact: true })
        .count(),
      0,
    );
    await page
      .getByRole("button", { name: "View latest revision", exact: true })
      .click();
    await page
      .getByRole("heading", { name: "My retained browser edit", exact: true })
      .waitFor();
    for (const width of [320, 768, 1440]) {
      await page.setViewportSize({ width, height: 900 });
      assert.equal(
        await page.evaluate(
          () => document.documentElement.scrollWidth > innerWidth,
        ),
        false,
        `overflow ${width}`,
      );
      await page.screenshot({
        path: `${artifacts}/review-${width}.png`,
        fullPage: false,
      });
    }
    await page.goto(runUrl);
    await page
      .getByRole("link", { name: "Synthetic decision", exact: true })
      .click();
    await page
      .getByLabel("Reason for rejection", { exact: true })
      .fill("Decision is unsupported.");
    await page
      .getByRole("button", { name: "Reject revision 1", exact: true })
      .click();
    await page
      .getByText("Reviewed outcome · read-only.", { exact: false })
      .waitFor();
    await page.goto(runUrl);
    await control({ model: "unconfigured" });
    await page
      .getByRole("button", {
        name: "Regenerate as a new analysis",
        exact: true,
      })
      .click();
    await page
      .getByText("Analysis is unavailable until a model is configured.", {
        exact: false,
      })
      .waitFor();
    await page
      .getByRole("button", { name: "Discard pending request", exact: true })
      .click();
    await control({ model: "failed" });
    await page
      .getByRole("button", {
        name: "Regenerate as a new analysis",
        exact: true,
      })
      .click();
    await page.getByText("Analysis failed:", { exact: false }).waitFor();
    await control({ model: "empty" });
    await page
      .getByRole("button", {
        name: "Regenerate as a new analysis",
        exact: true,
      })
      .click();
    await page
      .getByText("No outcomes match this selection.", { exact: false })
      .waitFor();
    await control({ model: "valid" });
    await page.getByText("Add a manual draft", { exact: true }).click();
    await page
      .getByRole("combobox", { name: "Proposal kind", exact: true })
      .selectOption("Decision");
    await page
      .getByLabel("Title", { exact: true })
      .fill("Manual browser decision");
    await page
      .getByLabel("Body", { exact: true })
      .fill("A separate manual proposal.");
    await page
      .getByRole("checkbox", {
        name: "Content evidence segment 1",
        exact: true,
      })
      .check();
    await page
      .getByLabel("Reason for manual proposal", { exact: true })
      .fill("Reviewer supplements a missing decision.");
    await page
      .getByRole("button", { name: "Create manual draft", exact: true })
      .click();
    await page
      .getByRole("heading", { name: "Manual browser decision", exact: true })
      .waitFor();
    await page.waitForURL(/\/outcomes\/[0-9a-f-]+$/);
    const manualUrl = page.url();
    await control({ role: "Member" });
    await page.reload();
    await page
      .getByRole("button", { name: "Edit draft", exact: true })
      .waitFor();
    assert.equal(
      await page
        .getByRole("button", { name: "Edit draft", exact: true })
        .isEnabled(),
      true,
    );
    assert.equal(
      await page
        .getByRole("button", { name: "Preview confirmation", exact: true })
        .isEnabled(),
      false,
    );
    await control({ role: "Viewer" });
    await page.reload();
    await page
      .getByRole("heading", { name: "Manual browser decision", exact: true })
      .waitFor();
    assert.equal(
      await page
        .getByRole("button", { name: "Edit draft", exact: true })
        .isEnabled(),
      false,
    );
    await control({ role: "Owner" });
    await page.reload();
    await page
      .getByRole("button", { name: "Preview confirmation", exact: true })
      .click();
    await control({ role: "Viewer" });
    await page
      .getByRole("button", { name: "Confirm revision 1", exact: true })
      .click();
    await page
      .getByText("Your workspace permissions changed.", { exact: false })
      .waitFor();
    assert.equal(
      await page
        .getByRole("heading", { name: "Manual browser decision", exact: true })
        .count(),
      0,
    );
    await control({ role: "Owner" });
    await page
      .getByRole("button", { name: "Refresh access", exact: true })
      .click();
    await page
      .getByRole("heading", { name: "Manual browser decision", exact: true })
      .waitFor();
    await control({ import: meetingId });
    await page
      .getByRole("button", { name: "Preview confirmation", exact: true })
      .click();
    await page
      .getByRole("button", { name: "Confirm revision 1", exact: true })
      .click();
    await page
      .getByRole("heading", { name: "This record changed", exact: true })
      .waitFor();
    await page
      .getByRole("button", {
        name: "Load current record for comparison",
        exact: true,
      })
      .click();
    await page
      .getByRole("button", {
        name: "View current record and discard my edits",
        exact: true,
      })
      .click();
    await page.getByText("Outdated source.", { exact: false }).waitFor();
    assert.equal(
      await page
        .getByRole("button", { name: "Preview confirmation", exact: true })
        .isEnabled(),
      false,
    );
    await page
      .getByLabel("Reason for rejection", { exact: true })
      .fill("Older source proposal is closed.");
    await page
      .getByRole("button", { name: "Reject revision 1", exact: true })
      .click();
    await page
      .getByText("Reviewed outcome · read-only.", { exact: false })
      .waitFor();
    const createDecision = async (title, body) => {
      await page.goto(meetingUrl);
      await page.getByText("Add a manual draft", { exact: true }).click();
      await page.getByRole("combobox", { name: "Proposal kind", exact: true }).selectOption("Decision");
      await page.getByLabel("Title", { exact: true }).fill(title);
      await page.getByLabel("Body", { exact: true }).fill(body);
      await page.getByRole("checkbox", { name: "Content evidence segment 1", exact: true }).check();
      await page.getByLabel("Reason for manual proposal", { exact: true }).fill("Decision browser fixture.");
      await page.getByRole("button", { name: "Create manual draft", exact: true }).click();
      await page.getByRole("heading", { name: title, exact: true }).waitFor();
      await page.waitForURL(/\/outcomes\/[0-9a-f-]+$/);
      return page.url();
    };
    const earlierTitle = "Original browser decision";
    const earlierUrl = await createDecision(earlierTitle, "Keep this original decision and source.");
    await page.getByRole("button", { name: "Preview confirmation", exact: true }).click();
    await page.getByRole("button", { name: "Confirm revision 1", exact: true }).click();
    await page.getByText("Decision · Outcome Confirmed", { exact: true }).waitFor();

    const competingUrl = await createDecision("Competing browser decision", "A competing proposal.");
    const contender = await context.newPage();
    contender.on("console", consoleError);
    contender.on("pageerror", (e) => errors.push(e.message));
    await contender.goto(competingUrl);
    await contender.getByRole("button", { name: "Preview confirmation", exact: true }).click();
    const earlierId = new URL(earlierUrl).pathname.split("/").at(-1);
    await contender.getByRole("combobox", { name: "Effective decision to replace" }).selectOption(earlierId);

    const replacementTitle = "Replacement browser decision";
    const replacementUrl = await createDecision(replacementTitle, "Replace the earlier decision.");
    await page.getByRole("button", { name: "Preview confirmation", exact: true }).click();
    const target = page.getByRole("combobox", { name: "Effective decision to replace" });
    await target.selectOption(earlierId);
    await page.getByText("Confirmation will replace", { exact: false }).waitFor();
    const reviewTarget = page.getByRole("link", { name: "Review selected decision in a new tab" });
    assert.equal(new URL(await reviewTarget.getAttribute("href"), base).href, earlierUrl);
    await page.getByRole("button", { name: "Confirm replacement", exact: true }).click();
    const earlierLink = page.getByRole("link", { name: "Earlier decision", exact: true });
    await earlierLink.click();
    await page.waitForURL(earlierUrl);
    await contender.getByRole("button", { name: "Confirm replacement", exact: true }).click();
    await contender.getByText("This decision already has a confirmed replacement.", { exact: false }).waitFor();
    await contender.getByText("Selected replacement target:", { exact: false }).waitFor();
    await contender.getByText("Decision · Outcome Draft", { exact: true }).waitFor();
    await contender.close();
    await page.getByText("Superseded", { exact: true }).waitFor();
    await page.getByText("Keep this original decision and source.", { exact: true }).waitFor();
    await page.getByRole("button", { name: /Content · segment 1/ }).click();
    await page.getByRole("heading", { name: "Exact evidence · segment 1", exact: true }).waitFor();
    await page.getByRole("link", { name: "Replacement decision", exact: true }).click();
    await page.waitForURL(replacementUrl);
    await page.getByRole("heading", { name: replacementTitle, exact: true }).waitFor();
    await page.getByRole("link", { name: "Decision Ledger for this meeting", exact: true }).click();
    await page.waitForURL(/\/decisions\?meetingId=/);
    await page.getByRole("link", { name: replacementTitle, exact: true }).waitFor();
    assert.equal(await page.getByRole("link", { name: earlierTitle, exact: true }).count(), 0);

    await control({ role: "Viewer" });
    await page.reload();
    const status = page.getByRole("combobox", { name: "Decision status" });
    await status.selectOption("superseded");
    await page.getByRole("link", { name: earlierTitle, exact: true }).waitFor();
    assert.equal(await page.getByRole("link", { name: replacementTitle, exact: true }).count(), 0);
    await status.selectOption("all");
    await page.getByRole("link", { name: replacementTitle, exact: true }).waitFor();
    await page.getByRole("link", { name: earlierTitle, exact: true }).waitFor();
    for (const width of [320, 768, 1440]) {
      await page.setViewportSize({ width, height: 900 });
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
      await page.screenshot({ path: `${artifacts}/decision-ledger-${width}.png`, fullPage: true });
    }
    await page.getByRole("link", { name: earlierTitle, exact: true }).click();
    await page.waitForURL(earlierUrl);
    await page.getByRole("heading", { name: "Outcome history", exact: true }).waitFor();
    await page.getByRole("button", { name: "Open event snapshot", exact: true }).first().click();
    await page.getByText("Historical snapshot, read-only.", { exact: false }).waitFor();
    await control({ role: "Owner" });

    await createDecision("Archive browser draft", "Read-only after archive.");
    await control({ archive: meetingId });
    await page.reload();
    await page
      .getByText("Archived · history is read-only.", { exact: true })
      .waitFor();
    assert.equal(
      await page
        .getByRole("button", { name: "Edit draft", exact: true })
        .isEnabled(),
      false,
    );
    assert.equal(
      await page
        .getByRole("button", { name: "Preview confirmation", exact: true })
        .isEnabled(),
      false,
    );
    await page.goto(outcomeUrl);
    await page
      .getByText("Archived · history is read-only.", { exact: true })
      .waitFor();
    await page
      .getByRole("heading", { name: "My retained browser edit", exact: true })
      .waitFor();
    await page.goto(
      `${base}/app/workspaces/${fixture.forbidden}/meetings/${fixture.forbiddenMeeting}`,
    );
    await page
      .getByText("This record is unavailable in this workspace.", {
        exact: true,
      })
      .waitFor();
    assert.equal(
      await page
        .getByRole("heading", { name: "My retained browser edit", exact: true })
        .count(),
      0,
    );
    assert.equal(
      await page
        .getByRole("heading", { name: "Private fixture meeting", exact: true })
        .count(),
      0,
    );
    const csrf = await (await page.request.get(base + "/api/auth/csrf")).json();
    assert.equal(
      (
        await page.request.post(base + "/api/auth/logout", {
          headers: { [csrf.headerName]: csrf.token },
        })
      ).status(),
      204,
    );
    await page.goto(manualUrl);
    await page
      .getByRole("heading", { name: "Welcome back.", exact: true })
      .waitFor();
    assert.equal(
      new URL(page.url()).searchParams.get("returnUrl"),
      new URL(manualUrl).pathname,
    );
    assert.equal(
      await page
        .getByRole("heading", { name: "Manual browser decision", exact: true })
        .count(),
      0,
    );
    assert.deepEqual(errors, []);
    console.log(
      "PASS: production UI, synthetic OIDC/model/Jira with real API/PostgreSQL/RabbitMQ/analysis and handoff workers; exact handoff preview; Failed/retry; Unknown/reconcile/reload; three deliberate creates without duplicate delivery; lost-response requestKey retry; segment 201; member page 2; two-tab conflict; exact confirmation/rejection/history/reload; manual draft; Decision Ledger filters/replacement conflict/reload/evidence/history/Viewer; 503/Failed/empty; role/source changes; archive/isolation/logout; safe text; keyboard focus; 320/768/1440px.",
    );
  } catch (e) {
    for (const [index, failedPage] of context.pages().entries()) {
      await failedPage
        .screenshot({
          path: `${artifacts}/failure-${index}.png`,
          fullPage: false,
        })
        .catch(() => {});
      fs.writeFileSync(
        `${artifacts}/failure-${index}.html`,
        await failedPage.content().catch(() => ""),
      );
      console.error("Failed page:", failedPage.url());
    }
    throw e;
  } finally {
    await browser.close();
    if (process.env.REVIEW_BROWSER_KEEP_HARNESS !== "1")
      await fetch(base + "/__stop", { method: "POST" }).catch(() => {});
  }
})().catch((e) => {
  console.error(e);
  process.exitCode = 1;
});
