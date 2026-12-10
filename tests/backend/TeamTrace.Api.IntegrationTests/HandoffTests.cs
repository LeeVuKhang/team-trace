using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TeamTrace.Application.Abstractions.Integrations;
using TeamTrace.Application.Handoff;
using TeamTrace.Application.Intake;
using TeamTrace.Application.Review;
using TeamTrace.Domain.Handoff;
using TeamTrace.Domain.Intake;
using TeamTrace.Infrastructure.Handoff;
using TeamTrace.Infrastructure.Intake;
using TeamTrace.Infrastructure.Configuration;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Api.IntegrationTests;

public sealed class HandoffTests
{
    private sealed class Fixture(AnalysisFixture source, ServiceProvider services, ReviewResult outcome, FakeDestination adapter) : IAsyncDisposable
    {
        public AnalysisFixture Source { get; } = source;
        public ServiceProvider Services { get; } = services;
        public ReviewResult Outcome { get; } = outcome;
        public FakeDestination Adapter { get; } = adapter;
        public Guid Connection { get; set; }
        public async Task<T> Store<T>(Func<IHandoffStore, Task<T>> action) { using var scope = Services.CreateScope(); return await action(scope.ServiceProvider.GetRequiredService<IHandoffStore>()); }
        public Task<bool> Store(Func<IHandoffStore, Task> action) => Store(async store => { await action(store); return true; });
        public Task<bool> Tick() => Services.GetRequiredService<HandoffProcessor>().TickAsync(default);
        public Task<HandoffView> Read(Guid id) => Store(s => s.GetAsync(Source.User, Source.Workspace, Source.Meeting, Outcome.Id, id, default));
        public async Task<RequestHandoff> Request()
        {
            var request = new RequestHandoff(Connection, Outcome.Version, Outcome.RevisionId, Guid.NewGuid().ToString());
            var preview = await Store(s => s.PreviewAsync(Source.User, Source.Workspace, Source.Meeting, Outcome.Id, request, default));
            return request with { ExpectedPayloadHash = preview.PayloadHash };
        }
        public Task<HandoffView> Send(RequestHandoff request) => Store(s => s.RequestAsync(Source.User, Source.Workspace, Source.Meeting, Outcome.Id, request, default));
        public async ValueTask DisposeAsync() { await Services.DisposeAsync(); await Source.DisposeAsync(); }
    }
    private sealed class FakeDestination : ITaskDestinationAdapter
    {
        public string Provider => "jira-cloud";
        public int Creates { get; private set; }
        public HandoffStatus Result { get; set; } = HandoffStatus.Succeeded;
        public Func<CancellationToken, Task>? BeforeResult { get; set; }
        public async Task<DestinationResult> CreateAsync(HandoffClaim claim, CancellationToken ct)
        {
            Creates++; if (BeforeResult is not null) await BeforeResult(ct);
            return Result == HandoffStatus.Succeeded ? new(Result, ExternalId: "10001", ExternalUrl: claim.Connection.BaseUrl + "/browse/TEST-1") : new(Result, "Injected" + Result);
        }
        public Task<DestinationResult> ReconcileAsync(HandoffClaim claim, string? candidateKey, CancellationToken ct) => Task.FromResult(new DestinationResult(HandoffStatus.Succeeded, ExternalId: "10001", ExternalUrl: claim.Connection.BaseUrl + "/browse/TEST-1"));
    }
    private static async Task<Fixture> Create(bool confirmed = true, string kind = "Task")
    {
        var f = await AnalysisFixture.CreateAsync();
        ReviewResult result = null!;
        await f.WithServices(async sp =>
        {
            var db = sp.GetRequiredService<TeamTraceDbContext>(); var review = sp.GetRequiredService<IOutcomeReviewService>();
            var owner = await db.Members.Where(x => x.UserId == f.User).Select(x => x.Id).SingleAsync(); var segment = await db.Segments.Select(x => x.Id).FirstAsync();
            result = await review.CreateAsync(f.User, f.Workspace, f.Meeting, new(f.Source, 2, kind, new("Send reviewed fixture", "Synthetic data only", null, null, kind == "Task" ? owner : null, null, [new(segment, "Content")]), "Handoff fixture"), default);
        });
        if (confirmed) await f.WithServices(async sp => result = await sp.GetRequiredService<IOutcomeReviewService>().ConfirmAsync(f.User, f.Workspace, f.Meeting, result.Id, new(result.Version, result.RevisionId, f.Source), default));
        var settings = f.Settings; var prefix = "Handoff:Targets:0:";
        settings[prefix + "Reference"] = "fixture"; settings[prefix + "WorkspaceId"] = f.Workspace.ToString();
        settings[prefix + "BaseUrl"] = "https://fixture.atlassian.net"; settings[prefix + "ProjectId"] = "10000"; settings[prefix + "IssueTypeId"] = "10001";
        settings[prefix + "AllowUnassigned"] = "true"; settings[prefix + "Email"] = "synthetic@example.test"; settings[prefix + "ApiToken"] = "synthetic-test-only";
        var second = "Handoff:Targets:1:";
        settings[second + "Reference"] = "other-project"; settings[second + "WorkspaceId"] = f.Workspace.ToString();
        settings[second + "BaseUrl"] = "https://fixture.atlassian.net"; settings[second + "ProjectId"] = "20000"; settings[second + "IssueTypeId"] = "10001";
        settings["Handoff:LeaseSeconds"] = "6"; settings["Handoff:HeartbeatSeconds"] = "1";
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build(); var services = new ServiceCollection(); var adapter = new FakeDestination();
        services.AddSingleton<IConfiguration>(config); services.AddLogging(); services.AddInfrastructureConfiguration(config); services.AddIntake(config); services.AddTaskHandoff(config);
        services.AddSingleton<TimeProvider>(f.Clock); services.AddSingleton<ITaskDestinationAdapter>(adapter);
        // Replace the production adapter only in this test provider.
        var production = services.First(x => x.ServiceType == typeof(ITaskDestinationAdapter)); services.Remove(production);
        var fixture = new Fixture(f, services.BuildServiceProvider(), result, adapter);
        fixture.Connection = (await fixture.Store(s => s.CreateConnectionAsync(f.User, f.Workspace, new("fixture"), default))).Id;
        return fixture;
    }
    [Fact]
    public async Task OnlyOneJiraProjectCanBeEnabledAndAChangeLeavesHistoryIntact()
    {
        await using var fixture = await Create();
        var (user, workspace) = (fixture.Source.User, fixture.Source.Workspace);
        var delivery = await fixture.Send(await fixture.Request());

        var conflict = await Assert.ThrowsAsync<HandoffException>(
            () => fixture.Store(store => store.CreateConnectionAsync(user, workspace, new("other-project"), default)));
        Assert.Equal("JiraProjectAlreadyConnected", conflict.Code);
        await fixture.Store(store => store.UpdateConnectionAsync(user, workspace, fixture.Connection, new(1, false), default));

        var next = await fixture.Store(store => store.CreateConnectionAsync(user, workspace, new("other-project"), default));
        var active = await fixture.Store(store => store.ConnectionsAsync(user, workspace, null, default, "jira-cloud", enabledOnly: true));
        Assert.Equal(next.Id, Assert.Single(active.Items).Id);
        conflict = await Assert.ThrowsAsync<HandoffException>(
            () => fixture.Store(store => store.UpdateConnectionAsync(user, workspace, fixture.Connection, new(2, true), default)));
        Assert.Equal("JiraProjectAlreadyConnected", conflict.Code);
        Assert.Equal(fixture.Connection, (await fixture.Read(delivery.Id)).ConnectionId);
    }

