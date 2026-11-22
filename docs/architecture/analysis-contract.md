# Analysis contract v1 (phase 2A)

FR-03/04 and evidence/history foundations for FR-06/10. This slice creates persisted **Draft** proposals; it does not confirm, review, hand off, notify clients, or establish AI quality. [Runbook](analysis-development.md), [phase plan](../implementation/phase-2a-analysis.md).

Reviewing these persisted drafts is now supplied by [phase 2B review API](outcome-review-contract.md); browser review is supplied by [phase 2C](../ui/persisted-review.md), while handoff remains separate.

## Replaceable model boundary

`Application/Analysis/IAnalysisModelAdapter` exposes `Provider`, `ResolveAsync` and `AnalyzeAsync`; `IAnalysisModels` selects a registered adapter. Provider SDKs stay in Infrastructure. Register another implementation with DI and select `Analysis:Provider`; it must have a unique provider name. Keep adapters needed by queued/running runs registered until they finish. Synthetic adapters are registered **only by tests**, with no production switch that enables fake inference.

`ResolveAsync` returns a `ModelReference` once per new request, outside database locks. The reference captures provider, model, digest, prompt/schema version, context/input/response limits and timeout. It is stored as JSONB on the run. Model availability errors return 503 without saving a run. Request-key replays reuse stored metadata and do not resolve the current model. The worker routes by the stored provider and passes the stored reference to `AnalyzeAsync`; retries cannot switch to a newly configured model.

The Ollama adapter resolves an explicitly configured installed **exact tag** using `/api/tags`, saves its digest and verifies that digest before each `/api/chat`. Tag movement fails `ModelVersionChanged`. Configuration must remain stable during a run; Ollama does not provide an atomic tag-lock across tag-check and inference, so operators must not mutate installed tags while jobs are running. No model is selected/downloaded automatically. The API/worker can run without a model; new analysis then returns `ConfigurationUnavailable`.

## Input and output

`AnalysisContract.GetSystemPrompt` and `SerializeInput` use the run's captured prompt version. New Ollama runs use prompt `2` with Unicode transcript text and an Ollama JSON Schema whose evidence IDs are limited to the supplied segments. Captured prompt `1` runs continue to use the original prompt, encoding and Ollama JSON mode. Both use output schema `1` and the same strict application validator. Transcript content is untrusted data. Input contains meeting `heldAt` (nullable, never import time), IANA `timeZone`, and **all** segments of the fixed source revision, including `id`, `sequenceNo`, nullable `speakerLabel`, `startMs`, `endMs`, `content`. HTTP pagination never limits worker input.

One request covers the complete source. The conservative UTF-8 budget counts serialized input plus the system prompt; it must fit `MaxInputBytes`, and with reserved `MaxResponseBytes` must fit the configured `ContextWindow`. This intentionally treats each byte as at least one reserved token, rather than claiming tokenizer precision. Operators must set limits from the selected model's measured capacity. Oversize input fails `InputTooLargeForModel`; no silent truncation or chunking.

Output is a JSON object with **all** these fields and no others:

```json
{
  "schemaVersion": "1",
  "outcomes": [
    {
      "kind": "Task",
      "title": "Check synthetic data",
      "body": "Review the generated fixtures.",
      "proposedOwnerText": "Lan",
      "proposedDueText": "next week",
      "evidence": {
        "contentSegmentIds": ["00000000-0000-0000-0000-000000000001"],
        "ownerSegmentIds": [],
        "dueDateSegmentIds": []
      }
    }
  ]
}
```

Fields are case-sensitive; `kind` is exactly `Summary`, `Task`, or `Decision`, never a number. Duplicate/missing/unknown properties fail. Limits: 100 outcomes; nonblank title ≤300 UTF-16 units, body ≤20,000; nullable raw suggestions ≤1,000 each; ≤100 distinct IDs per evidence purpose. Content evidence is nonempty. Every ID must belong to the run's fixed revision. Summary/Decision have null suggestions and empty Owner/DueDate evidence. Owner/DueDate evidence requires a nonblank corresponding suggestion. Empty `outcomes` is successful with zero counts. One invalid outcome fails the whole run, with no partial draft writes.

