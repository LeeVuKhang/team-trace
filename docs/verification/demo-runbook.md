# Phase 5 repeatable demonstration

Use [the evidence ledger](core-workflow.md) to distinguish verified synthetic workflow from open external gates. Work from repository root with .NET 8.0.424, Node 24.19.0, pnpm 11.19.0, Docker and the pinned tools. No real transcript, account or token is bundled.

## Synthetic acceptance environment

`compose.acceptance.yaml` provisions isolated PostgreSQL 16 and RabbitMQ 4.1 with public test-only credentials on loopback 55435/5675. Do not combine it with `compose.yaml`, use its credentials for deployment, or point tests at application data. Test fixtures create/drop their own unique databases; the intake tests populate the dedicated base test DB.

```powershell
docker compose -f compose.acceptance.yaml up -d --wait
$env:TEAMTRACE_TEST_DATABASE='Host=localhost;Port=55435;Database=teamtrace_acceptance_test;Username=postgres;Password=acceptance-test-only'
$env:TEAMTRACE_TEST_RABBITMQ_HOST='localhost'
$env:TEAMTRACE_TEST_RABBITMQ_PORT='5675'
dotnet restore TeamTrace.sln
dotnet build TeamTrace.sln --configuration Release --no-restore -warnaserror
dotnet test TeamTrace.sln --configuration Release --no-build --logger trx --results-directory artifacts/phase5/tests
dotnet format TeamTrace.sln --no-restore --verify-no-changes
pnpm --dir src/frontend install --frozen-lockfile
pnpm --dir src/frontend exec ng test --watch=false
pnpm --dir src/frontend build
docker compose --env-file .env.example config --quiet
```

For the browser acceptance, install Playwright 1.56.1 in an ignored local tools directory (CI does the same), build the harness, then start it in a separate terminal retaining the three test environment variables:

```powershell
npm install --prefix artifacts/browser-tools playwright@1.56.1 --no-audit --no-fund
dotnet build scripts/ReviewBrowserHarness --configuration Release -warnaserror
dotnet run --project scripts/ReviewBrowserHarness --configuration Release --no-build
```

In the helper terminal:

```powershell
$env:NODE_PATH=(Resolve-Path artifacts/browser-tools/node_modules).Path
# Windows: use installed Edge; Linux CI uses pinned Playwright Chromium.
$env:CHROME_BIN='C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
$env:REVIEW_BROWSER_ARTIFACTS=Join-Path $PWD 'artifacts/phase5/browser'
$env:REVIEW_BROWSER_KEEP_HARNESS='1'
node scripts/verify-review-ui.cjs
```

If using Playwright's bundled browser instead, install it with `node artifacts/browser-tools/node_modules/playwright/cli.js install chromium` and omit `CHROME_BIN`. The helper runs production frontend/API/database/broker/analysis and handoff workers with test-only OIDC/model/Jira adapters. It covers VTT import → analysis → segment 201 evidence → correction/assignment → exact Confirm/Reject → handoff preview → Unknown/reconcile and definite Failed/explicit retry → history/reload; Viewer/Member restrictions, stale source, missing owner/null deadline, two-tab conflicts, archive/isolation/logout and FR-11 ledger replacements. Screenshots cover 320/768/1440 px. The harness keeps its cookie session server-side, so this does not validate real browser consent/TLS/Secure cookies.

The keep option leaves the synthetic DB alive for backup inspection; the default helper still stops/cleans up. Do not deploy this harness. Its test control endpoints must never be registered in a production host.

## Backup/restore exercise

Before backup, optionally run `node scripts/verify-broker-recovery.cjs --accept-disposable-test-restart` while the completed harness is idle. It stops only `teamtrace-phase5-rabbitmq` (or an explicit CI service container ID), submits a synthetic analysis while the broker is offline, checks its durable outbox, restarts the broker in a finally block and verifies one recovered run/two drafts/two proposal events and same-key replay. Never point it at an application broker. The backend suite separately tests host restarts, crash boundaries and expired Sending without blind remote create retries. CI runs this recovery exercise before the restore check.

With the helper complete and harness idle, find the **one** new `review_browser_<32 hex>` DB from this run; stop if several exist and identify the correct one explicitly. Run:

```powershell
docker exec teamtrace-phase5-postgres psql -U postgres -d postgres -At -c "SELECT datname FROM pg_database WHERE datname LIKE 'review_browser_%'"
./scripts/verify-backup-restore.ps1 -Container teamtrace-phase5-postgres -SourceDatabase review_browser_REPLACE_WITH_THIS_RUN_32_HEX
```

The script accepts only the dedicated test container (or an explicit CI service container ID) and a browser fixture DB. It dumps inside the disposable container, restores to a freshly generated `acceptance_restore_*` database, compares row counts and sorted whole-row checksums for all 16 tables plus migration history, then reads confirmed revision/evidence/source/history joins. It checks the source was unchanged during the dump and removes only its own generated restore database and dump. It never writes raw backup content into the repository. This SQL read smoke verifies restoration; it does not claim production disaster recovery, encryption, RPO/RTO or browser login after a restore.

After inspecting evidence, close the harness gracefully so it disposes hosts and removes its unique fixture DB:

```powershell
Invoke-WebRequest -Method Post http://localhost:18899/__stop | Out-Null
docker compose -f compose.acceptance.yaml stop
```

Keep synthetic logs/screenshots/TRX locally under ignored `artifacts/phase5`; the committed report is the portable result. No volume purge or reset of application data is needed.

## Local real-model demonstration

With the isolated acceptance DB and broker configured above, start native Ollama and verify the exact tag with `ollama list`. Run the [versioned fixture evaluation](../../tests/fixtures/analysis-evaluation/v1/README.md) to capture adapter results and complete the attributed human review separately. The test harness can also exercise the real model through API, RabbitMQ, worker and PostgreSQL with synthetic OIDC. Use separate terminals for the following commands, and stop any previous review harness before starting this one.

