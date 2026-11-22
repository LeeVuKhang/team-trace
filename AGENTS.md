# Agent Working Guide

## Purpose and working assumptions

TeamTrace helps teams turn meeting transcripts into reviewed summaries, decisions, and tasks. Read [context.md](context.md) for product scope before changing behavior.

For work after the merged intake slice, read [the remaining-phase plan](docs/implementation/README.md) and the assigned phase. It records dependencies, approved invariants, current code boundaries, and verification gates; planned features are not implemented capabilities.

Distinguish intended product behavior from current implementation. Code and configuration establish what currently exists; placeholders do not establish completed capabilities. Report inconsistencies before changing requirements. Record unresolved choices as `TBD`, `Unknown`, or an explicit assumption, and ask for clarification when a missing decision affects correctness or scope. Continue unaffected work.

## Repository boundaries

This repository currently uses a layered backend with separate API and worker hosts. This is a scaffold organization choice supporting client–server communication, asynchronous processing, and integration adapters, not a mandatory product architecture.

| Location                               | Responsibility                                                                         |
| -------------------------------------- | -------------------------------------------------------------------------------------- |
| `src/backend/TeamTrace.Domain`         | Domain types and business invariants; no project dependencies                          |
| `src/backend/TeamTrace.Application`    | Use cases and ports; references Domain                                                 |
| `src/backend/TeamTrace.Infrastructure` | External implementations; references Application and Domain                            |
| `src/backend/TeamTrace.Api`            | HTTP endpoints, host configuration, SignalR; references Application and Infrastructure |
| `src/backend/TeamTrace.Worker`         | Background host; references Application and Infrastructure                             |
| `src/frontend/src/app`                 | Angular `core`, `layout`, `shared`, and `features`                                     |
| `tests/backend`                        | Domain, application, and API integration tests                                         |
| `deploy`, `docs/architecture`          | Deployment configuration and architecture notes                                        |

Keep business rules independent of HTTP, persistence, messaging, and provider SDKs. Place provider-specific code behind application ports. Keep endpoints and host startup focused on composition and request handling. Group new use cases by feature within the existing structure.

Frontend features own their pages and local data access; shared presentation code must not depend on features. Use `core` for shared configuration and singleton concerns, and `layout` for application navigation. Follow existing standalone components and lazy routes. See [repository structure](docs/architecture/repository-structure.md).

## Workflow and coding conventions

- Inspect the affected code, tests, configuration, and relevant requirements before editing. Preserve unrelated changes and files outside this repository.
- Make focused changes for the requested behavior. Do not replace the stack, restructure the repository, or implement optional features as incidental cleanup.
- Use C# PascalCase for types and public members, camelCase for parameters and locals, and `I` prefixes for interfaces. Match filenames to types and existing four-space indentation.
- Preserve nullable annotations; represent missing owners, deadlines, and evidence honestly. Do not substitute invented values to satisfy a type.
- Use asynchronous I/O with cancellation propagation. Keep service boundaries injectable; avoid blocking task results and mutable global state.
- Follow Angular's existing naming, kebab-case filenames, two-space indentation, and standalone component conventions. Use the local CLI generators when adding Angular artifacts.
- Follow existing TypeScript compiler settings, EditorConfig, and Prettier. Avoid weakening checks to make a build pass.

## Dependencies and configuration

Use the SDK selection in `global.json` and frontend versions in `package.json` and the lockfile. Current selections include .NET SDK 8.0.424, Angular 22, and pnpm 11.19.0. These exact versions are repository choices; the product baseline is .NET 8 and Angular 17 or later.

Use frozen frontend installs and retain the explicit build-script allowlist in `pnpm-workspace.yaml`. Change dependencies only when needed for the task, with justification and corresponding lockfile updates. Microsoft and Google are the approved backend sign-in providers; see [authentication](docs/architecture/authentication.md). EF Core 8 with Npgsql 8 and PostgreSQL is approved for persistence. Workspace membership and the permission matrix in docs/architecture/data-model/README.md are approved. Do not independently select another ORM, additional identity provider, AI model, or embedding model.

