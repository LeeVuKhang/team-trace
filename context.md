# TeamTrace Project Context

This document summarizes intended product behavior; the current repository status is described separately below. See [AGENTS.md](AGENTS.md) for development instructions.

## Purpose and actors

TeamTrace reduces the effort of reviewing long meetings and identifying actionable outcomes. Discussions and execution span platforms, obscuring ownership, confirmation, and task origins.

It proposes summaries/tasks from transcripts and supports authorized evidence review, correction, and confirmation. It complements meeting platforms and project-management tools; execution remains in the destination system.

Approved organizational roles are Owner, Manager, Member, and Viewer. Authorized reviewers inspect evidence and accept, correct, or reject drafts. Task owners are accountable for confirmed commitments. Workspace membership and permissions follow the approved data-design baseline.

## Functional scope

| Requirements | Intended capability                                                                                                                                                                        |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| FR-01–FR-02  | Import supported transcripts, including VTT, or receive meeting data through configured integrations. Manual import remains available when automatic intake is unavailable.                |
| FR-03–FR-04  | Generate draft summaries and identify potential decisions/tasks, including descriptions, owners, and deadlines where identifiable.                                                         |
| FR-05–FR-06  | Filter extracted tasks and inspect supporting transcript sections, including speaker and timestamp information where available.                                                            |
| FR-07–FR-08  | Allow authorized correction, confirmation, or rejection. Unconfirmed output remains draft and cannot become official or be handed off as confirmed tasks.                                  |
| FR-09–FR-10  | Transfer confirmed tasks through configured destinations, retain external references where available, and record proposals, corrections, reviews, and integration actions chronologically. |
| FR-11        | As a secondary capability, maintain a Decision Ledger and preserve earlier decisions with superseding relationships.                                                                       |

The complete transcript-to-reviewed-task workflow is the priority. Complex governance, conflict resolution, workload management, extensive analytics, and broad integration coverage are secondary. Whisper transcription is optional; RAG-based decision search and conflict support are extensions.

A full conferencing system or replacement project-management platform is outside scope. Teams is a potential source, Jira a potential destination, and Slack another possible provider. Completion depends on APIs, time, and priorities.

## Architecture and workflow

The intended design uses client–server communication, asynchronous analysis, and integration adapters.

1. A user uploads a supported transcript, or a configured integration supplies meeting data.
2. The backend coordinates processing through RabbitMQ.
3. AI analysis generates draft summaries, decisions, and tasks.
4. Results are associated with supporting transcript spans.
5. An authorized reviewer checks evidence, filters tasks, and corrects, confirms, or rejects proposals.
6. Confirmed outcomes become official; confirmed tasks may be handed to a configured execution system.
7. Evidence associations, review events, and integration history preserve traceability.

SignalR complements API communication with notifications; notifications do not replace backend confirmation controls. No autonomous-agent or orchestration framework is prescribed.

| Technology                | Proposed responsibility                                                            |
| ------------------------- | ---------------------------------------------------------------------------------- |
| ASP.NET Core on .NET 8    | Requests, authorization, review, processing coordination, and handoff              |
| Angular 17 or later       | Transcript submission, result inspection, filtering, evidence access, and review   |
| PostgreSQL with pgvector  | Relational records and support for vector retrieval                                |
| RabbitMQ                  | Asynchronous transcript-processing work                                            |
| SignalR                   | Server-to-client notifications                                                     |
| JWT / OAuth 2.0 / RBAC    | Backend authentication / controlled external access / organizational authorization |
| Ollama                    | Locally deployable language-model processing                                       |
| Docker and Docker Compose | Baseline on-premise deployment                                                     |
| Whisper, optional         | Local audio transcription                                                          |

EF Core 8/Npgsql 8 is selected; the language model remains unresolved; a microservice topology is not a requirement.

## Non-functional requirements and constraints

