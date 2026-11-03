# Persisted analysis and review UI (phase 2C)

The real workflow starts at `/app/workspaces`: choose a workspace, create/select a meeting, import VTT, then **Open analysis and review**. Data comes from the cookie-authenticated APIs described in [analysis v1](../architecture/analysis-contract.md) and [review v1](../architecture/outcome-review-contract.md). Sample `/workspaces` and `/w/...` screens remain separate; no sample store, browser storage or inferred provider role supplies real meeting data or permissions.

## Routes and workflow

| Route | Purpose |
| --- | --- |
| `/app/workspaces/:workspaceId/meetings/:meetingId` | Source/meeting context, analysis history/default selection, manual proposals and meeting history |
| `.../runs/:runId` | One fixed run/source, status, server-filtered results and paging |
| `.../outcomes/:outcomeId` | Current stored snapshot, correction, exact Confirm/Reject and history |
| `.../outcomes/:outcomeId?revision=:revisionId` | Exact read-only historical snapshot, retained across reload/sign-in |

The default selects the newest Succeeded run for the current source, checking further run pages if needed; otherwise it selects the newest received current-source run. Run links keep a fixed ID in the URL. **Show analyses from all source revisions** exposes older history explicitly. Results never merge runs. Manual proposals are listed separately for the current source; older manual snapshots remain reachable through meeting history/deep links.

New analysis uses a new request key only for an intentional new/regenerate action. A response lost after acceptance keeps the original source/version/key for **Retry same analysis request**; controls prevent concurrent POSTs. Check received runs before discarding an uncertain request. Regeneration preserves old outcomes and review history. Missing model configuration, Failed processing and successful empty output have separate states. No client-side cloud AI fallback exists.

Status polling uses exponential delays (1/2/4/8 seconds, capped at 10 seconds), at most 20 reads per visible polling session, and stops at Succeeded/Failed. Hidden tabs unsubscribe active polling; visibility/Refresh resumes a bounded session. Route/destroy/scope changes cancel HTTP and polling. A bounded wait is not proof of failure; Refresh can inspect a still-running job later.

Filters go to the server with the run selector: kind/status/member, assigned/unassigned owner state, date bounds and missing/set due dates. Choose Task for task-only views. Null deadlines remain **No due date**, never overdue. Lists use cursor paging and deduplicate repeated page responses by stable record ID. Raw AI owner/deadline suggestions are shown separately from assigned workspace member/date.

## Evidence and human review

Each outcome shows kind/status/origin, fixed run/source, exact revision, contents, real owner/date and raw suggestions. Evidence opens the exact segment ID in the exact source; segment 201+ does not depend on the first 200-line HTTP page. Transcript/model text is interpolated as plain text, never unsanitized HTML.

**Edit draft** supports title/body, active member selection, nullable date, raw suggestions, Content/Owner/DueDate evidence and required reason. Member search/paging reads active users from the workspace; it does not guess from a speaker label or silently stop at 50 members. Existing inactive owner references remain visible until explicitly changed. Evidence selection persists across source pages. Summary/Decision forms clear task-only fields. Human responsibility/date choices are explained by reason, without invented evidence.

Correction posts the viewed outcome version and exact revision. On 409, input remains in memory, mutation controls stop, and **Load current record for comparison** fetches a separate preview. **Keep my text on revision N** is an explicit choice of a new edit base; it does not submit anything. Save requires another deliberate action. A terminal comparison offers read-only viewing instead of reopening. Ambiguous manual-create receipts similarly require checking proposals/history before explicitly allowing a separate proposal; they are not automatically replayed as idempotent commands.

Confirmation is disabled while edits are unsaved, during reload, for a missing/inactive task owner, outdated source, insufficient permission or archive. **Preview confirmation** names the exact revision/source/content/owner/date/evidence and highlights duplicate warnings. Its inline region receives keyboard focus; Cancel returns focus to the trigger. Confirm posts exact version/revision/source. Reject needs a nonblank reason and can close an outdated Draft. Neither action silently retries against a new snapshot.

Confirmed/Rejected records are read-only. Their review actor/time/role comes from the activity referencing that exact snapshot. A historical revision is explicitly labeled read-only; current outcome status is not presented as approval of an older revision. New information can become a separate manual proposal on the current source. No handoff/undo-confirm/ledger action is fabricated.

## Access, errors and state lifetime

Guards recheck the real session. The frontend return URL allowlist accepts only exact internal GUID meeting/run/outcome routes and the optional GUID revision query; it rejects external/protocol-relative, encoded, traversal, whitespace/control and extra-query targets. Backend login retains its same-origin protection and additionally rejects encoded/traversal paths. Synthetic tests check the round trip; actual provider consent and production TLS remain separate verification.

