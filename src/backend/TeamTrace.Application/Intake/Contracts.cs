using TeamTrace.Domain.Intake;

namespace TeamTrace.Application.Intake;

public sealed class IntakeException(int status, string message, string? code = null) : Exception(message)
{
    public int Status { get; } = status;
    public string? Code { get; } = code;
}
public sealed record CreateWorkspace(string? Name, Guid RequestId);
public sealed record CreateMeeting(string Title, DateTimeOffset? HeldAt, string TimeZone);
public sealed record ChangeMember(Guid UserId, MemberRole Role, MemberStatus Status, int? ExpectedVersion);
public sealed record TranscriptImportResult(Guid Id, int RevisionNo, int MeetingVersion, Guid? JobId = null, string? AnalysisErrorCode = null);
public sealed record ParsedCue(int SequenceNo, string? SpeakerLabel, long StartMs, long EndMs, string Content);
public sealed record MeetingListItem(Guid Id, Guid WorkspaceId, string Title, DateTimeOffset? HeldAt,
    string TimeZone, Guid CreatedByUserId, DateTimeOffset CreatedAt, DateTimeOffset? ArchivedAt, int Version, bool HasTranscript);
public interface IIntakeService
{
    bool Enabled { get; }
    Task<Guid> ResolveIdentityAsync(string provider, string issuer, string subject, string? name, string? email, CancellationToken ct);
    Task<bool> IsUserActiveAsync(Guid user, CancellationToken ct);
    Task<object> ReadAsync(Guid user, Guid? workspace, Guid? meeting, Guid? revision, string resource, int page, CancellationToken ct);
    Task<IReadOnlyList<MeetingListItem>> ListMeetingsAsync(Guid user, Guid workspace, int page, string? search, string? state, CancellationToken ct);
    Task<Guid> CreateWorkspaceAsync(Guid user, CreateWorkspace request, CancellationToken ct);
    Task<Guid> BootstrapAsync(Guid owner, string name, CancellationToken ct);
    Task<object> ChangeMemberAsync(Guid user, Guid workspace, Guid? member, ChangeMember request, CancellationToken ct);
    Task<object> CreateMeetingAsync(Guid user, Guid workspace, CreateMeeting request, CancellationToken ct);
    Task ArchiveAsync(Guid user, Guid workspace, Guid meeting, int version, CancellationToken ct);
    Task<TranscriptImportResult> ImportAsync(Guid user, Guid workspace, Guid meeting, int version, string source, string? reason, CancellationToken ct);
}

public interface IWorkspaceAuthorization
{
    Task<WorkspaceMember> AuthorizeAsync(Guid user, Guid workspace, bool write, bool owner, CancellationToken ct);
}
