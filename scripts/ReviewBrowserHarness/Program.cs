using System.Net;
using Npgsql;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TeamTrace.Api.IntegrationTests;
using TeamTrace.Application.Analysis;
using TeamTrace.Application.Intake;
using TeamTrace.Application.Review;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Infrastructure.Persistence;
using TeamTrace.Worker;
using TeamTrace.BrowserReviewFixtures;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Abstractions.Integrations;
using TeamTrace.Application.Handoff;
using TeamTrace.Domain.Handoff;
using TeamTrace.Infrastructure.Handoff;

// Test-only bridge. The optional smoke uses Ollama while identity and Jira remain fixtures.
var outlook = args is ["--outlook"];
var ollamaModel = args switch
{
    [] or ["--outlook"] => null,
    ["--ollama-model", var tag] when !string.IsNullOrWhiteSpace(tag) => tag,
    _ => throw new ArgumentException("Usage: ReviewBrowserHarness [--outlook | --ollama-model <installed-tag>]."),
};
var connection = Environment.GetEnvironmentVariable("TEAMTRACE_TEST_DATABASE") ?? throw new InvalidOperationException("Set TEAMTRACE_TEST_DATABASE to a dedicated browser test database.");
var portSetting = Environment.GetEnvironmentVariable("REVIEW_BROWSER_PORT") ?? "18899";
if (!int.TryParse(portSetting, out var port) || port is < 1024 or > 65535)
    throw new InvalidOperationException("REVIEW_BROWSER_PORT must be between 1024 and 65535.");