Response size is bounded both while streaming the Ollama envelope (8× response budget +16 KiB to accommodate JSON escaping) and on the extracted UTF-8 output. HTTP timeout/cancellation applies to response streaming as well as headers. No raw prompt/response is logged or returned in errors.

AI outcomes have `origin=Ai`, `reviewStatus=Draft`, immutable revision 1, null internal owner/due date/actor. Raw suggestions remain unverified text. Evidence uses purpose Content/Owner/DueDate and scoped FKs. Worker activities use `actorKind=System`, no invented user; requested events record the real actor and workspace role at that time. Existing activity rows are backfilled Human without inventing historical roles.

## HTTP contract

Prefix: `/api/workspaces/{workspaceId}/meetings/{meetingId}/analysis-runs`.

| Method | Behavior |
| --- | --- |
| POST | `{ transcriptRevisionId, expectedMeetingVersion, requestKey }`; active Owner/Manager/Member, CSRF, current nonarchived source/version for new requests. Returns 202 with Location while nonterminal, 200 for a terminal replay. |
| GET collection | All active members; optional `transcriptRevisionId`, `limit` default 50/max 100, opaque `cursor`. Returns `{ items, nextCursor }`; sort requestedAt descending then UUID descending. |
| GET `/{runId}` | Scoped DTO: status string, fixed source/model reference, version, attempt/count/timestamp/retry metadata, safe error code, derived `isOutdated`. |

`requestKey` is a nonblank string ≤128 characters, unique within workspace. Fingerprint = meeting + source revision + expected meeting version. Reusing it with changed input yields 409 `RequestKeyConflict`; deliberate regeneration needs a new key. Replay requires current active membership and a write-capable role, but returns the original run even if the source has changed or the model is unavailable. A read-only archived history remains accessible with GET. Unknown/out-of-scope resources return 404; disabled user 401, Viewer POST 403, source/version/archive conflict 409, invalid input/cursor/limit 422, missing configuration/dependency 503, invalid CSRF 400. New ProblemDetails include `code` and `traceId`; responses use `no-store`. No global enum serializer change affects intake.

## Persistence and concurrency

Migration `20261103073253_AddAnalysisPipeline` appends five tables to the eight intake tables: `analysis_run`, `outcome`, `outcome_revision`, `outcome_evidence`, `outbox_message`. Fixed-source composite FKs, Restrict deletion, enums, unique revision/request/evidence keys, positive versions/attempts and queue indexes protect stored relationships. Future review/handoff tables and endpoints are outside this slice. Phase 2B replaces the old `ReviewableOutcome` scaffold with actual `Outcome` domain review rules; Confirmed does not authorize handoff.

Request, outbox and activity commit atomically under Workspace → Meeting locks. Completion locks Workspace → Meeting → Run, fences by unexpired lease token, and commits every outcome/revision/evidence/activity plus counts and Succeeded together. Archive/new source during inference preserves the accepted historical result; `isOutdated` is derived at read time. Domain run transitions own claim/renew/complete/fail/recover rules. EF implementations own transaction/IO behind application ports; the API never accesses them directly.

Outbox claims are short `FOR UPDATE SKIP LOCKED` transactions; publisher confirms precede Published. Expired Processing rows can be reclaimed. Queue delivery is at-least-once. Run CAS/lease ownership prevents duplicate completion; claims increment attempts. Early/duplicate deliveries can be acknowledged because the pending retry outbox or expired-run recovery scan remains durable. Transient errors schedule a **new** outbox row, same run, exponential backoff. Running lease expiry schedules retry or terminal failure even without redelivery. No locks survive model/broker I/O. Shutdown leaves an interrupted run recoverable, never falsely successful.

## Handoff to phase 2B

Reuse scoped keys in `Outcome`, `OutcomeRevision`, `OutcomeEvidence`; `EvidencePurpose` and `ReviewStatus`; shared `IWorkspaceAuthorization`; fixed-source `AnalysisRun`; and `TimeProvider` for deterministic tests. Build review transitions around exact latest revisions and current authorization/source, not the old scaffold boolean. Phase 2A itself adds no review API; phase 2B now provides [scoped read/review DTOs](outcome-review-contract.md). Model/worker fixtures seed outcomes through the application processor with real DB/broker; they do not grant production auth bypass.
