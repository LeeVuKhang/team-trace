# Core workflow verification — v1

Initial acceptance: **2026-11-15 (Asia/Bangkok)**. Scope: manual VTT, FR-01–10, the implemented FR-11 Decision Ledger, test fixtures, operational verification and reproducible handoff. [Local real-model evaluation and persisted pipeline evidence](real-model.md) were added on **2026-11-21**. Real Jira creation and target deployment are pending.

Source baseline: `origin/main` **15bf311**, merge PR [#12](https://github.com/LeeVuKhang/team-trace/pull/12), containing phase 4 at `148707a`. Verification branch: `test/core-workflow-acceptance`, including the Phase 5 additions described below. The older phase counts are historical snapshots. This report records locally observed results, not a claim that remote CI has run on this branch.

**Result: synthetic core acceptance and local real-model inference pass.** Attributed model-quality evaluation, real Microsoft/Google browser consent, one authorized real Jira create and deployment-specific TLS/session/key persistence verification remain open.

## Environment and commands

Windows host, .NET SDK **8.0.424** / runtime **8.0.30**, Node **24.19.0**, pnpm **11.19.0**, PostgreSQL **16.15**, RabbitMQ **4.1.8**, Playwright **1.56.1**, installed Edge **157.0.4341.60**. Database and broker ran in separate disposable containers on loopback **55435/5675**, without touching the application's existing Compose volumes. New Ollama runs use prompt/schema **2/1**. `browser-fixture-v1` / digest `synthetic` and the Jira fixture are test-only. The real model smoke uses native Ollama with the same isolated DB and broker.

Run the [demo/operations runbook](demo-runbook.md) for complete commands and prerequisites. Local evidence lives under ignored `artifacts/phase5`; the results here and repository-owned fixtures are portable without those local files.

| Check | Observed result |
| --- | --- |
| `dotnet restore TeamTrace.sln` | Passed with pinned SDK/dependencies |
| `dotnet build TeamTrace.sln --configuration Release --no-restore -warnaserror` | Passed, zero warnings/errors |
| `dotnet test TeamTrace.sln --configuration Release --no-build --blame-hang-timeout 120s --blame-hang-dump-type none ...` | **204/204 passed**, zero failed/skipped: 10 Domain, 8 Application, 186 API/integration |
| `pnpm --dir src/frontend install --frozen-lockfile` | Passed; lockfile unchanged |
| `pnpm --dir src/frontend exec ng test --watch=false` | **105/105 passed**, 12 files |
| `pnpm --dir src/frontend build` | Passed; three existing sample-page stylesheet budget warnings (dashboard, landing, app shell) |
| `node scripts/verify-review-ui.cjs` with Release ReviewBrowserHarness | Passed, 320/768/1440 px, no unexpected runtime page/console errors |
| `scripts/verify-backup-restore.ps1` on completed browser fixture | Passed; all 15 tables and migration history matched; confirmed revision/source/evidence/history join returned 4 rows |
| `node scripts/verify-broker-recovery.cjs --accept-disposable-test-restart` | Passed; actual test broker stopped while API accepted Queued run/outbox, restarted and recovered one run/two drafts/two proposal events; same-key replay did not duplicate |
| `dotnet run --project scripts/AnalysisEvaluation ... -- validate tests/fixtures/analysis-evaluation/v1` | Nine synthetic fixtures valid; labels still awaiting human review |
| Final new-test rerun after the held-out Decision fixture was added | **5/5 passed**, zero failed/skipped; final Release build again had zero warnings/errors |
| Backend regression after the real-model adapter change | **205/205 passed**, zero failed/skipped: 10 Domain, 8 Application, 187 API/integration. Release harness and referenced projects built with warnings as errors. |
| Synthetic browser regression after adding the opt-in real-model harness mode | Playwright passed at 320/768/1440 px with the original synthetic defaults. The fixture database was removed after the run. |
| `dotnet format ... --verify-no-changes`, new-script/CI Prettier, PowerShell parser | Passed |
| App Compose + isolated acceptance Compose `config --quiet`; EF `has-pending-model-changes` | Passed; model matches the last migration |
| Changed/new local Markdown links, `git diff --check` and credential-pattern review | Passed; no missing links or detected credential patterns in the scoped files |

Final check results and test evidence are also summarized in [the phase status](../implementation/phase-5-acceptance.md). An early unbounded baseline test run was stopped while investigating a wait; the subsequent complete run above passed with bounded hang diagnostics. Build attempts while that old testhost held its assembly open failed with Windows file locks; those attempts do not represent passing builds. The final build/test results supersede them.

## Requirement evidence ledger

All test names below are in `tests/backend/TeamTrace.Api.IntegrationTests`; browser assertions are in `scripts/verify-review-ui.cjs`. These are evidence pointers, not plans being treated as implementation.

| Requirement | Expected behavior and actual evidence | Status / limit |
| --- | --- | --- |
| FR-01–02 | `IntakeTests.OidcIntakePersistsRevisionsAndEnforcesCsrfConflictAndArchive`, concurrent import/rollback tests and browser import/read/reload preserve raw source/revisions and reject malformed/stale input. Identity provisioning and four roles/scoped access are exercised. | Technical checks passed with synthetic OIDC. Real provider browser consent pending. |
| FR-03–04 | `AnalysisTests.RealBrokerPersistsDraftAndDuplicateDeliveryDoesNotInferAgain`, empty vs invalid/atomic failure, retry/backoff/lease/quarantine and source-change tests execute the production processor against PostgreSQL/RabbitMQ. Browser sees run → evidence-bearing drafts and distinct unavailable/Failed/empty states. Also ran the normal API and worker with real Ollama on two synthetic VTTs. Regenerate retains prior runs/outcomes. | Real-model drafts and source-linked evidence persisted locally. Formal semantic quality review pending. [Real model results](real-model.md) |
| FR-05–06 | `OutcomeReviewTests` latest-before-filter/cursor queries, member picker page 2 and exact segment lookup past page 1; browser opens segment 201 with original source/speaker/time and filters persisted outcomes. | Technical checks passed. Human judgment of evidence support remains separate from valid segment IDs. |
| FR-07–08 | Four-role/CSRF tests, exact version/revision/source Confirm, correction/history, required active owner and nullable due, Reject reason, conflict/source/archive tests; browser two-tab conflict retains losing input and requires explicit comparison. | Passed; Member corrects but cannot Confirm; Owner/Manager review; Viewer read-only. |
| FR-09 | `HandoffTests`, `JiraHandoffTests` and browser exercise exact preview/hash, request/outbox, duplicate delivery, definite failure/explicit bounded retry and Unknown/verified reconciliation. Expired Sending and late completion never create again. | Technical/HTTP protocol checks passed with synthetic Jira. Real site/project/type/permissions/mapping/create and issue inspection pending; FR-09 is not fully accepted. |
| FR-10 | Exact correction/review/handoff activities retain actor/revision/source; reload, host restart recovery, archive/history reads and backup/restore preserve rows. Runtime role test denies direct rewriting of immutable history. | Passed within the tested environment. Production restore/session recovery remains a deployment gate. |
| FR-11 | Confirmed-decision ledger filters, cross-meeting chains, stale/self/cross-workspace/cycle rejection, unique replacement race, source/evidence preservation and browser two-tab replacement/reload/history/Viewer checks. | Implemented and technically accepted on merged phase 4 plus this verification. No similarity-based replacement. |

## Operational and NFR evidence

| Area | Evidence and interpretation |
| --- | --- |
| NFR-01 organizational authorization | Active internal user/membership, workspace scope, CSRF, role changes immediately before mutation/send, last active Owner, archive and isolation tests pass. Provider role claims never create membership. No new public test-auth endpoint exists. |
| NFR-02 local/configured processing | Unconfigured model requests fail without creating runs; no fallback cloud AI. Runner only accepts explicitly selected installed local Ollama on loopback. Fixtures contain no real meeting/account data. Real deployment locality/access policy still needs operator verification. |
| NFR-03–04 drafts and human review | Outputs stay Draft, current scoped Content evidence and active task owner are required for Confirm, exact snapshots and human terminal activity retained. Valid evidence IDs alone do not establish semantic correctness. |
| NFR-05–06 traceability and adapter isolation | Production application ports/HTTP adapter protocol tests, immutable revision/evidence references, outbox transaction rollback and history checks pass. Provider state remains distinct from review state. |
| NFR-07 asynchronous recovery | Real broker publishing/settlement/duplicates plus persisted outbox/backoff/lease fencing and host stop/restart tests pass. Handoff crash/ambiguity stays Unknown. Analysis retry is not applied to remote create. |
| NFR-08–09 stack/deployability | Pinned stack builds and Compose validates. This is local technical verification, not an authorized TLS deployment, capacity test, availability SLA or production-readiness certification. |

Migration coverage includes clean latest schema and populated intake → analysis/review/handoff upgrades, plus populated phase-3 → Decision Ledger and idempotent reapply. Existing migrations were not regenerated or reset to make checks pass. The final schema has **15 business/technical tables and six migration records**; ledger adds constraints/columns rather than another table.

`RuntimePrivilegeTests.NonOwnerRuntimeCanIntakeAnalyzeCorrectConfirmAndReadButCannotRewriteHistoryOrDdl` applies [runtime grants](../../deploy/postgres/runtime-grants.sql) to a unique non-owner/non-superuser role. Through real services it creates/imports a meeting, queues/processes analysis, appends correction, Confirms and reads exact activity. Direct UPDATE/DELETE of transcript snapshots, outcome revisions/evidence and activity; TRUNCATE; and schema CREATE are denied. Migrations use the separate administrator. This test does not establish protection from DB owners/superusers, inherited broad grants or arbitrary SQL tenant isolation. Review/handoff mutable state still requires the application policy.

Backup/restore used PostgreSQL custom format inside the disposable test container, `--no-owner --no-acl`, a new uniquely named restore DB and normal constraint restoration. Sorted whole-row checksums/counts matched for 57 users, one external identity, two workspaces, 58 memberships, two meetings, two transcript revisions/202 segments, 42 activities, three analysis runs, eight outcomes/11 outcome revisions/11 evidence rows, six outbox rows, one connection, two handoffs, and six migration rows. Source stability was checked across the dump. The restored confirmed revision/evidence/source/history join returned **4** rows; the restore DB/dump were removed. No raw backup was committed. Login/key/provider secrets and role grants are separately provisioned after a restore.

The API readiness endpoint checks DB/migrations only; broker/model/worker are observed separately as described in the runbook. Tests include interrupted model host restart, before-mark/before-ack crashes, durable retries, poison delivery, duplicate outcomes and Sending lease expiry. Remote Jira side effects remain subject to the documented race after the final local permission check.

## AI evaluation status and open gates

[Evaluation v1](../../tests/fixtures/analysis-evaluation/v1/README.md) has **one tuning and eight evaluation cases**, including one expected over-budget rejection. Draft raw labels cover Task/Decision meaning, owner/due and segment evidence; a named human must review them. Production VTT parsing, input-budget checks and strict output/evidence validation are reused by the runner. Automated grader tests verify misses/hallucinations, unknown values, zero-denominator handling, duplicate match rejection and provenance. Those fabricated outputs test the grader, not any model.

| Measurement | Current value |
| --- | --- |
| Local model/tag/digest and inference runs | Qwen3-4B Instruct Q4_K_M on Ollama for the demo. The comparison with Qwen3.5 is in [the local model report](real-model.md). |
| Schema/evidence-valid output counts | 7/7 in-budget evaluation cases accepted on prompt 2 for Qwen3 and in a separate Qwen3.5 diagnostic with thinking disabled. Oversized case rejected before generation in both. |
| Task/Decision precision/recall | Agent inspection against draft labels recorded in [the local model report](real-model.md). Attributed human labels/matching pending. |
| Raw owner/due correct/unknown rates | Both fields null on all three matched Qwen3 Tasks in the provisional evaluation. Formal scoring pending. |
| Summary faithfulness/coverage | **Not measured; rubric prepared** |
| Human edits/review seconds | **Not measured; attributed observation fields prepared** |
| Queue/inference/end-to-end latency/capacity | Warm Qwen3 adapter elapsed 0.62–8.32 s on the seven in-budget cases. Two persisted runs completed in 5.22/8.85 s from request time. Load/capacity and queue-only measurements pending. |
| Approved numerical quality/performance thresholds | **TBD**; no SLA or thesis quality pass claimed |

Before full acceptance, complete human adjudication and agree on quality and capacity thresholds. Verify actual Microsoft/Google browser consent/session/CSRF, configure and inspect one authorized Jira test issue with exact TeamTrace history, and verify TLS, trusted forwarding, persistent protected Data Protection keys and restart/session behavior on the target deployment. Retention/purge and production backup policy remain deployment/product decisions.

The passing checks found no known core data-loss or authorization defect. The evidence above records local results, including existing sample stylesheet warnings and remaining provider/model/deployment limits. The Phase 5 pull request tracks remote CI separately. The workflow retains backend TRX and browser/restore evidence.
