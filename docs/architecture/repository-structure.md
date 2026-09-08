# Repository structure

## Architecture choice

TeamTrace begins as a modular monolith with two executable hosts: `TeamTrace.Api` and `TeamTrace.Worker`. This matches the capstone's core workflow without introducing operational overhead from premature microservices. A module can be extracted later only when its deployment or scaling needs are demonstrated.

## Backend dependency direction

```text
TeamTrace.Api ---------> TeamTrace.Application <--------- TeamTrace.Worker
      |                           ^                             |
      v                           |                             v
TeamTrace.Infrastructure --------+-----------------------------+
      |
      v
TeamTrace.Domain <--------------- TeamTrace.Application
```

The enforced project references are simpler than the drawing:

- `Domain` has no project dependencies.
- `Application` depends only on `Domain`.
- `Infrastructure` implements ports from `Application` and may use domain types.
- `Api` and `Worker` are composition roots; they may reference `Application` and `Infrastructure`.

Provider SDK types must not cross into `Domain` or `Application`. Microsoft Teams, Jira, Slack, Ollama, RabbitMQ, PostgreSQL, and future providers belong behind adapters in `Infrastructure`.

## Backend placement rules

- Organize use cases by feature under `Application`, such as `Meetings`, `Review`, and `Handoffs`.
- Keep entities, value objects, and invariants in `Domain`; do not put HTTP, database, or provider code there.
- Keep EF Core mappings and migrations under `Infrastructure/Persistence` when persistence is added.
- Keep queue publishers/consumers under `Infrastructure/Messaging`; the worker host only coordinates lifetime and dependency injection.
- Keep API endpoints thin. They validate transport input, call an application use case, and translate the result to HTTP.
- Treat AI output as a proposal. Only confirmed outcomes are eligible for external handoff.

## Frontend placement rules

- `core/` contains singleton cross-cutting concerns such as API configuration, authentication state, and HTTP interceptors.
- `layout/` contains application chrome and router outlets.
- `features/` contains independently routed business areas. Each feature owns its pages, data access, and feature-local UI.
- `shared/` contains reusable presentational components and types with no feature-specific behavior.
- Keep non-primary feature routes lazy-loaded.

## Scope boundary

The initial directories reserve clean extension points but do not pretend integrations are complete. Persistence, RabbitMQ consumers, JWT/OAuth flows, Ollama prompts, Teams/Jira adapters, Whisper, and RAG should be added through reviewed vertical slices with tests.

