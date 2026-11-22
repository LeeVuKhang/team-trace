using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Analysis;
using TeamTrace.Infrastructure.Analysis;

namespace TeamTrace.Infrastructure.Ai.Ollama;

public sealed class OllamaAnalysisAdapter(HttpClient http, IOptions<OllamaOptions> ollama, IOptions<AnalysisOptions> analysis) : IAnalysisModelAdapter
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

    public string Provider => "ollama";
    public async Task<ModelReference> ResolveAsync(CancellationToken ct)
    {
        var o = analysis.Value;
        if (string.IsNullOrWhiteSpace(ollama.Value.Model)) throw new ModelException("ConfigurationUnavailable");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(o.TimeoutSeconds));
        var digest = await DigestAsync(ollama.Value.Model, timeout.Token);
        return new(Provider, ollama.Value.Model, digest, o.MaxInputBytes, o.MaxResponseBytes, o.ContextWindow, o.TimeoutSeconds,
            AnalysisContract.StructuredPromptVersion);
    }
    public async Task<string> AnalyzeAsync(ModelReference model, AnalysisInput input, CancellationToken ct)
    {
        if (model.Provider != Provider || model.SchemaVersion != "1") throw new ModelException("ConfigurationUnavailable");
        var prompt = AnalysisContract.GetSystemPrompt(model.PromptVersion);
        AnalysisContract.CheckInput(model, input);
        if (await DigestAsync(model.Model, ct) != model.Digest) throw new ModelException("ModelVersionChanged");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(ollama.Value.BaseUrl, "/api/chat"));
        request.Content = JsonContent.Create(new
        {
            model = model.Model,
            stream = false,
            format = model.PromptVersion == AnalysisContract.StructuredPromptVersion ? (object)SchemaFor(input) : "json",
            options = new { temperature = 0, num_ctx = model.ContextWindow, num_predict = model.MaxResponseBytes },
            messages = new[] { new { role = "system", content = prompt }, new { role = "user", content = AnalysisContract.SerializeInput(input, model.PromptVersion) } }
        });
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        CheckStatus(response);
        var bytes = await ReadBoundedAsync(response, model.MaxResponseBytes * 8 + 16384, ct);
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            if (!doc.RootElement.GetProperty("done").GetBoolean()) throw new ModelException("InvalidModelOutput");
            var result = doc.RootElement.GetProperty("message").GetProperty("content").GetString() ?? throw new ModelException("InvalidModelOutput");
            if (Encoding.UTF8.GetByteCount(result) > model.MaxResponseBytes) throw new ModelException("ResponseTooLarge");
            return result;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { throw new ModelException("InvalidModelOutput"); }
    }
    private static JsonNode SchemaFor(AnalysisInput input)
    {
        var schema = OutcomeSchema.DeepClone();
        if (input.Segments.Count > 0)
        {
            var ids = input.Segments.Select(segment => segment.Id);
            schema["$defs"]!["segmentId"] = JsonSerializer.SerializeToNode(new { @enum = ids });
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
