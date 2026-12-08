// Production frontend + real API/PostgreSQL/RabbitMQ/worker, with test-only OIDC/model fixtures.
const { chromium } = require("playwright/test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const base = process.env.REVIEW_BROWSER_ORIGIN || "http://localhost:18899";
const artifacts =
  process.env.REVIEW_BROWSER_ARTIFACTS || "/tmp/teamtrace-review-ui";
fs.mkdirSync(artifacts, { recursive: true });
async function checkActionContrast(page) {
  const failures = await page.locator(".tt-button:visible:not(:disabled)").evaluateAll(controls => {
    const luminance = color => color.match(/\d+/g).slice(0, 3).map(Number)
      .map(n => n / 255).map(v => v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4)
      .reduce((sum, v, i) => sum + v * [0.2126, 0.7152, 0.0722][i], 0);
    return controls.flatMap(control => {
      if (!control.textContent.trim()) return [];
      let background = "rgb(255, 255, 255)";
      for (let node = control; node; node = node.parentElement) {
        const color = getComputedStyle(node).backgroundColor;
        if (color.startsWith("rgb(")) { background = color; break; }
      }
      const values = [luminance(background), luminance(getComputedStyle(control).color)].sort((a,b) => b-a);
      const ratio = (values[0]+0.05)/(values[1]+0.05);
      return ratio < 4.5 ? [{label:control.textContent.trim(), ratio}] : [];
    });
  });
  assert.deepEqual(failures, [], "Action contrast at " + new URL(page.url()).pathname + ": " + JSON.stringify(failures));
}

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
    await page.goto(base + "/login?returnUrl=%2Fapp%2Fworkspaces");
    const continueLink = page.getByRole("link", {name: "Continue", exact: true});
    for (const hover of [false, true]) {
      if (hover) await continueLink.hover();
      await continueLink.waitFor();
      await checkActionContrast(page);
    }
    await page.screenshot({ path: `${artifacts}/signed-in-continue.png` });
    await continueLink.click();
    await page.getByRole("heading", { name: "Workspaces", exact: true }).waitFor();
    await page.getByRole("link", { name: "Review integration", exact: true }).waitFor();
    await checkActionContrast(page);
    await page.screenshot({ path: `${artifacts}/production-workspaces.png` });
    await page
      .getByRole("link", { name: "Review integration", exact: true })
      .click();
    await page.waitForURL(/\/workspaces\/[^/]+\/home$/);
    await page
      .getByRole("heading", { name: "No meetings awaiting review" })
      .or(page.getByRole("heading", { name: "Turn your first meeting into reviewed next steps" }))
      .waitFor();
    await page.getByRole("link", { name: "Review inbox", exact: true }).click();
    await page.getByRole("heading", { name: "Review inbox", exact: true }).waitFor();
    await page.getByRole("link", { name: "Meetings", exact: true }).click();
    await page.waitForURL(/\/workspaces\/[^/]+\/meetings$/);
    const meetingsUrl = page.url();
    await page.getByRole("link", { name: "Workspace settings", exact: true }).click();
    await page.getByRole("heading", { name: "General", exact: true }).waitFor();
    await page.getByRole("link", { name: "People", exact: true }).click();
    await page.getByRole("searchbox", { name: "Search by name" }).fill("Member 55");
    await page.getByRole("button", { name: "Search", exact: true }).click();
    await page.getByText("Member 55", { exact: true }).waitFor();
    await page.getByRole("link", { name: "Integrations", exact: true }).click();
    await page.getByRole("heading", { name: "Integrations", exact: true }).waitFor();
    await page.getByText("Project 10000 · fixture.atlassian.net", { exact: true }).waitFor();
    await page.getByRole("link", { name: "Manage Jira Cloud" }).click();
    await page.getByRole("heading", { name: "Default project", exact: true }).waitFor();
    await page.getByText("Connection details", { exact: true }).click();
    await page.getByRole("button", { name: "Disconnect project", exact: true }).click();
    await page.getByRole("dialog", { name: "Disconnect Jira project?" })
      .getByRole("button", { name: "Disconnect project", exact: true }).click();
    await page.getByRole("button", { name: "Set up Jira", exact: true }).click();
    const setupJira = page.getByRole("dialog", { name: "Connect a Jira project" });
    await setupJira.getByText("Project 10000", { exact: true }).waitFor();
    assert.equal(await setupJira.getByRole("combobox").count(), 0);
    await setupJira.getByRole("button", { name: "Connect project", exact: true }).click();
    await page.getByRole("heading", { name: "Default project", exact: true }).waitFor();
    await checkActionContrast(page);
    await page.screenshot({ path: `${artifacts}/jira-project-1440.png` });
    await page.getByRole("link", { name: "All integrations", exact: true }).click();
    await page.getByRole("heading", { name: "Integrations", exact: true }).waitFor();
    await page.getByText("Project 10000 · fixture.atlassian.net", { exact: true }).waitFor();
    await page.goto(meetingsUrl.replace(/\/meetings$/, "/settings/integrations"));
    await page.waitForURL(/\/workspaces\/[^/]+\/integrations$/);
    await page.getByRole("link", { name: "Manage Jira Cloud" }).waitFor();
    const hiddenTarget = await page.request.post(base + '/api/workspaces/' + fixture.workspace + '/integration-connections', {
      headers: { 'X-CSRF-Token': (await (await page.request.get(base + '/api/auth/csrf')).json()).token },
      data: { targetReference: 'private-fixture' },
    });
    assert.equal(hiddenTarget.status(), 503);
    await page.setViewportSize({ width: 375, height: 812 });
    const mobileNav = page.getByRole("button", { name: "Open navigation", exact: true });
    await mobileNav.click();
    await page.getByRole("button", { name: "Close navigation", exact: true }).first().waitFor();
    await page.keyboard.press("Escape");
    await mobileNav.waitFor();
    await page.waitForFunction(() => document.activeElement?.getAttribute("aria-label") === "Open navigation");
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
    await page.screenshot({ path: `${artifacts}/production-settings-375.png` });
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.goto(meetingsUrl);
    const meetingTitle = `Review browser ${Date.now()}`;
    await page.getByRole("button", { name: "Create meeting", exact: true }).click();
    await page.getByLabel("Meeting title", { exact: true }).fill(meetingTitle);
    await page
      .getByRole("dialog", { name: "Create meeting" })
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
    await page.getByRole("heading", { name: "Add transcript", exact: true }).waitFor();
    await control({ model: "unconfigured" });
    await page.getByLabel("VTT file").setInputFiles({
      name: "synthetic.vtt",
      mimeType: "text/vtt",
      buffer: Buffer.from(vtt),
    });
    await page
      .getByRole("button", { name: "Save transcript revision", exact: true })
      .click();
    const transcriptSegments = page.getByRole("list", { name: "Transcript segments" });
    await transcriptSegments.getByText(/Segment 1: check fixtures/).waitFor();
    await page.getByText("Analysis could not start.", { exact: false }).waitFor();
    const transcriptPages = page.getByRole("navigation", { name: "Transcript pages" });
    const showMore = page.getByRole("button", { name: "Show more", exact: true });
    assert.equal(await transcriptSegments.getByRole("listitem").count(), 5);
    assert.equal(await transcriptPages.count(), 0);
    await showMore.click();
    await transcriptSegments.getByText(/Segment 200: check fixtures/).waitFor();
    assert.equal(await transcriptSegments.getByRole("listitem").count(), 200);
    await transcriptPages.getByRole("button", { name: "Next", exact: true }).click();
    await transcriptSegments.getByText(/Segment 201: check fixtures/).waitFor();
    assert.equal(await transcriptSegments.getByRole("listitem").count(), 1);
    assert.equal(await transcriptPages.getByRole("button", { name: "Next", exact: true }).isDisabled(), true);
    await transcriptPages.getByRole("button", { name: "Previous", exact: true }).click();
    await transcriptSegments.getByText(/Segment 200: check fixtures/).waitFor();
    assert.equal(await transcriptSegments.getByRole("listitem").count(), 200);
    await control({ model: "valid" });
    await page.goto(meetingsUrl);
    const meetingSearch = page.getByRole("searchbox", { name: "Search meetings" });
    await meetingSearch.fill("%");
    await page.getByRole("heading", { name: "No matching meetings" }).waitFor();
    await meetingSearch.fill(meetingTitle.toLowerCase());
    await page.getByRole("link", { name: meetingTitle, exact: true }).waitFor();
    await page.setViewportSize({ width: 375, height: 812 });
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
    await mobileNav.click();
    await page.getByRole("link", { name: /Account settings/ }).click();
    const account = page.getByRole("dialog", { name: "Your account" });
    await account.getByRole("button", { name: "Security", exact: true }).click();
    await account.getByText("Active in this browser").waitFor();
    await account.getByRole("button", { name: "Close dialog" }).click();
    await page.waitForFunction(() => document.activeElement?.getAttribute("aria-label") === "Open navigation");
    assert.equal(await meetingSearch.inputValue(), meetingTitle.toLowerCase());
    await checkActionContrast(page);
    await page.screenshot({ path: `${artifacts}/meetings-375.png` });
    await page.getByRole("link", {name: meetingTitle, exact: true}).click();
    await page.getByRole("navigation", {name:"Meeting navigation"}).getByRole("link", {name:"Meetings",exact:true}).click();
    await meetingSearch.waitFor();
    assert.equal(await meetingSearch.inputValue(), meetingTitle.toLowerCase());
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.getByRole("link", { name: "History", exact: true }).click();
    await page.getByRole("button", { name: "Reviews", exact: true }).click();
    await page.getByRole("heading", { name: "No matching activity", exact: true }).waitFor();
    await page.getByRole("button", { name: "Meetings", exact: true }).click();
    await page.getByRole("heading", { name: "Transcript imported", exact: true }).waitFor();
    const historyTranscript = page.getByRole("link", { name: "View transcript", exact: true }).first();
    assert.match(await historyTranscript.getAttribute("href"), /\/transcript\?revision=[0-9a-f-]+$/);
    await page.setViewportSize({ width: 375, height: 812 });
    const mobileHistoryFilter = page.getByRole("combobox", { name: "Activity type" });
    assert.equal(await mobileHistoryFilter.inputValue(), "meetings");
    await mobileHistoryFilter.selectOption("review");
    await page.getByRole("heading", { name: "No matching activity", exact: true }).waitFor();
    await mobileHistoryFilter.selectOption("meetings");
    await page.getByRole("heading", { name: "Transcript imported", exact: true }).waitFor();
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
    await checkActionContrast(page);
    await page.screenshot({ path: `${artifacts}/history-375.png` });
    await page.setViewportSize({ width: 1440, height: 1000 });
    await historyTranscript.click();
    await page.waitForURL(/\/transcript\?revision=[0-9a-f-]+$/);
    await transcriptSegments.getByText(/Segment 1: check fixtures/).waitFor();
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
    const meetingApiPath = new URL(runUrl).pathname
      .replace("/app/workspaces/", "/api/workspaces/")
      .split("/runs/")[0];
    const lists = [
      { endpoint: "outcomes", label: "Analysis outcomes", paging: "More matching outcomes" },
      { endpoint: "activity", label: "Meeting activity", paging: "Older history" },
    ];
    for (const list of lists) {
      list.match = (url) => url.pathname === meetingApiPath + "/" + list.endpoint &&
        (list.endpoint === "activity" || url.searchParams.has("analysisRunId"));
      await page.route(list.match, async (route) => {
        const url = new URL(route.request().url());
        const next = url.searchParams.has("cursor");
        url.searchParams.delete("cursor");
        const response = await route.fetch({ url: url.toString() });
        const result = await response.json();
        await route.fulfill({
          response,
          json: {
            items: Array.from({ length: next ? 2 : 12 }, (_, i) => ({
              ...result.items[0],
              id: (next ? "additional-" : "initial-") + i,
            })),
            nextCursor: next ? null : "fixture-next",
          },
        });
      });
    }
    await page.goto(runUrl);
    for (const { label, paging } of lists) {
      const list = page.getByRole("list", { name: label, exact: true });
      const panel = list.locator("..");
      const expand = panel.getByRole("button", { name: "Show more", exact: true });
      await expand.waitFor();
      assert.equal(await list.getByRole("listitem").count(), 3);
      assert.equal(await panel.getByRole("button", { name: paging, exact: true }).count(), 0);
      await expand.click();
      await panel.getByRole("button", { name: "Show less", exact: true }).waitFor();
      assert.equal(await list.getByRole("listitem").count(), 12);
      assert.ok(await list.evaluate((element) => element.scrollHeight > element.clientHeight));
      await page.setViewportSize({ width: 375, height: 812 });
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
      await page.setViewportSize({ width: 1440, height: 1000 });
      await panel.getByRole("button", { name: paging, exact: true }).click();
      await list.getByRole("listitem").nth(13).waitFor();
      await panel.getByRole("button", { name: "Show less", exact: true }).click();
      await expand.waitFor();
      assert.equal(await list.getByRole("listitem").count(), 3);
    }
    for (const list of lists) await page.unroute(list.match);
    await page.goto(runUrl);
    await page
      .getByRole("link", { name: "Synthetic follow-up", exact: true })
      .click();
    await page
      .getByRole("heading", { name: "Synthetic follow-up", exact: true })
      .waitFor();
    await page.waitForURL(/\/outcomes\/[0-9a-f-]+$/);
    const outcomeUrl = page.url();
    await page.getByRole("link", { name: "Analysis results", exact: true }).click();
    await page.waitForURL(runUrl);
    await page.getByRole("link", { name: "Synthetic follow-up", exact: true }).waitFor();
    const inboxUrl = meetingsUrl.replace(/\/meetings$/, "/review");
    await page.goto(inboxUrl);
    const queueRow = page.getByRole("link", { name: new RegExp(meetingTitle) });
    await queueRow.waitFor();
    await checkActionContrast(page);
    await page.screenshot({path: `${artifacts}/review-inbox.png`});
    await queueRow.click();
    await page.waitForURL(runUrl);
    await page.getByRole("link", { name: "Synthetic follow-up", exact: true }).waitFor();
    await page.goto(meetingsUrl.replace(/\/meetings$/, "/home"));
    await page.getByRole("heading", { name: meetingTitle, exact: true }).waitFor();
    await page.getByRole("complementary",{name:"Next draft"}).waitFor();
    await checkActionContrast(page);
    await page.screenshot({path: `${artifacts}/workspace-home.png`});
    await page.setViewportSize({width: 375, height: 812});
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    await page.screenshot({path: `${artifacts}/workspace-home-375.png`});
    await page.setViewportSize({width: 1440, height: 1000});
    const profile = page.getByRole("link", { name: /Account settings/ });
    await profile.click();
    await account.waitFor();
    await checkActionContrast(page);
    await page.screenshot({path: `${artifacts}/account-panel.png`});
    await page.keyboard.press("Escape");
    assert.equal(await profile.evaluate(el => el === document.activeElement), true);
    const evidenceApi = outcomeUrl.replace("/app/workspaces/", "/api/workspaces/");
    await page.route(evidenceApi, async (route) => {
      const response = await route.fetch();
      const outcome = await response.json();
      const excerpt = outcome.latestRevision.evidence[0];
      outcome.latestRevision.evidence = Array.from({ length: 12 }, (_, index) => ({
        ...excerpt,
        segmentId: String(index),
        content: "Long transcript excerpt for checking the evidence layout. ".repeat(18),
      }));
      await route.fulfill({ response, json: outcome });
    });
    await page.goto(outcomeUrl);
    const moreEvidence = page.getByRole("button", { name: "Show more", exact: true });
    await moreEvidence.waitFor();
    const excerpts = page.getByRole("region", { name: "Evidence excerpts", exact: true });
    const reviewGap = () => page.locator(".outcome-layout").evaluate((layout) =>
      layout.querySelector(".outcome-review").getBoundingClientRect().top -
      layout.querySelector(".outcome-content").getBoundingClientRect().bottom,
    );
    assert.equal(await excerpts.getByRole("listitem").count(), 3);
    await moreEvidence.click();
    assert.equal(await excerpts.getByRole("listitem").count(), 12);
    assert.ok(await excerpts.evaluate((area) => area.scrollHeight > area.clientHeight));
    assert.ok(await reviewGap() <= 24, "Expanded evidence must not push down the review controls");
    await page.setViewportSize({ width: 375, height: 812 });
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    await page.getByRole("button", { name: "Show less", exact: true }).click();
    await moreEvidence.waitFor();
    assert.equal(await excerpts.getByRole("listitem").count(), 3);
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.unroute(evidenceApi);
    await page.goto(outcomeUrl);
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
    await checkActionContrast(page);
    await page.getByRole("link", { name: "View segment in transcript" }).click();
    await page.waitForFunction(() => document.activeElement?.textContent?.trim() === "Selected evidence · segment 201");
    assert.equal(await transcriptSegments.locator(".selected-cue").count(), 1);
    assert.equal(await showMore.count(), 0);
    const firstPageEvidence = new URL(page.url());
    firstPageEvidence.searchParams.set("segment", "6");
    await page.goto(firstPageEvidence.toString());
    await page.waitForFunction(() => document.activeElement?.textContent?.trim() === "Selected evidence · segment 6");
    await page.goBack();
    await page.waitForFunction(() => document.activeElement?.textContent?.trim() === "Selected evidence · segment 201");
    await checkActionContrast(page);
    await page.goBack();
    await page.getByRole("button", { name: "Edit draft", exact: true }).click();
    const evidencePicker = page.getByRole("region", { name: "Transcript segments for evidence" });
    const searchTranscript = page.getByRole("searchbox", { name: "Search transcript" });
    await searchTranscript.fill("Segment 201:");
    await searchTranscript.press("Enter");
    const segment201 = evidencePicker.getByRole("checkbox", { name: "Content evidence segment 201", exact: true });
    await segment201.waitFor();
    assert.equal(await segment201.isChecked(), true);
    assert.equal(await evidencePicker.locator("article").count(), 1);
    await page.getByRole("button", { name: "Clear search", exact: true }).click();
    await evidencePicker.getByRole("checkbox", { name: "Content evidence segment 200", exact: true }).waitFor();
    assert.equal(await evidencePicker.evaluate((element) => element.scrollHeight > element.clientHeight), true);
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
      .getByRole("region", { name: "Task details" })
      .getByText("Member 55", { exact: true })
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
    const confirmationDialog = page.getByRole("dialog", { name: "Confirm revision 4" });
    const cancelConfirmation = confirmationDialog.getByRole("button", { name: "Cancel confirmation", exact: true });
    await confirmationDialog.waitFor();
    assert.equal(
      await cancelConfirmation.evaluate((el) => el === document.activeElement),
      true,
    );
    await page.keyboard.press("Escape");
    await confirmationDialog.waitFor({ state: "hidden" });
    assert.equal(
      await preview.evaluate((el) => el === document.activeElement),
      true,
    );
    await page.setViewportSize({ width: 375, height: 812 });
    await preview.click();
    await confirmationDialog.waitFor();
    assert.equal(await confirmationDialog.evaluate((dialog) => dialog.getBoundingClientRect().width < innerWidth), true);
    const confirmOnMobile = confirmationDialog.getByRole("button", { name: "Confirm revision 4", exact: true });
    assert.equal((await cancelConfirmation.boundingBox()).width, (await confirmOnMobile.boundingBox()).width);
    await page.screenshot({ path: `${artifacts}/confirmation-375.png` });
    await cancelConfirmation.click();
    await confirmationDialog.waitFor({ state: "hidden" });
    await page.setViewportSize({ width: 1440, height: 1000 });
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
    await page.getByText(/Outcome confirmed by/).waitFor();
    // Real API/DB/broker/handoff worker; the provider is explicitly synthetic.
    const handoff = page.locator('app-handoff-panel');
    await handoff.getByText("Project 10000", { exact: true }).waitFor();
    assert.equal(await handoff.getByRole("combobox").count(), 0);
    await handoff.getByRole('button', { name: 'Preview Jira issue', exact: true }).click();
    await handoff.getByText('Jira assignee: Unassigned', { exact: true }).waitFor();
    await handoff.getByRole('button', { name: 'Send to Jira', exact: true }).click();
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
    await handoff.getByRole('button', { name: 'Preview Jira issue', exact: true }).click();
    await handoff.getByRole('button', { name: 'Send to Jira', exact: true }).click();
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
    await page.goto(confirmedUrl); await page.getByText(/Outcome confirmed by/).waitFor();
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
    await page.getByText("Reject draft", { exact: true }).click();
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
        name: "Run analysis again",
        exact: true,
      })
      .click();
    await page
      .getByText("Analysis is temporarily unavailable.", {
        exact: false,
      })
      .waitFor();
    await page
      .getByRole("button", { name: "Discard pending request", exact: true })
      .click();
    await control({ model: "failed" });
    await page
      .getByRole("button", {
        name: "Run analysis again",
        exact: true,
      })
      .click();
    await page.getByText("Analysis failed:", { exact: false }).waitFor();
    await control({ model: "empty" });
    await page
      .getByRole("button", {
        name: "Run analysis again",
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
    assert.equal(
      await page.getByRole("link", { name: "Meeting review", exact: true }).getAttribute("href"),
      new URL(manualUrl).pathname.replace(/\/outcomes\/[^/]+$/, ""),
    );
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
    await page.getByText("Reject draft", { exact: true }).click();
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
    await page.getByText("Effective", { exact: true }).waitFor();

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
    await contender.getByText("Draft", { exact: true }).waitFor();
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
    await page.getByRole("button", { name: "Replaced", exact: true }).click();
    await page.getByRole("link", { name: earlierTitle, exact: true }).waitFor();
    assert.equal(await page.getByRole("link", { name: replacementTitle, exact: true }).count(), 0);
    await page.getByRole("button", { name: "All", exact: true }).click();
    await page.getByRole("link", { name: replacementTitle, exact: true }).waitFor();
    await page.getByRole("link", { name: earlierTitle, exact: true }).waitFor();
    const decisionSearch = page.getByRole("searchbox", { name: "Search decisions or meetings" });
    await decisionSearch.fill(replacementTitle.toLowerCase());
    await page.getByRole("link", { name: replacementTitle, exact: true }).waitFor();
    assert.equal(await page.getByRole("link", { name: earlierTitle, exact: true }).count(), 0);
    await decisionSearch.fill("");
    await page.getByRole("link", { name: earlierTitle, exact: true }).waitFor();
    for (const width of [320, 768, 1440]) {
      await page.setViewportSize({ width, height: 900 });
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
      await checkActionContrast(page);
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
    const inboxApi = base + "/api/workspaces/" + fixture.workspace + "/review-inbox";
    const archivedQueue = await (await page.request.get(inboxApi)).json();
    assert.ok(!archivedQueue.items.some(item => item.meetingId === meetingId));
    const deniedQueue = await page.request.get(base + "/api/workspaces/" + fixture.forbidden + "/review-inbox");
    assert.ok([403, 404].includes(deniedQueue.status()));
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
      .getByText("Workspace unavailable", {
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
    await page.goto(meetingsUrl);
    await page.getByRole("button", { name: "Create meeting", exact: true }).click();
    await page.getByLabel("Meeting title", { exact: true }).fill("Transcript revision fixture");
    await page.getByRole("dialog", { name: "Create meeting" }).getByRole("button", { name: "Create meeting", exact: true }).click();
    await page.getByRole("heading", { name: "Add transcript", exact: true }).waitFor();
    const upload = (name, content) => page.getByLabel("VTT file", { exact: true }).setInputFiles({
      name,
      mimeType: "text/vtt",
      buffer: Buffer.from(`WEBVTT\n\n00:00.000 --> 00:02.000\n${content}\n`),
    });
    await control({ model: "chunked" });
    const padding = Array.from({ length: 80 }, (_, i) =>
      `\n\n00:00.000 --> 00:02.000\nCue ${i + 2}: This is synthetic context for transcript chunk browser verification.`
    ).join("");
    await upload("original.vtt", "Original transcript" + padding);
    await page.getByRole("button", { name: "Save transcript revision", exact: true }).click();
    await page.waitForURL(/\/runs\/[0-9a-f-]+$/);
    const transcriptProgress = page.getByRole("progressbar", { name: "Transcript processing" });
    await page.getByText(/Transcript processing · [1-9]\d?%/).waitFor();
    const percent = Number(await transcriptProgress.getAttribute("value"));
    assert.ok(percent > 0 && percent < 100);
    assert.equal(await transcriptProgress.getAttribute("max"), "100");
    await page.getByText("Unreconciled preview", { exact: true }).click();
    await page.getByText("Synthetic chunk evidence", { exact: true }).waitFor();
    assert.equal(await page.getByRole("link", { name: "Synthetic chunk evidence" }).count(), 0);
    await page.setViewportSize({ width: 375, height: 812 });
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
    await page.screenshot({ path: `${artifacts}/analysis-progress-375.png` });
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.screenshot({ path: `${artifacts}/analysis-progress-1440.png` });
    await control({ model: "valid" });
    await page.getByRole("link", { name: "Reconciled chunks", exact: true }).waitFor();
    assert.equal(await page.getByText("Unreconciled preview", { exact: true }).count(), 0);
    await page.getByRole("link", { name: "Transcript", exact: true }).first().click();
    await page.getByRole("button", { name: "Replace transcript", exact: true }).click();
    await upload("replacement.vtt", "Updated transcript");
    const replace = page.getByRole("dialog", { name: "Replace transcript" }).getByRole("button", { name: "Replace transcript", exact: true });
    assert.equal(await replace.isEnabled(), false);
    await page.getByLabel("Reason for replacing the transcript").fill("Correct the meeting record");
    await replace.click();
    await page.waitForURL(/\/runs\/[0-9a-f-]+$/);
    await page.getByRole("link", { name: "Transcript", exact: true }).first().click();
    await transcriptSegments.getByText("Updated transcript", { exact: true }).waitFor();
    assert.equal(await transcriptSegments.getByRole("listitem").count(), 1);
    assert.equal(await showMore.count(), 0);
    assert.equal(await transcriptPages.count(), 0);
    await page.getByText("Original VTT", { exact: true }).click();
    const originalVtt = page.locator(".raw-transcript pre");
    await originalVtt.waitFor();
    assert.match(await originalVtt.textContent(), /^WEBVTT/);
    await page.getByText("Transcript revisions", { exact: true }).click();
    await page.getByRole("button", { name: "Revision 1", exact: true }).click();
    await transcriptSegments.getByText("Original transcript", { exact: true }).waitFor();
    await page.waitForURL(/\/transcript\?revision=[0-9a-f-]+$/);
    await page.reload();
    await transcriptSegments.getByText("Original transcript", { exact: true }).waitFor();
    await page.getByText("Earlier revision", { exact: true }).waitFor();
    await page.getByText("Meeting actions", { exact: true }).click();
    await page.getByRole("button", { name: "Archive meeting", exact: true }).click();
    await page.getByRole("dialog", { name: "Archive this meeting?" }).getByRole("button", { name: "Archive meeting", exact: true }).click();
    await page.getByText("This meeting is archived.", { exact: false }).waitFor();
    assert.equal(await page.getByRole("button", { name: "Replace transcript", exact: true }).count(), 0);
    await page.goto(meetingsUrl);
    await page.getByRole("button", { name: "Archived", exact: true }).click();
    await page.getByRole("link", { name: "Transcript revision fixture", exact: true }).waitFor();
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
      .getByRole("heading", { name: "Sign in", exact: true })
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
      "PASS: production UI, synthetic OIDC/model/Jira with real API/PostgreSQL/RabbitMQ/analysis and handoff workers; exact handoff preview; Failed/retry; Unknown/reconcile/reload; three deliberate creates without duplicate delivery; lost-response requestKey retry; upload job, chunk progress and unreconciled preview; segment 201; member page 2; two-tab conflict; exact confirmation/rejection/history/reload; manual draft; Decision Ledger filters/replacement conflict/reload/evidence/history/Viewer; 503/Failed/empty; role/source changes; archive/isolation/logout; safe text; keyboard focus; 320/768/1440px.",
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
