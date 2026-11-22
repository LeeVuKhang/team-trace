using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TeamTrace.Application.Analysis;
using TeamTrace.Application.Intake;
using TeamTrace.Application.Review;
using TeamTrace.Infrastructure.Analysis;
using TeamTrace.Infrastructure.Configuration;
using TeamTrace.Infrastructure.Intake;
using TeamTrace.Infrastructure.Review;

namespace TeamTrace.Api.IntegrationTests;

public sealed class RuntimePrivilegeTests
{
    [Fact]
    public async Task NonOwnerRuntimeCanIntakeAnalyzeCorrectConfirmAndReadButCannotRewriteHistoryOrDdl()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var role = "acceptance_runtime_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(f.Settings["ConnectionStrings:Database"]);
        await admin.OpenAsync();
        await Execute(admin, $"CREATE ROLE {role} NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION");
        try
        {
            var grants = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "runtime-grants.sql"));
            grants = Regex.Replace(grants, @"^--.*$", "", RegexOptions.Multiline).Replace(":\"runtime_role\"", role, StringComparison.Ordinal);
            await Execute(admin, grants);
            var settings = new Dictionary<string, string?>(f.Settings)
            {
                ["ConnectionStrings:Database"] = new NpgsqlConnectionStringBuilder(f.Settings["ConnectionStrings:Database"]) { Options = "-c role=" + role }.ToString()
            };
            var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(config);
            services.AddLogging(); services.AddInfrastructureConfiguration(config); services.AddIntake(config); services.AddAnalysis(config); services.AddOutcomeReview();
            services.AddSingleton<IAnalysisModelAdapter>(f.Adapter);
            services.AddSingleton<TimeProvider>(f.Clock);
            await using (var provider = services.BuildServiceProvider())
            {
                using var scope = provider.CreateScope();
                var intake = scope.ServiceProvider.GetRequiredService<IIntakeService>();
                var meeting = (TeamTrace.Domain.Intake.Meeting)await intake.CreateMeetingAsync(f.User, f.Workspace, new("Runtime smoke", null, "UTC"), default);
                await intake.ImportAsync(f.User, f.Workspace, meeting.Id, 1, "WEBVTT\n\n00:00.000 --> 00:01.000\nSynthetic runtime task.\n", null, default);
                var source = await f.ReadDb(db => db.Revisions.SingleAsync(x => x.MeetingId == meeting.Id));
                var request = await scope.ServiceProvider.GetRequiredService<IAnalysisService>().RequestAsync(f.User, f.Workspace, meeting.Id, new(source.Id, 2, "runtime-smoke"), default);
                await scope.ServiceProvider.GetRequiredService<AnalysisProcessor>().TickAsync(default);
                var reads = scope.ServiceProvider.GetRequiredService<IReviewReads>();
                var outcome = Assert.Single((await reads.ListAsync(f.User, f.Workspace, meeting.Id, new(AnalysisRunId: request.Run.Id), default)).Items);
                var owner = await f.ReadDb(db => db.Members.SingleAsync(x => x.UserId == f.User));
                var review = scope.ServiceProvider.GetRequiredService<IOutcomeReviewService>();
                var corrected = await review.CorrectAsync(f.User, f.Workspace, meeting.Id, outcome.Id,
                    new(outcome.Version, outcome.LatestRevision.Id, new("Runtime corrected", "Synthetic correction", null, null, owner.Id, null,
                        outcome.LatestRevision.Evidence.Select(x => new EvidenceInput(x.SegmentId, x.Purpose)).ToArray()), "Runtime smoke"), default);
                await review.ConfirmAsync(f.User, f.Workspace, meeting.Id, outcome.Id, new(corrected.Version, corrected.RevisionId, source.Id), default);
                Assert.Equal("Confirmed", (await reads.GetAsync(f.User, f.Workspace, meeting.Id, outcome.Id, default)).ReviewStatus);
                Assert.Contains((await reads.ActivityAsync(f.User, f.Workspace, meeting.Id, outcome.Id, null, 50, default)).Items, x => x.Action == "OutcomeConfirmed");
            }
            await Execute(admin, "SET ROLE " + role);
            foreach (var table in new[] { "transcript_revision", "transcript_segment", "outcome_revision", "outcome_evidence", "activity_event" })
            {
                var column = table == "outcome_evidence" ? "outcome_revision_id" : "id";
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => Execute(admin, $"UPDATE {table} SET {column} = {column}"))).SqlState);
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => Execute(admin, $"DELETE FROM {table}"))).SqlState);
            }
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => Execute(admin, "CREATE TABLE public.forbidden_runtime_table(id int)"))).SqlState);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => Execute(admin, "TRUNCATE outcome"))).SqlState);
        }
        finally
        {
            await Execute(admin, "RESET ROLE");
            await Execute(admin, $"DROP OWNED BY {role}; DROP ROLE {role}");
        }
    }
    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
