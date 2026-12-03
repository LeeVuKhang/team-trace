# Outcome review API v1 (phase 2B)

FR-05–08/10 backend slice. This contract supplies persisted draft editing, authorized review, exact evidence/history and task filtering to phase 2C. The [persisted review UI](../ui/persisted-review.md) supplies Phase 2C. See the [Decision Ledger contract](../implementation/phase-4-decision-ledger.md) for Phase 4 replacement behavior. Real-model inference remains unverified; review can be exercised with the synthetic analysis fixture or manual drafts.

## Routes and protection

Meeting prefix: `/api/workspaces/{workspaceId}/meetings/{meetingId}`. All routes require an active internal user and current active membership. Responses use `no-store`. POST additionally requires the session cookie and `X-CSRF-Token` obtained from `/api/auth/csrf`; body actor/role fields never grant permissions.

| Method / suffix | Contract |
| --- | --- |
| GET `/outcomes` | Required selector: `analysisRunId`, **or** `origin=Manual&transcriptRevisionId=...`. Never combines runs or manual/AI proposals implicitly. |
| GET `/outcomes/{id}` | Fixed source/run/origin/kind/status/version, latest immutable snapshot, derived `isOutdated`, advisory `permittedActions`, duplicate warning. |
| GET `/outcomes/{id}/revisions` | Cursor-paged snapshots, revision number descending. |
| GET `/outcomes/{id}/revisions/{revisionId}` | Exact immutable historical content/evidence, even after confirmation or source replacement. |
| GET `/transcript-revisions/{sourceId}/segments/{segmentId}` | Exact scoped segment, including beyond the first 200 HTTP-paginated segments. |
| POST `/outcomes` | Create manual Draft, 201 + Location + `ReviewResult`. |
| POST `/outcomes/{id}/revisions` | Append correction, 200 + `ReviewResult`. |
| POST `/outcomes/{id}/confirm` | Confirm exact latest snapshot, 200 + `ReviewResult`. |
| POST `/outcomes/{id}/reject` | Reject exact latest snapshot with reason, 200 + `ReviewResult`. |
| GET `/activity` | Meeting timeline, optional `outcomeId`, stable occurredAt/UUID descending cursor. |

All active roles read. Owner/Manager/Member create/correct; only Owner/Manager Confirm/Reject. Archived workspace/meeting permits reads but blocks every mutation. Outdated Draft can be corrected in its original source or Rejected; it cannot be Confirmed. Manual additions require the current source and meeting version.

## Request bodies

Manual creation:

```json
{
  "transcriptRevisionId": "<current-source-uuid>",
  "expectedMeetingVersion": 2,
  "kind": "Task",
  "content": {
    "title": "Check synthetic fixtures",
    "body": "Review the generated samples.",
    "proposedOwnerText": null,
    "proposedDueText": null,
    "ownerMemberId": "<active-workspace-member-uuid>",
    "dueDate": null,
    "evidence": [ { "segmentId": "<segment-in-this-source>", "purpose": "Content" } ]
  },
  "reason": "Reviewer adds a missed commitment"
}
```

Correction uses `{ expectedVersion, expectedRevisionId, content, reason }`, with the same complete `content` structure; it is not a partial PATCH. Kind/origin/run/source cannot change. To clear owner/date/suggestions, send null. Owner/date changes are human decisions supported by reason, not inferred member IDs or parsed natural-language deadlines.

Confirm takes `{ expectedVersion, expectedRevisionId, expectedTranscriptRevisionId }`. For a replacement Decision, include both `supersedesOutcomeId` and `expectedTargetVersion`. See the [Phase 4 contract](../implementation/phase-4-decision-ledger.md).

Reject: `{ expectedVersion, expectedRevisionId, reason }`.

`ReviewResult` is `{ id, version, revisionId, reviewStatus, transcriptRevisionId }`, captured by the committed mutation. Fetch detail after success for the full read model. A response lost after mutation must be resolved by GET: terminal actions do not reopen/reapply, and stale corrections return conflict.

