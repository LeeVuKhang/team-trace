using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Analysis;
using TeamTrace.Infrastructure.Analysis;

namespace TeamTrace.Infrastructure.Ai.Ollama;

public sealed partial class OllamaAnalysisAdapter(HttpClient http, IOptions<OllamaOptions> ollama, IOptions<AnalysisOptions> analysis, ILogger<OllamaAnalysisAdapter>? logger = null) : ILongTranscriptAdapter
{
    // The grammar constrains shape. AnalysisContract still validates limits, IDs, and cross-field rules.
    private static readonly JsonNode OutcomeSchema = JsonNode.Parse("""
        {
          "type": "object", "additionalProperties": false,
          "$defs": {"segmentId": {"type": "string", "format": "uuid"}},
          "required": ["schemaVersion", "outcomes"],
          "properties": {
            "schemaVersion": {"const": "1"},
            "outcomes": {"type": "array", "items": {
              "type": "object", "additionalProperties": false,
              "required": ["kind", "title", "body", "proposedOwnerText", "proposedDueText", "evidence"],
              "properties": {
                "kind": {"enum": ["Summary", "Task", "Decision"]},
                "title": {"type": "string"},
                "body": {"type": "string"},
                "proposedOwnerText": {"type": ["string", "null"]},
                "proposedDueText": {"type": ["string", "null"]},
                "evidence": {
                  "type": "object", "additionalProperties": false,
                  "required": ["contentSegmentIds", "ownerSegmentIds", "dueDateSegmentIds"],
                  "properties": {
                    "contentSegmentIds": {"type": "array", "minItems": 1, "items": {"$ref": "#/$defs/segmentId"}},
                    "ownerSegmentIds": {"type": "array", "items": {"$ref": "#/$defs/segmentId"}},
                    "dueDateSegmentIds": {"type": "array", "items": {"$ref": "#/$defs/segmentId"}}
                  }
                }
              }
            }}
          }
        }
        """)!;
    private static readonly JsonNode GroundingSchema = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"required":["schemaVersion","verdicts"],"properties":{
          "schemaVersion":{"const":"1"},
          "verdicts":{"type":"array","items":{"type":"object","additionalProperties":false,
            "required":["index","contentSupported","ownerSupported"],"properties":{
              "index":{"type":"integer","minimum":0},"contentSupported":{"type":"boolean"},"ownerSupported":{"type":"boolean"}
            }}}
        }}
        """)!;

    [LoggerMessage(1, LogLevel.Information,
        "Ollama inference {Stage} {Model} {Digest} context {ContextTokens} output budget {OutputTokens} total {TotalNs} load {LoadNs} prompt {PromptTokens} in {PromptNs} generated {GeneratedTokens} in {GeneratedNs}")]
    private static partial void LogInference(ILogger logger, string stage, string model, string? digest, int contextTokens, int outputTokens,
        long? totalNs, long? loadNs, long? promptTokens, long? promptNs, long? generatedTokens, long? generatedNs);

    private static readonly JsonSerializerOptions ChatJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public string Provider => "ollama";
    public async Task<ModelReference> ResolveAsync(CancellationToken ct)
    {
        var o = analysis.Value;
        if (string.IsNullOrWhiteSpace(ollama.Value.Model)) throw new ModelException("ConfigurationUnavailable");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(o.TimeoutSeconds));
        var digest = await DigestAsync(ollama.Value.Model, timeout.Token);
        return new(Provider, ollama.Value.Model, digest, o.MaxInputBytes, o.MaxResponseBytes, o.ContextWindow, o.TimeoutSeconds,
            AnalysisContract.StructuredPromptVersion, MaxOutputTokens: o.MaxOutputTokens,
            LongTranscriptVersion: o.EnableLongTranscripts ? LongTranscriptAnalysis.Version : null,
            MapParallelism: o.EnableLongTranscripts ? o.MapParallelism : null, Think: o.Think);
    }
    public Task<string> AnalyzeAsync(ModelReference model, AnalysisInput input, CancellationToken ct)
    {
        var prompt = AnalysisContract.GetSystemPrompt(model.PromptVersion);
        var payload = AnalysisContract.SerializeInput(input, model.PromptVersion);
        object format = model.PromptVersion == AnalysisContract.StructuredPromptVersion
            ? SchemaFor(input.Segments.Select(segment => segment.Id.ToString("D")).ToArray()) : "json";
        return ChatAsync(model, "single", prompt, payload, format, ct);
    }

    public Task<string> GenerateAsync(ModelReference model, string stage, string prompt, string payload,
        IReadOnlyCollection<string> evidenceIds, CancellationToken ct)
    {
        if (stage == "verify") return ChatAsync(model, stage, prompt, payload, GroundingSchema, ct);
        string?[]? draftIds = null;
        string?[]? newEvidence = null;
        var maxChanges = 0;
        if (stage == "reconcile")
        {
            using var input = JsonDocument.Parse(payload);
            newEvidence = input.RootElement.GetProperty("newEvidenceIds").EnumerateArray().Select(id => id.GetString()).ToArray();
            maxChanges = input.RootElement.GetProperty("newSignals").GetArrayLength() + 1;
            draftIds = input.RootElement.GetProperty("priorDrafts").EnumerateArray()
                .Select(draft => draft.GetProperty("draftId").GetString()).Append(null).ToArray();
        }
        var format = SchemaFor(evidenceIds, enforceAssignments: true, draftIds, newEvidence, maxChanges,
            extractChanges: stage == "extract" && LongTranscriptAnalysis.IsSelective(model.LongTranscriptVersion),
            summaryOnly: stage == "summarize");
        return ChatAsync(model, stage, prompt, payload, format, ct);
    }

    private async Task<string> ChatAsync(ModelReference model, string stage, string prompt, string payload, object format, CancellationToken ct)
    {
        if (model.Provider != Provider || model.SchemaVersion != "1") throw new ModelException("ConfigurationUnavailable");
        if (!AnalysisContract.FitsInput(model, prompt, payload)) throw new ModelException("InputTooLargeForModel");
        if (await DigestAsync(model.Model, ct) != model.Digest) throw new ModelException("ModelVersionChanged");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(ollama.Value.BaseUrl, "/api/chat"));
        request.Content = JsonContent.Create(new
        {
            model = model.Model,
            stream = false,
            think = model.Think,
            format,
            options = new { temperature = 0, num_ctx = model.ContextWindow, num_predict = model.MaxOutputTokens ?? model.MaxResponseBytes },
            messages = new[] { new { role = "system", content = prompt }, new { role = "user", content = payload } }
        }, options: ChatJson);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        CheckStatus(response);
        var bytes = await ReadBoundedAsync(response, model.MaxResponseBytes * 8 + 16384, ct);
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            if (!doc.RootElement.GetProperty("done").GetBoolean()) throw new ModelException("InvalidModelOutput");
            var root = doc.RootElement;
            if (logger is not null)
                LogInference(logger, stage, model.Model, model.Digest, model.ContextWindow, model.MaxOutputTokens ?? model.MaxResponseBytes,
                    Metric(root, "total_duration"), Metric(root, "load_duration"), Metric(root, "prompt_eval_count"),
                    Metric(root, "prompt_eval_duration"), Metric(root, "eval_count"), Metric(root, "eval_duration"));
            if (model.MaxOutputTokens.HasValue && root.TryGetProperty("done_reason", out var reason) && reason.GetString() == "length")
                throw new ModelException("ModelOutputTokenLimit");
            var result = doc.RootElement.GetProperty("message").GetProperty("content").GetString() ?? throw new ModelException("InvalidModelOutput");
            if (Encoding.UTF8.GetByteCount(result) > model.MaxResponseBytes) throw new ModelException("ResponseTooLarge");
            return result;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { throw new ModelException("InvalidModelOutput"); }
    }
    private static long? Metric(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    private static JsonNode SchemaFor(IReadOnlyCollection<string> ids, bool enforceAssignments = false, string?[]? draftIds = null, string?[]? newEvidence = null, int maxChanges = 0,
        bool extractChanges = false, bool summaryOnly = false)
    {
        var schema = OutcomeSchema.DeepClone();
        if (ids.Count > 0) schema["$defs"]!["segmentId"] = JsonSerializer.SerializeToNode(new { @enum = ids });
        if (enforceAssignments)
        {
            var outcomes = schema["properties"]!["outcomes"]!;
            var task = outcomes["items"]!.DeepClone();
            var nonTask = task.DeepClone();
            task["properties"]!["kind"] = JsonNode.Parse("""{"const": "Task"}""");
            var properties = nonTask["properties"]!;
            properties["kind"] = JsonNode.Parse("""{"enum": ["Summary", "Decision"]}""");
            properties["proposedOwnerText"] = JsonNode.Parse("""{"type": "null"}""");
            properties["proposedDueText"] = JsonNode.Parse("""{"type": "null"}""");
            var evidence = properties["evidence"]!["properties"]!;
            evidence["ownerSegmentIds"]!["maxItems"] = 0;
            evidence["dueDateSegmentIds"]!["maxItems"] = 0;
            outcomes["items"] = new JsonObject { ["anyOf"] = new JsonArray(task, nonTask) };
            if (extractChanges || summaryOnly)
            {
                foreach (var variant in new[] { task, nonTask })
                {
                    var fields = variant["properties"]!;
                    fields["title"]!["maxLength"] = 90;
                    fields["body"]!["maxLength"] = summaryOnly ? 950 : 200;
                    var refs = fields["evidence"]!["properties"]!;
                    refs["contentSegmentIds"]!["maxItems"] = summaryOnly ? 12 : 4;
                    if (variant == task)
                    {
                        refs["ownerSegmentIds"]!["maxItems"] = 2;
                        refs["dueDateSegmentIds"]!["maxItems"] = 2;
                    }
                }
                var summary = nonTask.DeepClone();
                summary["properties"]!["kind"] = JsonNode.Parse("""{"const":"Summary"}""");
                if (extractChanges)
                {
                    schema["required"] = new JsonArray("schemaVersion", "outcomes", "changes");
                    schema["properties"]!["changes"] = new JsonObject { ["type"] = "array", ["items"] = summary };
                }
                if (summaryOnly)
                {
                    outcomes["items"] = summary;
                    outcomes["minItems"] = 1;
                    outcomes["maxItems"] = 1;
                }
            }
            if (draftIds is not null)
            {
                var changes = JsonNode.Parse("""
                    {"type":"array","items":{"type":"object","additionalProperties":false,
                     "required":["draftId","sourceSegmentIds","outcome"],"properties":{}}}
                    """)!;
                changes["maxItems"] = maxChanges;
                foreach (var variant in new[] { task, nonTask })
                {
                    var fields = variant["properties"]!;
                    fields["title"]!["maxLength"] = 90;
                    fields["body"]!["maxLength"] = 260;
                    var purpose = fields["evidence"]!["properties"]!;
                    purpose["contentSegmentIds"]!["maxItems"] = 4;
                    if (variant == task)
                    {
                        fields["proposedOwnerText"]!["maxLength"] = 90;
                        fields["proposedDueText"]!["maxLength"] = 90;
                        purpose["ownerSegmentIds"]!["maxItems"] = 2;
                        purpose["dueDateSegmentIds"]!["maxItems"] = 2;
                    }
                }
                changes["items"]!["properties"]!["sourceSegmentIds"] =
                    JsonSerializer.SerializeToNode(new { type = "array", minItems = 1, maxItems = 4, items = new { @enum = newEvidence } });
                changes["items"]!["properties"]!["draftId"] = JsonSerializer.SerializeToNode(new { @enum = draftIds });
                changes["items"]!["properties"]!["outcome"] =
                    new JsonObject { ["anyOf"] = new JsonArray(outcomes["items"]!.DeepClone(), JsonNode.Parse("""{"type":"null"}""")) };
                schema["required"] = new JsonArray("schemaVersion", "changes");
                var propertiesNode = schema["properties"]!.AsObject();
                propertiesNode.Remove("outcomes");
                propertiesNode["changes"] = changes;
            }
        }
        return schema;
    }
    private async Task<string> DigestAsync(string model, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(ollama.Value.BaseUrl, "/api/tags"));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        CheckStatus(response);
        var bytes = await ReadBoundedAsync(response, 1024 * 1024, ct);
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            foreach (var item in doc.RootElement.GetProperty("models").EnumerateArray())
                if (item.GetProperty("name").GetString() == model)
                    return item.GetProperty("digest").GetString() is { Length: > 0 } digest ? digest : throw new ModelException("ConfigurationUnavailable");
            throw new ModelException("ConfigurationUnavailable");
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { throw new ModelException("ConfigurationUnavailable"); }
    }
    private static void CheckStatus(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode) throw new ModelException("ModelUnavailable", (int)response.StatusCode >= 500 || (int)response.StatusCode == 429);
    }
    private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, int limit, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > limit) throw new ModelException("ResponseTooLarge");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var memory = new MemoryStream(); var buffer = new byte[8192];
        int read; while ((read = await stream.ReadAsync(buffer, ct)) != 0)
        {
            if (memory.Length + read > limit) throw new ModelException("ResponseTooLarge");
            await memory.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        return memory.ToArray();
    }
}
