# Long transcript pipeline performance

Measured on 2026-12-02 with the public [ExampleTranscript1.vtt](https://github.com/tccgroup/VTTMeetingNoteGenerator/blob/master/ExampleTranscript/ExampleTranscript1.vtt), SHA-256 `1211B42435A53B664A2DB92088E74F01EAB7B47A0DAD9EED43374224D0A48F08`. The file contains 1,944 cues across approximately 105 minutes. Test inputs and raw model outputs stay outside Git.

The opt-in `LocalOllamaAnalyzesSuppliedTranscriptThroughApiAndWorker` test uploaded the file through the API, received a job ID, ran the production worker with real PostgreSQL/RabbitMQ and local Ollama, and verified source-linked Draft results. Authentication uses synthetic OIDC.

## Configuration

- Qwen3 `qwen3:4b-instruct-2507-q4_K_M`, digest `0edcdef34593eac1aa2be9c7d06c432dcf81945adca5eca2f27662c18f168ba0`.
- RTX 4060 Laptop 8 GB, Ollama 0.40.15, context 12,288, maximum output 2,048 tokens and response limit 8,000 bytes per call.
- MAP parallelism 1, thinking override unset. Qwen3 Instruct uses non-thinking generation.
- Existing GPU applications were running during this measurement. Compare repeated runs on controlled hardware before setting a latency target.

## Observed result

| Measure | Pipeline 1 baseline | Pipeline 2 |
| --- | --- | --- |
| Fresh run wall time | 820.83 s | 198.36 s |
| Extraction calls | 37 | 26 |
| Reconciliation calls | 32 | 1 |
| Summary calls | Included in reconciliation | 2 |
| Attempts | 1 | 1 |
| Final drafts | 6 Summary, 2 Task, 1 Decision | 2 Summary, 12 Task, 8 Decision |

The fresh baseline predates the final pipeline 1 evidence guard. A separate guarded pipeline 1 replay reused all 37 extraction checkpoints and spent 458.32 s on reconciliation. Pipeline 2 uses new extraction prompts and has different outcomes, so timing reduction alone does not establish equal semantic quality.

| Pipeline 2 stage | Ollama elapsed | Generated tokens |
| --- | --- | --- |
| Extract | 179.57 s | 8,468 |
| Reconcile | 4.98 s | 283 |
| Summarize | 10.13 s | 444 |

This run reduced fresh wall time by approximately 76%. Code normalizes whitespace, compacts cue payloads, ignores overlap-only repeats, merges exact compatible duplicates and retains independent task/decision candidates. Explicit changes and same-title conflicts require model reconciliation. Summary notes are handled separately from change signals.

A preliminary 180-cue smoke encountered two cold model-load timeouts before succeeding on attempt 3. The full-file result above ran with the model resident and completed on attempt 1. Model startup and concurrent GPU use remain operational considerations.

## Verification boundaries

Strict schema, source-scoped evidence IDs, draft persistence and progress were checked through the real pipeline. A human review of extraction completeness, content support, reversals, owners and deadlines is still required. Vietnamese 60/120/180-minute benchmarks remain pending representative inputs.

MAP concurrency 2 is covered by a deterministic integration test that forces out-of-order completion. Real multi-request GPU throughput requires a matching Ollama slot configuration and a separate benchmark. Versioned model settings, thinking and concurrency participate in checkpoint cache identity.
