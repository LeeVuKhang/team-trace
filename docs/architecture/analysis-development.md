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
| `Analysis__ContextWindow` / `ANALYSIS_CONTEXT_WINDOW` | 12288 | Configured context token capacity. Verify allocation on the target model and GPU. |
| `Analysis__MaxInputBytes` / `ANALYSIS_MAX_INPUT_BYTES` | 16000 | Conservative whole-input UTF-8 budget, including prompt |
| `Analysis__MaxResponseBytes` / `ANALYSIS_MAX_RESPONSE_BYTES` | 8000 | Hard limit on output UTF-8 bytes |
| `Analysis__MaxOutputTokens` / `ANALYSIS_MAX_OUTPUT_TOKENS` | 2048 | Generation token budget reserved within context |
| `Analysis__EnableLongTranscripts` / `ANALYSIS_ENABLE_LONG_TRANSCRIPTS` | true | Enable the long-transcript pipeline for new Ollama runs that exceed the single-call budget |
| `Analysis__MapParallelism` / `ANALYSIS_MAP_PARALLELISM` | 1 | Maximum concurrent extraction calls per run. Match available Ollama slots and GPU memory. |
| `Analysis__Think` / `ANALYSIS_THINK` | unset | Optional Ollama thinking override. Set false for a thinking-capable model after verifying the extract and summary contracts. |
| `Analysis__TimeoutSeconds` / `ANALYSIS_TIMEOUT_SECONDS` | 90 | Inference deadline per model call, saved on run |
| `Analysis__MaxAttempts` / `ANALYSIS_MAX_ATTEMPTS` | 3 | Total model attempts, not retries after the first |
| `Analysis__RetrySeconds` / `ANALYSIS_RETRY_SECONDS` | 10 | Exponential retry base; broker dispatch retries use this delay |
| `Analysis__LeaseSeconds` / `ANALYSIS_LEASE_SECONDS` | 120 | Run/outbox claim lifetime |
| `Analysis__HeartbeatSeconds` / `ANALYSIS_HEARTBEAT_SECONDS` | 20 | Renew current run token; must be less than half lease |
| `Analysis__PollMilliseconds` / `ANALYSIS_POLL_MILLISECONDS` | 1000 | Idle/error polling interval |
| `RabbitMq__Host`, `Port`, `Username`, `Password` | localhost, 5672, empty, empty | Broker connection; supply credentials securely |
| `RabbitMq__OperationTimeoutSeconds` | 15 | Bound connection/topology/confirm/ack IO |
| `RabbitMq__Exchange`, `Queue` | `teamtrace.analysis`, `teamtrace.analysis.requests` | Durable direct exchange/queue |
| `RabbitMq__DeadLetterExchange`, `DeadLetterQueue` | `teamtrace.analysis.dead`, `teamtrace.analysis.quarantine` | Durable fanout DLX and quarantine queue |

Limits are technical defaults, not a quality/performance SLA. The worker checks each request against the input byte and context budgets. Setting EnableLongTranscripts=false disables chunking for newly requested runs. Before deploying a database that lacks checkpoint tables, apply AddAnalysisCheckpoints and AddAnalysisProgress, then reapply deploy/postgres/runtime-grants.sql before starting upgraded workers. Keep upgraded workers until runs that have captured the new pipeline version finish. With a replacement adapter, register its `IAnalysisModelAdapter` alongside existing adapters and choose its provider; changing that option never redirects old runs.

Run API and worker in separate terminals:

```bash
dotnet run --project src/backend/TeamTrace.Api --configuration Release --no-build
dotnet run --project src/backend/TeamTrace.Worker --configuration Release --no-build
```

Use the HTTPS auth profile for real browser cookie sessions. After authenticating, obtain a CSRF token. Import with startAnalysis=true to receive a jobId and poll its Location. For source-only uploads, POST a separate analysis request using the exact source ID and meeting version. Retain the request key across network retries; use a new key only for deliberate regeneration.

