# Analysis development and operations

Read [intake development](data-model/intake-development.md) for PostgreSQL, internal accounts, workspace bootstrap and HTTPS OIDC. Read [contract v1](analysis-contract.md) for ports, JSON, API, source and transaction guarantees.

## Configure and run

Use .NET SDK 8.0.424. Supply `ConnectionStrings__Database` to **both** API and worker, and apply migrations explicitly with the existing API `--migrate` command before either handles data. Startup does not create tables. Back up existing data before migration; use forward fixes once system analysis history exists rather than downgrading it into the older nonnullable human-actor schema.

Start PostgreSQL and RabbitMQ with `docker compose up -d postgres rabbitmq`. The optional `ai` Compose profile starts Ollama, but does not pull/select a model. Set `OLLAMA_MODEL` to the approved installed exact tag only after choosing a model and measuring its capacity. Compose maps the variables below into `Analysis__...`; direct `dotnet run` does **not** read `.env`.

| Environment / options | Default | Purpose |
| --- | --- | --- |
| `Analysis__Provider` / `ANALYSIS_PROVIDER` | `ollama` | Registered adapter name |
| `Ollama__BaseUrl` | `http://localhost:11434` outside Compose | Trusted configured endpoint; never supplied by API callers |
| `Ollama__Model` / `OLLAMA_MODEL` | empty | Explicit installed exact model tag |
| `Analysis__ContextWindow` / `ANALYSIS_CONTEXT_WINDOW` | 32768 | Capacity configured from model measurements |
| `Analysis__MaxInputBytes` / `ANALYSIS_MAX_INPUT_BYTES` | 16000 | Conservative whole-input UTF-8 budget, including prompt |
| `Analysis__MaxResponseBytes` / `ANALYSIS_MAX_RESPONSE_BYTES` | 8000 | Output bytes and conservative reserved output tokens |
| `Analysis__TimeoutSeconds` / `ANALYSIS_TIMEOUT_SECONDS` | 90 | Inference deadline saved on run |
| `Analysis__MaxAttempts` / `ANALYSIS_MAX_ATTEMPTS` | 3 | Total model attempts, not retries after the first |
| `Analysis__RetrySeconds` / `ANALYSIS_RETRY_SECONDS` | 10 | Exponential retry base; broker dispatch retries use this delay |
| `Analysis__LeaseSeconds` / `ANALYSIS_LEASE_SECONDS` | 120 | Run/outbox claim lifetime |
| `Analysis__HeartbeatSeconds` / `ANALYSIS_HEARTBEAT_SECONDS` | 20 | Renew current run token; must be less than half lease |
| `Analysis__PollMilliseconds` / `ANALYSIS_POLL_MILLISECONDS` | 1000 | Idle/error polling interval |
| `RabbitMq__Host`, `Port`, `Username`, `Password` | localhost, 5672, empty, empty | Broker connection; supply credentials securely |
| `RabbitMq__OperationTimeoutSeconds` | 15 | Bound connection/topology/confirm/ack IO |
| `RabbitMq__Exchange`, `Queue` | `teamtrace.analysis`, `teamtrace.analysis.requests` | Durable direct exchange/queue |
| `RabbitMq__DeadLetterExchange`, `DeadLetterQueue` | `teamtrace.analysis.dead`, `teamtrace.analysis.quarantine` | Durable fanout DLX and quarantine queue |

Limits are technical defaults, not a quality/performance SLA. Input+response budgets must not exceed the configured context window. With a replacement adapter, register its `IAnalysisModelAdapter` alongside existing adapters and choose its provider; changing that option never redirects old runs.

Run API and worker in separate terminals:

```bash
dotnet run --project src/backend/TeamTrace.Api --configuration Release --no-build
dotnet run --project src/backend/TeamTrace.Worker --configuration Release --no-build
```

Use the HTTPS auth profile for real browser cookie sessions. After authenticating, obtain a CSRF token, import VTT through intake, and POST an analysis request using that exact source ID and meeting version. Poll its Location. Retain the request key across network retries; use a new key only for deliberate regeneration.

