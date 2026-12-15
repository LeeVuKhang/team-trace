-- Run as migration/admin role after explicit migrations, in the intended database.
-- psql -v runtime_role=teamtrace_runtime -f deploy/postgres/runtime-grants.sql
-- The DBA creates the non-owner, non-superuser role and provisions login secrets separately.
-- Reapply after migrations add tables; do not grant future tables unrestricted DML.
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
REVOKE ALL ON ALL TABLES IN SCHEMA public FROM :"runtime_role";
GRANT USAGE ON SCHEMA public TO :"runtime_role";
GRANT SELECT, INSERT ON
    transcript_revision, transcript_segment, outcome_revision, outcome_evidence, activity_event, analysis_checkpoint
    TO :"runtime_role";
GRANT SELECT, INSERT, UPDATE ON
    app_user, external_identity, workspace, workspace_member, meeting,
    analysis_run, outcome, outbox_message, integration_connection, task_handoff, microsoft_connection, microsoft_export_operation,
    outlook_calendar_sync, workspace_invitation, notification_state
    TO :"runtime_role";
GRANT SELECT ON "__EFMigrationsHistory" TO :"runtime_role";
-- No DELETE/TRUNCATE/DDL and no UPDATE on immutable snapshots/evidence/history.
-- This is not tenant isolation against arbitrary SQL; workspace checks remain in the application.
