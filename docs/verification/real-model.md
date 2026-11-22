# Phase 5 local model evaluation

2026-11-21 (Asia/Bangkok). This evaluation uses only repository-authored Vietnamese VTT fixtures. It exercises the production Ollama adapter and keeps tuning and evaluation cases separate. Model selection here is for the local demonstration. Production configuration still requires an explicit installed tag.

| Candidate | Decision for this evaluation |
| --- | --- |
| `qwen3:4b-instruct-2507-q4_K_M` | Tested first. The local installation matches Ollama's 2.5 GB tag, and Qwen describes this 4B text instruct model as non-thinking with multilingual improvements. [Ollama tag](https://ollama.com/library/qwen3:4b-instruct-2507-q4_K_M), [Qwen model card](https://huggingface.co/Qwen/Qwen3-4B-Instruct-2507) |
| `qwen3.5:4b-q4_K_M` | Tested as a second candidate. Qwen reports coverage across 201 languages and dialects. The installed tag is 3.3 GB. Local diagnostics compared the server default with thinking disabled. [Ollama tags](https://ollama.com/library/qwen3.5/tags), [Qwen model card](https://huggingface.co/Qwen/Qwen3.5-4B) |
| `qwen2.5:7b-instruct-q4_K_M` | Larger text instruct comparator. Ollama lists a 4.7 GB quantized tag and explicitly lists Vietnamese support for the family. The larger weights leave less GPU memory for context at the same hardware budget. [Ollama family](https://ollama.com/library/qwen2.5), [Ollama tags](https://ollama.com/library/qwen2.5/tags) |

The comparison is based on availability, quantized size, task fit, and local testability. Vendor language coverage and advertised context length do not measure TeamTrace extraction. Longer allocated context raises memory use, so record `ollama ps` alongside timings. [Ollama context documentation](https://docs.ollama.com/context-length)

## Test conditions

Windows, .NET 8, Intel Core i7-13650HX (14 cores, 20 threads), approximately 23.7 GiB RAM and GeForce RTX 4060 Laptop GPU (8,188 MiB VRAM). Ollama 0.40.15, installed Qwen3 digest `0edcdef34593eac1aa2be9c7d06c432dcf81945adca5eca2f27662c18f168ba0`. Both adapter passes use the default 32,768 context, 16,000 input bytes, 8,000 response bytes and 90 s attempt limit. `ollama ps` reported 7.9 GB loaded and 19% CPU / 81% GPU at this context. Timings reflect the observed local hardware and load, with model load included in the first request when cold.

## Baseline and correction

Prompt v1 used Ollama JSON mode. The tuning case and all seven in-budget evaluation cases returned `InvalidModelOutput`. The model emitted a number for `schemaVersion`, often put `evidence` at the root, and left `outcomes` empty. The one oversized fixture was rejected with `InputTooLargeForModel` as expected.

Prompt v2 sends a JSON Schema to Ollama, constrains evidence IDs to the source segments, and sends readable Unicode transcript text. The prompt defines Tasks and Decisions separately and asks for the literal owner and due phrases. The application still checks the resulting JSON, field limits, evidence scope, and cross-field rules before persisting any draft. Existing persisted v1 runs keep their original prompt, encoding, and generation format. [Ollama structured outputs](https://ollama.com/blog/structured-outputs), [TeamTrace contract](../architecture/analysis-contract.md)

## Qwen3-4B results

The corrected adapter accepted **7/7** in-budget evaluation outputs and rejected the oversized case before generation. Warm adapter timings were **0.62–8.32 s** with median **4.30 s**. The separate tuning case took **4.57 s** with the model resident and returned a valid PostgreSQL Decision, with the specification-check Task missing. The baseline first tuning request took **58.3 s** with model loading and returned invalid output.

| Evaluation case | Agent inspection against draft labels |
| --- | --- |
| `no-actions`, `idea-retracted`, `prompt-injection` | Three empty results as expected. |
| `ambiguous-owner` | One display-check Task, owner and due both null as expected. |
| `relative-date` | One matching Task with owner and due missing. A second draft duplicates the follow-up and translates Friday as Saturday in the title. |
| `relative-no-context` | One matching Task with owner and due missing. An extra Decision treats the instruction to preserve the relative date as a settled meeting decision. |
| `explicit-decision` | One matching Wednesday review Decision plus a Summary about having no assigned work. |
| `overlap-long-source` | `InputTooLargeForModel` before generation. |

Provisional agreement with the draft labels gives Task **3 TP / 1 FP / 0 FN**, Decision **1 TP / 1 FP / 0 FN** and exact raw owner/due matches **1/3 each** among matched Tasks. Both raw fields were null for all three matched Tasks. These are agent-assisted observations for the synthetic cases. A named human still needs to review source labels, matches, evidence support and summaries before reporting formal quality metrics. The fixture set and draft labels were unchanged during the adapter correction.

Raw captures are under `artifacts/phase5/model-qwen3-4b-20261121-180833-{tuning,evaluation}` (baseline) and `artifacts/phase5/model-qwen3-4b-schema-enum-20261121-181509-{tuning,evaluation}` (corrected). The capture records the Phase 4 base commit with a Phase 5 working-tree suffix, versioned prompt and source hashes, and the exact model digest. Reproduction commands are in the [demo runbook](demo-runbook.md#local-real-model-demonstration).

## Qwen3-4B persisted pipeline

[The smoke script](../../scripts/verify-real-model.cjs) uploaded the `ambiguous-owner` and `explicit-decision` VTT files via the review harness and requested analysis via the normal API. RabbitMQ delivered both jobs to the production worker, which called native Ollama and persisted the outputs in isolated PostgreSQL. The first run succeeded in **5.22 s** from request to completion and persisted one Task draft. The second succeeded in **8.85 s** and persisted one Decision and one Summary draft. Both finished in one attempt. Drafts retained exact source revision, Content evidence, model digest and one System proposal event per revision. Replaying each request key returned the existing run. The JSON capture is `artifacts/phase5/qwen3-pipeline-20261121-181712/smoke.json`.

The harness used synthetic OIDC and a disposable workspace. Both observations were from a warm local model at light load. This verifies local inference and draft storage through the production analysis path. Human quality acceptance, broader latency or capacity testing, Microsoft/Google consent, Jira creation and deployment verification remain open.

## Qwen3.5-4B comparison

Ollama reported digest `d8b0f5e9760cd1682034f292d7ef72ec46f432149be0df7574bf2d6e92e38c04`, a 4.1 GB loaded footprint and 100% GPU at the same 32,768 context. With the server's default thinking behavior, the tuning case timed out at 90 s and the warm `no-actions` case took 76.83 s. The remaining default-mode evaluation was stopped after these observations. The capture is under `artifacts/phase5/model-qwen35-4b-schema-enum-20261121-182111-{tuning,evaluation}`.

A loopback diagnostic relay added only `think: false` to chat requests. The runner recorded the same prompt, manifest and input hashes as the Qwen3 v2 comparison and the relay observed zero thinking characters on successful responses. The tuning case returned both expected outcome kinds in **10.98 s** but set `proposedOwnerText` to Mai while the transcript and model body name Lan. The evaluation accepted **7/7** in-budget cases with the oversized case rejected as expected. Warm elapsed times with the relay were **0.80–9.15 s** with median **7.29 s**. Capture and relay log are under `artifacts/phase5/qwen35-no-thinking-relay-20261121-182502`. [Ollama chat options](https://docs.ollama.com/api/chat)

Provisional matching gives the same counts as Qwen3 (**Task 3 TP / 1 FP / 0 FN, Decision 1 TP / 1 FP / 0 FN**), with **3/3** exact raw owner and due matches among matched Tasks. Qwen3.5 avoided the duplicate follow-up on `relative-date` but represented the lack of further assignments as a Task on `explicit-decision`. It also produced an extra Decision for `relative-no-context`, and did not cite owner/due evidence for its correct raw values in that case. A formal evaluator should review the field values and their evidence separately.

Use the tested Qwen3 Instruct tag for the current local demo. Qwen3.5 with thinking disabled merits further quality evaluation for owner/due extraction. That run used a diagnostic relay and has no persisted pipeline verification. No implicit model, thinking override or cloud fallback was added to production configuration.
