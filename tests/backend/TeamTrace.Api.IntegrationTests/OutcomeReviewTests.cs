using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TeamTrace.Application.Intake;
using TeamTrace.Application.Review;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Domain.Review;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Api.IntegrationTests;

public sealed class OutcomeReviewTests
{
    private static async Task<T> Review<T>(AnalysisFixture f, Func<IOutcomeReviewService, Task<T>> action)
    { using var scope = f.Host.Services.CreateScope(); return await action(scope.ServiceProvider.GetRequiredService<IOutcomeReviewService>()); }
    private static async Task<T> Read<T>(AnalysisFixture f, Func<IReviewReads, Task<T>> action)
    { using var scope = f.Host.Services.CreateScope(); return await action(scope.ServiceProvider.GetRequiredService<IReviewReads>()); }
    private static async Task<DraftContent> Content(AnalysisFixture f, Guid? owner = null, string title = "Check fixtures", DateOnly? due = null)
    {
        var segment = await f.ReadDb(db => db.Segments.Where(x => x.TranscriptRevisionId == f.Source).Select(x => x.Id).FirstAsync());
        return new(title, "Review synthetic data; human confirmation required.", null, null, owner, due, [new(segment, "Content")]);
    }
    private static async Task<Guid> Owner(AnalysisFixture f) => await f.ReadDb(db => db.Members.Where(x => x.WorkspaceId == f.Workspace && x.UserId == f.User).Select(x => x.Id).SingleAsync());
    private static async Task<ReviewResult> Create(AnalysisFixture f, DraftContent content, string kind = "Task") => await Review(f, s => s.CreateAsync(f.User, f.Workspace, f.Meeting, new(f.Source, 2, kind, content, "Manual addition"), default));
    private static Task<ReviewResult> Correct(AnalysisFixture f, ReviewResult row, DraftContent content) => Review(f, s => s.CorrectAsync(f.User, f.Workspace, f.Meeting, row.Id, new(row.Version, row.RevisionId, content, "Reviewer decision"), default));
    private static Task<ReviewResult> Confirm(AnalysisFixture f, ReviewResult row) => Review(f, s => s.ConfirmAsync(f.User, f.Workspace, f.Meeting, row.Id, new(row.Version, row.RevisionId, row.TranscriptRevisionId), default));
    private static Task<ReviewResult> Reject(AnalysisFixture f, ReviewResult row) => Review(f, s => s.RejectAsync(f.User, f.Workspace, f.Meeting, row.Id, new(row.Version, row.RevisionId, "Not supported"), default));
    private static Task<OutcomeView> Detail(AnalysisFixture f, Guid id) => Read(f, s => s.GetAsync(f.User, f.Workspace, f.Meeting, id, default));
    private static async Task<int> Race(Func<Task> action)
    {
        try { await action(); return 200; }
        catch (ReviewException e) { return e.Status; }
        catch (IntakeException e) { return e.Status; }
    }
    private static async Task<WorkspaceMember> AddOwnerCandidate(AnalysisFixture f)
    {
        var user = new AppUser { DisplayName = "Synthetic owner" }; var member = new WorkspaceMember { WorkspaceId = f.Workspace, UserId = user.Id, Role = MemberRole.Member };
        await f.Db(async db => { db.Users.Add(user); db.Members.Add(member); await db.SaveChangesAsync(); }); return member;
    }
    [Fact]
    public async Task DraftHintsMatchOnlyAUniqueActiveWorkspaceMemberAndKeepReviewRequired()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var person = await AddOwnerCandidate(f);
        var original = await Content(f);
        var segment = original.Evidence[0].SegmentId;
        var row = await Create(f, original with
        {
            ProposedOwnerText = "  synthetic  Owner ",
            ProposedDueText = "2026-12-17",
            Evidence = [new(segment, "Content"), new(segment, "Owner"), new(segment, "DueDate")]
        });

        var view = await Detail(f, row.Id);
        Assert.Equal(person.Id, view.LatestRevision.NormalizedHints?.Owner?.Id);
        Assert.Equal(new DateOnly(2026, 12, 17), view.LatestRevision.NormalizedHints?.DueDate);
        Assert.Equal("  synthetic  Owner ", view.LatestRevision.ProposedOwnerText);
        Assert.Null(view.LatestRevision.OwnerMemberId);
        Assert.Null(view.LatestRevision.DueDate);
        Assert.False(view.PermittedActions.Confirm);