The worker alone dispatches and consumes; API startup never registers a consumer. Each process uses one confirmed publisher channel and one manual-ack polling consumer channel, processes one run at a time, and renews its run lease independently. BasicGet polling is intentionally bounded to one outstanding inference per worker; QoS is set to 1, without claiming that it controls BasicGet. Scale with additional workers after measuring model capacity. Queue is durable, messages persistent, and publishing uses confirms/mandatory routing. Topology names must match between workers.

## Failures and recovery

New requests without an installed selected model return 503 and save nothing. Empty valid output succeeds with zero counts; schema/evidence/size errors fail without partial outputs. Model 5xx/429/network/timeout errors retry up to the configured total attempt limit. Missing/moved model, invalid schema/evidence and oversized input are terminal safe codes. All retries keep the captured reference. On worker shutdown or dependency/storage failure, an uncommitted delivery remains unacked; channel closure requeues it and lease recovery covers a lost broker delivery.

Dispatcher retries broker failures without losing the Pending row. A crash after publish before DB mark may publish duplicates; consumer run state deduplicates them. A crash after commit before ack does not rerun inference. Malformed/unknown-version/unknown-target envelopes go to quarantine, never a hot requeue loop. Inspect and repair the producer/configuration before an operator redrives quarantine; do not copy payloads into logs. Envelope contains IDs/version only, not transcript or credentials.

`/health` remains liveness and `/health/ready` remains **database/migration readiness only**. They do not establish model/broker/worker readiness. Inspect worker `AnalysisDependencyUnavailable` events, RabbitMQ queue/DLQ and consumer connection state, pending/expired `outbox_message` rows, and analysis status/error/attempt/lease metadata separately. The worker logs safe event codes without exception payloads. No model means inference is unverified even when database readiness is green.

## Verification

CI provisions PostgreSQL 16 and RabbitMQ 4.1, and registers a deterministic synthetic adapter **only in test hosts**. `TEAMTRACE_TEST_DATABASE` must point to a dedicated test DB using a test-only role allowed to create databases: analysis tests create uniquely named databases and drop **only those they created**; existing intake tests use the configured test DB. Never point this at production. `TEAMTRACE_TEST_RABBITMQ_HOST` is mandatory; port defaults to 5672, with test-only credentials `analysis` / `analysis-test-only`. Use an isolated broker/vhost: fixtures declare uniquely named test queues. Missing services fail tests instead of skipping them.

```bash
dotnet restore TeamTrace.sln
dotnet build TeamTrace.sln --configuration Release --no-restore -warnaserror
dotnet test TeamTrace.sln --configuration Release --no-build
dotnet format TeamTrace.sln --no-restore --verify-no-changes
docker compose --env-file .env.example config --quiet
```

Coverage includes clean/upgrade migrations with populated intake, authorization/CSRF/configuration failure, request-key concurrency/replay, source change/archive, actual broker confirms and duplicates, before-mark/before-ack crash boundaries, host stop/restart during model IO, lease renewal/fencing/recovery, durable backoff/exhaustion, poison quarantine, atomic DB failure rollback, strict schema/evidence validation and Ollama HTTP protocol/digest/size handling.

The [Phase 5 local model report](../verification/real-model.md) records real inference with the installed Qwen3 tag, captured digest, hardware, limits and remaining quality review. To evaluate another installed tag, repeat the [local demonstration](../verification/demo-runbook.md#local-real-model-demonstration) and record the same evidence. Choosing the model for a deployment still requires explicit configuration and capacity testing on that target.

Local verification on 2026-11-03: Release build with warnings as errors, 126 backend tests (4 Domain, 8 Application, 114 API/integration; none skipped), formatting, EF snapshot consistency, Compose syntax and local documentation links pass. Startup-configuration tests retain the actual validation assertion even when .NET DeferredHost races with failed-host disposal, by checking the captured OptionsValidationException.