`ReviewContext` belongs to the routed shell. It clears prior records before switching scope, and clears/cancels sensitive state on sign-out, session/access loss, unavailable session or destroy. Focus/visibility rechecks session and access/source/archive state, temporarily disabling mutations while access is being checked. 401/403/404 stop actions and clear old content; 409 preserves local edit text for comparison; service/network failures display bounded retry states. ProblemDetails **codes**, not title parsing, drive new error messages. No draft/transcript/auth payload is stored in localStorage/sessionStorage. Unsaved text is local to the current view and does not survive hard reload.

## Small API additions for the UI

All additions reuse active internal user/workspace authorization and `no-store`:

- GET `/api/workspaces/{workspaceId}/review-access` → `{ role, canWrite, canReview, archivedAt }`. These are current advisory hints; mutations still revalidate in their transactions.
- GET `.../review-members?search=...&cursor=...` → `{ items, nextCursor }`, 50 active memberships/non-disabled users per page. Search is a case-insensitive literal display-name substring or exact user ID; wildcard characters are escaped. Items use the existing MemberView shape.
- Outcome list adds `ownerState=Any|Missing|Set`, applied to the latest revision before paging. Other intake/review enum and response shapes remain unchanged.

No migration, application dependency, model choice or environment publication is required by 2C.

## Run and verify

Use the existing .NET/Node/pnpm pins and [auth HTTPS setup](../architecture/authentication.md) for actual cookie sign-in. API/worker need database/broker and an explicitly configured installed model for real inference; follow [analysis operations](../architecture/analysis-development.md). Production uses same-origin API requests.

```bash
pnpm --dir src/frontend install --frozen-lockfile
pnpm --dir src/frontend exec ng test --watch=false
pnpm --dir src/frontend build
dotnet build TeamTrace.sln --configuration Release --no-restore -warnaserror
dotnet test TeamTrace.sln --configuration Release --no-build
dotnet format TeamTrace.sln --no-restore --verify-no-changes
```

Use the dedicated test DB/broker variables from the analysis runbook. Format/check changed frontend files with Prettier; existing unrelated sample stylesheet budget warnings are retained.

For the production-build browser test, build `scripts/ReviewBrowserHarness`, start it, then run the helper in another terminal:

```bash
dotnet build scripts/ReviewBrowserHarness --configuration Release -warnaserror
dotnet run --project scripts/ReviewBrowserHarness --configuration Release --no-build
node scripts/verify-review-ui.cjs
```

The helper needs Playwright 1.56.1 (`NODE_PATH` may point to a tool installation) and Chromium (`CHROME_BIN` optional, system Chromium preferred). It uses a test-only HTTP bridge at port 18899; no production API test-auth/model/control routes are added. Each run creates/drops only its uniquely named fixture DB through the dedicated test role, and uses unique RabbitMQ topology. The bridge holds a synthetic OIDC cookie session server-side; it is not proof of a real browser's provider consent/Secure-cookie/TLS deployment. The **production worker** dispatches and processes real PostgreSQL/RabbitMQ work through the test-only deterministic model adapter.

CI job `review-browser` builds production frontend/harness, provisions PostgreSQL 16/RabbitMQ 4.1, installs pinned Playwright Chromium and runs the same helper. It retains synthetic screenshots/failure HTML and harness logs as `review-browser-evidence`. Local artifacts default to `/tmp/teamtrace-review-ui`; override `REVIEW_BROWSER_ARTIFACTS` when exporting them.

Verification covers lost analysis response/request-key replay; segment 201 and member page 2; two tabs retaining/editing conflicts; exact correction/Confirm/Reject; reload and historic snapshots; manual proposals; 503/Failed/success-empty; role/source changes before submit; archive/read-only, workspace isolation and logout; safe text; preview/cancel keyboard focus; and 320/768/1440px overflow. This is focused browser coverage, not complete screen-reader/accessibility certification. Real-model inference/quality and Microsoft/Google consent remain unverified.

## Handoff to phase 3

The browser fixture produces a persisted Confirmed Task with active real workspace member, nullable due date, exact outcome revision/source/evidence and human terminal activity. Route it via the outcome URL above and use the review contract IDs/version. A handoff action belongs beside the current outcome's review summary only after the backend validates current source/owner/connection/permission and defines ambiguity/retry behavior. No provider was selected and no success state is inferred from sample clipboard data.

Local verification on 2026-11-03 (`1107fc9`): 100 frontend tests, 156 backend tests (8 Domain, 8 Application, 140 API/integration), production build, backend/harness warnings-as-errors, Prettier/format verification, matching EF snapshot, Compose syntax and documentation links passed. Browser acceptance passed with zero unexpected runtime console/page errors at 320/768/1440px, including a still-Draft outcome becoming read-only after archive. Test navigation waits for the destination URL before opening the second tab, rather than assuming a repeated title proves navigation completed.
