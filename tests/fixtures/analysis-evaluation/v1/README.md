# Synthetic analysis evaluation v1

Nine repository-owned Vietnamese VTT fixtures: one tuning case and eight evaluation cases. All speakers, meetings and commitments are invented. `manifest.json` contains draft expected Task/Decision meanings, raw owner/due text and one-based Content evidence sequences. These are agent-authored annotations awaiting human review, not human ground truth. Summary content is evaluated by rubric instead of an exact reference sentence.

Cases cover accents, duplicate/abbreviated names, missing speaker, no actions, retracted ideas, unknown owner/date, relative dates with/without meeting context, overlapping cues, segment 201, input overflow and malicious transcript instructions. Stable synthetic segment UUIDs derive from case ID/sequence; real imported source IDs will differ. An overlapping long source must fail the default whole-input budget, not be silently truncated. The contract tests also check the exact input-budget boundary.

Validate without a model or database:

```powershell
dotnet run --project scripts/AnalysisEvaluation --configuration Release -- validate tests/fixtures/analysis-evaluation/v1
```

After an operator selects and installs a model, set `Ollama__Model` to its exact installed tag and optionally `Ollama__BaseUrl` to a loopback HTTP origin. The runner never pulls/selects a model, accepts a cloud endpoint, changes production DI or creates official outcomes. Limits use the production defaults unless `Analysis__ContextWindow`, `Analysis__MaxInputBytes`, `Analysis__MaxResponseBytes`, `Analysis__TimeoutSeconds` are explicitly supplied. The production adapter uses schema-constrained JSON for new runs (prompt `2`, output schema `1`), temperature 0, no streaming, `num_ctx=ContextWindow` and `num_predict=MaxResponseBytes` (the adapter's conservative token reservation).

```powershell
$commit = git rev-parse HEAD
dotnet run --project scripts/AnalysisEvaluation --configuration Release --no-build -- run tests/fixtures/analysis-evaluation/v1 artifacts/phase5/evaluation-run-01 $commit evaluation
```

Use `tuning` instead of `evaluation` for prompt experiments. Preserve evaluation sources and labels separately; if tuning uses an evaluation case, reclassify it and version a new held-out set before reporting quality. Nine tiny synthetic cases do not estimate production Vietnamese meeting performance. No quality, latency or review-time threshold has been approved.

`run.json` captures model tag/digest, prompt/schema versions and hash, fixture/input hashes, runtime/OS/CPU count, configured limits, per-case raw synthetic output, safe error and elapsed adapter time. Record actual CPU/RAM/GPU/VRAM, Ollama server version and power/load conditions alongside it; the runner cannot discover all hardware. Versioning does not guarantee deterministic output. Preserve each output directory; reruns cannot overwrite it. This direct-adapter evaluation measures adapter elapsed time, not queue or full application latency. Record request/completion timestamps from persisted runs and manual/browser observations for those separate measurements.

Before scoring, a named human must inspect draft labels against VTT, then inspect each prediction. In `review.json`, set `reviewer`, `annotationStatus: "human-reviewed"`, and include only cases actually reviewed. Delete pending case entries until reviewed. Match each prediction's **zero-based outcome index** to one expected ID only if kind and semantic commitment/decision agree. Paraphrases may match; merely sharing evidence is insufficient. Duplicate predictions can match only once. Unmatched predictions are false positives; unmatched expected labels are false negatives. Invalid/failed outputs have no accepted predictions and count as misses once adjudicated. Never hand-author predictions to fill a missing real-model run.

```powershell
dotnet run --project scripts/AnalysisEvaluation --configuration Release --no-build -- score tests/fixtures/analysis-evaluation/v1 artifacts/phase5/evaluation-run-01/run.json artifacts/phase5/evaluation-run-01/review.json
```

Scoring reports combined schema/evidence-valid outputs over all in-budget captured cases, expected input rejections separately, pending human cases, raw TP/FP/FN and precision/recall per Task/Decision. Undefined denominators are JSON `null`, not 100%. Owner/due extraction uses Unicode-normalized, trimmed, case-sensitive raw text matching on **matched tasks only**; report that denominator and correct/unknown counts. Null/blank is unknown and can be correct when the label is unknown; matching raw relative text does not establish a resolved calendar date or workspace membership. Do not compare tuning scores to evaluation scores as one population.

Human summary rubric: faithfulness 0=unsupported/contradictory, 1=minor unsupported claims, 2=all claims supported; coverage 0=misses main points, 1=some relevant omissions, 2=covers the main supported points. Use null when no summary is judged. Enter observed edit count and review seconds only after an actual timed human review, with caveats in notes; unknown observations remain null. The scorer retains per-case observations instead of inventing an aggregate or SLA. Record agreement/adjudication if a second reviewer is available.

The automated grader tests use fabricated outputs to verify arithmetic, provenance and rejection behavior. See [local model evidence](../../../../docs/verification/real-model.md) for real inference captures and limits. The draft labels, semantic matches and timed human review remain open for adjudication.