using var listener = new HttpListener();
listener.Prefixes.Add($"http://localhost:{port}/");
listener.Start();
var baseConnection = connection;
var browserDatabase = "review_browser_" + Guid.NewGuid().ToString("N");
await using (var admin = new NpgsqlConnection(baseConnection)) { await admin.OpenAsync(); await using var create = new NpgsqlCommand($"CREATE DATABASE {browserDatabase}", admin); await create.ExecuteNonQueryAsync(); }
connection = new NpgsqlConnectionStringBuilder(baseConnection) { Database = browserDatabase }.ToString();
await using (var migrations = new TeamTraceDbContext(new DbContextOptionsBuilder<TeamTraceDbContext>().UseNpgsql(connection).Options)) await migrations.Database.MigrateAsync();
var model = new BrowserModel();
var destination = new BrowserDestination();
var settings = new Dictionary<string, string?>
{
    ["ConnectionStrings:Database"] = connection,
    ["Analysis:Provider"] = ollamaModel is null ? "browser-synthetic" : "ollama",
    ["Analysis:PollMilliseconds"] = "50",
    ["RabbitMq:Host"] = Environment.GetEnvironmentVariable("TEAMTRACE_TEST_RABBITMQ_HOST") ?? throw new InvalidOperationException("Set TEAMTRACE_TEST_RABBITMQ_HOST."),
    ["RabbitMq:Port"] = Environment.GetEnvironmentVariable("TEAMTRACE_TEST_RABBITMQ_PORT") ?? "5672",
    ["RabbitMq:Username"] = "analysis",
    ["RabbitMq:Password"] = "analysis-test-only"
};
if (ollamaModel is not null)
{
    settings["Ollama:Model"] = ollamaModel;
    settings["Ollama:BaseUrl"] = "http://127.0.0.1:11434";
}
settings["Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command"] = "Warning";
settings["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning";
var topology = "browser-" + Guid.NewGuid().ToString("N"); settings["RabbitMq:Queue"] = topology; settings["RabbitMq:Exchange"] = topology; settings["RabbitMq:DeadLetterQueue"] = topology + ".dead"; settings["RabbitMq:DeadLetterExchange"] = topology + ".dead";
var graph = new MicrosoftOutlookTests.GraphFixture();
if (outlook) settings["MicrosoftGraph:Enabled"] = "true";
using var oidc = new OidcApiFactory(settings, outlook ? () => new MicrosoftOutlookTests.GraphBackchannel(graph) : null);
using var factory = oidc.WithWebHostBuilder(b => b.ConfigureServices(s =>
{
    if (ollamaModel is null) s.AddSingleton<IAnalysisModelAdapter>(model);
    s.AddHostedService<TranscriptProcessingWorker>();
    s.RemoveAll<ITaskDestinationAdapter>();
    s.AddSingleton<ITaskDestinationAdapter>(destination);
    s.AddHostedService<TaskHandoffWorker>();
}));

using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri(OidcApiFactory.ApiOrigin), AllowAutoRedirect = false, HandleCookies = true });
async Task Login()
{
    var provider = outlook ? "microsoft" : "google";
    using var login = await client.GetAsync("/api/auth/login/" + provider);
    using var callback = await client.GetAsync(oidc.CreateCallback(login.Headers.Location!, provider));
    if (callback.StatusCode != HttpStatusCode.Redirect) throw new InvalidOperationException("Synthetic OIDC failed.");
}
await Login();
var user = (await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetGuid();
Guid workspace, forbidden, forbiddenMeeting, secondOwner;
Guid? outlookMeeting = null;
using (var scope = factory.Services.CreateScope())
{
    var intake = scope.ServiceProvider.GetRequiredService<IIntakeService>(); var db = scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>();
    workspace = await intake.BootstrapAsync(user, "Review integration", default);
    var other = new AppUser { DisplayName = "Fixture administrator" }; db.Users.Add(other); await db.SaveChangesAsync(); secondOwner = other.Id;
    db.Members.Add(new WorkspaceMember { WorkspaceId = workspace, UserId = other.Id, Role = MemberRole.Owner });
    for (var i = 1; i <= 55; i++) { var memberUser = new AppUser { DisplayName = $"Member {i:00}" }; db.Users.Add(memberUser); db.Members.Add(new WorkspaceMember { Id = Guid.Parse($"00000000-0000-0000-0000-{i:000000000000}"), WorkspaceId = workspace, UserId = memberUser.Id, Role = MemberRole.Member }); }
    await db.SaveChangesAsync();
    if (outlook)
    {
        var meeting = (Meeting)await intake.CreateMeetingAsync(user, workspace, new CreateMeeting("Confirmed fixture", null, "UTC"), default);
        var transcript = await intake.ImportAsync(user, workspace, meeting.Id, 1, "WEBVTT\n\n00:00.000 --> 00:01.000\nPrivate fixture transcript.\n", null, default);
        var segment = await db.Segments.Where(x => x.TranscriptRevisionId == transcript.Id).Select(x => x.Id).SingleAsync();
        var review = scope.ServiceProvider.GetRequiredService<IOutcomeReviewService>();
        var draft = await review.CreateAsync(user, workspace, meeting.Id, new(transcript.Id, 2, "Summary",
            new("Confirmed fixture summary", "Reviewed meeting results", null, null, null, null, [new(segment, "Content")]), "Browser fixture"), default);
        await review.ConfirmAsync(user, workspace, meeting.Id, draft.Id, new(draft.Version, draft.RevisionId, transcript.Id), default);
        outlookMeeting = meeting.Id;
    }
    forbidden = await intake.BootstrapAsync(other.Id, "Private fixture workspace", default); forbiddenMeeting = ((Meeting)await intake.CreateMeetingAsync(other.Id, forbidden, new CreateMeeting("Private fixture meeting", null, "UTC"), default)).Id;
}
var configuration = factory.Services.GetRequiredService<IConfiguration>();
void ConfigureTarget(int index, Guid workspaceId, string reference, string site, string projectId)
{
    var prefix = $"Handoff:Targets:{index}:";
    configuration[prefix + "Reference"] = reference;
    configuration[prefix + "WorkspaceId"] = workspaceId.ToString();
    configuration[prefix + "BaseUrl"] = $"https://{site}.atlassian.net";
    configuration[prefix + "ProjectId"] = projectId;
    configuration[prefix + "IssueTypeId"] = "10001";
    configuration[prefix + "AllowUnassigned"] = "true";
    configuration[prefix + "Email"] = "synthetic@example.test";
    configuration[prefix + "ApiToken"] = "synthetic-test-only";
}
ConfigureTarget(0, workspace, "browser-fixture", "fixture", "10000");
ConfigureTarget(1, forbidden, "private-fixture", "private-fixture", "10000");
factory.Services.GetRequiredService<IOptionsMonitorCache<HandoffOptions>>().TryRemove(Options.DefaultName);
Guid connectionId;
using (var scope = factory.Services.CreateScope())
{
    var store = scope.ServiceProvider.GetRequiredService<IHandoffStore>();
    connectionId = (await store.CreateConnectionAsync(user, workspace, new("browser-fixture"), default)).Id;
}
var root = Path.GetFullPath("src/frontend/dist/teamtrace-web/browser");
Console.WriteLine($"Review browser harness ready on port {port}.");
while (true)
{
    var incoming = await listener.GetContextAsync(); var path = incoming.Request.Url!.AbsolutePath;
    if (path == "/__stop") { incoming.Response.Close(); break; }
    try
    {
        if (path == "/__fixture")
        {
            incoming.Response.ContentType = "application/json"; await JsonSerializer.SerializeAsync(incoming.Response.OutputStream, new { workspace, user, forbidden, forbiddenMeeting, connectionId, ollamaModel, outlookMeeting, outlookWrites = graph.Writes.Count, handoffCreates = destination.Creates, lateMember = "00000000-0000-0000-0000-000000000055" });
        }
        else if (path == "/__control")
        {
            using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>(); var q = incoming.Request.QueryString;
            if (q["role"] is { } role) { var row = await db.Members.SingleAsync(x => x.WorkspaceId == workspace && x.UserId == user); row.Role = Enum.Parse<MemberRole>(role); row.Version++; await db.SaveChangesAsync(); }
            if (q["model"] is { } mode) model.Mode = mode;
            if (q["handoff"] is { } handoffMode) destination.Mode = handoffMode;
            if (q["login"] is not null) await Login();
            if (q["import"] is { } meetingId) { var id = Guid.Parse(meetingId); var meeting = await db.Meetings.SingleAsync(x => x.Id == id && x.WorkspaceId == workspace); await scope.ServiceProvider.GetRequiredService<IIntakeService>().ImportAsync(secondOwner, workspace, id, meeting.Version, "WEBVTT\n\n00:00.000 --> 00:02.000\nReplacement source\n", "Browser fixture correction", default); }
            if (q["archive"] is { } archiveId) { var meeting = await db.Meetings.SingleAsync(x => x.Id == Guid.Parse(archiveId) && x.WorkspaceId == workspace); await scope.ServiceProvider.GetRequiredService<IIntakeService>().ArchiveAsync(secondOwner, workspace, meeting.Id, meeting.Version, default); }
            incoming.Response.StatusCode = 204;
        }
        else if (path.StartsWith("/api/", StringComparison.Ordinal))
        {
            using var request = new HttpRequestMessage(new HttpMethod(incoming.Request.HttpMethod), incoming.Request.RawUrl);
            if (incoming.Request.HasEntityBody) { request.Content = new StreamContent(incoming.Request.InputStream); request.Content.Headers.TryAddWithoutValidation("Content-Type", incoming.Request.ContentType); }
            if (incoming.Request.Headers["X-CSRF-Token"] is { } token) request.Headers.Add("X-CSRF-Token", token);
            using var response = await client.SendAsync(request); incoming.Response.StatusCode = (int)response.StatusCode; incoming.Response.ContentType = response.Content.Headers.ContentType?.ToString();
            if (response.Headers.Location is { } location)
            {
                if (outlook && path == "/api/auth/microsoft-graph/authorize" && location.Host == "identity.example")
                {
                    using var consent = await client.GetAsync(oidc.CreateCallback(location, "microsoft-graph"));
                    incoming.Response.StatusCode = (int)consent.StatusCode;
                    incoming.Response.Headers["Location"] = consent.Headers.Location!.PathAndQuery;
                }
                else incoming.Response.Headers["Location"] = location.ToString();
            }
            await response.Content.CopyToAsync(incoming.Response.OutputStream);
        }
        else
        {
            var file = Path.GetFullPath(Path.Combine(root, path.TrimStart('/'))); if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(file)) file = Path.Combine(root, "index.html");
            incoming.Response.ContentType = Path.GetExtension(file) switch { ".js" => "application/javascript", ".css" => "text/css", _ => "text/html" }; await using var stream = File.OpenRead(file); await stream.CopyToAsync(incoming.Response.OutputStream);
        }
    }
    catch (Exception e) when (e is not OperationCanceledException)
    {
        Console.WriteLine("Test bridge failure: " + e.GetType().Name);
        try { incoming.Response.StatusCode = 500; await incoming.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("Test harness request failed.")); }
        catch (Exception disconnected) when (disconnected is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { }
    }
    finally
    {
        try { incoming.Response.Close(); }
        catch (Exception disconnected) when (disconnected is HttpListenerException or ObjectDisposedException) { }
    }
}