Enums are exact case-sensitive strings: kind Summary/Task/Decision; evidence Content/Owner/DueDate. No global serializer change affects the older intake enum contracts. Dates are ISO `YYYY-MM-DD`; no automatic conversion from raw text such as “next week”. Version must be positive; revision/source IDs must identify the exact viewed snapshot. Malformed JSON/type/date binding returns 400.

Limits match analysis v1: nonblank title ≤300 UTF-16 units, body ≤20,000; nullable raw suggestions ≤1,000; ≤100 evidence keys per purpose, no duplicate segment/purpose pair, and at least one Content key. Every segment must belong to the outcome's fixed workspace/meeting/source. Task owner is optional in Draft; when set it must refer to an active membership and non-disabled user in the workspace. Confirm requires that owner to remain active, with due date optional. Summary/Decision accept no raw/resolved owner/date fields or Owner/DueDate evidence. Owner/DueDate evidence requires a corresponding resolved value or nonblank raw suggestion. All manual/correction/rejection reasons are nonblank and ≤1,000 characters; reviewer-supplied responsibility/date can have no Owner/DueDate evidence when reason explains the choice.

## Read models, filters and cursors

Detail contains:

- `id`, `workspaceId`, `meetingId`, `transcriptRevisionId`, nullable `analysisRunId`, `origin`, `kind`, `reviewStatus`, `version`, `isOutdated`.
- `latestRevision`: `id`, `revisionNo`, fixed source, title/body/raw suggestions, nullable `ownerMemberId`/`dueDate`, actor/time and evidence entries including purpose, sequence, speaker, start/end milliseconds and content.
- `latestRevision.owner`: stable membership/user IDs plus current display-name hint, membership status and `userActive`. Deactivation does not remove or replace the historical owner reference. Display-name hints/status are current identity metadata, not invented historical names/roles.
- `permittedActions: { correct, confirm, reject }`: advisory hints based on current reads; the server rechecks every invariant during mutation.
- `possibleDuplicateOutcomeIds`, `duplicateCriterion`, `duplicateMatchesTruncated`: warnings only. Same meeting, confirmed Task, **latest** title normalized by PostgreSQL whitespace collapse/trim and case folding; exclude self, cap 50 IDs. No semantic matching, block, merge, or automatic confirmation.

Optional list filters: `kind`, `reviewStatus`, `ownerMemberId`, `dueFrom`, `dueTo`, `dueState=Any|Missing|Set`. Select `kind=Task` for task-only due/owner views; Missing matches null dates, never treats null as overdue. Date bounds exclude null. Missing cannot combine with date bounds, and dueFrom cannot exceed dueTo. Invalid selectors/filters return 422. Nonexistent/out-of-scope run, source or member filters return 404.

Each outcome's **latest revision is selected before applying owner/date filters**. List order is UUID ascending; revisions order is revisionNo descending; timeline order is occurredAt then UUID descending. All new list endpoints return `{ items, nextCursor }`, limit default 50/max 100, opaque bounded cursors. Cursor pagination is live, not a frozen snapshot of future edits/imports. Historical content never substitutes the latest revision for an older revision ID.

Timeline entries include all old intake fields plus actorKind/actorDisplayName/actorRole, analysisRunId, outcomeId, exact outcomeRevisionId and correlationId. AI proposals are System, requests/corrections/review are Human. Role-at-time is saved only when known. Existing intake rows remain untouched.

The existing workspace `/api/workspaces/{workspaceId}/activity?page=0` keeps its **array/page** response and 50-row page size for compatibility, using the same DTO projection as meeting activity. Use meeting `/activity` for cursor paging and outcome filtering. This avoids breaking intake clients while handing 2C a cursor-based meeting timeline.

## Errors and transaction invariants

