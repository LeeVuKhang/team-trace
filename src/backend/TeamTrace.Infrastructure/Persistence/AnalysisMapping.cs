using Microsoft.EntityFrameworkCore;
using TeamTrace.Domain.Analysis;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;

namespace TeamTrace.Infrastructure.Persistence;

internal static class AnalysisMapping
{
    public static void Configure(ModelBuilder m)
    {
        var run = m.Entity<AnalysisRun>();
        run.ToTable("analysis_run", t =>
        {
            t.HasCheckConstraint("run_status", "status IN ('Queued','Running','Succeeded','Failed')");
            t.HasCheckConstraint("run_positive", "version > 0 AND attempt_count >= 0 AND expected_meeting_version > 0");
            t.HasCheckConstraint("run_counts", "(summary_count IS NULL OR summary_count >= 0) AND (task_count IS NULL OR task_count >= 0) AND (decision_count IS NULL OR decision_count >= 0)");
            t.HasCheckConstraint("run_lease", "(status = 'Running') = (lease_token IS NOT NULL AND lease_until IS NOT NULL)");
            t.HasCheckConstraint("run_complete", "status <> 'Succeeded' OR (summary_count IS NOT NULL AND task_count IS NOT NULL AND decision_count IS NOT NULL AND completed_at IS NOT NULL)");
        });
        run.Property(x => x.Status).HasConversion<string>();
        run.Property(x => x.ModelConfiguration).HasColumnType("jsonb");
        run.Property(x => x.RequestKey).HasMaxLength(128);
        run.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        run.HasAlternateKey(x => new { x.WorkspaceId, x.MeetingId, x.Id });
        run.HasAlternateKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.Id });
        run.HasIndex(x => new { x.WorkspaceId, x.RequestKey }).IsUnique();
        run.HasIndex(x => new { x.MeetingId, x.RequestedAt, x.Id });
        run.HasIndex(x => x.LeaseUntil).HasFilter("status = 'Running'");
        run.HasOne<TranscriptRevision>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.Id });
        run.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RequestedByUserId);
        var checkpoint = m.Entity<AnalysisCheckpoint>();
        checkpoint.ToTable("analysis_checkpoint", t => t.HasCheckConstraint("analysis_checkpoint_stage",
            "stage IN ('extract', 'reconcile') AND number > 0"));
        checkpoint.HasIndex(x => new { x.Stage, x.InputHash });
        checkpoint.HasKey(x => new { x.RunId, x.Stage, x.Number });
        checkpoint.Property(x => x.Stage).HasMaxLength(16);
        checkpoint.Property(x => x.InputHash).HasMaxLength(64);
        checkpoint.Property(x => x.Output).HasColumnType("text");
        checkpoint.HasOne<AnalysisRun>().WithMany().HasForeignKey(x => x.RunId);

        m.Entity<TranscriptSegment>().HasAlternateKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.Id });
        var outcome = m.Entity<Outcome>();
        outcome.ToTable("outcome", t =>
        {
            t.HasCheckConstraint("outcome_origin", "(origin = 'Ai' AND analysis_run_id IS NOT NULL) OR (origin = 'Manual' AND analysis_run_id IS NULL)");
            t.HasCheckConstraint("outcome_kind", "kind IN ('Summary','Task','Decision')");
            t.HasCheckConstraint("outcome_review", "review_status IN ('Draft','Confirmed','Rejected') AND version > 0");
            t.HasCheckConstraint("outcome_supersedes_decision", "supersedes_outcome_id IS NULL OR (supersedes_outcome_id <> id AND kind = 'Decision')");
        });
        outcome.Property(x => x.Origin).HasConversion<string>();
        outcome.Property(x => x.Kind).HasConversion<string>();
        outcome.Property(x => x.ReviewStatus).HasConversion<string>();
        outcome.HasAlternateKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.Id });
        outcome.HasOne<Outcome>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.SupersedesOutcomeId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        outcome.HasIndex(x => new { x.WorkspaceId, x.SupersedesOutcomeId }, "UX_outcome_confirmed_replacement")
            .IsUnique().HasFilter("review_status = 'Confirmed' AND supersedes_outcome_id IS NOT NULL");
        outcome.HasIndex(x => new { x.WorkspaceId, x.Kind, x.ReviewStatus, x.MeetingId, x.Id });
        outcome.HasOne<TranscriptRevision>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.Id });
        outcome.HasOne<AnalysisRun>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.AnalysisRunId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.Id });
        var revision = m.Entity<OutcomeRevision>();
        revision.ToTable("outcome_revision", t => t.HasCheckConstraint("outcome_revision_positive", "revision_no > 0 AND length(trim(title)) > 0 AND length(trim(body)) > 0"));
        revision.Property(x => x.Title).HasMaxLength(300); revision.Property(x => x.Body).HasMaxLength(20000);
        revision.Property(x => x.ProposedOwnerText).HasMaxLength(1000); revision.Property(x => x.ProposedDueText).HasMaxLength(1000);
        revision.HasAlternateKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.Id });
        revision.HasAlternateKey(x => new { x.WorkspaceId, x.MeetingId, x.OutcomeId, x.Id });
        revision.HasIndex(x => new { x.OutcomeId, x.RevisionNo }).IsUnique();
        revision.HasIndex(x => new { x.WorkspaceId, x.OwnerMemberId, x.DueDate }).HasFilter("owner_member_id IS NOT NULL");
        revision.HasOne<Outcome>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.OutcomeId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.Id });
        revision.HasOne<WorkspaceMember>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.OwnerMemberId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id });
        revision.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId);
        var evidence = m.Entity<OutcomeEvidence>();
        evidence.ToTable("outcome_evidence", t => t.HasCheckConstraint("evidence_purpose", "purpose IN ('Content','Owner','DueDate')"));
        evidence.HasKey(x => new { x.OutcomeRevisionId, x.SegmentId, x.Purpose });
        evidence.Property(x => x.Purpose).HasConversion<string>();
        evidence.HasOne<OutcomeRevision>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.OutcomeRevisionId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.Id });
        evidence.HasOne<TranscriptSegment>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.SegmentId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.TranscriptRevisionId, x.Id });
        evidence.HasIndex(x => x.SegmentId);
        var activity = m.Entity<ActivityEvent>();
        activity.ToTable("activity_event", t =>
        {
            t.HasCheckConstraint("activity_actor", "(actor_kind = 'Human' AND actor_user_id IS NOT NULL) OR (actor_kind = 'System' AND actor_user_id IS NULL)");
            t.HasCheckConstraint("activity_outcome", "(outcome_id IS NULL AND outcome_revision_id IS NULL) OR (outcome_id IS NOT NULL AND outcome_revision_id IS NOT NULL AND meeting_id IS NOT NULL)");
            t.HasCheckConstraint("activity_review", "action NOT IN ('OutcomeCreated','OutcomeCorrected','OutcomeConfirmed','OutcomeRejected') OR (actor_kind = 'Human' AND actor_user_id IS NOT NULL AND outcome_id IS NOT NULL AND outcome_revision_id IS NOT NULL AND transcript_revision_id IS NOT NULL)");
            t.HasCheckConstraint("activity_review_reason", "action NOT IN ('OutcomeCreated','OutcomeCorrected','OutcomeRejected') OR (reason IS NOT NULL AND length(trim(reason)) > 0 AND length(reason) <= 1000)");
            t.HasCheckConstraint("activity_proposed", "action <> 'OutcomeProposed' OR (outcome_revision_id IS NOT NULL AND analysis_run_id IS NOT NULL AND actor_kind = 'System')");
        });
        activity.Property(x => x.ActorKind).HasDefaultValue("Human");
        activity.HasOne<AnalysisRun>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.AnalysisRunId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.Id });
        activity.HasOne<OutcomeRevision>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.MeetingId, x.OutcomeId, x.OutcomeRevisionId }).HasPrincipalKey(x => new { x.WorkspaceId, x.MeetingId, x.OutcomeId, x.Id });
        activity.HasIndex(x => new { x.MeetingId, x.OccurredAt, x.Id });
        activity.HasIndex(x => x.OutcomeId).IsUnique().HasFilter("action IN ('OutcomeConfirmed','OutcomeRejected')");
        var box = m.Entity<OutboxMessage>();
        box.ToTable("outbox_message", t =>
        {
            t.HasCheckConstraint("outbox_type", "schema_version = 1 AND ((message_type = 'AnalysisRequested' AND analysis_run_id IS NOT NULL AND task_handoff_id IS NULL) OR (message_type = 'HandoffRequested' AND task_handoff_id IS NOT NULL AND analysis_run_id IS NULL))");
            t.HasCheckConstraint("outbox_status", "status IN ('Pending','Processing','Published') AND version > 0 AND attempt_count >= 0");
            t.HasCheckConstraint("outbox_lease", "(status = 'Processing') = (lease_token IS NOT NULL AND lease_until IS NOT NULL)");
        });
        box.Property(x => x.Status).HasConversion<string>();
        box.HasOne<AnalysisRun>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.AnalysisRunId }).HasPrincipalKey(x => new { x.WorkspaceId, x.Id });
        box.HasIndex(x => new { x.AvailableAt, x.Id }).HasFilter("status = 'Pending'");
        box.HasIndex(x => x.LeaseUntil).HasFilter("status = 'Processing'");
    }
}