factory.Dispose();
await using (var admin = new NpgsqlConnection(baseConnection)) { await admin.OpenAsync(); await using var drop = new NpgsqlCommand($"DROP DATABASE {browserDatabase} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync(); }

namespace TeamTrace.BrowserReviewFixtures
{
    public sealed class BrowserDestination : ITaskDestinationAdapter
    {
        public string Provider => "jira-cloud";
        public string Mode { get; set; } = "unknown";
        public int Creates { get; private set; }
        public Task<DestinationResult> CreateAsync(HandoffClaim claim, CancellationToken ct)
        {
            Creates++;
            return Task.FromResult(Mode == "failed" ? new DestinationResult(HandoffStatus.Failed, "SyntheticRejected") : new DestinationResult(HandoffStatus.Unknown, "SyntheticLostResponse"));
        }
        public Task<DestinationResult> ReconcileAsync(HandoffClaim claim, string? candidateKey, CancellationToken ct) => Task.FromResult(new DestinationResult(HandoffStatus.Succeeded, ExternalId: "10001", ExternalUrl: claim.Connection.BaseUrl + "/browse/TEST-1"));
    }
    public sealed class BrowserModel : ILongTranscriptAdapter
    {
        public string Provider => "browser-synthetic";
        private volatile string mode = "valid";
        public string Mode { get => mode; set => mode = value; }
        public Task<ModelReference> ResolveAsync(CancellationToken ct) => Mode == "unconfigured" ? throw new ModelException("ConfigurationUnavailable") : Task.FromResult(Mode == "chunked"
            ? new ModelReference(Provider, "browser-fixture-v1", "synthetic", 6500, 8000, 12288, 30,
                AnalysisContract.StructuredPromptVersion, MaxOutputTokens: 2048, LongTranscriptVersion: LongTranscriptAnalysis.LegacyVersion)
            : new ModelReference(Provider, "browser-fixture-v1", "synthetic", 200000, 16000, 262144, 10));

        public async Task<string> GenerateAsync(ModelReference model, string stage, string prompt, string payload,
            IReadOnlyCollection<string> evidenceIds, CancellationToken ct)
        {
            using var request = JsonDocument.Parse(payload);
            var root = request.RootElement;
            var extracting = stage == "extract";
            if (extracting && root.GetProperty("contextThroughSequenceNo").ValueKind != JsonValueKind.Null)
                while (Mode == "chunked") await Task.Delay(50, ct);
            if (!extracting && root.GetProperty("priorDrafts").GetArrayLength() > 0)
                return """{"schemaVersion":"1","changes":[]}""";
            var outcome = new
            {
                kind = "Summary",
                title = extracting ? "Synthetic chunk evidence" : "Reconciled chunks",
                body = "Synthetic transcript summary for browser QA.",
                proposedOwnerText = (string?)null,
                proposedDueText = (string?)null,
                evidence = new { contentSegmentIds = new[] { evidenceIds.Last() }, ownerSegmentIds = Array.Empty<string>(), dueDateSegmentIds = Array.Empty<string>() }
            };
            return extracting
                ? JsonSerializer.Serialize(new { schemaVersion = "1", outcomes = new[] { outcome } })
                : JsonSerializer.Serialize(new { schemaVersion = "1", changes = new[] { new { draftId = (string?)null, sourceSegmentIds = new[] { evidenceIds.Last() }, outcome } } });
        }
        public Task<string> AnalyzeAsync(ModelReference model, AnalysisInput input, CancellationToken ct)
        {
            if (Mode == "failed") return Task.FromResult("invalid JSON");
            var outcomes = Mode == "empty" ? Array.Empty<ProposedOutcome>() : new[]{
            new ProposedOutcome(OutcomeKind.Task,"Synthetic follow-up","Review fixtures <img src=x onerror=\"window.__fixtureInjection=true\">", "Member 55","next week",new([input.Segments[^1].Id],[],[])),
            new ProposedOutcome(OutcomeKind.Decision,"Synthetic decision","A proposal requiring human review.",null,null,new([input.Segments[0].Id],[],[]))};
            return Task.FromResult(JsonSerializer.Serialize(new ModelOutput("1", outcomes), AnalysisContract.Json));
        }
    }

}