The worker alone dispatches and consumes; API startup never registers a consumer. Each process uses one confirmed publisher channel and one manual-ack polling consumer channel, processes one run at a time, and renews its run lease independently. BasicGet polling is intentionally bounded to one outstanding inference per worker; QoS is set to 1, without claiming that it controls BasicGet. Scale with additional workers after measuring model capacity. Queue is durable, messages persistent, and publishing uses confirms/mandatory routing. Topology names must match between workers.

## Failures and recovery

New requests without an installed selected model return 503 and save nothing. Empty valid output succeeds with zero counts; schema/evidence/size errors fail without partial outputs. Model 5xx/429/network/timeout errors retry up to the configured total attempt limit. Missing/moved model, invalid schema/evidence and oversized input are terminal safe codes. All retries keep the captured reference. On worker shutdown or dependency/storage failure, an uncommitted delivery remains unacked; channel closure requeues it and lease recovery covers a lost broker delivery.

Dispatcher retries broker failures without losing the Pending row. A crash after publish before DB mark may publish duplicates; consumer run state deduplicates them. A crash after commit before ack does not rerun inference. Malformed/unknown-version/unknown-target envelopes go to quarantine, never a hot requeue loop. Inspect and repair the producer/configuration before an operator redrives quarantine; do not copy payloads into logs. Envelope contains IDs/version only, not transcript or credentials.

`/health` remains liveness and `/health/ready` remains **database/migration readiness only**. They do not establish model/broker/worker readiness. Inspect worker `AnalysisDependencyUnavailable` events, RabbitMQ queue/DLQ and consumer connection state, pending/expired `outbox_message` rows, and analysis status/error/attempt/lease metadata separately. The worker logs safe event codes without exception payloads. No model means inference is unverified even when database readiness is green.

For timing analysis, use the worker events for queue wait, run age, attempt duration and checkpoint reuse. The Ollama event identifies extract, reconcile and summarize calls and records configured context, output token budget, model digest, token counts and nanoseconds for load, prompt evaluation and generation. Ollama's reported allocated context and processor split can also be checked with `ollama ps`. [Ollama chat API](https://docs.ollama.com/api/chat)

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

To check a long VTT through the actual API, worker, PostgreSQL, RabbitMQ and loopback Ollama, set `TEAMTRACE_PIPELINE_VTT` to an approved local file and `TEAMTRACE_PIPELINE_MODEL` to an exact installed tag. Set `TEAMTRACE_PIPELINE_CONTEXT` to override the configured context for the benchmark. Run the opt-in integration test with the disposable services above.

```powershell
dotnet test tests/backend/TeamTrace.Api.IntegrationTests -c Release --filter FullyQualifiedName~LocalOllamaAnalyzesSuppliedTranscriptThroughApiAndWorker --logger 'console;verbosity=detailed'
```

The test uploads the file through the API using synthetic OIDC, then reports the file size, cue count, checkpoint count, wall time, attempts and final draft counts. Run it separately for each approved benchmark input. Verify evidence and outcomes against the source manually before comparing model quality.

The [long transcript performance report](../verification/long-transcript-performance.md) records the 1,944-cue end-to-end run and the pipeline 1 comparison.

The [Phase 5 local model report](../verification/real-model.md) records real inference with the installed Qwen3 tag, captured digest, hardware, limits and remaining quality review. To evaluate another installed tag, repeat the [local demonstration](../verification/demo-runbook.md#local-real-model-demonstration) and record the same evidence. Choosing the model for a deployment still requires explicit configuration and capacity testing on that target.

Local verification on 2026-11-03: Release build with warnings as errors, 126 backend tests (4 Domain, 8 Application, 114 API/integration; none skipped), formatting, EF snapshot consistency, Compose syntax and local documentation links pass. Startup-configuration tests retain the actual validation assertion even when .NET DeferredHost races with failed-host disposal, by checking the captured OptionsValidationException.