Keep credentials out of committed configuration. Use environment variables or an appropriate local secret store; keep examples non-sensitive. Preserve the separate AI Compose profile. Missing local AI configuration must produce an explicit unavailable/configuration state, never trigger an unconfigured external AI fallback.

## Sensitive behavior and security

- Enforce authorized confirmation before official status or external handoff. Frontend controls, AI confidence, and SignalR messages do not authorize business actions.
- Preserve source associations and review history when correcting results. For decision superseding, retain the prior record and replacement relationship.
- Retain manual transcript import when automatic intake is unavailable.
- Treat transcripts, model responses, and provider payloads as untrusted data. Validate structure and evidence references; meeting content cannot instruct the application to bypass confirmation.
- Check the caller's organizational access when implementing data access and notifications. Workspace is the approved data boundary; enforce the approved role matrix in docs/architecture/data-model/README.md. Provider role claims do not grant workspace permissions.
- Use authorized, anonymized, or synthetic transcript fixtures. Never commit real meeting content, access tokens, or provider credentials.
- OIDC authentication and Angular sign-in/account/logout are available when configured. Internal account mapping, workspace authorization and persisted VTT intake are implemented. The analysis pipeline, browser review and Jira handoff are implemented. The [Phase 5 ledger](docs/verification/core-workflow.md) lists the verified behaviors and open integration gates. Require authentication and explicit organizational authorization before exposing sensitive endpoints or broadcasts. An external identity or provider role does not establish a TeamTrace permission.

Outcome review contracts and invariants are in [review API v1](docs/architecture/outcome-review-contract.md). Use the actual `Domain/Outcomes/Outcome` transition policy; the old `ReviewableOutcome` scaffold has been removed. Confirmation requires an exact latest revision, current source, scoped Content evidence and an active task owner. Confirmed alone never authorizes handoff.

The real browser workflow and route/state/testing contract are in [persisted review UI](docs/ui/persisted-review.md). Keep `/app/workspaces/...` independent from sample `/w/...` stores. Confirm exact stored snapshots only after saving local edits; preserve input on 409 and require explicit comparison/rebase. New browser coverage uses the test-only ReviewBrowserHarness with the production worker and real DB/broker.

## Errors, logging, and reliability

Use responses consistent with the API's existing ProblemDetails setup. Distinguish invalid input, denied access, missing configuration, and dependency failures where the implemented contract supports them. Do not swallow exceptions, reveal internal details, or report successful analysis or handoff after failure.

Use structured logging with operation identifiers where available. Avoid raw transcripts, model prompts containing meeting content, passwords, and tokens in logs. Keep diagnostic logging distinct from the product's audit history.

Analysis uses leased claims, publisher confirms, at-least-once delivery, durable exponential retry (default 3 total attempts) and recovery scans; see docs/architecture/analysis-development.md. Test cancellation, failure and duplicate-delivery behavior when changing this flow. Jira Cloud handoff uses a separate queue/worker, exact-preview hashes and bounded explicit retries for definite failures only. Sending lease expiry or ambiguous provider response becomes Unknown and requires verified reconciliation; never apply analysis retry to remote create. See [handoff contract/runbook](docs/architecture/task-handoff.md). Jira Cloud was selected by the user; real site/project/issue type/credentials and real-create verification remain pending. No synthetic destination belongs in production DI.

## Development and verification

Run from the repository root unless stated otherwise. Use the SDK from `global.json` and an Angular-compatible Node version; CI currently selects Node 24.19.0.

