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

The original proposal and design/reference artifacts remain one level above this repository so source code is isolated from academic working files.

## Local development

Prerequisites: .NET 8 SDK, Node.js 24.15+ and pnpm 11.19.0. Docker Desktop is only required for the supporting services or the full container stack.

```powershell
Copy-Item .env.example .env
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

```powershell
dotnet restore TeamTrace.sln
dotnet build TeamTrace.sln --no-restore
dotnet test TeamTrace.sln --no-build
pnpm --dir src/frontend test -- --watch=false
pnpm --dir src/frontend build
docker compose --env-file .env.example config --quiet
```

The current scaffold proves project wiring and core review-state behavior. It does not claim that provider integrations, persistence, queue consumers, authentication, or AI inference are implemented yet.

