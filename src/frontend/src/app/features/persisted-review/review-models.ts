export interface Page<T> {
  items: T[];
  nextCursor: string | null;
}
export interface ReviewAccess {
  role: string;
  canWrite: boolean;
  canReview: boolean;
  archivedAt: string | null;
}
export interface Member {
  id: string;
  userId: string;
  displayName: string | null;
  status: string;
  userActive: boolean;
}
export interface Segment {
  id: string;
  sequenceNo: number;
  speakerLabel: string | null;
  startMs: number;
  endMs: number;
  content: string;
}
export type Kind = 'Summary' | 'Task' | 'Decision';
export type Purpose = 'Content' | 'Owner' | 'DueDate';
export interface Evidence {
  segmentId: string;
  purpose: Purpose;
}
export interface EvidenceView extends Evidence {
  sequenceNo: number;
  speakerLabel: string | null;
  startMs: number;
  endMs: number;
  content: string;
}
/** One transcript segment shown once, with every reason it was cited (content, owner, due date). */
export interface EvidenceGroup extends Omit<EvidenceView, 'purpose'> {
  purposes: Purpose[];
}
/** Groups evidence by segment in first-cited order, so a segment cited for several purposes is listed once. */
export function groupEvidence(items: readonly EvidenceView[]): EvidenceGroup[] {
  const groups = new Map<string, EvidenceGroup>();
  for (const { purpose, ...segment } of items) {
    const group = groups.get(segment.segmentId);
    if (!group) groups.set(segment.segmentId, { ...segment, purposes: [purpose] });
    else if (!group.purposes.includes(purpose)) group.purposes.push(purpose);
  }
  return [...groups.values()];
}
export function evidencePurposeLabel(purpose: Purpose): string {
  return purpose === 'Owner' ? 'Assignment' : purpose === 'DueDate' ? 'Due date' : 'Content';
}
export interface DraftContent {
  title: string;
  body: string;
  proposedOwnerText: string | null;
  proposedDueText: string | null;
  ownerMemberId: string | null;
  dueDate: string | null;
  evidence: Evidence[];
}
export interface Snapshot extends DraftContent {
  normalizedHints?: { owner: Member | null; dueDate: string | null } | null;
  id: string;
  revisionNo: number;
  transcriptRevisionId: string;
  actorUserId: string | null;
  createdAt: string;
  owner: Member | null;
  evidence: EvidenceView[];
}
export interface DecisionLink {
  outcomeId: string;
  meetingId: string;
}
export interface DecisionLedgerItem {
  id: string;
  meetingId: string;
  meetingTitle: string;
  version: number;
  transcriptRevisionId: string;
  isOutdated: boolean;
  revisionId: string;
  revisionNo: number;
  title: string;
  confirmedAt: string | null;
  confirmedByUserId: string | null;
  confirmedByDisplayName: string | null;
  supersedes: DecisionLink | null;
  supersededBy: DecisionLink | null;
}
export interface Outcome {
  id: string;
  workspaceId: string;
  meetingId: string;
  transcriptRevisionId: string;
  analysisRunId: string | null;
  origin: string;
  kind: Kind;
  reviewStatus: string;
  version: number;
  isOutdated: boolean;
  latestRevision: Snapshot;
  permittedActions: { correct: boolean; confirm: boolean; reject: boolean };
  possibleDuplicateOutcomeIds: string[];
  duplicateCriterion: string;
  duplicateMatchesTruncated: boolean;
  supersedes?: DecisionLink | null;
  supersededBy?: DecisionLink | null;
}
export interface Run {
  id: string;
  transcriptRevisionId: string;
  status: 'Queued' | 'Running' | 'Succeeded' | 'Failed';
  version: number;
  isOutdated: boolean;
  requestedAt: string;
  completedAt: string | null;
  attemptCount: number;
  nextAttemptAt: string;
  summaryCount: number | null;
  taskCount: number | null;
  decisionCount: number | null;
  errorCode: string | null;
  progress?: {
    completedChunks: number;
    totalChunks: number;
    unreconciledPreview: { kind: string; title: string; body: string }[];
  } | null;
}
export interface RunRequest {
  transcriptRevisionId: string;
  expectedMeetingVersion: number;
  requestKey: string;
}
export interface ReviewResult {
  id: string;
  version: number;
  revisionId: string;
  reviewStatus: string;
  transcriptRevisionId: string;
}
export interface Activity {
  id: string;
  action: string;
  actorKind: string;
  actorUserId: string | null;
  actorDisplayName: string | null;
  actorRole: string | null;
  outcomeId: string | null;
  outcomeRevisionId: string | null;
  transcriptRevisionId: string | null;
  analysisRunId: string | null;
  reason: string | null;
  occurredAt: string;
}
export function activityLabel(action: string): string {
  if (action === 'MemberChanged') return 'Workspace access updated';
  if (action === 'WorkspaceCreated') return 'Created workspace';
  if (action === 'OutlookMeetingImported') return 'Imported Outlook meeting';
  if (action === 'OutlookDraftSaved') return 'Saved Outlook draft';
  if (action === 'OutlookFollowUpCreated') return 'Created Outlook follow-up';
  if (action === 'OutlookCalendarSynced') return 'Added to Outlook calendar';
  if (action === 'InvitationCreated') return 'Created an invite link';
  if (action === 'InvitationAccepted') return 'Joined via invitation';
  if (action === 'InvitationRevoked') return 'Revoked an invite link';
  return action.replace(
    /([a-z0-9])([A-Z])/g,
    (_, previous: string, upper: string) => previous + ' ' + upper.toLowerCase(),
  );
}

export interface Filters {
  kind: string;
  reviewStatus: string;
  ownerMemberId: string;
  ownerState: string;
  dueState: string;
  dueFrom: string;
  dueTo: string;
}
export const emptyDraft = (): DraftContent => ({
  title: '',
  body: '',
  proposedOwnerText: null,
  proposedDueText: null,
  ownerMemberId: null,
  dueDate: null,
  evidence: [],
});
export function editSnapshot(s: Snapshot): DraftContent {
  return {
    title: s.title,
    body: s.body,
    proposedOwnerText: s.proposedOwnerText,
    proposedDueText: s.proposedDueText,
    ownerMemberId: s.ownerMemberId,
    dueDate: s.dueDate,
    evidence: s.evidence.map((e) => ({ segmentId: e.segmentId, purpose: e.purpose })),
  };
}
export function validDraft(d: DraftContent): boolean {
  return (
    !!d.title.trim() &&
    d.title.length <= 300 &&
    !!d.body.trim() &&
    d.body.length <= 20000 &&
    d.evidence.some((e) => e.purpose === 'Content')
  );
}

export function uniqueRecords<T extends { id: string }>(rows: T[]): T[] {
  return [...new Map(rows.map((row) => [row.id, row])).values()];
}
