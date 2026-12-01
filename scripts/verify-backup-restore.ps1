[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^(teamtrace-phase5-postgres|[a-f0-9]{12,64})$')][string]$Container,
    [Parameter(Mandatory)][ValidatePattern('^review_browser_[a-f0-9]{32}$')][string]$SourceDatabase
)
$ErrorActionPreference = 'Stop'
$restoreDatabase = 'acceptance_restore_' + [guid]::NewGuid().ToString('N')
$dumpPath = '/tmp/' + $restoreDatabase + '.dump'
$created = $false
function Invoke-TestDocker([string[]]$DockerArguments) {
    $result = & docker @DockerArguments
    if ($LASTEXITCODE -ne 0) { throw "Docker test operation failed (exit $LASTEXITCODE)." }
    return $result
}
function Read-Signature([string]$Database) {
    $tables = @('app_user','external_identity','workspace','workspace_member','meeting',
        'transcript_revision','transcript_segment','activity_event','analysis_run','outcome',
        'outcome_revision','outcome_evidence','analysis_checkpoint','outbox_message','integration_connection','task_handoff','__EFMigrationsHistory')
    foreach ($table in $tables) {
        $sql = 'SELECT ''{0}'', count(*), md5(coalesce(string_agg(md5(row_to_json(t)::text), '''' ORDER BY row_to_json(t)::text), '''')) FROM "{0}" t' -f $table
        Invoke-TestDocker @('exec',$Container,'psql','-X','-v','ON_ERROR_STOP=1','-U','postgres','-d',$Database,'-At','-c',$sql)
    }
}
try {
    $before = @(Read-Signature $SourceDatabase)
    Invoke-TestDocker @('exec',$Container,'pg_dump','-U','postgres','-d',$SourceDatabase,'-Fc','--no-owner','--no-acl','-f',$dumpPath) | Out-Null
    Invoke-TestDocker @('exec',$Container,'createdb','-U','postgres',$restoreDatabase) | Out-Null
    $created = $true
    Invoke-TestDocker @('exec',$Container,'pg_restore','-U','postgres','-d',$restoreDatabase,'--no-owner','--no-acl','--exit-on-error',$dumpPath) | Out-Null
    $after = @(Read-Signature $SourceDatabase)
    $restored = @(Read-Signature $restoreDatabase)
    if (($before -join "`n") -cne ($after -join "`n")) { throw 'Source changed during backup; quiesce test writers and rerun.' }
    if (($before -join "`n") -cne ($restored -join "`n")) { throw 'Restored rows differ from source.' }
    $sql = @'
SELECT count(*) FROM outcome o
JOIN outcome_revision r ON r.outcome_id=o.id AND r.workspace_id=o.workspace_id
JOIN outcome_evidence e ON e.outcome_revision_id=r.id AND e.workspace_id=r.workspace_id
JOIN transcript_segment s ON s.id=e.segment_id AND s.transcript_revision_id=o.transcript_revision_id
JOIN activity_event a ON a.outcome_revision_id=r.id AND a.action='OutcomeConfirmed'
WHERE o.review_status='Confirmed';
'@
    $smoke = Invoke-TestDocker @('exec',$Container,'psql','-X','-v','ON_ERROR_STOP=1','-U','postgres','-d',$restoreDatabase,'-At','-c',$sql)
    if ([int]$smoke -lt 1) { throw 'Restored fixture has no readable confirmed revision/evidence/source/history chain.' }
    $restored
    "PASS: all 16 business tables and migration history match; confirmed source/evidence/history read smoke returned $smoke rows. Dump remained inside disposable test container."
}
finally {
    if ($created) { Invoke-TestDocker @('exec',$Container,'dropdb','-U','postgres','--force',$restoreDatabase) | Out-Null }
    Invoke-TestDocker @('exec',$Container,'rm','-f',$dumpPath) | Out-Null
}
