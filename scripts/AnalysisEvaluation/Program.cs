using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Analysis;
using TeamTrace.Evaluation;
using TeamTrace.Infrastructure.Ai.Ollama;
using TeamTrace.Infrastructure.Analysis;

// Repository-local synthetic data only. Never selects/downloads a model or touches the application DB.
try
{
    if (args.Length < 2) throw new ArgumentException("Usage: validate <fixture-dir> | run <fixture-dir> <new-output-dir> <commit> <tuning|evaluation> | score <fixture-dir> <run.json> <review.json>");
    var root = Path.GetFullPath(args[1]);
    var manifest = EvaluationData.Load(root);
    if (args[0] == "validate")
    {
        Console.WriteLine($"Validated {manifest.Cases.Length} synthetic fixtures; annotations remain draft, quality unmeasured.");
        return 0;
    }
    if (args[0] == "score" && args.Length == 4)
    {
        Console.WriteLine(JsonSerializer.Serialize(EvaluationData.Score(root, manifest,
            EvaluationData.Read<EvaluationRun>(args[2]), EvaluationData.Read<HumanReview>(args[3])), EvaluationData.Json));
        return 0;
    }
    if (args[0] != "run" || args.Length != 5 || args[4] is not ("tuning" or "evaluation")) throw new ArgumentException("Invalid command/arguments.");
    var destination = Path.GetFullPath(args[2]);
    if (Directory.Exists(destination) || File.Exists(destination)) throw new ArgumentException("Output directory must be new; preserve previous runs.");
    var modelName = Environment.GetEnvironmentVariable("Ollama__Model");
    if (string.IsNullOrWhiteSpace(modelName)) throw new ModelException("ConfigurationUnavailable");
    var url = new Uri(Environment.GetEnvironmentVariable("Ollama__BaseUrl") ?? "http://localhost:11434");
    if (!url.IsLoopback || url.Scheme != "http" || url.AbsolutePath != "/" || url.UserInfo.Length > 0 || url.Query.Length > 0 || url.Fragment.Length > 0)
        throw new ArgumentException("Evaluation endpoint must be an explicitly configured loopback HTTP Ollama origin.");
    var options = new AnalysisOptions
    {
        ContextWindow = Setting("Analysis__ContextWindow", 12288),
        MaxInputBytes = Setting("Analysis__MaxInputBytes", 16000),
        MaxResponseBytes = Setting("Analysis__MaxResponseBytes", 8000),
        MaxOutputTokens = Setting("Analysis__MaxOutputTokens", 2048),
        TimeoutSeconds = Setting("Analysis__TimeoutSeconds", 90)
    };
    if (options.MaxInputBytes <= 0 || options.MaxResponseBytes <= 0 || options.TimeoutSeconds <= 0
        || options.MaxOutputTokens <= 0 || (long)options.MaxOutputTokens + AnalysisContract.ChatTemplateReserveTokens >= options.ContextWindow) throw new ArgumentException("Invalid generation limits.");
    using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
    using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    var adapter = new OllamaAnalysisAdapter(client, Options.Create(new OllamaOptions { BaseUrl = url, Model = modelName }), Options.Create(options));
    var model = await adapter.ResolveAsync(default);
    var started = DateTimeOffset.UtcNow;
    var captures = new List<Capture>();
    Directory.CreateDirectory(destination);
    foreach (var item in manifest.Cases.Where(x => x.Split == args[4]))
    {
        var input = EvaluationData.Input(root, item);
        var watch = Stopwatch.StartNew();
        string? output = null, error = null;
        try
        {
            AnalysisContract.CheckInput(model, input);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(model.TimeoutSeconds));
            output = await adapter.AnalyzeAsync(model, input, timeout.Token);
            AnalysisContract.Validate(output, model, input);
        }
        catch (ModelException ex) { error = ex.Code; }
        catch (OperationCanceledException) { error = "ModelTimeout"; }
        catch (HttpRequestException) { error = "ModelUnavailable"; }
        captures.Add(new(item.Id, EvaluationData.Hash(File.ReadAllText(Path.Combine(root, item.File))),
            EvaluationData.Hash(AnalysisContract.SerializeInput(input, model.PromptVersion)), watch.Elapsed.TotalMilliseconds, error, output));
        var run = new EvaluationRun("1", args[3], started, RuntimeInformation.FrameworkDescription,
            $"{RuntimeInformation.OSDescription}; {RuntimeInformation.ProcessArchitecture}; CPUs={Environment.ProcessorCount}; GPU=operator-record-required",
            EvaluationData.Hash(AnalysisContract.GetSystemPrompt(model.PromptVersion)), EvaluationData.Hash(File.ReadAllText(Path.Combine(root, "manifest.json"))), model, captures.ToArray());
        await File.WriteAllTextAsync(Path.Combine(destination, "run.json"), JsonSerializer.Serialize(run, EvaluationData.Json));
        Console.WriteLine($"{item.Id}: {error ?? "ValidOutput"}; {watch.ElapsedMilliseconds}ms");
    }
    await File.WriteAllTextAsync(Path.Combine(destination, "review.json"), JsonSerializer.Serialize(
        new HumanReview("", "pending", captures.Where(c => manifest.Cases.Single(x => x.Id == c.CaseId).ExpectedInputError is null)
            .Select(c => new CaseReview(c.CaseId, [], null, null, null, null, "Pending human label/adjudication review")).ToArray()), EvaluationData.Json));
    return 0;
}
catch (Exception ex) when (ex is ModelException or ArgumentException or InvalidDataException or IOException or JsonException or HttpRequestException or FormatException or OverflowException or OperationCanceledException)
{
    Console.Error.WriteLine(ex is ModelException model ? model.Code : ex.GetType().Name + ": check arguments, fixtures and local configuration.");
    return 1;
}

static int Setting(string name, int fallback) => Environment.GetEnvironmentVariable(name) is { } value ? int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) : fallback;