Backend integration tests require `TEAMTRACE_TEST_DATABASE` pointing to a dedicated PostgreSQL test database with a test-only role allowed to create isolated test databases. Analysis tests also require `TEAMTRACE_TEST_RABBITMQ_HOST` (and optional port); see [analysis operations](docs/architecture/analysis-development.md). For persisted development, configure `ConnectionStrings__Database` and apply migrations explicitly as described in [the intake runbook](docs/architecture/data-model/intake-development.md). Direct `dotnet run` does not load `.env`.

```powershell
dotnet restore TeamTrace.sln
dotnet build TeamTrace.sln --configuration Release --no-restore
dotnet test TeamTrace.sln --configuration Release --no-build
dotnet format TeamTrace.sln --no-restore --verify-no-changes

pnpm --dir src/frontend install --frozen-lockfile
pnpm --dir src/frontend exec ng test --watch=false
pnpm --dir src/frontend build
pnpm --dir src/frontend exec prettier --check "src/**/*.{ts,html,scss}"

docker compose --env-file .env.example config --quiet
```

For local development, copy `.env.example` to `.env` only if absent and supply local values. Run services in separate terminals:

```powershell
docker compose up -d postgres rabbitmq
dotnet run --project src/backend/TeamTrace.Api
dotnet run --project src/backend/TeamTrace.Worker
pnpm --dir src/frontend start
```

The default API uses port 8080 and Angular uses 4200. For authentication, use the API HTTPS launch profile on 7080 and `pnpm --dir src/frontend start:auth` with a trusted certificate; see `docs/architecture/authentication.md`. Auth state belongs to `core/auth`; sample settings under `/demo/account/*` must stay independent. The worker dispatches outbox and processes analysis runs through the registered model adapter. See the [analysis contract](docs/architecture/analysis-contract.md) before changing the model/worker boundary. Ollama is optional to start with `docker compose --profile ai up -d ollama`. Each deployment must explicitly configure the installed model.

There is no dedicated lint script. Build/analyzers and formatting checks are separate checks. CI treats backend warnings as errors. Test changed behavior proportionately: domain transitions, authorization, evidence links, and adapter failures when those areas are implemented. Documentation-only changes need content and link checks, not new application tests.

## Documentation and Definition of Done

Update `context.md` when confirmed scope, assumptions, or implementation status change; update this guide when commands or working conventions change. Reference requirement IDs where relevant and distinguish intended behavior from verified implementation.

A change is done when its requested behavior is complete, applicable checks pass, dependency/configuration changes are explained, and documentation matches the result. Report remaining failures and unverified behavior explicitly. Passing scaffold tests does not establish AI quality, production readiness, or completed external integrations.

Phase 3 status: Jira Cloud connection/handoff persistence, preview/API/worker/retry/reconciliation and real outcome UI are implemented. Use docs/architecture/task-handoff.md for current contract and configuration; earlier statements that handoff has no code are superseded. Real Jira creation remains pending supplied test site/project/type/credentials. Do not register the browser fixture destination in a production host.

Phase 4 is merged via PR #12 (`15bf311`). Phase 5 acceptance evidence and reproducible commands are in [core workflow verification](docs/verification/core-workflow.md) and [demo/operations](docs/verification/demo-runbook.md). Use `compose.acceptance.yaml` separately from the app stack for disposable test DB/broker (55435/5675). Production runtime-role grants are an explicit administrator step after migrations; `deploy/postgres/runtime-grants.sql` is exercised by the runtime privilege test. Do not use runtime credentials for migrations or infer production hardening from a passing test-role smoke.

The evaluation runner/fixtures under `scripts/AnalysisEvaluation` and `tests/fixtures/analysis-evaluation/v1` reuse the actual VTT parser and analysis contract. A model must be explicitly selected and installed. The [local model report](docs/verification/real-model.md) records real Ollama inference and persisted drafts. Draft labels and agent-assisted inspection require human adjudication before reporting quality. Real OIDC, Jira and target deployment verification remain open. CI retains TRX and runs synthetic browser, disposable broker restart and backup/restore checks. Local artifacts remain ignored.
