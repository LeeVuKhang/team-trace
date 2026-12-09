# Task handoff v1 — Jira Cloud

Phase 3 implements persisted connections, exact-snapshot preview, handoff requests, a separate RabbitMQ worker, bounded manual retry, reconciliation and the real review UI. The schema has 15 tables. **Real Jira creation is unverified:** the user selected Jira Cloud, but has no site/project/issue type/credentials yet. Tests use an explicitly synthetic destination; no production fake adapter is registered. Real Ollama inference and Microsoft/Google consent remain independent open gates.

## Authorization and API

All endpoints require an active internal user/current workspace membership and return `Cache-Control: no-store`. Every mutation requires a fresh `/api/auth/csrf` token in `X-CSRF-Token`. Provider identity claims do not grant workspace roles.

Workspace prefix: `/api/workspaces/{workspaceId}`.

| Method/path | Contract |
| --- | --- |
| GET `/integration-targets` | Owner only. Deployment-approved target projections, without credentials/reference-to-secret details. |
| GET `/integration-connections?cursor=...` | Active members. `{ items, nextCursor }`, 50 per page. Optional `provider` and `enabledOnly` filters apply before paging. |
| POST `/integration-connections` | Owner; `{ targetReference }` selects a target assigned to this workspace by deployment configuration. Returns connection projection. |
| GET / POST `/integration-connections/jira/oauth` | Owner; checks availability or starts Atlassian consent with `{ site, projectKey, issueType }`. POST is CSRF-protected. |
| GET `/api/integrations/jira/oauth/callback` | Authenticated callback with short-lived browser state bound to the workspace and initiating Owner. Checks consent and Jira project access before enabling the connection. |
| PATCH `/integration-connections/{id}` | Owner; `{ expectedVersion, enabled }`. Host/project/type cannot be changed. |

Each workspace has at most one enabled Jira project. Connecting or re-enabling a second project returns `409 JiraProjectAlreadyConnected` under the workspace write lock. Disconnect the current project before connecting another. Deployment-managed connections can be re-enabled using their stored version. OAuth connections require new consent after disconnect. Existing workspaces with multiple enabled Jira projects can disconnect the extra projects in Jira settings. New preview and send requests require one project. Delivery records retain their original connection.

Outcome prefix: `.../meetings/{meetingId}/outcomes/{outcomeId}/handoffs`.

| Method/path | Contract |
| --- | --- |
| POST `/preview` | Owner/Manager; `{ connectionId, expectedOutcomeVersion, outcomeRevisionId, idempotencyKey }`. Returns `{ snapshot, payloadHash, baseUrl }`; no delivery is queued. |
| POST empty suffix | Same body plus `expectedPayloadHash` from preview. Returns 202, stored handoff and Location. |
| GET empty suffix / `/{id}` | Active members read exact snapshot/status/history. The 50-row UUID cursor list can filter by `connectionId`. |
| POST `/{id}/retry` | Owner/Manager; `{ expectedVersion, reason }`. Only Failed, still eligible, original requester still authorized, below attempt limit. Same row/key/payload. |
| POST `/{id}/reconcile` | Current Owner/Manager, including archived historical records; `{ expectedVersion, candidateKey: null or "PROJECT-123" }`. Reads Jira, never creates. |

Only a Confirmed Task is eligible. The latest revision must match the human terminal confirmation activity, source must be current, Content evidence must exist, owner membership/user must remain active, target must be enabled, requester must be an active Owner/Manager and workspace/meeting must allow new work. A nullable due date is valid. Draft/Rejected/Summary/Decision never send. Preview hash prevents sending a different assignment/payload after preview.

Request transaction locks Workspace → Meeting → Outcome → Handoff. Handoff + outbox + human activity commit together. Scoped typed FKs protect connection, exact reviewed revision and handoff activity. Unique workspace request key and outcome/connection prevent duplicate intent, including new keys. A replay with incompatible revision/target/hash is 409. Connection operations take the same workspace lock as import/membership changes.

Errors use safe ProblemDetails `code`/`traceId`: 401 inactive account, 403 role, 404 scope/missing records, 409 source/version/preview/status/target conflict, 422 invalid request/owner/assignee/reason, 503 unavailable destination or credentials. Invalid CSRF remains 400. API never returns tokens, deployment credential references or raw Jira errors.

## Delivery and recovery

`Pending → Sending → Succeeded / Failed / Unknown`. Worker claims a lease and checks current requester/source/owner/connection before committing Sending. No DB transaction remains open across provider I/O. Successful completion requires an unexpired token and valid external ID/URL. A separate handoff queue/exchange/DLQ is derived by appending `.handoff` to each existing RabbitMQ topology name; analysis dispatch claims only AnalysisRequested outbox rows.

