import { TestBed } from '@angular/core/testing';
import { WorkspaceDirectory, DIRECTORY_KEY, LEGACY_KEY } from './workspace-directory';
import { SampleWorkspace } from './sample-workspace';
import { createSeed } from './sample-data';

describe('WorkspaceDirectory', () => {
  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({});
  });
  afterEach(() => {
    vi.restoreAllMocks();
    sessionStorage.clear();
  });
  it('migrates v2 edits to Product team without overwriting the legacy copy', () => {
    const seed = { version: 2, ...createSeed() };
    seed.meetings[0].title = 'Preserved meeting';
    const original = JSON.stringify(seed);
    sessionStorage.setItem(LEGACY_KEY, original);
    const directory = TestBed.inject(WorkspaceDirectory);
    expect(directory.active().id).toBe('product-team');
    expect(directory.active().meetings[0].title).toBe('Preserved meeting');
    expect(sessionStorage.getItem(LEGACY_KEY)).toBe(original);
    expect(JSON.parse(sessionStorage.getItem(DIRECTORY_KEY)!).version).toBe(3);
  });
  it('isolates meeting edits, evidence, records, history and imported transcripts between workspaces', () => {
    const directory = TestBed.inject(WorkspaceDirectory),
      workspace = TestBed.inject(SampleWorkspace);
    const meeting = workspace.meetings()[0],
      task = meeting.tasks[0],
      evidence = task.quote;
    workspace.confirmTask(meeting.id, task.id, task);
    workspace.setImportedTranscript({ id: 'local', name: 'private.vtt', text: 'Local transcript' });
    directory.invite('someone@example.com', 'Member');
    directory.saveIntegration({
      provider: 'jira',
      url: 'https://example.atlassian.net',
      destination: 'TEAM',
    });
    const other = directory.createWorkspace('Research', 'Different conversations')!;
    expect(workspace.meetings()).toEqual([]);
    expect(workspace.records()).toEqual([]);
    expect(workspace.auditEvents()).toEqual([]);
    expect(workspace.importedTranscript()).toBeNull();
    expect(directory.active().invitations).toEqual([]);
    expect(directory.active().integrations).toEqual([]);
    expect(workspace.confirmTask(meeting.id, task.id, task)).toBe(false);
    workspace.setImportedTranscript({ id: 'other', name: 'other.txt', text: 'Research only' });
    directory.activate('product-team');
    expect(workspace.outcome(meeting.id, task.id)?.quote).toBe(evidence);
    expect(workspace.outcome(meeting.id, task.id)?.status).toBe('confirmed');
    expect(workspace.importedTranscript()?.text).toBe('Local transcript');
    expect(directory.active().invitations).toHaveLength(1);
    directory.activate(other.id);
    expect(workspace.importedTranscript()?.text).toBe('Research only');
    expect(sessionStorage.getItem(DIRECTORY_KEY)).not.toContain('Local transcript');
  });
  it('restores the selected workspace and settings after a reload', () => {
    let directory = TestBed.inject(WorkspaceDirectory);
    const created = directory.createWorkspace('Research', 'Notes')!;
    directory.saveGeneral('Research group', 'Updated description');
    directory.savePreferences({ activity: false, review: true });
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({});
    directory = TestBed.inject(WorkspaceDirectory);
    expect(directory.active().id).toBe(created.id);
    expect(directory.active().name).toBe('Research group');
    expect(directory.preferences().activity).toBe(false);
  });
  it('rejects duplicate sample invitations, including member emails and different casing', () => {
    const directory = TestBed.inject(WorkspaceDirectory);
    expect(directory.invite('  LOC@example.com ', 'Member')).toContain('already');
    expect(directory.invite('new@example.com', 'Viewer')).toBeUndefined();
    expect(directory.invite('NEW@example.com', 'Member')).toContain('already');
    expect(directory.invite('not-an-email', 'Member')).toContain('valid');
    expect(directory.active().invitations).toHaveLength(1);
    directory.cancelInvitation(directory.active().invitations[0].id);
    expect(directory.active().invitations).toHaveLength(0);
  });
  it('preserves historical actor names when a profile is edited', () => {
    const directory = TestBed.inject(WorkspaceDirectory),
      workspace = TestBed.inject(SampleWorkspace);
    const historicalActor = workspace.auditEvents()[0].actor;
    const updated = { ...directory.profile(), name: 'New display name' };
    directory.saveProfile(updated);
    const task = workspace.meetings()[0].tasks[0];
    workspace.confirmTask('sprint-12', task.id, task);
    expect(workspace.auditEvents()[0].actor).toBe('New display name');
    expect(workspace.records()[0].reviewer).toBe('New display name');
    expect(workspace.auditEvents().at(-1)?.actor).toBe(historicalActor);
    expect(directory.active().members[0].name).toBe('New display name');
  });
  it('honors activity preferences for new notifications while preserving existing ones', () => {
    const directory = TestBed.inject(WorkspaceDirectory),
      workspace = TestBed.inject(SampleWorkspace);
    const existingCount = directory.active().notifications.length;
    directory.savePreferences({ review: true, activity: false });
    workspace.confirmOutcome('sprint-12', workspace.meetings()[0].summaryOutcome.id);
    expect(directory.active().notifications).toHaveLength(existingCount);
    directory.savePreferences({ review: true, activity: true });
    workspace.confirmOutcome('sprint-12', workspace.meetings()[0].tasks[0].id);
    expect(directory.active().notifications).toHaveLength(existingCount + 1);
    directory.markRead();
    expect(directory.unreadCount()).toBe(0);
  });
  it('keeps operating when browser storage cannot save', () => {
    const directory = TestBed.inject(WorkspaceDirectory);
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new DOMException('Storage is full');
    });
    const created = directory.createWorkspace('Temporary', '')!;
    expect(directory.active().id).toBe(created.id);
    expect(directory.storageNotice()).toContain('temporarily');
  });
  it('handles invalid saved data and unknown workspace ids without switching silently', () => {
    sessionStorage.setItem(DIRECTORY_KEY, JSON.stringify({ version: 3, workspaces: [{}] }));
    const directory = TestBed.inject(WorkspaceDirectory);
    expect(directory.active().id).toBe('product-team');
    expect(directory.storageNotice()).toContain('could not be read');
    expect(directory.activate('missing')).toBe(false);
    expect(directory.active().id).toBe('product-team');
  });
  it('rejects integration URLs carrying credentials or query parameters', () => {
    const directory = TestBed.inject(WorkspaceDirectory);
    for (const url of [
      'http://example.com',
      'https://user:pass@example.com',
      'https://example.com?token=secret',
      'javascript:alert(1)',
    ]) {
      expect(
        directory.saveIntegration({ provider: 'jira', url, destination: 'TEAM' }),
      ).toBeDefined();
    }
    expect(directory.active().integrations).toEqual([]);
    expect(
      directory.saveIntegration({
        provider: 'jira',
        url: 'https://example.atlassian.net',
        destination: 'TEAM',
      }),
    ).toBeUndefined();
  });
});