New semantic errors return safe ProblemDetails with `code` and `traceId`: 401 AccountUnavailable, 403 PermissionDenied, 404 Workspace/Meeting/Outcome/Revision/Segment/Run/Source/MemberUnavailable, 409 SourceOrVersionChanged/SourceChanged/SourceOutdated/VersionOrRevisionChanged/OutcomeTerminal/WorkspaceArchived/MeetingArchived, 422 InvalidRequest/InvalidContent/InvalidEnum/InvalidEvidence/OwnerUnavailable/TaskOwnerRequired/ContentEvidenceRequired/TaskFieldsNotAllowed/ReasonRequired/RunOrManualSourceRequired/InvalidDueFilter/InvalidCursor/InvalidLimit, 503 DatabaseUnavailable. Invalid CSRF is 400 InvalidCsrf. Identified concurrency and terminal-review uniqueness conflicts map to 409; unrelated database exceptions are not disguised as conflicts.

Application `OutcomeReviewService` orchestrates validation and pure domain transitions through `IReviewStore`/`IReviewTransaction`. Infrastructure owns EF/transactions and projections. Mutations lock Workspace → Meeting → Outcome, recheck authorization/archive/current source/latest revision/version and commit revision/evidence/status/version/activity together. Import and membership changes take the same workspace lock. If import/deactivation commits first, Confirm sees the new state and fails; if Confirm commits first, it remains historical after a later change. No revisions/evidence are updated or deleted. No database/broker/model IO is hidden in domain methods.

Migration `20261103080746_AddOutcomeReviewGuards` appends to 2A without new tables: partial unique terminal review on **outcome_id**, Human review targets and required-reason checks. The existing scoped FK `(workspace_id, meeting_id, outcome_id, outcome_revision_id)` already binds activities to the typed exact revision and is retained; adding a redundant weaker FK is unnecessary. The old `ReviewableOutcome`/handoff boolean scaffold is removed; `Domain/Outcomes/Outcome` owns the actual terminal transition rules. Confirmed alone does not authorize any future handoff.

## Phase 2C fixture and verification handoff

`tests/backend/TeamTrace.Api.IntegrationTests/AnalysisFixture.cs` provisions an isolated DB and uniquely named real RabbitMQ topology, imports synthetic VTT through intake and registers a test-only `IAnalysisModelAdapter`. `RequestAsync` + `Tick` produces persisted AI outcomes. `OutcomeReviewTests` demonstrates run-separated reads, manual additions, revision/owner selection, Confirm/Reject and exact history. `AnalysisTests.ApiAcceptsAndPollsRunAndTerminalReplayWithInjectedReplacementAdapter` shows synthetic OIDC + HTTP analysis; the four-role review test shows HTTP mutation/CSRF/read DTOs. Use these contracts and registration pattern when extending the test-only browser harness in 2C; they are not production auth bypasses or proof of real model inference.

Run the existing backend commands with `TEAMTRACE_TEST_DATABASE` and mandatory RabbitMQ fixture variables as described in [analysis operations](analysis-development.md). Tests exercise populated-2A upgrade, all four roles, disabled/inactive users, archive, cross-source evidence/typed FKs, stale/exact version handling, rollback, all specified transaction races, latest-before-filter, run isolation/regeneration warnings, stable history pagination and exact segment lookup beyond page 1. Phase 2C now supplies [browser interaction and synthetic pipeline validation](../ui/persisted-review.md); real-model quality and real provider consent remain separate gates.

Local verification (2026-11-03, implementation `2cf2732`): 150 backend tests passed (8 Domain, 8 Application, 134 API/integration; none skipped), Release warnings-as-errors, formatting, matching EF snapshot, Compose syntax and documentation links. The shared startup assertion verifies real OptionsValidationException evidence when DeferredHost races with failed-host disposal, for both authentication and infrastructure settings; production validation is unchanged.

Phase 2C API additions: GET workspace `review-access` returns current role/write/review/archive hints; GET `review-members` returns cursor-paged active/non-disabled MemberView records with literal name/ID search. Outcome list additionally accepts `ownerState=Any|Missing|Set`, evaluated on the latest revision. See the UI runbook for routes and exact shapes. No migration or serializer change is needed.

Draft task detail can include normalizedHints for evidence-backed raw suggestions. Names match a single active workspace member after Unicode, whitespace and case normalization. ISO dates and supported explicit Vietnamese or relative date phrases resolve against the recorded meeting time and timezone. Reviewers still select the official owner and due date.