    [Fact]
    public async Task ProviderIoDoesNotHoldWorkspaceLocks()
    {
        await using var f = await Create(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Adapter.BeforeResult = async ct => { entered.SetResult(); await release.Task.WaitAsync(ct); };
        var row = await f.Send(await f.Request()); var processing = f.Tick(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            await f.Source.WithServices(sp => sp.GetRequiredService<IIntakeService>().ImportAsync(f.Source.User, f.Source.Workspace, f.Source.Meeting, 2, "WEBVTT\n\n00:00.000 --> 00:01.000\nChanged during provider IO\n", "Concurrent source replacement", default)).WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.TrySetResult(); }
        await processing; Assert.Equal("Succeeded", (await f.Read(row.Id)).Status); Assert.Equal(1, f.Adapter.Creates);
    }
    [Fact]
    public async Task ActivityFailureRollsBackHandoffAndOutboxAtomically()
    {
        await using var f = await Create(); var request = await f.Request();
        await f.Source.Db(db => db.Database.ExecuteSqlRawAsync("CREATE FUNCTION fail_handoff_activity() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN IF NEW.action = ''HandoffRequested'' THEN RAISE EXCEPTION ''test rollback''; END IF; RETURN NEW; END'; CREATE TRIGGER fail_handoff_activity BEFORE INSERT ON activity_event FOR EACH ROW EXECUTE FUNCTION fail_handoff_activity();"));
        await Assert.ThrowsAsync<DbUpdateException>(() => f.Send(request));
        Assert.Equal(0, await f.Source.ReadDb(db => db.Handoffs.CountAsync())); Assert.Equal(0, await f.Source.ReadDb(db => db.Outbox.CountAsync()));
    }
    [Fact]
    public async Task PreviewHashMustMatchAndCannotBeReplayedWithDifferentPayload()
    {
        await using var f = await Create(); var request = await f.Request();
        Assert.Equal("PreviewChanged", (await Assert.ThrowsAsync<HandoffException>(() => f.Send(request with { ExpectedPayloadHash = "changed" }))).Code);
        await f.Send(request);
        Assert.Equal("IdempotencyKeyConflict", (await Assert.ThrowsAsync<HandoffException>(() => f.Send(request with { ExpectedPayloadHash = "changed" }))).Code);
    }
    [Fact]
    public async Task ConcurrentReplayAndDuplicateDeliveryCreateOnlyOnceAndRetainExactSnapshot()
    {
        await using var f = await Create(); var request = await f.Request();
        var responses = await Task.WhenAll(f.Send(request), f.Send(request)); Assert.Equal(responses[0].Id, responses[1].Id);
        var replay = await f.Send(request with { IdempotencyKey = Guid.NewGuid().ToString() }); Assert.Equal(responses[0].Id, replay.Id);
        Assert.Equal(1, await f.Source.ReadDb(db => db.Handoffs.CountAsync())); Assert.Equal(1, await f.Source.ReadDb(db => db.Outbox.CountAsync()));
        await f.Tick(); var result = await f.Read(replay.Id); Assert.Equal("Succeeded", result.Status); Assert.Equal(1, f.Adapter.Creates);
        Assert.Equal(f.Outcome.RevisionId, result.Snapshot.RevisionId); Assert.Null(result.Snapshot.DueDate); Assert.Null(result.Snapshot.AssigneeId);
        var replayAfterSuccess = await f.Send(await f.Request());
        Assert.Equal(result, replayAfterSuccess);
        var currentDelivery = await f.Store(store => store.ListAsync(f.Source.User, f.Source.Workspace,
            f.Source.Meeting, f.Outcome.Id, null, default, f.Connection));
        Assert.Equal(result, Assert.Single(currentDelivery.Items));
        var differentDelivery = await f.Store(store => store.ListAsync(f.Source.User, f.Source.Workspace,
            f.Source.Meeting, f.Outcome.Id, null, default, Guid.NewGuid()));
        Assert.Empty(differentDelivery.Items);
        var box = await f.Source.ReadDb(db => db.Outbox.SingleAsync());
        await f.Services.GetRequiredService<IHandoffBroker>().PublishAsync(new(box.Id, "HandoffRequested", 1, f.Source.Workspace, replay.Id), default);
        await f.Tick(); Assert.Equal(1, f.Adapter.Creates);
        Assert.Equal("IdempotencyKeyConflict", (await Assert.ThrowsAsync<HandoffException>(() => f.Send(request with { OutcomeRevisionId = Guid.NewGuid() }))).Code);
        Assert.Equal(1, await f.Source.ReadDb(db => db.Activities.CountAsync(x => x.Action == "HandoffSucceeded" && x.OutcomeRevisionId == f.Outcome.RevisionId && x.TaskHandoffId == replay.Id)));
    }
    [Fact]
    public async Task LostResponseAndSendingLeaseExpiryNeverRepeatCreateAndReconcileHistoryAfterArchive()
    {
        await using var f = await Create(); f.Adapter.Result = HandoffStatus.Unknown;
        var row = await f.Send(await f.Request()); await f.Tick(); Assert.Equal("Unknown", (await f.Read(row.Id)).Status);
        var unknown = await f.Read(row.Id);
        Assert.Equal("HandoffNotRetryable", (await Assert.ThrowsAsync<HandoffException>(() => f.Store(s => s.RetryAsync(f.Source.User, f.Source.Workspace, f.Source.Meeting, f.Outcome.Id, row.Id, new(unknown.Version, "Must not retry"), default)))).Code);
        await f.Source.WithServices(sp => sp.GetRequiredService<IIntakeService>().ArchiveAsync(f.Source.User, f.Source.Workspace, f.Source.Meeting, 2, default));
        var current = await f.Read(row.Id); var claim = await f.Store(s => s.ReconcileAsync(f.Source.User, f.Source.Workspace, f.Source.Meeting, f.Outcome.Id, row.Id, current.Version, default));
        var proof = await f.Adapter.ReconcileAsync(claim, "TEST-1", default); await f.Store(s => s.FinishReconcileAsync(claim, proof, f.Source.User, default));
        Assert.Equal("Succeeded", (await f.Read(row.Id)).Status); await f.Tick(); Assert.Equal(1, f.Adapter.Creates);
    }
    [Fact]
    public async Task CrashDuringSendingBecomesUnknownAndFencesLateCompletion()
    {
        await using var f = await Create(); var row = await f.Send(await f.Request());
        var dispatch = (await f.Store(s => s.DispatchAsync(default)))!;
        var claim = (await f.Store(s => s.ClaimAsync(dispatch.Envelope, default)))!;
        f.Source.Clock.Advance(7); await f.Store(s => s.RecoverAsync(default));
        Assert.Equal("Unknown", (await f.Read(row.Id)).Status);
        await f.Store(s => s.CompleteAsync(claim, new(HandoffStatus.Succeeded, ExternalId: "10000", ExternalUrl: "https://fixture.atlassian.net/browse/TEST-1"), default));
        Assert.Equal("Unknown", (await f.Read(row.Id)).Status);
        Assert.Null(await f.Store(s => s.ClaimAsync(dispatch.Envelope, default))); Assert.Equal(0, f.Adapter.Creates);
    }
    [Theory]
    [InlineData("disabled")]
    [InlineData("source")]
    [InlineData("requester")]
    [InlineData("owner")]
    public async Task ChangesBeforeSendBlockSideEffects(string change)
    {
        await using var f = await Create(); var row = await f.Send(await f.Request());
        if (change == "disabled") await f.Store(s => s.UpdateConnectionAsync(f.Source.User, f.Source.Workspace, f.Connection, new(1, false), default));
        if (change == "source") await f.Source.WithServices(sp => sp.GetRequiredService<IIntakeService>().ImportAsync(f.Source.User, f.Source.Workspace, f.Source.Meeting, 2, "WEBVTT\n\n00:00.000 --> 00:01.000\nReplacement\n", "Changed source", default));
        if (change == "requester") await f.Source.Db(async db => { var user = await db.Users.SingleAsync(x => x.Id == f.Source.User); user.DisabledAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); });
        if (change == "owner") await f.Source.Db(async db => { var member = await db.Members.SingleAsync(x => x.UserId == f.Source.User); member.Status = MemberStatus.Inactive; await db.SaveChangesAsync(); });
        await f.Tick(); Assert.Equal(0, f.Adapter.Creates);
        Assert.Equal(HandoffStatus.Failed, await f.Source.ReadDb(db => db.Handoffs.Where(x => x.Id == row.Id).Select(x => x.Status).SingleAsync()));
    }
    [Fact]
    public async Task DefiniteFailureRetriesSameSnapshotWithBoundedAttempts()
    {
        await using var f = await Create(); f.Adapter.Result = HandoffStatus.Failed; var first = await f.Send(await f.Request());
        for (var i = 0; i < 3; i++)
        {
            await f.Tick(); var row = await f.Read(first.Id); Assert.Equal("Failed", row.Status);
            if (i < 2) await f.Store(s => s.RetryAsync(f.Source.User, f.Source.Workspace, f.Source.Meeting, f.Outcome.Id, row.Id, new(row.Version, "Corrected test configuration"), default));
        }
        var last = await f.Read(first.Id); Assert.Equal(3, f.Adapter.Creates); Assert.Equal(first.Snapshot, last.Snapshot);
        Assert.Equal(409, (await Assert.ThrowsAsync<HandoffException>(() => f.Store(s => s.RetryAsync(f.Source.User, f.Source.Workspace, f.Source.Meeting, f.Outcome.Id, last.Id, new(last.Version, "Over limit"), default)))).Status);
    }
    [Theory]
    [InlineData(false, "Task")]
    [InlineData(true, "Decision")]
    [InlineData(true, "Summary")]
    public async Task OnlyConfirmedTasksCanBePreviewed(bool confirmed, string kind)
    {
        await using var f = await Create(confirmed, kind);
        Assert.Equal("ConfirmedTaskRequired", (await Assert.ThrowsAsync<HandoffException>(() => f.Request())).Code);
        Assert.Equal(0, await f.Source.ReadDb(db => db.Handoffs.CountAsync()));
    }
    [Theory]
    [InlineData(MemberRole.Owner, true)]
    [InlineData(MemberRole.Manager, true)]
    [InlineData(MemberRole.Member, false)]
    [InlineData(MemberRole.Viewer, false)]
    public async Task HttpEnforcesAuthCsrfRoleAndScope(MemberRole role, bool allowed)
    {
        await using var f = await Create(); using var factory = new OidcApiFactory(f.Source.Settings); using var client = factory.CreateBrowser();
        var path = $"/api/workspaces/{f.Source.Workspace}/meetings/{f.Source.Meeting}/outcomes/{f.Outcome.Id}/handoffs";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        using var login = await client.GetAsync("/api/auth/login/google"); using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "google"));
        var user = (await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetGuid();
        await f.Source.Db(async db => { db.Members.Add(new WorkspaceMember { WorkspaceId = f.Source.Workspace, UserId = user, Role = role }); await db.SaveChangesAsync(); });
        var request = await f.Request();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path, request)).StatusCode);
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf"); client.DefaultRequestHeaders.Add("X-CSRF-Token", csrf.GetProperty("token").GetString());
        Assert.Equal(allowed ? HttpStatusCode.Accepted : HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path, request)).StatusCode);
        using var read = await client.GetAsync(path); Assert.Equal(HttpStatusCode.OK, read.StatusCode); Assert.True(read.Headers.CacheControl!.NoStore);
        var targets = await client.GetAsync($"/api/workspaces/{f.Source.Workspace}/integration-targets"); Assert.Equal(role == MemberRole.Owner ? HttpStatusCode.OK : HttpStatusCode.Forbidden, targets.StatusCode);
        var body = await read.Content.ReadAsStringAsync(); Assert.DoesNotContain("synthetic-test-only", body); Assert.DoesNotContain("targetReference", body);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path.Replace(f.Source.Workspace.ToString(), Guid.NewGuid().ToString(), StringComparison.Ordinal))).StatusCode);
    }
}