```powershell
$trialModel = 'qwen3:4b-instruct-2507-q4_K_M'
dotnet run --project scripts/ReviewBrowserHarness --configuration Release -- --ollama-model $trialModel
```

```powershell
node scripts/verify-real-model.cjs
Invoke-WebRequest -Method Post http://localhost:18899/__stop | Out-Null
```

The smoke imports two synthetic VTT files, checks the persisted tag/digest, finds Task and Decision drafts linked to the exact source, verifies proposal activity and replays each request key. It does not create a Jira issue. Keep the emitted JSON under ignored `artifacts/phase5` if needed. Use [the local model report](real-model.md) for observed results and hardware limits.

## Real-provider demonstration (pending configuration)

1. An operator selects exact installed Ollama tag/digest, hardware and context budgets. Run the [versioned fixture evaluation](../../tests/fixtures/analysis-evaluation/v1/README.md), retain captures, and obtain human label/matching/rubric review. No model is selected automatically.
2. Configure actual Microsoft/Google registrations and the [HTTPS authentication profile](../architecture/authentication.md). Set process environment explicitly for native API/worker, including the same application DB and broker. Start PostgreSQL/RabbitMQ via `compose.yaml`; start optional Ollama with `docker compose --profile ai up -d ollama`. Host addresses are localhost/published ports; container addresses are `postgres:5432`, `rabbitmq:5672`, `ollama:11434`.
3. Back up the intended database; apply migrations with a separate migration/admin role using `dotnet run --project src/backend/TeamTrace.Api --configuration Release --no-build --no-launch-profile -- --migrate`. Reapply is supported. Existing migrations are immutable; use a forward fix or tested backup/binary compatibility instead of promising a safe `Down` for populated history.
4. Provision a non-owner, non-superuser runtime login through the local secret store/DBA. With `psql` as administrator run `-v runtime_role=YOUR_RUNTIME_ROLE -f deploy/postgres/runtime-grants.sql` against the migrated database. Apply grants again after schema changes. Runtime can read/insert immutable snapshots/history but cannot update/delete them; mutable business rows allow update for claims/reviews/versions. Runtime has no DDL/migration privilege. Never run API `--migrate` with runtime credentials. The test role demonstrates this policy, not server-wide hardening or database-level tenant RLS.
5. Sign in once to provision the intended internal Owner. Obtain its `userId` from `/api/auth/me`, set `Bootstrap__OwnerId` and `Bootstrap__WorkspaceName`, and invoke `--bootstrap` once with the administrative process configuration. Save the printed workspace ID. Each invocation creates another workspace. Add already provisioned users through the Owner's CSRF-protected membership API; an external identity grants no membership.
6. Use `/app/workspaces`, create a meeting with known time zone/date or explicit unknown date, and import `ambiguous-owner.vtt` to exercise a Task or `explicit-decision.vtt` to exercise a Decision. Request analysis with the selected real model and inspect run/source/model and evidence. Correct the task, select an active member, leave due null where appropriate and preview/Confirm exact stored revision. Show Member can correct but cannot Confirm; Viewer cannot write; replacing source prevents old-source Confirm/handoff; earlier revisions remain readable.
7. Supply one administrator-approved Jira Cloud test site/project/type and credentials using the [handoff runbook](../architecture/task-handoff.md). Verify account-ID mapping or explicit unassigned permission. Configure API and worker identically, create the workspace connection, preview exact task revision/assignee/hash, then deliberately request one authorized create in that project. Inspect the actual issue ID/link and matching history. Duplicate request reuses the same handoff; ambiguous delivery stays Unknown until verified reconciliation. Synthetic fault scenarios suffice for timeout/recovery; do not cause faults in a real production destination.
8. Reload/restart the demo API/worker after quiescing writes; show fixed run/source, correction/review/handoff actor and exact revisions, and FR-11 A → B replacement with A/evidence/history retained. Use separate observed queue/run/review timing records, not unit-test duration as performance evidence.

## Deployment and operations limits

The baseline Compose file builds API/worker/Angular with optional Ollama and persistent database/broker volumes. Its loopback HTTP ports and development settings are for local development; Secure OIDC cookies require the documented HTTPS profile or an explicitly configured TLS deployment. No cloud deployment is authorized by this phase. Actual external TLS origin, forwarding trust, callback URLs, CORS, secrets and cookie/CSRF behavior need verification on the target deployment.

The current production host does not configure durable shared Data Protection keys for a container deployment. Provisioning a persistent key ring, stable application identity and protection at rest requires a deployment-specific composition change and restart/session verification; database backups do not preserve those keys. This remains an open deployment gate. Do not describe a rebuilt read-only API container as preserving existing sessions automatically. Preserve DB/broker storage, key material, provider registrations/secrets, target allowlist, model digest/configuration and compatible application binaries separately from a data restore.

`/health` checks liveness; `/health/ready` checks DB connectivity/migrations only. Observe worker safe event codes, RabbitMQ connections/queue/DLQ, pending/expired `outbox_message`, analysis status/error/attempt/lease and handoff Pending/Failed/Unknown separately. Before recovery, distinguish unsent outbox publication from a potentially completed external create. Expired Sending never permits blind resend. Runtime logs are diagnostics, not review history. Use operation IDs/safe codes and keep transcripts/prompts/tokens out of operational logs.

Retention/purge, production backup access/encryption/restore drills, capacity thresholds and real integration measurements remain explicit follow-up decisions. Archive retains data/history. No hard-delete or broad optional product feature is required for this synthetic acceptance package.
