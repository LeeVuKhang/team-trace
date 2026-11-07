using Microsoft.EntityFrameworkCore;
using TeamTrace.Domain.Analysis;
using TeamTrace.Domain.Handoff;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;

namespace TeamTrace.Infrastructure.Persistence;

internal static class HandoffMapping
{
    public static void Configure(ModelBuilder m)
    {
        var connection = m.Entity<IntegrationConnection>();
        connection.ToTable("integration_connection", t =>
        {
            t.HasCheckConstraint("connection_version", "version > 0");
            t.HasCheckConstraint("connection_provider", "provider = 'jira-cloud'");
        });
        connection.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        connection.HasIndex(x => new { x.WorkspaceId, x.TargetReference }).IsUnique();
        connection.Property(x => x.TargetReference).HasMaxLength(100);
        connection.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
        connection.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId);
        var handoff = m.Entity<TaskHandoff>();
        handoff.ToTable("task_handoff", t =>
        {
            t.HasCheckConstraint("handoff_status", "status IN ('Pending','Sending','Succeeded','Failed','Unknown')");
            t.HasCheckConstraint("handoff_positive", "version > 0 AND attempt_count >= 0");
            t.HasCheckConstraint("handoff_lease", "(status = 'Sending') = (lease_token IS NOT NULL AND lease_until IS NOT NULL)");
            t.HasCheckConstraint("handoff_success", "status <> 'Succeeded' OR (external_id IS NOT NULL AND length(trim(external_id)) > 0 AND external_url IS NOT NULL AND completed_at IS NOT NULL)");
        });
        handoff.Property(x => x.Status).HasConversion<string>();
        handoff.Property(x => x.Payload).HasColumnType("jsonb");
        handoff.Property(x => x.IdempotencyKey).HasMaxLength(128);
        handoff.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        handoff.HasAlternateKey(x => new { x.WorkspaceId, x.MeetingId, x.OutcomeId, x.OutcomeRevisionId, x.Id });
        handoff.HasAlternateKey(x => new { x.WorkspaceId, x.MeetingId, x.OutcomeId, x.OutcomeRevisionId, x.ConnectionId, x.Id });
        handoff.HasIndex(x => new { x.WorkspaceId, x.IdempotencyKey }).IsUnique();
        handoff.HasIndex(x => new { x.OutcomeId, x.ConnectionId }).IsUnique();
        handoff.HasIndex(x => x.LeaseUntil).HasFilter("status = 'Sending'");
        handoff.HasOne<IntegrationConnection>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ConnectionId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id });
        handoff.HasOne<OutcomeRevision>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.OutcomeId, x.OutcomeRevisionId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.OutcomeId, x.Id });
        handoff.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RequestedByUserId);
        m.Entity<OutboxMessage>().HasOne<TaskHandoff>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.TaskHandoffId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id });
        var activity = m.Entity<ActivityEvent>();
        activity.HasOne<IntegrationConnection>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ConnectionId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id });
        activity.HasOne<TaskHandoff>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.OutcomeId, x.OutcomeRevisionId, x.ConnectionId, x.TaskHandoffId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.OutcomeId, x.OutcomeRevisionId, x.ConnectionId, x.Id });
        activity.ToTable("activity_event", t => t.HasCheckConstraint("activity_handoff", "(task_handoff_id IS NULL OR (connection_id IS NOT NULL AND outcome_id IS NOT NULL AND outcome_revision_id IS NOT NULL AND meeting_id IS NOT NULL)) AND (action NOT LIKE 'Handoff%' OR task_handoff_id IS NOT NULL) AND (action NOT LIKE 'Connection%' OR connection_id IS NOT NULL)"));
        activity.ToTable("activity_event", t => t.HasCheckConstraint("activity_handoff_actor", "action NOT IN ('ConnectionCreated','ConnectionEnabled','ConnectionDisabled','HandoffRequested','HandoffRetryRequested','HandoffReconciled','HandoffReconciliationUnresolved') OR actor_kind = 'Human'"));
        activity.ToTable("activity_event", t => t.HasCheckConstraint("activity_handoff_reason", "action <> 'HandoffRetryRequested' OR (reason IS NOT NULL AND length(trim(reason)) > 0 AND length(reason) <= 1000)"));
    }
}