- **NFR-01–NFR-02:** Organizational authorization governs access and confirmation. Sensitive content supports local AI processing; external AI requires explicit configuration and cannot be a silent fallback.
- **NFR-03–NFR-04:** Distinguish drafts from confirmed results. Users inspect evidence and correct uncertain output; extracted owners and deadlines are not verified facts.
- **NFR-05–NFR-06:** Preserve evidence/review associations and isolate provider communication through adapters.
- **NFR-07–NFR-09:** Support asynchronous processing, the specified stack, and on-premise deployment. Performance and concurrency targets require separate evaluation.

AI may misinterpret Vietnamese names, speakers, implicit responsibilities, and deadlines. Representative, anonymized, or mock transcripts may be needed because enterprise data access is limited. Evaluate summaries, extraction, human review, and integration reliability; numerical success thresholds are unspecified.

On-premise processing is the baseline; SaaS is an optional direction. Workspace is the approved isolation boundary for the capstone.

## Domain terminology

- **Draft:** An AI proposal awaiting authorized review.
- **Source span:** Supporting transcript segment with speaker and timestamp where available.
- **Commitment:** Human-confirmed action item with an accountable owner and optional deadline/external reference.
- **Audit trail:** Chronological proposals, corrections, review outcomes, and integration actions.
- **Decision Ledger:** Official decisions with evidence, status, review history, and superseding relationships.
- **Supersede:** Replace a decision with a later approved decision while preserving the earlier record.

Vector similarity is not proof of correctness or conflict and cannot authorize an outcome.

## Current repository status

