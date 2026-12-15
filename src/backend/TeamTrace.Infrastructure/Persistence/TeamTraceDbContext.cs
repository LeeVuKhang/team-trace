using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Analysis;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Infrastructure.MicrosoftGraph;

namespace TeamTrace.Infrastructure.Persistence;

public sealed class TeamTraceDbContext(DbContextOptions<TeamTraceDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<ExternalIdentity> Identities => Set<ExternalIdentity>();
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<WorkspaceMember> Members => Set<WorkspaceMember>();
    public DbSet<Meeting> Meetings => Set<Meeting>();
    public DbSet<TranscriptRevision> Revisions => Set<TranscriptRevision>();
    public DbSet<TranscriptSegment> Segments => Set<TranscriptSegment>();
    public DbSet<ActivityEvent> Activities => Set<ActivityEvent>();
    public DbSet<AnalysisRun> AnalysisRuns => Set<AnalysisRun>();
    public DbSet<Outcome> Outcomes => Set<Outcome>();
    public DbSet<OutcomeRevision> OutcomeRevisions => Set<OutcomeRevision>();
    public DbSet<OutcomeEvidence> Evidence => Set<OutcomeEvidence>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<TeamTrace.Domain.Handoff.IntegrationConnection> Connections => Set<TeamTrace.Domain.Handoff.IntegrationConnection>();
    public DbSet<TeamTrace.Domain.Handoff.TaskHandoff> Handoffs => Set<TeamTrace.Domain.Handoff.TaskHandoff>();
    public DbSet<MicrosoftExportOperation> MicrosoftExports => Set<MicrosoftExportOperation>();
    public DbSet<MicrosoftConnection> MicrosoftConnections => Set<MicrosoftConnection>();
    public DbSet<OutlookCalendarSync> OutlookCalendarSyncs => Set<OutlookCalendarSync>();
    public DbSet<WorkspaceInvitation> Invitations => Set<WorkspaceInvitation>();
    public DbSet<TeamTrace.Infrastructure.Notifications.NotificationState> NotificationStates => Set<TeamTrace.Infrastructure.Notifications.NotificationState>();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>().ToTable("app_user").HasKey(x => x.Id);
        modelBuilder.Entity<ExternalIdentity>().ToTable("external_identity").HasIndex(x => new { x.Issuer, x.Subject }).IsUnique();
        modelBuilder.Entity<ExternalIdentity>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId);
        modelBuilder.Entity<Workspace>().ToTable("workspace", t => t.HasCheckConstraint("workspace_version", "version > 0")).HasAlternateKey(x => new { x.Id });
        modelBuilder.Entity<Workspace>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId);
        modelBuilder.Entity<WorkspaceMember>().ToTable("workspace_member", t => { t.HasCheckConstraint("member_version", "version > 0"); t.HasCheckConstraint("member_role", "role IN ('Owner','Manager','Member','Viewer')"); t.HasCheckConstraint("member_status", "status IN ('Active','Inactive')"); });
        modelBuilder.Entity<WorkspaceMember>().HasIndex(x => new { x.WorkspaceId, x.UserId }).IsUnique();
        modelBuilder.Entity<WorkspaceMember>().HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        modelBuilder.Entity<WorkspaceMember>().HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
        modelBuilder.Entity<WorkspaceMember>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId);
        modelBuilder.Entity<WorkspaceMember>().Property(x => x.Role).HasConversion<string>();
        modelBuilder.Entity<WorkspaceMember>().Property(x => x.Status).HasConversion<string>();
        modelBuilder.Entity<Meeting>().ToTable("meeting", t => t.HasCheckConstraint("meeting_version", "version > 0")).HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        modelBuilder.Entity<Meeting>().HasIndex(x => new { x.WorkspaceId, x.OutlookSourceKey }).IsUnique();
        modelBuilder.Entity<Meeting>().HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
        modelBuilder.Entity<Meeting>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId);
        modelBuilder.Entity<TranscriptRevision>().ToTable("transcript_revision", t => t.HasCheckConstraint("revision_positive", "revision_no > 0"));
        modelBuilder.Entity<TranscriptRevision>().HasAlternateKey(x => new { x.WorkspaceId, x.MeetingId, x.Id });
        modelBuilder.Entity<TranscriptRevision>().HasIndex(x => new { x.MeetingId, x.RevisionNo }).IsUnique();
        modelBuilder.Entity<TranscriptRevision>().HasOne<Meeting>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id });
        modelBuilder.Entity<TranscriptRevision>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId);
        modelBuilder.Entity<TranscriptSegment>().ToTable("transcript_segment", t => t.HasCheckConstraint("segment_valid", "sequence_no > 0 AND start_ms >= 0 AND end_ms > start_ms"));
        modelBuilder.Entity<TranscriptSegment>().HasIndex(x => new { x.TranscriptRevisionId, x.SequenceNo }).IsUnique();
        modelBuilder.Entity<TranscriptSegment>().HasOne<TranscriptRevision>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.Id });
        modelBuilder.Entity<ActivityEvent>().ToTable("activity_event");
        modelBuilder.Entity<ActivityEvent>().HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
        modelBuilder.Entity<ActivityEvent>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId);
        modelBuilder.Entity<ActivityEvent>().HasOne<Meeting>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id });
        modelBuilder.Entity<ActivityEvent>().HasOne<WorkspaceMember>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MemberId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id });
        modelBuilder.Entity<ActivityEvent>().HasOne<TranscriptRevision>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.Id });
        modelBuilder.Entity<ActivityEvent>().HasIndex(x => new { x.WorkspaceId, x.OccurredAt, x.Id });
        modelBuilder.Entity<MicrosoftConnection>().ToTable("microsoft_connection").HasKey(x => x.UserId);
        modelBuilder.Entity<MicrosoftConnection>().HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId);
        var export = modelBuilder.Entity<MicrosoftExportOperation>();
        export.ToTable("microsoft_export_operation", t =>
        {
            t.HasCheckConstraint("microsoft_export_kind", "kind IN ('draft','event')");
            t.HasCheckConstraint("microsoft_export_status", "status IN ('pending','unknown','rejected','saved')");
        });
        export.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId);
        export.HasOne<Meeting>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id });
        var calendar = modelBuilder.Entity<OutlookCalendarSync>();
        calendar.ToTable("outlook_calendar_sync", t =>
        {
            t.HasCheckConstraint("outlook_calendar_sync_kind", "item_kind IN ('task','meeting') AND (item_kind <> 'meeting' OR item_id = meeting_id)");
            t.HasCheckConstraint("outlook_calendar_sync_status", "status IN ('pending','processing','synced','failed','skipped') AND attempts >= 0");
            t.HasCheckConstraint("outlook_calendar_sync_lease", "(status = 'processing') = (lease_until IS NOT NULL)");
        });
        calendar.Property(x => x.ItemKind).HasMaxLength(16);
        calendar.Property(x => x.Status).HasMaxLength(16);
        calendar.Property(x => x.Code).HasMaxLength(80);
        calendar.Property(x => x.WebLink).HasMaxLength(2048);
        calendar.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId);
        calendar.HasOne<Meeting>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id });
        calendar.HasIndex(x => new { x.UserId, x.ItemKind, x.ItemId }).IsUnique();
        calendar.HasIndex(x => new { x.Status, x.AvailableAt });
        calendar.HasIndex(x => new { x.WorkspaceId, x.UserId });
        var invitation = modelBuilder.Entity<WorkspaceInvitation>();
        invitation.ToTable("workspace_invitation", t =>
        {
            t.HasCheckConstraint("invitation_version", "version > 0");
            t.HasCheckConstraint("invitation_role", "role IN ('Manager','Member','Viewer')");
            t.HasCheckConstraint("invitation_status", "status IN ('Pending','Accepted','Revoked') AND ((status = 'Pending') = (closed_at IS NULL)) AND ((status = 'Accepted') = (accepted_by_user_id IS NOT NULL))");
        });
        invitation.Property(x => x.Email).HasMaxLength(WorkspaceInvitation.MaxEmailLength);
        invitation.Property(x => x.TokenHash).HasMaxLength(64);
        invitation.Property(x => x.Role).HasConversion<string>().HasMaxLength(16);
        invitation.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
        invitation.HasIndex(x => x.TokenHash).IsUnique();
        invitation.HasIndex(x => new { x.WorkspaceId, x.Status, x.CreatedAt });
        invitation.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
        invitation.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId);
        invitation.HasOne<AppUser>().WithMany().HasForeignKey(x => x.AcceptedByUserId);
        var notification = modelBuilder.Entity<TeamTrace.Infrastructure.Notifications.NotificationState>();
        notification.ToTable("notification_state").HasKey(x => x.UserId);
        notification.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId);
        AnalysisMapping.Configure(modelBuilder);
        HandoffMapping.Configure(modelBuilder);
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties()) property.SetColumnName(System.Text.RegularExpressions.Regex.Replace(property.Name, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant());
            var version = entity.FindProperty("Version");
            if (version is not null) { version.IsConcurrencyToken = true; }
            foreach (var fk in entity.GetForeignKeys()) fk.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }
}

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<TeamTraceDbContext>
{
    public TeamTraceDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<TeamTraceDbContext>().UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__Database") ?? throw new InvalidOperationException("Set ConnectionStrings__Database for migration tooling.")).Options);
}
