// Deliberately restarts only the disposable Phase 5 broker (or an explicit CI service container ID).
const assert = require("node:assert/strict");
const { execFileSync } = require("node:child_process");
const { randomUUID } = require("node:crypto");
const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const rabbit =
  process.env.RECOVERY_RABBIT_CONTAINER || "teamtrace-phase5-rabbitmq";
const postgres =
  process.env.RECOVERY_POSTGRES_CONTAINER || "teamtrace-phase5-postgres";
assert.match(rabbit, /^(teamtrace-phase5-rabbitmq|[a-f0-9]{12,64})$/);
assert.match(postgres, /^(teamtrace-phase5-postgres|[a-f0-9]{12,64})$/);
assert.equal(process.argv[2], "--accept-disposable-test-restart");
const base = "http://localhost:18899";
const docker = (...args) =>
  execFileSync("docker", args, { encoding: "utf8", timeout: 30000 }).trim();
async function request(path, options) {
  const response = await fetch(base + path, {
    ...options,
    signal: AbortSignal.timeout(30000),
  });
  assert.ok(response.ok, `${path}: HTTP ${response.status}`);
  return response.status === 204 ? null : response.json();
}
(async () => {
  await request("/__control?login=1&role=Owner&model=valid", {
    method: "POST",
  });
  const fixture = await request("/__fixture");
  const csrf = (await request("/api/auth/csrf")).token;
  const headers = { "X-CSRF-Token": csrf, "Content-Type": "application/json" };
  const meeting = await request(
    `/api/workspaces/${fixture.workspace}/meetings`,
    {
      method: "POST",
      headers,
      body: JSON.stringify({
        title: "Synthetic broker restart acceptance",
        heldAt: null,
        timeZone: "UTC",
      }),
    },
  );
  const path = `/api/workspaces/${fixture.workspace}/meetings/${meeting.id}`;
  const form = new FormData();
  form.set("expectedVersion", "1");
  form.set(
    "file",
    new Blob(
      ["WEBVTT\n\n00:00.000 --> 00:01.000\nSynthetic broker restart task.\n"],
      { type: "text/vtt" },
    ),
    "restart.vtt",
  );
  const source = await request(path + "/transcript-revisions", {
    method: "POST",
    headers: { "X-CSRF-Token": csrf },
    body: form,
  });
  const body = JSON.stringify({
    transcriptRevisionId: source.id,
    expectedMeetingVersion: source.meetingVersion,
    requestKey: randomUUID(),
  });
  let stopped = false;
  let run;
  try {
    stopped = true;
    docker("stop", "--time", "5", rabbit);
    run = await request(path + "/analysis-runs", {
      method: "POST",
      headers,
      body,
    });
    assert.equal(run.status, "Queued");
    const database = docker(
      "exec",
      postgres,
      "psql",
      "-U",
      "postgres",
      "-d",
      "postgres",
      "-At",
      "-c",
      "SELECT datname FROM pg_database WHERE datname LIKE 'review_browser_%'",
    );
    assert.match(database, /^review_browser_[a-f0-9]{32}$/);
    assert.match(run.id, /^[a-f0-9-]{36}$/);
    const count = docker(
      "exec",
      postgres,
      "psql",
      "-U",
      "postgres",
      "-d",
      database,
      "-At",
      "-c",
      `SELECT count(*) FROM outbox_message WHERE analysis_run_id='${run.id}' AND status IN ('Pending','Processing')`,
    );
    assert.equal(count, "1");
    console.log(
      "Accepted Queued run and durable outbox while the actual test broker was stopped.",
    );
  } finally {
    if (stopped) docker("start", rabbit);
  }
  for (let i = 0; i < 90; i++) {
    run = await request(path + "/analysis-runs/" + run.id);
    if (run.status === "Succeeded") break;
    assert.notEqual(run.status, "Failed");
    await wait(1000);
  }
  assert.equal(run.status, "Succeeded");
  assert.equal(
    (await request(path + "/analysis-runs", { method: "POST", headers, body }))
      .id,
    run.id,
  );
  const outcomes = await request(path + "/outcomes?analysisRunId=" + run.id);
  assert.equal(outcomes.items.length, 2);
  const history = await request(path + "/activity");
  assert.equal(
    history.items.filter(
      (x) => x.action === "OutcomeProposed" && x.analysisRunId === run.id,
    ).length,
    2,
  );
  console.log(
    "PASS: actual broker stop/start recovered the durable outbox through the production worker; same-key replay retained one run, two drafts and two proposal events. Synthetic inference only; no Jira create was attempted.",
  );
})().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
