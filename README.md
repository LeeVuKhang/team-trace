# TeamTrace

TeamTrace is an AI-assisted meeting analysis and task-management platform. AI output remains a draft until an authorized user reviews its source evidence and confirms or rejects it.

This repository starts as a modular monolith with a separate background worker. That keeps the capstone scope deployable while preserving clean boundaries for database, messaging, AI, and external-platform adapters.

## Technology baseline

- ASP.NET Core on .NET 8 for the API and background worker
- Angular 22 (within the proposal's Angular 17+ constraint) for the web application
- PostgreSQL 16 with pgvector for relational data and future semantic retrieval
- RabbitMQ for asynchronous transcript-processing jobs
- SignalR for real-time processing notifications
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

Set `TEAMTRACE_TEST_DATABASE` to a dedicated PostgreSQL test database before backend tests; CI supplies its own PostgreSQL service. See the intake runbook for setup and browser verification.

```powershell
dotnet restore TeamTrace.sln
dotnet build TeamTrace.sln --no-restore
dotnet test TeamTrace.sln --no-build
pnpm --dir src/frontend exec ng test --watch=false
pnpm --dir src/frontend build
docker compose --env-file .env.example config --quiet
```

Microsoft/Google browser sign-in, session display and CSRF-protected logout are connected to the backend when providers are configured. Start at `/login`; sample workspaces remain available at `/workspaces` without signing in. See [authentication setup](docs/architecture/authentication.md) for HTTPS development and provider registration. Real provider browser sign-in still requires verification with credentials.

Internal OIDC accounts, workspace authorization, VTT intake, analysis/outbox/worker, persisted outcome review and Jira handoff code are implemented across 15 tables; the authenticated UI starts at `/app/workspaces`. Analysis/browser validation uses synthetic model/provider fixtures. Real-model inference, Microsoft/Google consent and a real Jira create remain unverified. See [handoff configuration and open verification gate](docs/architecture/task-handoff.md) and [the phase plans](docs/implementation/README.md).
