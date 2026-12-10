// Run after a production frontend build, with a provider-disabled API on TEAMTRACE_QA_API.
// Resolve Playwright from the caller's installed packages (NODE_PATH is supported).
const assert = require("node:assert/strict");
const fs = require("node:fs/promises");
const http = require("node:http");
const path = require("node:path");
const { chromium } = require("playwright");

const root = path.resolve(__dirname, "..");
const dist = path.join(root, "src/frontend/dist/teamtrace-web/browser");
const output = path.join(root, "tests/frontend/TestResults/auth-ui");
const api = process.env.TEAMTRACE_QA_API || "http://127.0.0.1:8088";
const types = {
  ".html": "text/html",
  ".js": "text/javascript",
  ".css": "text/css",
  ".ico": "image/x-icon",
  ".woff2": "font/woff2",
};

async function main() {
  await fs.mkdir(output, { recursive: true });
  const server = http.createServer(async (request, response) => {
    try {
      const pathname = new URL(request.url, "http://localhost").pathname;
      if (pathname.startsWith("/api/")) {
        // Only GET is needed for the live disabled-provider smoke test. Mutations are mocked below.
        if (request.method !== "GET") {
          response.writeHead(405).end();
          return;
        }
        const result = await fetch(api + request.url);
        response.writeHead(result.status, {
          "Content-Type":
            result.headers.get("content-type") || "application/json",
        });
        response.end(Buffer.from(await result.arrayBuffer()));
        return;
      }
      let file = path.resolve(dist, "." + decodeURIComponent(pathname));
      if (!file.startsWith(dist + path.sep))
        file = path.join(dist, "index.html");
      let bytes;
      try {
        bytes = await fs.readFile(file);
      } catch {
        file = path.join(dist, "index.html");
        bytes = await fs.readFile(file);
      }
      response.writeHead(200, {
        "Content-Type": types[path.extname(file)] || "application/octet-stream",
      });
      response.end(bytes);
    } catch {
      response.writeHead(503).end();
    }
  });
  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  const origin = `http://127.0.0.1:${server.address().port}`;
  let browser;
  const report = {
    scope:
      "Live provider-disabled API smoke; synthetic HTTP for identity/session UI. No real OAuth login.",
    checks: [],
    runtimeErrors: [],
  };
  try {
    const executablePath = process.env.CHROME_BIN;
    browser = await chromium.launch({
      ...(executablePath ? { executablePath } : { channel: "msedge" }),
      headless: true,
    });
    const page = await browser.newPage({
      viewport: { width: 1440, height: 1000 },
    });
    page.on("pageerror", (error) => report.runtimeErrors.push(error.message));
    await page.goto(origin + "/login");
    await page
      .getByText("Sign-in is temporarily unavailable.", { exact: false })
      .waitFor();
    assert.equal(await page.locator("input[type=password]").count(), 0);
    report.checks.push(
      "Live API: disabled-provider state and anonymous session",
    );
    await page.goto(origin + "/workspaces");
    await page
      .getByRole("heading", { name: "Your workspaces", exact: true })
      .waitFor();
    const sampleBefore = await page.evaluate(() =>
      sessionStorage.getItem("teamtrace-sample-workspace-v3"),
    );
    assert.ok(sampleBefore);

    let signedIn = false,
      failProviders = false,
      failMe = false,
      logoutStatus = 204,
      providerCount = 2;
    let lastLogin = "",
      csrfSeen = false;
    const choices = [
      { id: "microsoft", loginUrl: "/api/auth/login/microsoft" },
      { id: "google", loginUrl: "/api/auth/login/google" },
    ];
    const identity = {
      provider: "google",
      issuer: "https://accounts.google.com",
      subject: "auth-browser-user",
      name: "Synthetic reviewer",
      email: null,
    };
    let workspaceStatus = 200;
    await page.route("**/api/workspaces?page=0", (route) =>
      route.fulfill({ status: workspaceStatus, json: workspaceStatus === 200 ? [] : { status: workspaceStatus } }),
    );
    await page.route("**/api/auth/**", async (route) => {
      const url = new URL(route.request().url());
      if (url.pathname.endsWith("/providers")) {
        if (failProviders) return route.abort();
        return route.fulfill({ json: choices.slice(0, providerCount) });
      }
      if (url.pathname.endsWith("/me")) {
        if (failMe) return route.abort();
        return route.fulfill({
          status: signedIn ? 200 : 401,
          json: signedIn ? identity : { status: 401 },
        });
      }
      if (url.pathname.includes("/login/")) {
        lastLogin = url.pathname + url.search;
        signedIn = true;
        return route.fulfill({
          status: 302,
          headers: {
            location: url.searchParams.get("returnUrl") || "/account/profile",
          },
        });
      }
      if (url.pathname.endsWith("/csrf"))
        return route.fulfill({
          json: { token: "synthetic-browser-csrf", headerName: "X-CSRF-Token" },
        });
      if (url.pathname.endsWith("/logout")) {
        assert.equal(route.request().method(), "POST");
        assert.equal(
          route.request().headers()["x-csrf-token"],
          "synthetic-browser-csrf",
        );
        csrfSeen = true;
        if (logoutStatus === 204) signedIn = false;
        return route.fulfill({
          status: logoutStatus,
          body: logoutStatus === 204 ? "" : "{}",
        });
      }
      throw new Error("Unexpected auth request: " + url.pathname);
    });

    await page.goto(origin + "/login");
    await page.getByRole("radio", { name: "Microsoft", exact: true }).waitFor();
    assert.equal(
      await page
        .getByRole("button", { name: "Continue", exact: true })
        .isDisabled(),
      true,
    );
    for (const width of [320, 768, 1440]) {
      await page.setViewportSize({ width, height: 1000 });
      assert.ok(
        await page.evaluate(
          () => document.documentElement.scrollWidth <= innerWidth,
        ),
      );
      await page.screenshot({
        path: path.join(output, `login-${width}.png`),
        fullPage: true,
      });
    }
    await page.getByRole("radio", { name: "Microsoft", exact: true }).focus();
    await page.keyboard.press("Space");
    await page.keyboard.press("ArrowRight");
    assert.equal(
      await page
        .getByRole("radio", { name: "Google", exact: true })
        .isChecked(),
      true,
    );
    await page.waitForFunction(
      () => !document.querySelector('button[type="submit"]')?.disabled,
    );
    await page.keyboard.press("Tab");
    assert.equal(
      await page.evaluate(() => document.activeElement?.textContent.trim()),
      "Continue",
    );
    await page.keyboard.press("Enter");
    await page.waitForURL("**/app/workspaces?account=profile");
    const sessionDetails = page.getByRole("region", { name: "Session details" });
    await sessionDetails.getByText("Synthetic reviewer", { exact: true }).waitFor();
    assert.equal(
      lastLogin,
      "/api/auth/login/google?returnUrl=%2Faccount%2Fprofile",
    );
    assert.equal(await page.locator("input").count(), 0);
    report.checks.push(
      "Keyboard provider selection, safe login target, read-only identity",
    );

    await page.reload();
    await sessionDetails.getByText("Synthetic reviewer", { exact: true }).waitFor();
    for (const width of [320, 768, 1440]) {
      await page.setViewportSize({ width, height: 1000 });
      assert.ok(
        await page.evaluate(
          () => document.documentElement.scrollWidth <= innerWidth,
        ),
      );
      await page.screenshot({
        path: path.join(output, `account-${width}.png`),
        fullPage: true,
      });
    }
    await page.getByRole("button", { name: "Security", exact: true }).click();
    await page.waitForURL("**/app/workspaces?account=security");
    await page.getByText("Active in this browser", { exact: true }).waitFor();
    logoutStatus = 500;
    await page.getByRole("button", { name: "Sign out", exact: true }).click();
    await page.getByText("Could not sign out.", { exact: false }).waitFor();
    assert.ok(page.url().endsWith("/app/workspaces?account=security"));
    logoutStatus = 204;
    await page.getByRole("button", { name: "Sign out", exact: true }).click();
    await page.waitForURL("**/login?notice=signed-out");
    await page.getByText("You have signed out", { exact: false }).waitFor();
    assert.equal(csrfSeen, true);
    assert.equal(
      await page.evaluate(() =>
        sessionStorage.getItem("teamtrace-sample-workspace-v3"),
      ),
      sampleBefore,
    );
    report.checks.push(
      "Reload, account navigation, failed logout retry, CSRF logout, unchanged demo storage",
    );

    signedIn = true;
    await page.goto(origin + "/account/security");
    await page.getByText("Active in this browser", { exact: true }).waitFor();
    failMe = true;
    await page.evaluate(() => window.dispatchEvent(new Event("focus")));
    await page
      .getByText("We could not verify your session.", { exact: false })
      .waitFor();
    failMe = false;
    await page.getByRole("button", { name: "Try again", exact: true }).click();
    await page.getByText("Active in this browser", { exact: true }).waitFor();
    signedIn = false;
    await page.evaluate(() => window.dispatchEvent(new Event("focus")));
    await page.waitForURL("**/session-ended?returnUrl=%2Faccount%2Fsecurity");
    await page.getByRole("heading", { name: "Your session has ended", exact: true }).waitFor();
    await page.getByRole("link", { name: "Back to sign in", exact: true }).click();
    await page.waitForURL(
      "**/login?notice=expired&returnUrl=%2Faccount%2Fsecurity",
    );
    report.checks.push(
      "Focus check network failure, retry and expired session with sign-in link",
    );

    signedIn = true;
    workspaceStatus = 401;
    await page.route("**/api/workspaces?page=0", async (route) => {
      signedIn = false;
      await route.fallback();
    }, { times: 1 });
    await page.goto(origin + "/app/workspaces");
    await page.waitForURL("**/session-ended?returnUrl=%2Fapp%2Fworkspaces");
    await page.setViewportSize({ width: 320, height: 700 });
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    await page.screenshot({ path: path.join(output, "session-ended-320.png") });
    await page.waitForURL("**/login?notice=expired&returnUrl=%2Fapp%2Fworkspaces");
    await page.getByText("Your session has ended. Sign in again to continue.", { exact: true }).waitFor();
    await page.setViewportSize({ width: 1440, height: 1000 });
    workspaceStatus = 200;
    report.checks.push("Workspace HTTP 401, responsive expiry page and automatic sign-in redirect");

    failProviders = true;
    await page.goto(origin + "/login");
    await page
      .getByText("Could not load sign-in options.", { exact: false })
      .waitFor();
    failProviders = false;
    providerCount = 1;
    await page.getByRole("button", { name: "Try again", exact: true }).click();
    await page.getByRole("radio", { name: "Microsoft", exact: true }).waitFor();
    assert.equal(
      await page
        .getByRole("radio", { name: "Microsoft", exact: true })
        .isChecked(),
      true,
    );
    for (const [route, notice] of [
      ["signup", "registration"],
      ["signup-ready", "registration"],
      ["forgot-password", "password"],
      ["reset-ready", "password"],
    ]) {
      await page.goto(origin + "/" + route);
      await page.waitForURL("**/login?notice=" + notice);
    }
    await page.goto(origin + "/login?error=cancelled");
    await page.getByText("Sign-in was cancelled.", { exact: false }).waitFor();
    assert.equal(
      await page.evaluate(() => document.activeElement?.tagName),
      "APP-FEEDBACK",
    );
    report.checks.push(
      "Provider retry, sole provider, legacy redirects, callback error focus",
    );

    failProviders = true;
    failMe = true;
    let demoRequests = 0;
    const countAuth = (request) => {
      if (request.url().includes("/api/auth/")) demoRequests++;
    };
    await page.goto(origin + "/workspaces");
    await page
      .getByRole("heading", { name: "Your workspaces", exact: true })
      .waitFor();
    page.on("request", countAuth);
    await page.goto(origin + "/demo/account/profile");
    await page.getByLabel("Display name", { exact: true }).waitFor();
    await page.goto(origin + "/w/product-team/home");
    await page.locator("main h1").waitFor();
    assert.equal(demoRequests, 0);
    assert.equal(
      await page.evaluate(() =>
        sessionStorage.getItem("teamtrace-sample-workspace-v3"),
      ),
      sampleBefore,
    );
    report.checks.push(
      "Demo routes stay independent of unreachable authentication API",
    );
    assert.deepEqual(report.runtimeErrors, []);
    report.result = "passed";
  } catch (error) {
    report.result = "failed";
    report.error = String(error.stack || error);
    throw error;
  } finally {
    await fs.writeFile(
      path.join(output, "report.json"),
      JSON.stringify(report, null, 2),
    );
    if (browser) await browser.close();
    await new Promise((resolve) => server.close(resolve));
    console.log(JSON.stringify(report, null, 2));
  }
}
main().catch(() => {
  process.exitCode = 1;
});