Current baseline (2026-11-15): `origin/main` at `15bf311` includes merged intake, analysis, persisted review, Jira Cloud handoff code and FR-11 Decision Ledger (PR #12). The 15-table schema retains immutable source/outcome revisions, scoped evidence, human review history and bounded/fenced asynchronous processing. The authenticated workflow begins at `/app/workspaces`; sample `/w/...` pages remain separate.

Phase 5 on `test/core-workflow-acceptance` adds synthetic acceptance/evaluation fixtures, a production-contract evaluation runner, tested runtime DB grants, backup/restore and actual broker restart checks, CI evidence retention and repeatable runbooks. See the [evidence ledger](docs/verification/core-workflow.md) and [demo runbook](docs/verification/demo-runbook.md). The [local model report](docs/verification/real-model.md) records real Ollama inference and source-linked Draft persistence through the normal analysis path. New Ollama runs use prompt 2 and output schema 1. Nine synthetic VTT fixtures have draft labels awaiting human review and numerical quality/performance thresholds remain TBD. Real Microsoft/Google browser consent, Jira creation and target deployment/TLS/session-key persistence remain open.

The [phase plans/status](docs/implementation/README.md) explain dependencies and historical milestones. Later current-status updates take precedence over older snapshot descriptions below; do not recreate implemented features from those historical statements.

Active signed-in users can create a workspace in `/app/workspaces` and become its first Owner. Each account can create up to two workspaces through the app. Membership in others' workspaces does not count. See [workspace creation and membership](docs/architecture/data-model/intake-development.md#workspace-creation-and-membership).

### Historical snapshots through 2026-09-28

The following dated descriptions and test counts record earlier work; later implementation status above takes precedence. In particular, their statements about missing persistence/membership and an undefined permission matrix are historical, not instructions to recreate or redesign the merged intake slice.

Long transcript analysis supports compact cue input, checkpointed extraction with configurable concurrency, deterministic matching of exact duplicates, selective model reconciliation, and summary generation from notes and surviving outcomes. Draft detail resolves evidence-backed dates against the meeting timezone and shows a workspace member match only when the active display name is unique. Upload creates a job with progress and an unreconciled preview. The draft/evidence and human review boundaries still apply. See the [analysis contract](docs/architecture/analysis-contract.md) and [operations runbook](docs/architecture/analysis-development.md).

Snapshot: 2026-09-28. The layered .NET 8 scaffold has API and worker hosts. Angular 22 provides the landing page, Microsoft/Google sign-in, a workspace directory, and lazy routes under `/w/:workspaceId` for Home, meetings, transcript preview, evidence review, confirmed outcomes, handoff, and history.

The approved UI extension adds workspace details, sample membership/invitations, Jira/Teams configuration previews, personal profile/preferences/security status, in-app sample notifications, workspace search, and help. Shared presentation components provide consistent forms, feedback, lists, menus, dialogs, and actions. Workspace management and these supporting pages are UI proposals, not additional mandatory requirements inferred from the source document. Role labels still do not establish a permission matrix.

Workspace data is separated in the v3 browser-session directory; existing v2 data migrates into Product team while its original key is retained. Legacy deep links redirect to that workspace. Profile/preferences are shared across workspaces. Imported transcript text remains in memory per workspace. The UI reports when storage is unavailable.

The API has health/system endpoints, OIDC authentication endpoints, and an empty SignalR hub that requires authentication. This historical UI snapshot predates the intake/analysis updates below. The current worker dispatches and consumes analysis work; internal accounts, workspace authorization, intake, draft/evidence/activity persistence now exist. Real-model inference, notification delivery, browser review UI and external handoff are still pending; the later 2B update supplies backend review. Real account pages use backend cookie sessions, while demo account settings remain local under `/demo/account/*`; invitations send no emails; integration configuration does not connect providers; handoff copies only confirmed sample tasks.

Backend foundation update (2026-09-27): API errors now use safe ProblemDetails responses with a trace ID shared by response headers and structured request logs. CORS options and the existing RabbitMQ/Ollama connection settings are validated at startup; infrastructure validation is shared by API and worker. Models and credentials remain optional while adapters are absent. The 39 backend tests, Release build with warnings as errors, and formatting verification pass without external services. See [backend foundation](src/backend/README.md) for contracts, configuration, and commands.

Authentication update (2026-09-27): Microsoft and Google were selected for backend sign-in. OIDC Authorization Code with PKCE creates a secure cookie session and exposes the current external identity; logout requires antiforgery validation. Providers are disabled until configured. Microsoft uses an explicit directory GUID; support across multiple directories is deferred pending a tenant policy. Cookies are an implementation choice for browser sessions; bearer-token APIs remain unresolved. This adds no database or workspace role rules. All 81 backend tests, the Release build with warnings as errors, and formatting verification pass. Provider app registrations and real browser sign-in remain unverified; the frontend connection is described below. See [authentication](docs/architecture/authentication.md) for contracts, setup and verification scope.

The UI polish adds compact tablet navigation, readable shared colors and input boundaries, responsive evidence panels, and keyboard focus fixes for menus, dialogs, the skip link, and page navigation. The 26 unit/routing tests and production build pass. Focused browser verification covers 23 routes at five widths (320–1440px), menu/dialog/drawer keyboard operation, and shared color contrast. It records no runtime errors, data-submission requests, or changes to sample data. This does not establish full screen-reader coverage or production accessibility conformance. See [UI accessibility notes](docs/ui/accessibility-polish.md) for the verification scope and [workspace UI notes](docs/ui/workspaces.md) for the routes and data boundaries.

The shared-component refactor now applies the existing buttons, page headers, form fields, feedback and empty states to the original Auth/meeting/review/handoff pages. It also consolidates repeated list styles. Component integration checks cover the projected controls and their existing preview actions; feature class bodies and backend/core files remain unchanged. See [component standardization notes](docs/ui/component-standardization.md) and the [shared UI guide](src/frontend/src/app/shared/README.md).

Frontend authentication update (2026-09-28): `/login` discovers enabled providers and starts browser navigation to backend OIDC. `/account/profile` and `/account/security` require a verified session and display read-only identity. Session checks run on route entry, browser reload and returning to the account tab. Network failures offer retry; 401 redirects to sign-in. Logout obtains CSRF protection and waits for the backend result. Auth state stays in memory and never modifies sample profiles, memberships or review history. Legacy password forms now redirect to provider guidance. Browser callback errors redirect to fixed frontend messages; JSON clients retain the existing error contract. Validation for this connection passed 63 frontend tests, 89 backend tests, production/auth builds, changed-file formatting and focused Edge browser checks at 320/768/1440px. Browser identity/session scenarios used synthetic HTTP responses. Providers are disabled by default. Real provider browser sign-in and production TLS remain unverified until credentials and deployment configuration are supplied.
## Unresolved decisions

Microsoft sign-in update (2026-12-07): the user selected the `common` authority (personal Microsoft accounts plus work/school accounts from any directory) as an option alongside a single directory GUID. Each token's issuer must match its own `tid`; sign-in still grants no workspace permission. Verified with synthetic provider tokens; real Microsoft sign-in depends on the app registration described in [authentication](docs/architecture/authentication.md). With `common`, Outlook connection accepts the account's own verified tenant (synthetic-token tests only; real Graph consent with a personal account is unverified). Local setup copies `MICROSOFT_*` from `.env` into user secrets via `scripts/set-local-auth-secrets.ps1`.

`TBD`: internal account linking and session revocation; a Microsoft tenant allow-list policy and bearer-token API requirements; AI model and measured model limits (prompt/schema v1 are implemented in the analysis contract); embeddings and formats beyond VTT remain deferred; Jira Cloud site/project/type/permissions/credentials and verified assignment mappings; production tuning of retry/lease defaults; retention/purge; evaluation datasets and targets. Jira Cloud is the selected handoff provider. The phase plans propose measurable evaluation criteria without claiming approved numerical thresholds.

Analysis update (2026-11-03, phase 2A): five new tables bring the schema to 13. Scoped CSRF-protected analysis run APIs capture a fixed transcript revision and model reference; the worker uses RabbitMQ confirmed publishing, durable outbox, manual ack, leased/fenced claims, heartbeat, finite exponential retries and recovery scans. Validated output commits Draft outcomes, immutable revisions, scoped evidence and System activities atomically. `IAnalysisModelAdapter` is replaceable through DI; Ollama implements the production HTTP adapter, and tests register synthetic adapters only. The pipeline is verified against real PostgreSQL/RabbitMQ with synthetic inference; actual selected-model inference is **not verified**, and no model was selected or downloaded. Review/confirm/handoff and real review UI remain later phases. See [contract v1](docs/architecture/analysis-contract.md) and [operations](docs/architecture/analysis-development.md).

Outcome review update (2026-11-03, phase 2B): scoped backend APIs now provide run-separated outcome reads, latest-before-filter task queries, exact historical revisions/evidence, manual Draft creation, append-only correction, authorized Confirm/Reject and cursor-paged meeting activity. Confirmation validates latest version/revision, current source and active workspace task owner in a transaction; review is terminal and human-attributed. Source replacement preserves earlier snapshots and history. Duplicate title matches are advisory only. The schema remains 13 tables, with a new migration enforcing terminal-review uniqueness and human/reason audit constraints. See [review contract v1](docs/architecture/outcome-review-contract.md). This is the backend portion of FR-05–08/10; the subsequent 2C update supplies browser review with synthetic pipeline validation, handoff remains phase 3, and real-model inference remains unverified.

Persisted review UI update (2026-11-03, phase 2C): `/app/workspaces/:workspaceId/meetings/:meetingId` and run/outcome deep links now connect real intake, analysis, exact evidence, draft correction, member assignment, Confirm/Reject and history. URL-selected snapshots survive reload; local unsaved text remains separate from stored revisions. Access/session changes clear sensitive state, conflicts require deliberate comparison, and polling is finite/cancelled on route/tab changes. Member picker/search pages real active workspace users and outcome filtering runs on the server. Production-build browser checks exercise PostgreSQL/RabbitMQ and the production worker with synthetic OIDC/model fixtures, including ambiguous run receipt, segment 201/member page 2, two-tab conflict, role/source changes, archive/isolation and responsive keyboard behavior. See [UI/runbook](docs/ui/persisted-review.md). This verifies the interactive pipeline with synthetic inference; selected-model quality/real provider consent remain unverified, and handoff/ledger remain later phases.

Task handoff update (2026-11-03, phase 3): the user selected Jira Cloud; no site/project/type/credentials are available yet. Fifteen-table persistence, workspace-scoped deployment-approved connections, exact confirmed-revision preview/hash, atomic handoff/outbox/history, a separate RabbitMQ handoff worker and real persisted UI are implemented. Definite failures permit bounded explicit retry; ambiguous create responses and expired Sending leases remain Unknown until server-verified reconciliation. Unknown never blindly reopens create. Jira HTTP protocol and synthetic provider fixtures do not establish real Jira creation; FR-09 remains pending that external verification gate. See [handoff contract and configuration](docs/architecture/task-handoff.md). This update supersedes older descriptions that handoff has no implementation.

Decision Ledger update (Phase 4, FR-11 / UC-07). The persisted workspace ledger shows confirmed decisions and derives effectiveness from confirmed replacements. Owner/Manager can confirm a Decision draft as the replacement for an effective decision in the same workspace. Each decision retains its own source, evidence, revision and review history. See the [Decision Ledger contract and acceptance cases](docs/implementation/phase-4-decision-ledger.md).

## Personal Microsoft Outlook integration

When deployment enables the optional Microsoft Graph integration, a Microsoft user in the configured work or school tenant can connect Outlook through separate delegated consent. Workspace writers can import selected calendar events and owners or managers can export confirmed meeting results to personal Outlook drafts or a personal follow-up event. This preserves manual VTT intake, Google sign-in and the separate Jira workspace destination. Automated verification uses synthetic OIDC and Graph. Live tenant verification is tracked in the [Outlook runbook](docs/architecture/microsoft-outlook.md).

Automatic Outlook calendar (user-selected 2026-12-14): each user can opt in from the account panel (requires `Calendars.ReadWrite`). Confirmed tasks they own with a due date become all-day personal events, and meetings scheduled in TeamTrace with a future start become events for every opted-in member; no invitations are sent and Microsoft Teams shows the same calendar. A new Team calendar page shows the workspace's meetings and confirmed task due dates. Assumptions: the opt-in is the user's authorization for these writes; later changes, cancellation or superseding do not update events already created. Verified with synthetic OIDC/Graph integration tests only; live Graph writes remain unverified.

Workspace invitations, people management and notifications (user-selected 2026-12-14; previously deferred): Owners create a single-use invite link for one email address and a Manager, Member or Viewer role. The link expires after 7 days and Owners can revoke it. Only the SHA-256 hash of the token is stored. The token travels in the URL fragment and request bodies, never in request paths, so diagnostic logs cannot capture it. The secret link is the credential: provider email claims are not treated as verified identity, and a signed-in email that differs from the invited address is refused as a likely wrong account. TeamTrace does not send email; Owners copy the link or open a prepared message in their own mail client. Owners change roles and remove or restore access on the members page, within the existing last-active-Owner rule; owners cannot remove themselves. A header notification bell shows the last 30 days of relevant activity from the user's active workspaces (automatic analysis, Jira and Outlook results, and teammates' meeting, transcript, review and joining actions), with an unread count cleared when opened. Notifications come from the same audit events as History and never authorize actions. Verified with synthetic OIDC integration tests and component tests.

Live real-account verification (2026-12-14): with the developer's own Microsoft account, sign-in, automatic Outlook calendar entries, Outlook import, an Outlook email draft, local Qwen3 analysis and a Jira Cloud issue were exercised end to end on a local stack. This is a single manual demonstration, not production verification.

Workspace Owners can connect one Jira Cloud project through Atlassian OAuth once the TeamTrace deployment enables it. The connection validates project access and issue type, and confirmed handoffs use the project's Jira assignment defaults. Deployment-managed Jira connections remain supported. Live Atlassian consent and issue creation require a configured app and a designated test project. See the [Jira handoff runbook](docs/architecture/task-handoff.md).
