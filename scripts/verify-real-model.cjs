// Uses ReviewBrowserHarness with an explicitly selected local Ollama model.
const assert = require("node:assert/strict");
const { randomUUID } = require("node:crypto");
const { readFile } = require("node:fs/promises");
const path = require("node:path");
const { setTimeout: wait } = require("node:timers/promises");

const base = "http://localhost:18899";

async function request(route, options) {
  const response = await fetch(base + route, {
    ...options,
    signal: AbortSignal.timeout(30000),
  });
  assert.ok(response.ok, `${route}: HTTP ${response.status}`);
  return response.json();
}

async function verifyTranscript(fixture, auth, caseId, expectedKind) {
  const headers = { ...auth, "Content-Type": "application/json" };
  const workspace = `/api/workspaces/${fixture.workspace}`;
  const meeting = await request(`${workspace}/meetings`, {
    method: "POST",
    headers,
    body: JSON.stringify({
      title: `Real model acceptance smoke (${caseId})`,
      heldAt: null,
      timeZone: "Asia/Ho_Chi_Minh",
    }),
  });
  const meetingPath = `${workspace}/meetings/${meeting.id}`;
  const transcript = await readFile(
    path.join(
      __dirname,
      `../tests/fixtures/analysis-evaluation/v1/${caseId}.vtt`,
    ),
  );
  const form = new FormData();
  form.set("expectedVersion", String(meeting.version));
  form.set(
    "file",
    new Blob([transcript], { type: "text/vtt" }),
    `${caseId}.vtt`,
  );
  const source = await request(`${meetingPath}/transcript-revisions`, {
    method: "POST",
    headers: auth,
    body: form,
  });
  const runsPath = `${meetingPath}/analysis-runs`;
  const submission = {
    method: "POST",
    headers,
    body: JSON.stringify({
      transcriptRevisionId: source.id,
      expectedMeetingVersion: source.meetingVersion,
      requestKey: randomUUID(),
    }),
  };
  const queued = await request(runsPath, submission);
  assert.equal(queued.status, "Queued");
  assert.equal(queued.model.provider, "ollama");
  assert.equal(queued.model.model, fixture.ollamaModel);
  assert.match(queued.model.digest, /^(sha256:)?[a-f0-9]{64}$/);

  let run = queued;
  const deadline = Date.now() + (queued.model.timeoutSeconds + 15) * 1000;
  while (run.status !== "Succeeded" && Date.now() < deadline) {
    assert.notEqual(run.status, "Failed", `Analysis failed: ${run.errorCode}`);
    await wait(500);
    run = await request(`${runsPath}/${queued.id}`);
  }
  assert.equal(
    run.status,
    "Succeeded",
    `Analysis incomplete: ${run.errorCode}`,
  );
  assert.equal(run.transcriptRevisionId, source.id);
  assert.equal(run.attemptCount, 1);
  assert.equal((await request(runsPath, submission)).id, run.id);

  const { items: outcomes } = await request(
    `${meetingPath}/outcomes?analysisRunId=${run.id}`,
  );
  const { items: history } = await request(`${meetingPath}/activity`);
  assert.ok(
    outcomes.some((row) => row.kind === expectedKind),
    `Expected a ${expectedKind} draft for ${caseId}`,
  );
  assert.equal(
    outcomes.length,
    run.summaryCount + run.decisionCount + run.taskCount,
  );
  for (const outcome of outcomes) {
    assert.equal(outcome.reviewStatus, "Draft");
    assert.equal(outcome.analysisRunId, run.id);
    assert.equal(outcome.transcriptRevisionId, source.id);
    const revision = outcome.latestRevision;
    assert.equal(revision.transcriptRevisionId, source.id);
    assert.equal(revision.ownerMemberId, null);
    assert.equal(revision.dueDate, null);
    assert.ok(revision.evidence.some((item) => item.purpose === "Content"));
    const events = history.filter(
      (event) =>
        event.action === "OutcomeProposed" &&
        event.analysisRunId === run.id &&
        event.outcomeRevisionId === revision.id,
    );
    assert.equal(events.length, 1);
    assert.equal(events[0].actorKind, "System");
  }
  return { caseId, run, outcomes };
}

async function verify() {
  const fixture = await request("/__fixture");
  assert.ok(fixture.ollamaModel, "Start the harness with --ollama-model.");
  const csrf = await request("/api/auth/csrf");
  const auth = { [csrf.headerName]: csrf.token };
  const task = await verifyTranscript(fixture, auth, "ambiguous-owner", "Task");
  const decision = await verifyTranscript(
    fixture,
    auth,
    "explicit-decision",
    "Decision",
  );
  console.log(JSON.stringify([task, decision], null, 2));
}

verify().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