        await AddOwnerCandidate(f);
        Assert.Null((await Detail(f, row.Id)).LatestRevision.NormalizedHints?.Owner);
    }

    [Fact]
    public async Task WorkspaceInboxCountsOnlyCurrentDraftsAndOpensARemainingOutcome()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        Task<InboxPage> Inbox() => Read(f, reads => reads.InboxAsync(f.User, f.Workspace, 0, default));
        var content = await Content(f);
        var task = await Create(f, content);
        var decision = await Create(f, content, "Decision");
        var initial = await Inbox();
        Assert.Equal(1, initial.TotalMeetings);
        Assert.Equal(2, Assert.Single(initial.Items).DraftCount);
        Assert.False(initial.HasMore);

        await Confirm(f, decision);
        Assert.Equal(task.Id, Assert.Single((await Inbox()).Items).NextOutcomeId);
        await Reject(f, task);
        Assert.Empty((await Inbox()).Items);

        await Create(f, content);
        await f.WithServices(sp => sp.GetRequiredService<IIntakeService>().ImportAsync(f.User,
            f.Workspace, f.Meeting, 2, "WEBVTT\n\n00:00.000 --> 00:02.000\nUpdated transcript\n", "Replace source", default));
        var updated = await Inbox();
        Assert.Equal(0, updated.TotalMeetings);
        Assert.Empty(updated.Items);
    }

    [Fact]
    public async Task CorrectAndConfirmPreserveExactHistoryEvidenceAndAudit()
    {
        await using var f = await AnalysisFixture.CreateAsync(); await f.RequestAsync(); await f.Tick();
        var outcome = await f.ReadDb(db => db.Outcomes.SingleAsync()); var initial = await Detail(f, outcome.Id);
        Assert.False(initial.PermittedActions.Confirm); Assert.Equal("TaskOwnerRequired", (await Assert.ThrowsAsync<ReviewException>(() => Confirm(f, new(initial.Id, initial.Version, initial.LatestRevision.Id, initial.ReviewStatus, initial.TranscriptRevisionId)))).Code);
        var content = await Content(f, await Owner(f), "Reviewed title");
        var corrected = await Correct(f, new(initial.Id, initial.Version, initial.LatestRevision.Id, initial.ReviewStatus, initial.TranscriptRevisionId), content);
        Assert.Equal(2, corrected.Version); Assert.NotEqual(initial.LatestRevision.Id, corrected.RevisionId);
        Assert.Equal(409, (await Assert.ThrowsAsync<ReviewException>(() => Review(f, s => s.ConfirmAsync(f.User, f.Workspace, f.Meeting, outcome.Id, new(corrected.Version, initial.LatestRevision.Id, f.Source), default)))).Status);
        Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Review(f, s => s.CorrectAsync(f.User, f.Workspace, f.Meeting, outcome.Id, new(0, corrected.RevisionId, content, "Invalid version"), default)))).Status);
        Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Review(f, s => s.RejectAsync(f.User, f.Workspace, f.Meeting, outcome.Id, new(corrected.Version, corrected.RevisionId, " "), default)))).Status);
        var confirmed = await Confirm(f, corrected); Assert.Equal("Confirmed", confirmed.ReviewStatus); Assert.Equal(3, confirmed.Version);
        var old = await Read(f, s => s.RevisionAsync(f.User, f.Workspace, f.Meeting, outcome.Id, initial.LatestRevision.Id, default));
        Assert.Equal("Check synthetic data", old.Title); Assert.Null(old.OwnerMemberId); Assert.Single(old.Evidence);
        var latest = await Detail(f, outcome.Id); Assert.Equal("Reviewed title", latest.LatestRevision.Title); Assert.Null(latest.LatestRevision.DueDate); Assert.False(latest.PermittedActions.Correct);
        var history = await Read(f, s => s.ActivityAsync(f.User, f.Workspace, f.Meeting, outcome.Id, null, 50, default));
        Assert.Equal(3, history.Items.Count); Assert.Single(history.Items.Where(x => x.Action == "OutcomeProposed" && x.ActorKind == "System" && x.ActorUserId == null));
        Assert.Contains(history.Items, x => x.Action == "OutcomeConfirmed" && x.OutcomeRevisionId == corrected.RevisionId && x.ActorRole == "Owner" && x.ActorUserId == f.User);
        Assert.Equal(409, (await Assert.ThrowsAsync<ReviewException>(() => Correct(f, confirmed, content))).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<ReviewException>(() => Reject(f, confirmed))).Status);
        Assert.Equal(2, await f.ReadDb(db => db.OutcomeRevisions.CountAsync()));
    }
    [Fact]
    public async Task ManualDraftValidationKeepsSourceKindAndTaskFieldsHonest()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var content = await Content(f);
        foreach (var bad in new[] { content with { Title = " " }, content with { Body = "" }, content with { Evidence = [] }, content with { Evidence = [new(Guid.NewGuid(), "Content")] }, content with { OwnerMemberId = Guid.NewGuid() }, content with { Evidence = [new(content.Evidence[0].SegmentId, "content")] } })
            Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Create(f, bad))).Status);
        var owner = await Owner(f);
        Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Create(f, content with { OwnerMemberId = owner }, "Summary"))).Status);
        Assert.Equal(0, await f.ReadDb(db => db.Outcomes.CountAsync()));
        var summary = await Create(f, content, "Summary"); var confirmed = await Confirm(f, summary); Assert.Equal("Confirmed", confirmed.ReviewStatus);
        var manual = await Detail(f, summary.Id); Assert.Equal("Manual", manual.Origin); Assert.Null(manual.AnalysisRunId); Assert.Null(manual.LatestRevision.OwnerMemberId);
        Assert.Equal(409, (await Assert.ThrowsAsync<ReviewException>(() => Review(f, s => s.CreateAsync(f.User, f.Workspace, f.Meeting, new(Guid.NewGuid(), 2, "Task", content, "Wrong source"), default)))).Status);
        Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Review(f, s => s.CreateAsync(f.User, f.Workspace, f.Meeting, new(f.Source, 2, "Task", content, " "), default)))).Status);
    }
    [Fact]
    public async Task LatestBeforeFilterPaginationAndDuplicateWarningsKeepSeparateOutcomes()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var owner = await Owner(f); var other = await AddOwnerCandidate(f);
        var content = await Content(f, owner, "\t Check   Fixtures \n", new DateOnly(2026, 11, 5));
        var first = await Create(f, content); first = await Correct(f, first, content with { OwnerMemberId = other.Id, DueDate = null }); await Confirm(f, first);
        var second = await Create(f, content with { Title = "check fixtures", DueDate = new DateOnly(2026, 11, 6) });
        var warning = await Detail(f, second.Id); Assert.Contains(first.Id, warning.PossibleDuplicateOutcomeIds); Assert.Equal("Draft", warning.ReviewStatus);
        var filtered = await Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(Origin: "Manual", TranscriptRevisionId: f.Source, OwnerMemberId: owner), default));
        Assert.Single(filtered.Items); Assert.Equal(second.Id, filtered.Items[0].Id);
        var missing = await Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(Origin: "Manual", TranscriptRevisionId: f.Source, DueState: "Missing"), default));
        Assert.Single(missing.Items); Assert.Equal(first.Id, missing.Items[0].Id);
        var dated = await Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(Origin: "Manual", TranscriptRevisionId: f.Source, DueFrom: new(2026, 11, 6), DueTo: new(2026, 11, 6)), default)); Assert.Single(dated.Items);
        var page = await Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(Origin: "Manual", TranscriptRevisionId: f.Source, Limit: 1), default)); Assert.NotNull(page.NextCursor);
        var next = await Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(Origin: "Manual", TranscriptRevisionId: f.Source, Limit: 1, Cursor: page.NextCursor), default)); Assert.Single(next.Items); Assert.NotEqual(page.Items[0].Id, next.Items[0].Id);
        Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(), default)))).Status);
        Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(Origin: "Manual", TranscriptRevisionId: f.Source, Cursor: "not base64"), default)))).Status);
        var old = await Read(f, s => s.RevisionsAsync(f.User, f.Workspace, f.Meeting, first.Id, null, 1, default)); Assert.NotNull(old.NextCursor);
        var older = await Read(f, s => s.RevisionsAsync(f.User, f.Workspace, f.Meeting, first.Id, old.NextCursor, 1, default)); Assert.Equal(owner, older.Items[0].OwnerMemberId);
    }
    [Fact]
    public async Task RunIsolationRegenerationAndTimelinePaginationPreserveEveryExactReference()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var a = await f.RequestAsync(); await f.Tick(); var b = await f.RequestAsync(); await f.Tick();
        var first = await Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(AnalysisRunId: a.Run.Id), default));
        var second = await Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(AnalysisRunId: b.Run.Id), default));
        Assert.Single(first.Items); Assert.Single(second.Items); Assert.NotEqual(first.Items[0].Id, second.Items[0].Id);
        var ai = first.Items[0]; var corrected = await Correct(f, new(ai.Id, ai.Version, ai.LatestRevision.Id, ai.ReviewStatus, ai.TranscriptRevisionId), await Content(f, await Owner(f), ai.LatestRevision.Title)); await Confirm(f, corrected);
        Assert.Contains(ai.Id, (await Detail(f, second.Items[0].Id)).PossibleDuplicateOutcomeIds);
        var manual = await Create(f, await Content(f, await Owner(f), ai.LatestRevision.Title));
        var manualPage = await Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(Origin: "Manual", TranscriptRevisionId: f.Source), default)); Assert.Single(manualPage.Items); Assert.Equal(manual.Id, manualPage.Items[0].Id);
        var ids = new HashSet<Guid>(); string? cursor = null;
        do
        {
            var page = await Read(f, s => s.ActivityAsync(f.User, f.Workspace, f.Meeting, null, cursor, 2, default));
            foreach (var item in page.Items) Assert.True(ids.Add(item.Id));
            cursor = page.NextCursor;
        } while (cursor is not null);
        Assert.Equal(await f.ReadDb(db => db.Activities.CountAsync(x => x.MeetingId == f.Meeting)), ids.Count);
        Assert.Equal(404, (await Assert.ThrowsAsync<ReviewException>(() => Read(f, s => s.ListAsync(f.User, f.Workspace, f.Meeting, new(AnalysisRunId: Guid.NewGuid()), default)))).Status);
    }
    [Fact]
    public async Task ExactSegmentLookupReachesBeyondFirstPageAndScopesSourceAndMeeting()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var text = "WEBVTT\n\n" + string.Concat(Enumerable.Range(1, 201).Select(i => $"00:00.000 --> 00:01.000\nCue {i}\n\n"));
        await f.WithServices(sp => sp.GetRequiredService<IIntakeService>().ImportAsync(f.User, f.Workspace, f.Meeting, 2, text, "Long transcript", default));
        var segment = await f.ReadDb(db => db.Segments.SingleAsync(x => x.SequenceNo == 201));
        var exact = await Read(f, s => s.SegmentAsync(f.User, f.Workspace, f.Meeting, segment.TranscriptRevisionId, segment.Id, default)); Assert.Equal(201, exact.SequenceNo); Assert.Equal("Cue 201", exact.Content);
        Assert.Equal(404, (await Assert.ThrowsAsync<ReviewException>(() => Read(f, s => s.SegmentAsync(f.User, f.Workspace, f.Meeting, f.Source, segment.Id, default)))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<ReviewException>(() => Read(f, s => s.SegmentAsync(f.User, f.Workspace, Guid.NewGuid(), segment.TranscriptRevisionId, segment.Id, default)))).Status);
    }
    [Fact]
    public async Task SourceReplacementAllowsOldDraftCorrectionAndRejectButNeverConfirm()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var content = await Content(f, await Owner(f)); var draft = await Create(f, content);
        await f.WithServices(sp => sp.GetRequiredService<IIntakeService>().ImportAsync(f.User, f.Workspace, f.Meeting, 2, "WEBVTT\n\n00:00.000 --> 00:02.000\nNew source\n", "Correction", default));
        var stale = await Detail(f, draft.Id); Assert.True(stale.IsOutdated); Assert.False(stale.PermittedActions.Confirm); Assert.True(stale.PermittedActions.Reject);
        Assert.Equal("SourceOutdated", (await Assert.ThrowsAsync<ReviewException>(() => Confirm(f, draft))).Code);
        var foreignSegment = await f.ReadDb(db => db.Segments.Where(x => x.TranscriptRevisionId != f.Source).Select(x => x.Id).SingleAsync());
        Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Correct(f, draft, content with { Evidence = [new(foreignSegment, "Content")] }))).Status);
        var revised = await Correct(f, draft, content with { Title = "Historical correction" }); Assert.Equal(f.Source, revised.TranscriptRevisionId);
        await Reject(f, revised); var detail = await Detail(f, draft.Id); Assert.Equal("Rejected", detail.ReviewStatus);
        Assert.Equal(409, (await Assert.ThrowsAsync<ReviewException>(() => Correct(f, new(detail.Id, detail.Version, detail.LatestRevision.Id, detail.ReviewStatus, detail.TranscriptRevisionId), content))).Status);
        var newSegment = await f.ReadDb(db => db.Segments.Where(x => x.TranscriptRevisionId != f.Source).Select(x => x.Id).SingleAsync());
        Assert.Equal(404, (await Assert.ThrowsAsync<ReviewException>(() => Read(f, s => s.SegmentAsync(f.User, f.Workspace, f.Meeting, f.Source, newSegment, default)))).Status);
    }
    [Fact]
    public async Task InactiveOwnerIsReportedWithoutRewritingHistoricalRevision()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var member = await AddOwnerCandidate(f); var draft = await Create(f, await Content(f, member.Id));
        await f.WithServices(sp => sp.GetRequiredService<IIntakeService>().ChangeMemberAsync(f.User, f.Workspace, member.Id, new(member.UserId, member.Role, MemberStatus.Inactive, 1), default));
        var detail = await Detail(f, draft.Id); Assert.Equal(member.Id, detail.LatestRevision.OwnerMemberId); Assert.Equal("Inactive", detail.LatestRevision.Owner!.Status); Assert.False(detail.PermittedActions.Confirm);
        Assert.Equal("OwnerUnavailable", (await Assert.ThrowsAsync<ReviewException>(() => Confirm(f, draft))).Code);
        await f.Db(async db => { var row = await db.Members.SingleAsync(x => x.Id == member.Id); row.Status = MemberStatus.Active; var user = await db.Users.SingleAsync(x => x.Id == member.UserId); user.DisabledAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); });
        Assert.False((await Detail(f, draft.Id)).LatestRevision.Owner!.UserActive);
        Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Confirm(f, draft))).Status);
    }
    [Theory]
    [InlineData("correct-correct")]
    [InlineData("correct-confirm")]
    [InlineData("confirm-reject")]
    public async Task CompetingMutationsHaveOneWinnerAndOneExactHistory(string race)
    {
        await using var f = await AnalysisFixture.CreateAsync(); var content = await Content(f, await Owner(f)); var draft = await Create(f, content);
        var left = race == "confirm-reject" ? Race(() => Confirm(f, draft)) : Race(() => Correct(f, draft, content with { Title = "Changed" }));
        var right = race == "correct-correct" ? Race(() => Correct(f, draft, content with { Title = "Other" })) : race == "correct-confirm" ? Race(() => Confirm(f, draft)) : Race(() => Reject(f, draft));
        var codes = await Task.WhenAll(left, right); Assert.Contains(200, codes); Assert.Contains(409, codes);
        var detail = await Detail(f, draft.Id); Assert.Equal(2, detail.Version);
        Assert.Equal(detail.ReviewStatus == "Draft" ? 2 : 1, await f.ReadDb(db => db.OutcomeRevisions.CountAsync()));
        Assert.Equal(1, await f.ReadDb(db => db.Activities.CountAsync(x => x.Action == "OutcomeCorrected" || x.Action == "OutcomeConfirmed" || x.Action == "OutcomeRejected")));
        Assert.Equal(detail.ReviewStatus == "Draft" ? 0 : 1, await f.ReadDb(db => db.Activities.CountAsync(x => x.Action == "OutcomeConfirmed" || x.Action == "OutcomeRejected")));
    }
    [Fact]
    public async Task ImportAgainstConfirmHasAnExplicitCommitOrder()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var draft = await Create(f, await Content(f, await Owner(f)));
        var codes = await Task.WhenAll(Race(() => Confirm(f, draft)), Race(() => f.WithServices(sp => sp.GetRequiredService<IIntakeService>().ImportAsync(f.User, f.Workspace, f.Meeting, 2, "WEBVTT\n\n00:00.000 --> 00:02.000\nReplacement\n", "New source", default))));
        Assert.Equal(200, codes[1]); Assert.True(codes[0] is 200 or 409);
        var detail = await Detail(f, draft.Id); Assert.True(detail.IsOutdated); Assert.Equal(f.Source, detail.TranscriptRevisionId);
        Assert.Equal(codes[0] == 200 ? "Confirmed" : "Draft", detail.ReviewStatus);
        Assert.Equal(codes[0] == 200 ? 1 : 0, await f.ReadDb(db => db.Activities.CountAsync(x => x.Action == "OutcomeConfirmed")));
    }
    [Fact]
    public async Task OwnerDeactivationAgainstConfirmChecksCurrentMembershipUnderSameWorkspaceLock()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var member = await AddOwnerCandidate(f); var draft = await Create(f, await Content(f, member.Id));
        var codes = await Task.WhenAll(Race(() => Confirm(f, draft)), Race(() => f.WithServices(sp => sp.GetRequiredService<IIntakeService>().ChangeMemberAsync(f.User, f.Workspace, member.Id, new(member.UserId, member.Role, MemberStatus.Inactive, 1), default))));
        Assert.Equal(200, codes[1]); Assert.True(codes[0] is 200 or 422);
        var detail = await Detail(f, draft.Id); Assert.Equal(codes[0] == 200 ? "Confirmed" : "Draft", detail.ReviewStatus); Assert.Equal("Inactive", detail.LatestRevision.Owner!.Status);
        Assert.Equal(codes[0] == 200 ? 1 : 0, await f.ReadDb(db => db.Activities.CountAsync(x => x.Action == "OutcomeConfirmed")));
    }
    [Fact]
    public async Task DatabaseFailuresRollbackStatusVersionRevisionEvidenceAndActivityTogether()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var content = await Content(f, await Owner(f)); var draft = await Create(f, content);
        await f.Db(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE activity_event ADD CONSTRAINT review_test_fault CHECK (action NOT IN ('OutcomeCorrected','OutcomeConfirmed'))"));
        await Assert.ThrowsAsync<DbUpdateException>(() => Correct(f, draft, content with { Title = "Must rollback" }));
        await Assert.ThrowsAsync<DbUpdateException>(() => Confirm(f, draft));
        var detail = await Detail(f, draft.Id); Assert.Equal(1, detail.Version); Assert.Equal("Draft", detail.ReviewStatus); Assert.Equal(draft.RevisionId, detail.LatestRevision.Id);
        Assert.Equal(1, await f.ReadDb(db => db.OutcomeRevisions.CountAsync())); Assert.Equal(1, await f.ReadDb(db => db.Evidence.CountAsync()));
        Assert.Equal(1, await f.ReadDb(db => db.Activities.CountAsync(x => x.OutcomeId == draft.Id)));
    }
    [Fact]
    public async Task TypedForeignKeyAndUniqueTerminalReviewProtectDatabase()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var content = await Content(f, await Owner(f)); var first = await Create(f, content); var second = await Create(f, content); await Confirm(f, first);
        await f.Db(async db =>
        {
            db.Activities.Add(new ActivityEvent { WorkspaceId = f.Workspace, MeetingId = f.Meeting, ActorUserId = f.User, Action = "OutcomeRejected", Reason = "Duplicate", TranscriptRevisionId = f.Source, OutcomeId = first.Id, OutcomeRevisionId = first.RevisionId });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });
        await f.Db(async db =>
        {
            db.Activities.Add(new ActivityEvent { WorkspaceId = f.Workspace, MeetingId = f.Meeting, ActorUserId = f.User, Action = "OutcomeCorrected", Reason = "Wrong typed reference", TranscriptRevisionId = f.Source, OutcomeId = second.Id, OutcomeRevisionId = first.RevisionId });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });
        await f.Db(async db =>
        {
            db.Activities.Add(new ActivityEvent { WorkspaceId = f.Workspace, MeetingId = f.Meeting, ActorKind = "System", Action = "OutcomeRejected", Reason = "No human", TranscriptRevisionId = f.Source, OutcomeId = second.Id, OutcomeRevisionId = second.RevisionId });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });
        Assert.Equal(1, await f.ReadDb(db => db.Activities.CountAsync(x => x.Action == "OutcomeConfirmed" || x.Action == "OutcomeRejected")));
    }
    [Fact]
    public async Task MigrationFromPopulated2AKeepsOutputsEvidenceActivityAndIdentity()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var run = await f.RequestAsync(); await f.Tick(); var outcome = await f.ReadDb(db => db.Outcomes.SingleAsync()); var revision = await f.ReadDb(db => db.OutcomeRevisions.SingleAsync());
        await f.Db(db => db.GetService<IMigrator>().MigrateAsync("20261103073253_AddAnalysisPipeline"));
        await f.Db(async db => { await db.Database.MigrateAsync(); await db.Database.MigrateAsync(); });
        Assert.Equal(outcome.Id, (await Detail(f, outcome.Id)).Id); Assert.Equal(revision.Id, (await Detail(f, outcome.Id)).LatestRevision.Id);
        Assert.Equal(run.Run.Id, await f.ReadDb(db => db.AnalysisRuns.Select(x => x.Id).SingleAsync())); Assert.Equal(1, await f.ReadDb(db => db.Evidence.CountAsync()));
        Assert.Equal(f.User, await f.ReadDb(db => db.Identities.Select(x => x.UserId).SingleAsync()));
        Assert.Equal(1, await f.ReadDb(db => db.Activities.CountAsync(x => x.Action == "OutcomeProposed" && x.ActorKind == "System")));
    }
    private static Task<ReviewResult> Replace(AnalysisFixture f, ReviewResult draft, Guid target, int targetVersion, Guid? meeting = null) =>
        Review(f, s => s.ConfirmAsync(f.User, f.Workspace, meeting ?? f.Meeting, draft.Id,
            new(draft.Version, draft.RevisionId, draft.TranscriptRevisionId, target, targetVersion), default));

    [Fact]
    public async Task DecisionLedgerKeepsCrossMeetingChainAndOriginalSourceWhileFilteringAndPaging()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var content = await Content(f);
        var first = await Confirm(f, await Create(f, content with { Title = "First decision" }, "Decision"));
        var original = await Detail(f, first.Id);
        await f.Db(db => db.GetService<IMigrator>().MigrateAsync("20261103142228_AddTaskHandoff"));
        await f.Db(db => db.Database.MigrateAsync());
        Assert.Equal(original.LatestRevision.Id, (await Detail(f, first.Id)).LatestRevision.Id);

        var secondMeeting = Guid.Empty;
        await f.WithServices(async sp =>
        {
            var intake = sp.GetRequiredService<IIntakeService>();
            var row = (Meeting)await intake.CreateMeetingAsync(f.User, f.Workspace, new("Follow-up meeting", null, "UTC"), default);
            secondMeeting = row.Id;
            await intake.ImportAsync(f.User, f.Workspace, secondMeeting, 1, "WEBVTT\n\n00:00.000 --> 00:01.000\nRevised decision evidence\n", null, default);
            await intake.ImportAsync(f.User, f.Workspace, f.Meeting, 2, "WEBVTT\n\n00:00.000 --> 00:01.000\nLater transcript\n", "Updated transcript", default);
        });
        var segment = await f.ReadDb(db => db.Segments.SingleAsync(x => x.MeetingId == secondMeeting));
        Task<ReviewResult> Propose(string title, string kind = "Decision", Guid? owner = null) =>
            Review(f, s => s.CreateAsync(f.User, f.Workspace, secondMeeting, new(segment.TranscriptRevisionId, 2, kind,
                content with { Title = title, OwnerMemberId = owner, Evidence = [new(segment.Id, "Content")] }, "New proposal"), default));
        Task<ReviewPage<DecisionLedgerItem>> Ledger(DecisionFilter filter) => Read(f, s => s.DecisionsAsync(f.User, f.Workspace, filter, default));

        var stillEffective = Assert.Single((await Ledger(new())).Items);
        Assert.Equal(first.Id, stillEffective.Id);
        Assert.True(stillEffective.IsOutdated);
        var second = await Replace(f, await Propose("Second decision"), first.Id, first.Version, secondMeeting);
        var third = await Replace(f, await Propose("Third decision"), second.Id, second.Version, secondMeeting);
        await Propose("Still a draft");
        var rejected = await Propose("Rejected decision");
        await Review(f, s => s.RejectAsync(f.User, f.Workspace, secondMeeting, rejected.Id, new(1, rejected.RevisionId, "Unsupported"), default));
        var task = await Propose("Confirmed task", "Task", await Owner(f));
        await Review(f, s => s.ConfirmAsync(f.User, f.Workspace, secondMeeting, task.Id, new(1, task.RevisionId, task.TranscriptRevisionId), default));

        var effective = Assert.Single((await Ledger(new())).Items);
        Assert.Equal(third.Id, effective.Id);
        Assert.Equal(second.Id, effective.Supersedes?.OutcomeId);
        Assert.Equal(third.RevisionId, effective.RevisionId);
        Assert.Equal(f.User, effective.ConfirmedByUserId);
        Assert.NotNull(effective.ConfirmedAt);
        var middle = Assert.Single((await Ledger(new("superseded", secondMeeting))).Items);
        Assert.Equal(second.Id, middle.Id);
        Assert.Equal(new DecisionLink(first.Id, f.Meeting), middle.Supersedes);
        Assert.Equal(new DecisionLink(third.Id, secondMeeting), middle.SupersededBy);
        var earlier = await Detail(f, first.Id);
        Assert.Equal("Confirmed", earlier.ReviewStatus);
        Assert.Equal(first.Version, earlier.Version);
        Assert.Equal(original.LatestRevision.Id, earlier.LatestRevision.Id);
        Assert.Equal(original.LatestRevision.Title, earlier.LatestRevision.Title);
        Assert.Equal(original.LatestRevision.Body, earlier.LatestRevision.Body);
        Assert.Equal(original.LatestRevision.Evidence.ToArray(), earlier.LatestRevision.Evidence.ToArray());
        Assert.Equal(f.Source, earlier.TranscriptRevisionId);
        Assert.Equal(new DecisionLink(second.Id, secondMeeting), earlier.SupersededBy);
        var history = await Read(f, s => s.ActivityAsync(f.User, f.Workspace, secondMeeting, second.Id, null, 50, default));
        var confirmation = Assert.Single(history.Items.Where(x => x.Action == "OutcomeConfirmed"));
        Assert.Equal(second.RevisionId, confirmation.OutcomeRevisionId);
        Assert.Equal(first.Id, confirmation.SupersedesOutcomeId);

        var ids = new HashSet<Guid>();
        string? cursor = null;
        do
        {
            var page = await Ledger(new("all", Cursor: cursor, Limit: 1));
            Assert.True(ids.Add(Assert.Single(page.Items).Id));
            cursor = page.NextCursor;
        } while (cursor is not null);
        Assert.True(ids.SetEquals([first.Id, second.Id, third.Id]));
        Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Ledger(new("invalid")))).Status);
        Assert.Equal(422, (await Assert.ThrowsAsync<ReviewException>(() => Ledger(new(Cursor: "invalid")))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<ReviewException>(() => Ledger(new(MeetingId: Guid.NewGuid())))).Status);
    }

    [Fact]
    public async Task DecisionReplacementValidatesTargetScopeTypeVersionsAndChain()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var content = await Content(f);
        var draft = await Create(f, content, "Decision");
        var target = await Confirm(f, await Create(f, content, "Decision"));
        var summary = await Confirm(f, await Create(f, content, "Summary"));
        var task = await Confirm(f, await Create(f, content with { OwnerMemberId = await Owner(f) }));
        var foreignTarget = Guid.Empty;
        await f.WithServices(async sp =>
        {
            var intake = sp.GetRequiredService<IIntakeService>();
            var workspace = await intake.BootstrapAsync(f.User, "Foreign workspace", default);
            var meeting = (Meeting)await intake.CreateMeetingAsync(f.User, workspace, new("Foreign meeting", null, "UTC"), default);
            await intake.ImportAsync(f.User, workspace, meeting.Id, 1, "WEBVTT\n\n00:00.000 --> 00:01.000\nForeign cue\n", null, default);
            var segment = await f.ReadDb(db => db.Segments.SingleAsync(x => x.WorkspaceId == workspace));
            var service = sp.GetRequiredService<IOutcomeReviewService>();
            var candidate = await service.CreateAsync(f.User, workspace, meeting.Id, new(segment.TranscriptRevisionId, 2,
                "Decision", content with { Evidence = [new(segment.Id, "Content")] }, "Foreign decision"), default);
            foreignTarget = (await service.ConfirmAsync(f.User, workspace, meeting.Id, candidate.Id,
                new(candidate.Version, candidate.RevisionId, candidate.TranscriptRevisionId), default)).Id;
        });

        var nonDecision = await Create(f, content, "Summary");
        var nonDecisionTask = await Create(f, content with { OwnerMemberId = await Owner(f) });
        var wrongState = await Create(f, content, "Decision");
        async Task Fails(string code, Func<Task<ReviewResult>> action) =>
            Assert.Equal(code, (await Assert.ThrowsAsync<ReviewException>(action)).Code);
        await Fails("InvalidDecisionReplacement", () => Replace(f, draft, draft.Id, draft.Version));
        await Fails("InvalidDecisionReplacement", () => Replace(f, nonDecision, target.Id, target.Version));
        await Fails("InvalidDecisionReplacement", () => Replace(f, nonDecisionTask, target.Id, target.Version));
        await Fails("InvalidDecisionTarget", () => Replace(f, draft, summary.Id, summary.Version));
        await Fails("InvalidDecisionTarget", () => Replace(f, draft, task.Id, task.Version));
        await Fails("InvalidDecisionTarget", () => Replace(f, draft, wrongState.Id, wrongState.Version));
        await Fails("DecisionTargetUnavailable", () => Replace(f, draft, foreignTarget, 2));
        await Fails("DecisionTargetChanged", () => Replace(f, draft, target.Id, target.Version + 1));
        await Fails("VersionOrRevisionChanged", () => Replace(f, draft with { Version = draft.Version + 1 }, target.Id, target.Version));
        await Fails("InvalidDecisionReplacement", () => Review(f, s => s.ConfirmAsync(f.User, f.Workspace, f.Meeting,
            draft.Id, new(draft.Version, draft.RevisionId, draft.TranscriptRevisionId, target.Id), default)));

        // Simulate bad historical data in which accepting the candidate would close a cycle.
        await f.Db(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE outcome SET supersedes_outcome_id = {draft.Id} WHERE id = {target.Id}"));
        await Fails("InvalidDecisionChain", () => Replace(f, draft, target.Id, target.Version));
        Assert.Equal("Draft", (await Detail(f, draft.Id)).ReviewStatus);
        Assert.Null(await f.ReadDb(db => db.Outcomes.Where(x => x.Id == draft.Id).Select(x => x.SupersedesOutcomeId).SingleAsync()));
    }

    [Fact]
    public async Task ConcurrentDecisionReplacementsCommitOneTerminalEventAndDatabaseEnforcesUniqueness()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var content = await Content(f);
        var target = await Confirm(f, await Create(f, content, "Decision"));
        var first = await Create(f, content, "Decision");
        var second = await Create(f, content, "Decision");
        var codes = await Task.WhenAll(
            Race(() => Replace(f, first, target.Id, target.Version)),
            Race(() => Replace(f, second, target.Id, target.Version)));
        Assert.Equal([200, 409], codes.Order().ToArray());
        var loser = codes[0] == 409 ? first : second;
        var winner = codes[0] == 200 ? first : second;
        var error = await Assert.ThrowsAsync<ReviewException>(() => Replace(f, loser, target.Id, target.Version));
        Assert.Equal("DecisionAlreadySuperseded", error.Code);
        var draft = await Detail(f, loser.Id);
        Assert.Equal("Draft", draft.ReviewStatus);
        Assert.Equal(loser.Version, draft.Version);
        Assert.Equal(1, await f.ReadDb(db => db.Activities.CountAsync(x => x.OutcomeId == winner.Id && x.Action == "OutcomeConfirmed")));
        Assert.Equal(0, await f.ReadDb(db => db.Activities.CountAsync(x => x.OutcomeId == loser.Id && x.Action == "OutcomeConfirmed")));

        var violation = await Assert.ThrowsAsync<PostgresException>(() => f.Db(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE outcome SET supersedes_outcome_id = {target.Id}, review_status = 'Confirmed' WHERE id = {loser.Id}")));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, violation.SqlState);
        Assert.Equal("UX_outcome_confirmed_replacement", violation.ConstraintName);
    }

    [Theory]
    [InlineData(MemberRole.Owner, true, true)]
    [InlineData(MemberRole.Manager, true, true)]
    [InlineData(MemberRole.Member, true, false)]
    [InlineData(MemberRole.Viewer, false, false)]
    public async Task ApiEnforcesFourRolesCsrfAndExposesReadHistoryContracts(MemberRole role, bool canWrite, bool canReview)
    {
        await using var f = await AnalysisFixture.CreateAsync(); var content = await Content(f, await Owner(f)); var draft = await Create(f, content); var reject = await Create(f, content);
        using var factory = new OidcApiFactory(f.Settings); using var client = factory.CreateBrowser(); var path = $"/api/workspaces/{f.Workspace}/meetings/{f.Meeting}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"{path}/outcomes/{draft.Id}")).StatusCode);
        using var login = await client.GetAsync("/api/auth/login/google"); using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "google")); Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var user = (await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetGuid();
        await f.Db(async db => { db.Members.Add(new WorkspaceMember { WorkspaceId = f.Workspace, UserId = user, Role = role }); await db.SaveChangesAsync(); });
        using var read = await client.GetAsync($"{path}/outcomes/{draft.Id}"); read.EnsureSuccessStatusCode(); Assert.Equal("no-store", read.Headers.CacheControl!.ToString());
        var detail = (await read.Content.ReadFromJsonAsync<OutcomeView>())!; Assert.Equal(canWrite, detail.PermittedActions.Correct); Assert.Equal(canReview, detail.PermittedActions.Confirm);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{path}/outcomes/{draft.Id}/confirm", new ConfirmDraft(1, draft.RevisionId, f.Source))).StatusCode);
        var decision = await Confirm(f, await Create(f, await Content(f), "Decision"));
        var decisionDraft = await Create(f, await Content(f), "Decision");
        var replacement = new ConfirmDraft(1, decisionDraft.RevisionId, f.Source, decision.Id, decision.Version);
        using var ledger = await client.GetAsync($"/api/workspaces/{f.Workspace}/decisions?status=effective&limit=1");
        ledger.EnsureSuccessStatusCode();
        Assert.Equal("no-store", ledger.Headers.CacheControl!.ToString());
        Assert.Equal(decision.Id, Assert.Single((await ledger.Content.ReadFromJsonAsync<ReviewPage<DecisionLedgerItem>>())!.Items).Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{path}/outcomes/{decisionDraft.Id}/confirm", replacement)).StatusCode);
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf"); client.DefaultRequestHeaders.Add("X-CSRF-Token", csrf.GetProperty("token").GetString());
        Assert.Equal(canReview ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"{path}/outcomes/{decisionDraft.Id}/confirm", replacement)).StatusCode);
        using var manual = await client.PostAsJsonAsync($"{path}/outcomes", new ManualDraft(f.Source, 2, "Task", content, "Manual API addition")); Assert.Equal(canWrite ? HttpStatusCode.Created : HttpStatusCode.Forbidden, manual.StatusCode);
        using var correction = await client.PostAsJsonAsync($"{path}/outcomes/{draft.Id}/revisions", new CorrectDraft(1, draft.RevisionId, content with { Title = "API correction" }, "Review change")); Assert.Equal(canWrite ? HttpStatusCode.OK : HttpStatusCode.Forbidden, correction.StatusCode);
        var current = canWrite ? (await correction.Content.ReadFromJsonAsync<ReviewResult>())! : draft;
        using var confirm = await client.PostAsJsonAsync($"{path}/outcomes/{draft.Id}/confirm", new ConfirmDraft(current.Version, current.RevisionId, f.Source)); Assert.Equal(canReview ? HttpStatusCode.OK : HttpStatusCode.Forbidden, confirm.StatusCode);
        using var rejection = await client.PostAsJsonAsync($"{path}/outcomes/{reject.Id}/reject", new RejectDraft(1, reject.RevisionId, "Rejected via API")); Assert.Equal(canReview ? HttpStatusCode.OK : HttpStatusCode.Forbidden, rejection.StatusCode);
        using var list = await client.GetAsync($"{path}/outcomes?origin=Manual&transcriptRevisionId={f.Source}&limit=1"); list.EnsureSuccessStatusCode(); Assert.True((await list.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("nextCursor", out _));
        using var revisions = await client.GetAsync($"{path}/outcomes/{draft.Id}/revisions?limit=1"); revisions.EnsureSuccessStatusCode();
        using var snapshot = await client.GetAsync($"{path}/outcomes/{draft.Id}/revisions/{draft.RevisionId}"); snapshot.EnsureSuccessStatusCode();
        using var segment = await client.GetAsync($"{path}/transcript-revisions/{f.Source}/segments/{content.Evidence[0].SegmentId}"); segment.EnsureSuccessStatusCode();
        var history = await client.GetFromJsonAsync<ReviewPage<ActivityView>>($"{path}/activity?outcomeId={draft.Id}&limit=1"); Assert.Single(history!.Items);
        var workspace = await client.GetFromJsonAsync<ActivityView[]>($"/api/workspaces/{f.Workspace}/activity"); Assert.NotEmpty(workspace!);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/workspaces/{Guid.NewGuid()}/meetings/{f.Meeting}/outcomes/{draft.Id}")).StatusCode);
        await f.Db(async db => { var member = await db.Members.SingleAsync(x => x.UserId == user); member.Status = MemberStatus.Inactive; await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{path}/outcomes/{draft.Id}")).StatusCode);
        await f.Db(async db => { var member = await db.Members.SingleAsync(x => x.UserId == user); member.Status = MemberStatus.Active; var account = await db.Users.SingleAsync(x => x.Id == user); account.DisabledAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"{path}/outcomes/{draft.Id}")).StatusCode);
    }
    [Fact]
    public async Task ReviewAccessActiveMemberSearchAndOwnerStateSupportRealPickersBeyondFirstPage()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        await f.Db(async db =>
        {
            for (var i = 1; i <= 55; i++)
            {
                var user = new AppUser { DisplayName = i == 55 ? "Name_% literal" : $"Picker {i:00}" };
                db.Users.Add(user); db.Members.Add(new WorkspaceMember { Id = Guid.Parse($"00000000-0000-0000-0000-{i:000000000000}"), WorkspaceId = f.Workspace, UserId = user.Id, Role = MemberRole.Member });
            }
            await db.SaveChangesAsync();
        });
        var access = await Read(f, r => r.AccessAsync(f.User, f.Workspace, default)); Assert.True(access.CanWrite); Assert.True(access.CanReview); Assert.Equal("Owner", access.Role);
        var first = await Read(f, r => r.MembersAsync(f.User, f.Workspace, null, null, default)); Assert.Equal(50, first.Items.Count); Assert.NotNull(first.NextCursor);
        var next = await Read(f, r => r.MembersAsync(f.User, f.Workspace, null, first.NextCursor, default)); Assert.Contains(next.Items, m => m.DisplayName == "Name_% literal");
        var search = await Read(f, r => r.MembersAsync(f.User, f.Workspace, "Name_%", null, default)); Assert.Single(search.Items); Assert.Equal("Name_% literal", search.Items[0].DisplayName);
        await f.RequestAsync(); await f.Tick(); var run = await f.ReadDb(db => db.AnalysisRuns.Select(x => x.Id).SingleAsync());
        var missing = await Read(f, r => r.ListAsync(f.User, f.Workspace, f.Meeting, new(AnalysisRunId: run, OwnerState: "Missing"), default)); Assert.Single(missing.Items);
        var assigned = await Read(f, r => r.ListAsync(f.User, f.Workspace, f.Meeting, new(AnalysisRunId: run, OwnerState: "Set"), default)); Assert.Empty(assigned.Items);
        await f.Db(async db => { var actor = await db.Members.SingleAsync(x => x.UserId == f.User); actor.Role = MemberRole.Viewer; await db.SaveChangesAsync(); });
        access = await Read(f, r => r.AccessAsync(f.User, f.Workspace, default)); Assert.False(access.CanWrite); Assert.False(access.CanReview);
        Assert.Equal(404, (await Assert.ThrowsAsync<ReviewException>(() => Read(f, r => r.MembersAsync(f.User, Guid.NewGuid(), null, null, default)))).Status);
    }
    [Fact]
    public async Task ArchivedWorkspaceOrMeetingBlocksMutationsButKeepsHistory()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var content = await Content(f, await Owner(f)); var draft = await Create(f, content);
        await f.Db(async db => { var space = await db.Workspaces.SingleAsync(); space.ArchivedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); });
        Assert.Equal(409, (await Assert.ThrowsAsync<ReviewException>(() => Confirm(f, draft))).Status); Assert.False((await Detail(f, draft.Id)).PermittedActions.Confirm);
        await f.Db(async db => { var space = await db.Workspaces.SingleAsync(); space.ArchivedAt = null; await db.SaveChangesAsync(); });
        await f.WithServices(sp => sp.GetRequiredService<IIntakeService>().ArchiveAsync(f.User, f.Workspace, f.Meeting, 2, default));
        Assert.Equal(409, (await Assert.ThrowsAsync<ReviewException>(() => Reject(f, draft))).Status); Assert.Equal("Draft", (await Detail(f, draft.Id)).ReviewStatus);
    }
}
