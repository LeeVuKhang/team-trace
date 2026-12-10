using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TeamTrace.Application.Intake;
using TeamTrace.Application.Review;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Domain.Review;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.Review;

public sealed class ReviewReads(TeamTraceDbContext db, IWorkspaceAuthorization authorization) : IReviewReads
{
    public async Task<ReviewAccess> AccessAsync(Guid user, Guid workspace, CancellationToken ct)
    {
        var member = await ReviewStore.AuthorizeAsync(authorization, user, workspace, false, ct);
        var archived = await db.Workspaces.Where(x => x.Id == workspace).Select(x => x.ArchivedAt).SingleAsync(ct);
        return new(member.Role.ToString(), archived is null && member.Role != MemberRole.Viewer,
            archived is null && member.Role is MemberRole.Owner or MemberRole.Manager, archived);
    }
    public async Task<InboxPage> InboxAsync(Guid user, Guid workspace, int page, CancellationToken ct)
    {
        var access = await AccessAsync(user, workspace, ct);
        if (page is < 0 or > 10000) throw new ReviewException(422, "InvalidPage");
        if (access.ArchivedAt.HasValue) return new(0, [], false);

        const int pageSize = 25;
        var drafts = db.Outcomes.AsNoTracking().Where(o => o.WorkspaceId == workspace
            && o.ReviewStatus == ReviewStatus.Draft && o.TranscriptRevisionId == db.Revisions
                .Where(r => r.WorkspaceId == workspace && r.MeetingId == o.MeetingId)
                .OrderByDescending(r => r.RevisionNo).Select(r => (Guid?)r.Id).FirstOrDefault());
        var meetings = db.Meetings.AsNoTracking().Where(m => m.WorkspaceId == workspace && m.ArchivedAt == null
            && drafts.Any(o => o.MeetingId == m.Id));
        var total = await meetings.CountAsync(ct);
        var rows = await meetings.OrderBy(m => m.HeldAt ?? m.CreatedAt).ThenBy(m => m.Id)
            .Skip(page * pageSize).Take(pageSize + 1)
            .Select(m => new InboxMeeting(m.Id, m.Title, m.HeldAt ?? m.CreatedAt,
                drafts.Count(o => o.MeetingId == m.Id),
                drafts.Where(o => o.MeetingId == m.Id).OrderBy(o => o.Id).Select(o => o.Id).First()))
            .ToListAsync(ct);
        return new(total, rows.Take(pageSize).ToArray(), rows.Count > pageSize);
    }