Publishing uses persistent messages and publisher confirms. Outbox Processing leases are reclaimable; duplicate deliveries are no-ops after the handoff leaves Pending. Expired Sending becomes **Unknown**, never Pending. Shutdown/storage failure after possible create leaves the record recoverable as Unknown. Stale worker completion cannot overwrite it. IDs/version only go through the broker.

Jira 201 with valid ID/key yields Succeeded. Explicit 400/401/403/404/422 rejection is Failed; configuration failure before I/O is Failed. Transport reset/timeout, invalid success response, redirects, 429 and 5xx are conservatively Unknown. No automatic create retry is made. Definite failures allow an explicit reasoned retry, default **3 total create attempts**. Broker publish retry is separate (10-second delay).

Jira create includes a stable label `teamtrace-{handoffId:N}` and `teamtrace.handoff` issue property with handoff/workspace/revision IDs. Reconciliation searches the bounded project/label or reads a supplied issue key, then verifies the issue's project, type and exact property via Jira. Missing/multiple/malformed results or unavailable search remain Unknown. An empty eventually consistent search never proves absence; there is no endpoint that blindly marks success or reopens Unknown for create. Jira permissions can change or an operator can edit markers; unresolved cases require manual investigation.

Permission is checked just before the side effect, but can change after the check while Jira processes a request. The stored check time documents that limit; TeamTrace does not promise remote cancellation or exactly-once delivery. Handoff failure never removes the outcome's Confirmed status.

## Deployment configuration

