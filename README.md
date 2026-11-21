# TeamTrace

TeamTrace is an AI-assisted meeting analysis and task-management platform. AI output remains a draft until an authorized user reviews its source evidence and confirms or rejects it.

This repository starts as a modular monolith with a separate background worker. That keeps the capstone scope deployable while preserving clean boundaries for database, messaging, AI, and external-platform adapters.

## Technology baseline

- ASP.NET Core on .NET 8 for the API and background worker
- Angular 22 (within the proposal's Angular 17+ constraint) for the web application
- PostgreSQL 16 with pgvector for relational data and future semantic retrieval
- RabbitMQ for asynchronous transcript-processing jobs
- Authenticated SignalR hub scaffold; current processing status uses API polling
- Ollama for explicitly configured local AI processing
- Docker Compose for the on-premise development baseline

Whisper-based audio transcription and RAG/conflict support remain optional extensions. Manual transcript upload is the baseline intake path.

## Repository map

```text
src/
  backend/
    TeamTrace.Api/             HTTP API, authorization boundary, SignalR hubs
    TeamTrace.Application/     Use cases and ports
    TeamTrace.Domain/          Business rules and domain state
    TeamTrace.Infrastructure/  PostgreSQL, RabbitMQ, AI and provider adapters
    TeamTrace.Worker/          Asynchronous transcript-processing host
  frontend/                    Angular web application
tests/
  backend/                     Domain, application and API tests
deploy/                        Database and web-server configuration
docs/architecture/             Architecture decisions and placement rules
```

The detailed dependency rules are in [docs/architecture/repository-structure.md](docs/architecture/repository-structure.md).

Start remaining implementation work with [the phase plans and agent handoff context](docs/implementation/README.md). They continue the approved data design from the merged workspace/VTT intake slice.

The original proposal and design/reference artifacts remain one level above this repository so source code is isolated from academic working files.

## Local development

Prerequisites: .NET 8 SDK, Node.js 24.15+ and pnpm 11.19.0. Docker Desktop is only required for the supporting services or the full container stack.

Copy `.env.example` only if `.env` is absent. For persisted workspace/VTT development, follow [the intake runbook](docs/architecture/data-model/intake-development.md) for process configuration, explicit migrations and initial Owner bootstrap; direct `dotnet run` does not load `.env`.

```powershell
if (!(Test-Path .env)) { Copy-Item .env.example .env }
docker compose up -d postgres rabbitmq
dotnet run --project src/backend/TeamTrace.Api
dotnet run --project src/backend/TeamTrace.Worker
pnpm --dir src/frontend start
```

Open the web app at `http://localhost:4200`, the API at `http://localhost:8080`, and RabbitMQ management at `http://localhost:15672`.

Start the optional local AI service only when a model has been explicitly selected:

```powershell
docker compose --profile ai up -d ollama
```

## Verification

Set `TEAMTRACE_TEST_DATABASE` to a dedicated PostgreSQL test database and `TEAMTRACE_TEST_RABBITMQ_HOST` (optional port) before backend tests; CI provisions both services. The [Phase 5 demo/operations runbook](docs/verification/demo-runbook.md) includes an isolated local acceptance Compose stack, full checks, browser workflow, runtime-role grants, actual broker restart and backup/restore commands.

```powershell
dotnet restore TeamTrace.sln
dotnet build TeamTrace.sln --no-restore
dotnet test TeamTrace.sln --no-build
pnpm --dir src/frontend exec ng test --watch=false
pnpm --dir src/frontend build
docker compose --env-file .env.example config --quiet
```

Microsoft/Google browser sign-in, session display and CSRF-protected logout are connected to the backend when providers are configured. Start at `/login`; sample workspaces remain available at `/workspaces` without signing in. See [authentication setup](docs/architecture/authentication.md) for HTTPS development and provider registration. Real provider browser sign-in still requires verification with credentials.

Internal OIDC accounts, workspace authorization, VTT intake, analysis/outbox/worker, persisted outcome review, Jira handoff and Decision Ledger are implemented across 15 tables. The authenticated UI starts at `/app/workspaces`. The [Phase 5 evidence ledger](docs/verification/core-workflow.md) records synthetic browser/operational checks and a [real Ollama model evaluation and draft persistence smoke](docs/verification/real-model.md). The synthetic evaluation labels await human review. Microsoft/Google consent, a real Jira create and target deployment/TLS/session-key persistence also remain open. See [handoff configuration](docs/architecture/task-handoff.md) and [phase status](docs/implementation/README.md).