    public async Task<ReviewPage<MemberView>> MembersAsync(Guid user, Guid workspace, string? search, string? cursor, CancellationToken ct)
    {
        await ReviewStore.AuthorizeAsync(authorization, user, workspace, false, ct);
        if (search?.Length > 200) throw new ReviewException(422, "InvalidSearch");
        var query = db.Members.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.Status == MemberStatus.Active)
            .Join(db.Users.Where(x => x.DisabledAt == null), m => m.UserId, u => u.Id, (m, u) => new { Member = m, User = u });
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = SearchPattern.ContainsLiteral(search);
            query = query.Where(x => (x.User.DisplayName != null && EF.Functions.ILike(x.User.DisplayName, pattern, "\\")) || x.User.Id.ToString() == search);
        }
        if (cursor is not null) { var id = CursorId(cursor); query = query.Where(x => x.Member.Id.CompareTo(id) > 0); }
        var rows = await query.OrderBy(x => x.Member.Id).Take(51).Select(x => new MemberView(x.Member.Id, x.User.Id, x.User.DisplayName, x.Member.Status.ToString(), true)).ToListAsync(ct);
        return new(rows.Take(50).ToArray(), rows.Count > 50 ? Encode(rows[49].Id.ToString()) : null);
    }
    private IQueryable<Outcome> ConfirmedDecisions(Guid workspace) => db.Outcomes.AsNoTracking()
        .Where(x => x.WorkspaceId == workspace && x.Kind == OutcomeKind.Decision && x.ReviewStatus == ReviewStatus.Confirmed);

    public async Task<ReviewPage<DecisionLedgerItem>> DecisionsAsync(Guid user, Guid workspace, DecisionFilter filter, CancellationToken ct)
    {
        await ReviewStore.AuthorizeAsync(authorization, user, workspace, false, ct);
        Limit(filter.Limit);
        if (filter.Status is not ("effective" or "superseded" or "all"))
            throw new ReviewException(422, "InvalidDecisionFilter");
        if (filter.Search?.Length > 200) throw new ReviewException(422, "InvalidSearch");
        var pattern = string.IsNullOrWhiteSpace(filter.Search) ? null : SearchPattern.ContainsLiteral(filter.Search);
        if (filter.MeetingId.HasValue && !await db.Meetings.AnyAsync(x => x.WorkspaceId == workspace && x.Id == filter.MeetingId, ct))
            throw new ReviewException(404, "MeetingUnavailable");

        var confirmed = ConfirmedDecisions(workspace);
        var outcomes = confirmed.Where(x => filter.MeetingId == null || x.MeetingId == filter.MeetingId);
        if (filter.Cursor is not null)
        {
            var id = CursorId(filter.Cursor);
            outcomes = outcomes.Where(x => x.Id.CompareTo(id) > 0);
        }

        var query = from outcome in outcomes
                    join successor in confirmed on (Guid?)outcome.Id equals successor.SupersedesOutcomeId into replacements
                    from replacement in replacements.DefaultIfEmpty()
                    where filter.Status == "all" || (filter.Status == "effective" ? replacement == null : replacement != null)
                    join meeting in db.Meetings on new { outcome.WorkspaceId, Id = outcome.MeetingId } equals new { meeting.WorkspaceId, meeting.Id }
                    orderby outcome.Id
                    let revision = db.OutcomeRevisions.Where(x => x.OutcomeId == outcome.Id).OrderByDescending(x => x.RevisionNo).First()
                    where pattern == null || EF.Functions.ILike(revision.Title, pattern, "\\") || EF.Functions.ILike(meeting.Title, pattern, "\\")
                    let review = db.Activities.Where(x => x.WorkspaceId == workspace && x.OutcomeId == outcome.Id && x.Action == "OutcomeConfirmed").FirstOrDefault()
                    select new DecisionLedgerItem(outcome.Id, meeting.Id, meeting.Title, outcome.Version, outcome.TranscriptRevisionId,
                        outcome.TranscriptRevisionId != db.Revisions.Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting.Id)
                            .OrderByDescending(x => x.RevisionNo).Select(x => (Guid?)x.Id).FirstOrDefault(),
                        revision.Id, revision.RevisionNo, revision.Title, (DateTimeOffset?)review!.OccurredAt, review!.ActorUserId,
                        db.Users.Where(x => x.Id == review!.ActorUserId).Select(x => x.DisplayName).FirstOrDefault(),
                        confirmed.Where(x => x.Id == outcome.SupersedesOutcomeId).Select(x => new DecisionLink(x.Id, x.MeetingId)).FirstOrDefault(),
                        replacement == null ? null : new DecisionLink(replacement.Id, replacement.MeetingId));
        var rows = await query.Take(filter.Limit + 1).ToListAsync(ct);
        return new(rows.Take(filter.Limit).ToArray(), rows.Count > filter.Limit ? Encode(rows[filter.Limit - 1].Id.ToString()) : null);
    }

    private const string DuplicateCriterion = "Same meeting, Confirmed Task, latest title: PostgreSQL whitespace collapsed and case folded; warning only, not semantic deduplication.";
    private async Task<(WorkspaceMember Member, Meeting Meeting, Guid? Source, bool Archived)> Scope(Guid user, Guid workspace, Guid meeting, CancellationToken ct)
    {
        var member = await ReviewStore.AuthorizeAsync(authorization, user, workspace, false, ct);
        var row = await db.Meetings.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == meeting, ct) ?? throw new ReviewException(404, "MeetingUnavailable");
        var source = await db.Revisions.Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting).OrderByDescending(x => x.RevisionNo).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        var archived = row.ArchivedAt is not null || await db.Workspaces.AnyAsync(x => x.Id == workspace && x.ArchivedAt != null, ct);
        return (member, row, source, archived);
    }
    private async Task<Outcome> FindOutcome(Guid workspace, Guid meeting, Guid id, CancellationToken ct) => await db.Outcomes.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.Id == id, ct) ?? throw new ReviewException(404, "OutcomeUnavailable");
    public async Task<OutcomeView> GetAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, CancellationToken ct)
    {
        var scope = await Scope(user, workspace, meeting, ct); var pair = await db.Outcomes.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.Id == outcome)
            .Select(x => new { Outcome = x, Revision = db.OutcomeRevisions.Where(r => r.OutcomeId == x.Id).OrderByDescending(r => r.RevisionNo).First() }).SingleOrDefaultAsync(ct) ?? throw new ReviewException(404, "OutcomeUnavailable");
        var view = await View(pair.Outcome, pair.Revision, scope.Member, scope.Source, scope.Archived, ct);
        if (pair.Outcome.Kind == OutcomeKind.Task && pair.Outcome.ReviewStatus == ReviewStatus.Draft)
        {
            var hints = await NormalizeDraftAsync(workspace, scope.Meeting, view.LatestRevision, ct);
            return view with { LatestRevision = view.LatestRevision with { NormalizedHints = hints } };
        }
        if (pair.Outcome.Kind != OutcomeKind.Decision || pair.Outcome.ReviewStatus != ReviewStatus.Confirmed) return view;

        var links = await ConfirmedDecisions(workspace)
            .Where(x => x.Id == pair.Outcome.SupersedesOutcomeId || x.SupersedesOutcomeId == outcome)
            .Select(x => new { Link = new DecisionLink(x.Id, x.MeetingId), x.SupersedesOutcomeId }).ToListAsync(ct);
        return view with
        {
            Supersedes = links.SingleOrDefault(x => x.Link.OutcomeId == pair.Outcome.SupersedesOutcomeId)?.Link,
            SupersededBy = links.SingleOrDefault(x => x.SupersedesOutcomeId == outcome)?.Link
        };
    }
    private async Task<NormalizedDraftHints?> NormalizeDraftAsync(Guid workspace, Meeting meeting, RevisionView revision, CancellationToken ct)
    {
        var dueDate = !revision.DueDate.HasValue && !string.IsNullOrWhiteSpace(revision.ProposedDueText) &&
            revision.Evidence.Any(e => e.Purpose == "DueDate")
            ? DraftNormalization.ResolveDate(revision.ProposedDueText, meeting.HeldAt, meeting.TimeZone) : null;

        MemberView? owner = null;
        if (!revision.OwnerMemberId.HasValue && !string.IsNullOrWhiteSpace(revision.ProposedOwnerText)
            && revision.Evidence.Any(e => e.Purpose == "Owner"))
        {
            var key = DraftNormalization.NameKey(revision.ProposedOwnerText);
            var members = db.Members.AsNoTracking().Where(m => m.WorkspaceId == workspace && m.Status == MemberStatus.Active)
                .Join(db.Users.AsNoTracking().Where(u => u.DisabledAt == null && u.DisplayName != null), m => m.UserId, u => u.Id,
                    (m, u) => new MemberView(m.Id, u.Id, u.DisplayName, "Active", true));
            await foreach (var member in members.AsAsyncEnumerable().WithCancellation(ct))
            {
                if (!string.Equals(DraftNormalization.NameKey(member.DisplayName!), key, StringComparison.OrdinalIgnoreCase)) continue;
                if (owner is not null)
                {
                    owner = null;
                    break;
                }
                owner = member;
            }
        }
        return owner is null && dueDate is null ? null : new(owner, dueDate);
    }

    public async Task<ReviewPage<OutcomeView>> ListAsync(Guid user, Guid workspace, Guid meeting, OutcomeFilter filter, CancellationToken ct)
    {
        var scope = await Scope(user, workspace, meeting, ct); Limit(filter.Limit);
        var manual = filter.Origin == "Manual" && filter.TranscriptRevisionId.HasValue && !filter.AnalysisRunId.HasValue;
        var run = filter.AnalysisRunId.HasValue && filter.Origin is null && !filter.TranscriptRevisionId.HasValue;
        if (!manual && !run) throw new ReviewException(422, "RunOrManualSourceRequired");
        if (run && !await db.AnalysisRuns.AnyAsync(x => x.Id == filter.AnalysisRunId && x.WorkspaceId == workspace && x.MeetingId == meeting, ct)) throw new ReviewException(404, "RunUnavailable");
        if (manual && !await db.Revisions.AnyAsync(x => x.Id == filter.TranscriptRevisionId && x.WorkspaceId == workspace && x.MeetingId == meeting, ct)) throw new ReviewException(404, "SourceUnavailable");
        OutcomeKind? kind = filter.Kind is null ? null : OutcomeReviewService.Parse<OutcomeKind>(filter.Kind);
        ReviewStatus? status = filter.ReviewStatus is null ? null : OutcomeReviewService.Parse<ReviewStatus>(filter.ReviewStatus);
        if (filter.OwnerState is not ("Any" or "Missing" or "Set")) throw new ReviewException(422, "InvalidOwnerFilter");
        if (filter.DueState is not ("Any" or "Missing" or "Set") || (filter.DueState == "Missing" && (filter.DueFrom.HasValue || filter.DueTo.HasValue)) || filter.DueFrom > filter.DueTo) throw new ReviewException(422, "InvalidDueFilter");
        if (filter.OwnerMemberId.HasValue && !await db.Members.AnyAsync(x => x.Id == filter.OwnerMemberId && x.WorkspaceId == workspace, ct)) throw new ReviewException(404, "MemberUnavailable");
        var rows = db.Outcomes.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting
            && (run ? x.AnalysisRunId == filter.AnalysisRunId : x.Origin == OutcomeOrigin.Manual && x.TranscriptRevisionId == filter.TranscriptRevisionId)
            && (kind == null || x.Kind == kind) && (status == null || x.ReviewStatus == status));
        if (filter.Cursor is not null) { var id = CursorId(filter.Cursor); rows = rows.Where(x => x.Id.CompareTo(id) > 0); }
        var latest = rows.Select(x => new { Outcome = x, Revision = db.OutcomeRevisions.Where(r => r.OutcomeId == x.Id).OrderByDescending(r => r.RevisionNo).First() });
        latest = latest.Where(x => (filter.OwnerState != "Missing" || x.Revision.OwnerMemberId == null) && (filter.OwnerState != "Set" || x.Revision.OwnerMemberId != null) && (filter.OwnerMemberId == null || x.Revision.OwnerMemberId == filter.OwnerMemberId)
            && (filter.DueFrom == null || x.Revision.DueDate >= filter.DueFrom) && (filter.DueTo == null || x.Revision.DueDate <= filter.DueTo)
            && (filter.DueState != "Missing" || x.Revision.DueDate == null) && (filter.DueState != "Set" || x.Revision.DueDate != null));
        var items = await latest.OrderBy(x => x.Outcome.Id).Take(filter.Limit + 1).ToListAsync(ct); var views = new List<OutcomeView>();
        foreach (var item in items.Take(filter.Limit)) views.Add(await View(item.Outcome, item.Revision, scope.Member, scope.Source, scope.Archived, ct));
        return new(views, items.Count > filter.Limit ? Encode(items[filter.Limit - 1].Outcome.Id.ToString()) : null);
    }
    private async Task<OutcomeView> View(Outcome outcome, OutcomeRevision revision, WorkspaceMember member, Guid? source, bool archived, CancellationToken ct)
    {
        var snapshot = await RevisionView(revision, ct); var outdated = outcome.TranscriptRevisionId != source;
        var draft = outcome.ReviewStatus == ReviewStatus.Draft && !archived;
        var writer = draft && member.Role != MemberRole.Viewer;
        var reviewer = draft && member.Role is MemberRole.Owner or MemberRole.Manager;
        var confirm = reviewer && !outdated && snapshot.Evidence.Any(x => x.Purpose == "Content") && (outcome.Kind != OutcomeKind.Task || snapshot.Owner is { Status: "Active", UserActive: true });
        var duplicates = new List<Guid>();
        if (outcome.Kind == OutcomeKind.Task)
        {
            // Compare both operands in PostgreSQL so collation/case folding is consistent.
            duplicates = await db.Database.SqlQuery<Guid>($"SELECT o.id AS \"Value\" FROM outcome o JOIN LATERAL (SELECT title FROM outcome_revision r WHERE r.outcome_id = o.id ORDER BY revision_no DESC LIMIT 1) r ON true WHERE o.workspace_id = {outcome.WorkspaceId} AND o.meeting_id = {outcome.MeetingId} AND o.id <> {outcome.Id} AND o.kind = 'Task' AND o.review_status = 'Confirmed' AND lower(btrim(regexp_replace(r.title, '[[:space:]]+', ' ', 'g'))) = lower(btrim(regexp_replace({revision.Title}, '[[:space:]]+', ' ', 'g'))) ORDER BY o.id LIMIT 51").ToListAsync(ct);
        }
        return new(outcome.Id, outcome.WorkspaceId, outcome.MeetingId, outcome.TranscriptRevisionId, outcome.AnalysisRunId, outcome.Origin.ToString(), outcome.Kind.ToString(), outcome.ReviewStatus.ToString(), outcome.Version, outdated, snapshot,
            new(writer, confirm, reviewer), duplicates.Take(50).ToArray(), DuplicateCriterion, duplicates.Count > 50);
    }
    private async Task<RevisionView> RevisionView(OutcomeRevision revision, CancellationToken ct)
    {
        MemberView? owner = null;
        if (revision.OwnerMemberId.HasValue) owner = await db.Members.AsNoTracking().Where(x => x.WorkspaceId == revision.WorkspaceId && x.Id == revision.OwnerMemberId)
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new MemberView(m.Id, u.Id, u.DisplayName, m.Status.ToString(), u.DisabledAt == null)).SingleAsync(ct);
        var evidence = await db.Evidence.AsNoTracking().Where(x => x.WorkspaceId == revision.WorkspaceId && x.MeetingId == revision.MeetingId && x.OutcomeRevisionId == revision.Id)
            .Join(db.Segments, e => e.SegmentId, s => s.Id, (e, s) => new { Segment = s, e.Purpose })
            .OrderBy(x => x.Segment.SequenceNo).ThenBy(x => x.Purpose)
            .Select(x => new EvidenceView(x.Segment.Id, x.Purpose.ToString(), x.Segment.SequenceNo, x.Segment.SpeakerLabel, x.Segment.StartMs, x.Segment.EndMs, x.Segment.Content)).ToListAsync(ct);
        return new(revision.Id, revision.RevisionNo, revision.TranscriptRevisionId, revision.Title, revision.Body, revision.ProposedOwnerText, revision.ProposedDueText, revision.OwnerMemberId, owner, revision.DueDate, revision.ActorUserId, revision.CreatedAt, evidence);
    }
    public async Task<ReviewPage<RevisionView>> RevisionsAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, string? cursor, int limit, CancellationToken ct)
    {
        await Scope(user, workspace, meeting, ct); await FindOutcome(workspace, meeting, outcome, ct); Limit(limit);
        var query = db.OutcomeRevisions.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.OutcomeId == outcome);
        if (cursor is not null)
        {
            if (!int.TryParse(Decode(cursor), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1) throw new ReviewException(422, "InvalidCursor");
            query = query.Where(x => x.RevisionNo < number);
        }
        var rows = await query.OrderByDescending(x => x.RevisionNo).Take(limit + 1).ToListAsync(ct); var views = new List<RevisionView>();
        foreach (var row in rows.Take(limit)) views.Add(await RevisionView(row, ct));
        return new(views, rows.Count > limit ? Encode(rows[limit - 1].RevisionNo.ToString(CultureInfo.InvariantCulture)) : null);
    }
    public async Task<RevisionView> RevisionAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, Guid revision, CancellationToken ct)
    {
        await Scope(user, workspace, meeting, ct); await FindOutcome(workspace, meeting, outcome, ct);
        var row = await db.OutcomeRevisions.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.OutcomeId == outcome && x.Id == revision, ct) ?? throw new ReviewException(404, "RevisionUnavailable");
        return await RevisionView(row, ct);
    }
    public async Task<SegmentView> SegmentAsync(Guid user, Guid workspace, Guid meeting, Guid source, Guid segment, CancellationToken ct)
    {
        await Scope(user, workspace, meeting, ct);
        return await db.Segments.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.TranscriptRevisionId == source && x.Id == segment)
            .Select(x => new SegmentView(x.Id, x.TranscriptRevisionId, x.SequenceNo, x.SpeakerLabel, x.StartMs, x.EndMs, x.Content)).SingleOrDefaultAsync(ct) ?? throw new ReviewException(404, "SegmentUnavailable");
    }
    public async Task<SegmentSearchPage> SearchSegmentsAsync(Guid user, Guid workspace, Guid meeting, Guid source, string? search, int page, CancellationToken ct)
    {
        await Scope(user, workspace, meeting, ct);
        if (page is < 0 or > 10000) throw new ReviewException(422, "InvalidPage");
        if (search?.Length > 200) throw new ReviewException(422, "InvalidSearch");
        if (!await db.Revisions.AnyAsync(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.Id == source, ct))
            throw new ReviewException(404, "RevisionUnavailable");

        var query = db.Segments.AsNoTracking()
            .Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.TranscriptRevisionId == source);
        var pageSize = 200;
        if (!string.IsNullOrWhiteSpace(search))
        {
            pageSize = 50;
            var pattern = SearchPattern.ContainsLiteral(search.Trim());
            query = query.Where(x => EF.Functions.ILike(x.Content, pattern, "\\") ||
                (x.SpeakerLabel != null && EF.Functions.ILike(x.SpeakerLabel, pattern, "\\")));
        }
        var items = await query.OrderBy(x => x.SequenceNo).Skip(page * pageSize).Take(pageSize + 1)
            .Select(x => new SegmentView(x.Id, x.TranscriptRevisionId, x.SequenceNo, x.SpeakerLabel, x.StartMs, x.EndMs, x.Content))
            .ToListAsync(ct);
        return new(items.Take(pageSize).ToArray(), items.Count > pageSize);
    }
    private IQueryable<ActivityEvent> Activities(Guid workspace, Guid? meeting) => db.Activities.AsNoTracking().Where(x => x.WorkspaceId == workspace && (meeting == null || x.MeetingId == meeting));
    private IQueryable<ActivityView> ProjectActivities(IQueryable<ActivityEvent> query, bool includeMeetingTitle = false) => query.Select(x => new ActivityView(x.Id, x.WorkspaceId, x.MeetingId, x.ActorKind, x.ActorUserId, db.Users.Where(u => u.Id == x.ActorUserId).Select(u => u.DisplayName).FirstOrDefault(), x.ActorRole,
            x.Action, x.MemberId, x.TranscriptRevisionId, x.AnalysisRunId, x.OutcomeId, x.OutcomeRevisionId, x.Reason, x.CorrelationId, x.OccurredAt, x.TaskHandoffId, x.ConnectionId,
            x.Action == "OutcomeConfirmed" ? db.Outcomes.Where(o => o.WorkspaceId == x.WorkspaceId && o.Id == x.OutcomeId)
                .Select(o => o.SupersedesOutcomeId).FirstOrDefault() : null,
            includeMeetingTitle && x.MeetingId != null
                ? db.Meetings.Where(m => m.WorkspaceId == x.WorkspaceId && m.Id == x.MeetingId).Select(m => m.Title).FirstOrDefault()
                : null));
    public async Task<ReviewPage<ActivityView>> ActivityAsync(Guid user, Guid workspace, Guid meeting, Guid? outcome, string? cursor, int limit, CancellationToken ct)
    {
        await Scope(user, workspace, meeting, ct); Limit(limit);
        if (outcome.HasValue) await FindOutcome(workspace, meeting, outcome.Value, ct);
        var query = Activities(workspace, meeting).Where(x => outcome == null || x.OutcomeId == outcome);
        if (cursor is not null)
        {
            var parts = Decode(cursor).Split('|');
            if (parts.Length != 2 || !DateTimeOffset.TryParseExact(parts[0], "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) || !Guid.TryParse(parts[1], out var id)) throw new ReviewException(422, "InvalidCursor");
            query = query.Where(x => x.OccurredAt < time || (x.OccurredAt == time && x.Id.CompareTo(id) < 0));
        }
        var rows = await ProjectActivities(query.OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id).Take(limit + 1)).ToListAsync(ct);
        var last = rows.Take(limit).LastOrDefault(); return new(rows.Take(limit).ToArray(), rows.Count > limit && last is not null ? Encode($"{last.OccurredAt:O}|{last.Id}") : null);
    }
    public async Task<IReadOnlyList<ActivityView>> LegacyActivityAsync(Guid user, Guid workspace, int page, CancellationToken ct, string? category = null)
    {
        await ReviewStore.AuthorizeAsync(authorization, user, workspace, false, ct);
        var events = Activities(workspace, null);
        events = category switch
        {
            "integrations" => events.Where(x => x.TaskHandoffId != null || x.ConnectionId != null),
            "review" => events.Where(x => x.TaskHandoffId == null && x.ConnectionId == null && x.OutcomeId != null),
            "meetings" => events.Where(x => x.TaskHandoffId == null && x.ConnectionId == null && x.OutcomeId == null && x.MeetingId != null),
            "workspace" => events.Where(x => x.TaskHandoffId == null && x.ConnectionId == null && x.OutcomeId == null && x.MeetingId == null),
            null or "all" => events,
            _ => throw new ReviewException(422, "InvalidActivityFilter")
        };
        return await ProjectActivities(events.OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id)
            .Skip(Math.Clamp(page, 0, 10000) * 50).Take(50), includeMeetingTitle: true).ToListAsync(ct);
    }
    private static void Limit(int limit) { if (limit is < 1 or > 100) throw new ReviewException(422, "InvalidLimit"); }
    private static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    private static string Decode(string value)
    {
        if (value.Length > 256) throw new ReviewException(422, "InvalidCursor");
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
        catch (FormatException) { throw new ReviewException(422, "InvalidCursor"); }
    }
    private static Guid CursorId(string value) => Guid.TryParse(Decode(value), out var id) ? id : throw new ReviewException(422, "InvalidCursor");
}