Register one TeamTrace [Atlassian OAuth 2.0 (3LO) integration](https://developer.atlassian.com/cloud/jira/platform/oauth-2-3lo-apps/) with Jira API scopes `read:jira-work` and `write:jira-work`. The application also requests `offline_access`. Enable sharing for the integration if workspace owners other than the Atlassian app creator need to authorize it. Register the exact callback `{Authentication:PublicOrigin}/api/integrations/jira/oauth/callback` and configure the existing HTTPS API/frontend origins. Use a reachable, trusted origin that the Atlassian developer console accepts. Multiple API instances must share their ASP.NET Data Protection key ring for browser sessions and OAuth state.

Set `Handoff__JiraOAuth__ClientId`, `Handoff__JiraOAuth__ClientSecret`, and `Handoff__JiraOAuth__EncryptionKey` on both the API and worker (Compose passes the matching `JIRA_OAUTH_*` variables). Supply the same randomly generated 32-byte Base64 encryption key to both hosts and retain it across restarts. Replacing the encryption key requires fresh consent for existing OAuth connections. Apply the `AddJiraOAuthConnection` migration with the API's `--migrate` command before rolling out both hosts.

In **Integrations → Jira Cloud → Set up Jira**, the Owner enters a Jira Cloud site, project key and non-subtask issue type, then authorizes on Atlassian. The callback verifies access to the selected site and create metadata for the project and issue type. TeamTrace uses the project's default Jira assignee for OAuth connections while retaining the reviewed owner in TeamTrace. Check that the Jira create screen accepts TeamTrace's fields and has defaults for applicable required custom fields. The first real issue still requires a separately confirmed handoff.

The worker uses the site ID and bearer credentials through the Atlassian API gateway. Rotating OAuth grants are encrypted on the connection record and refreshed under a per-connection database lock. Disconnect removes the stored grant. Past issue links and delivery history remain available. To reconcile an unresolved historical delivery on an OAuth destination whose grant was removed or revoked, reconnect the same site, project and issue type.

### Deployment-managed targets

Set the same `Handoff` configuration in API and worker through environment variables or a deployment secret store. Direct `dotnet run` does not read `.env`. Empty Targets is valid and displays an unconfigured state. Nothing calls Jira at startup.

Example shape, with synthetic placeholders only:

```json
{
  "Handoff": {
    "TimeoutSeconds": 30,
    "LeaseSeconds": 120,
    "HeartbeatSeconds": 20,
    "MaxAttempts": 3,
    "Targets": [{
      "Reference": "approved-test-target",
      "WorkspaceId": "11111111-2222-3333-4444-555555555555",
      "BaseUrl": "https://your-test-site.atlassian.net",
      "ProjectId": "10000",
      "IssueTypeId": "10001",
      "AllowUnassigned": false,
      "Assignees": { "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee": "verified-jira-account-id" }
    }]
  }
}
```

`Handoff__Targets__0__Email` and `Handoff__Targets__0__ApiToken` belong in a secret store or process environment. Set `WorkspaceId` to the workspace that may use the project and keep its reference unique within that workspace. Apply the configuration to both API and worker, then open **Integrations → Jira Cloud** as a workspace Owner and connect the project. If the deployment offers multiple approved projects, the Owner selects one during setup.

Deployment-managed targets use the direct site API with the configured email and token. Use OAuth for self-service authorization.

Each destination uses one HTTPS `*.atlassian.net` origin on the default port. The public site origin identifies the tenant in UI responses and issue links. URL credentials, arbitrary paths/hosts, queries/fragments and redirects are rejected. HttpClient cookies, redirects, and request logging are disabled. External links are constructed from the trusted site and validated issue key, then validated again in the browser.

Before enabling a real target, an administrator must verify project/type permissions and supported fields/screens, unassigned policy and each TeamTrace member ID → Jira accountId mapping. No mapping is inferred from name/email. Setting AllowUnassigned explicitly permits a null Jira assignee, not Jira's default assignment. Mapping changes before send block the old snapshot; changing host/project/type requires a new target reference and connection. Credential rotation may keep a reference. Connection Save/Enabled does not claim connectivity was tested.

Apply migration `20261103142228_AddTaskHandoff` explicitly using the existing API `--migrate` command before starting API/worker. Upgrade preserves existing analysis/outcome/history/outbox records. Do not downgrade a database containing handoff rows: the previous schema requires non-null analysis IDs. Use backup/restore or a forward fix after checking compatibility.

## UI and verification

The workspace sidebar opens the Integrations catalog. Jira Cloud has its own project setup page. On a Confirmed Task, the Jira panel displays the default project and offers an exact preview before **Send to Jira**. The preview carries the connection ID and snapshot hash. History records carry exact outcome revision, transcript source, handoff/connection IDs, actor and correlation. Historical revision views do not display an action targeting the latest revision.

The frontend catalog and provider routes use `features/integrations/integration-registry.ts`. A supported tool adds a catalog entry with a purpose, a workspace-scoped status reader and a lazy setup page. Task destinations can use the existing `ITaskDestinationAdapter` dispatch by provider ID. Document export and chat publishing require their own authorization, payload rules and delivery implementation. Their setup pages can reuse the catalog and workspace shell.

The browser retains an immutable key/hash after an ambiguous request response, refreshes stored status, disables double-submit and never automatically confirms a changed preview. Existing outcome/connection uniqueness protects reloads. Sensitive state is cleared/cancelled with the parent review scope/session; no payload is written to browser storage.

Run the standard Release warnings-as-errors build, backend tests against isolated PostgreSQL/RabbitMQ, format verification, frontend tests/build/changed-file Prettier and the ReviewBrowserHarness/helper. The harness alone replaces Jira with a synthetic adapter and runs the production handoff worker against real DB/broker. Browser coverage includes Unknown → verified synthetic reconciliation → reload, one create, permissions and responsive review; it is not proof of a Jira issue existing.

Still required for FR-09 completion: supplied Jira site/project/type/credentials, administrator-verified assignment policy, one authorized create in the designated test project, external issue inspection/ID/link and matching TeamTrace history. No credentials/site currently exist, so this gate stays pending. Phase 5 also retains real-model quality/provider-consent/evaluation gates.

Protocol references: [Jira issue create/get](https://developer.atlassian.com/cloud/jira/platform/rest/v3/api-group-issues/), [enhanced JQL search](https://developer.atlassian.com/cloud/jira/platform/rest/v3/api-group-issue-search/), [issue properties](https://developer.atlassian.com/cloud/jira/platform/rest/v3/api-group-issue-properties/), [email/API-token authentication](https://developer.atlassian.com/cloud/jira/platform/basic-auth-for-rest-apis/). These define HTTP shapes; they do not establish permissions or capabilities of a future test site.

Local verification (2026-11-03): Release solution/harness builds with warnings as errors, 196 backend tests (10 Domain, 8 Application, 178 API/integration; none skipped), 105 frontend tests, production build, matching EF snapshot and changed-file Prettier passed. Edge/Playwright acceptance passed with real PostgreSQL/RabbitMQ and production analysis/handoff workers, synthetic OIDC/model/Jira: preview, Unknown/reconciliation/reload, Failed/explicit retry, dedup create counts, history, source/role/archive/isolation and 320/768/1440px screenshots with no unexpected runtime errors. The test bridge also handles a disconnected Windows HttpListener response without exiting. No real Jira issue or real-model inference was exercised.
