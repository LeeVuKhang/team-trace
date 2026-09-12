import { Injectable, computed, signal } from '@angular/core';
import { createSeed } from './sample-data';
import {
  AccountProfile,
  DirectoryState,
  IntegrationSettings,
  MemberRole,
  NotificationPreferences,
  Workspace,
  WorkspaceData,
  WorkspaceMember,
} from './workspace-models';

export const DIRECTORY_KEY = 'teamtrace-sample-workspace-v3';
export const LEGACY_KEY = 'teamtrace-sample-workspace-v2';
const roles: MemberRole[] = ['Owner', 'Manager', 'Member', 'Viewer'];
const initialProfile: AccountProfile = {
  name: 'Vu Khang',
  email: 'khang@example.com',
  jobTitle: 'Product designer',
  bio: 'Turning conversations into clear next steps.',
};

function makeWorkspace(
  id: string,
  name: string,
  description: string,
  profile: AccountProfile,
  data?: WorkspaceData,
): Workspace {
  return {
    id,
    name,
    description,
    meetings: data?.meetings ?? [],
    records: data?.records ?? [],
    auditEvents: data?.auditEvents ?? [],
    members: [{ id: 'self', name: profile.name, email: profile.email, role: 'Owner' }],
    invitations: [],
    integrations: [],
    notifications: (data?.meetings ?? [])
      .filter((meeting) =>
        [meeting.summaryOutcome, ...meeting.decisions, ...meeting.tasks].some(
          (outcome) => outcome.status === 'pending',
        ),
      )
      .map((meeting) => ({
        id: 'review-' + meeting.id,
        category: 'review',
        title: 'Ready for your review',
        description: meeting.title,
        path: '/review/' + meeting.id,
        read: false,
      })),
  };
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}
function hasStrings(value: unknown, keys: string[]): boolean {
  return isObject(value) && keys.every((key) => typeof value[key] === 'string');
}
function validOutcome(value: unknown): boolean {
  return (
    hasStrings(value, [
      'id',
      'kind',
      'title',
      'owner',
      'due',
      'quote',
      'speaker',
      'initials',
      'timestamp',
    ]) &&
    isObject(value) &&
    ['pending', 'confirmed', 'rejected'].includes(String(value['status'])) &&
    ['summary', 'decision', 'task'].includes(String(value['kind'])) &&
    hasStrings(value['original'], ['title', 'owner', 'due'])
  );
}
function validData(value: unknown): value is WorkspaceData {
  return (
    isObject(value) &&
    Array.isArray(value['meetings']) &&
    value['meetings'].every(
      (meeting: unknown) =>
        isObject(meeting) &&
        hasStrings(meeting, ['id', 'title', 'date', 'time', 'duration', 'source', 'summary']) &&
        validOutcome(meeting['summaryOutcome']) &&
        Array.isArray(meeting['decisions']) &&
        meeting['decisions'].every(validOutcome) &&
        Array.isArray(meeting['tasks']) &&
        meeting['tasks'].every(validOutcome),
    ) &&
    Array.isArray(value['records']) &&
    value['records'].every(
      (record: unknown) =>
        validOutcome(record) &&
        isObject(record) &&
        record['status'] === 'confirmed' &&
        record['kind'] === 'task' &&
        hasStrings(record, ['meeting', 'reviewer', 'when']),
    ) &&
    Array.isArray(value['auditEvents']) &&
    value['auditEvents'].every((event: unknown) =>
      hasStrings(event, ['id', 'type', 'title', 'description', 'actor', 'when']),
    )
  );
}
function validDirectory(value: unknown): value is DirectoryState {
  if (
    !isObject(value) ||
    value['version'] !== 3 ||
    !Array.isArray(value['workspaces']) ||
    !value['workspaces'].length ||
    !hasStrings(value['profile'], ['name', 'email', 'jobTitle', 'bio']) ||
    !isObject(value['preferences']) ||
    typeof value['preferences']['review'] !== 'boolean' ||
    typeof value['preferences']['activity'] !== 'boolean'
  )
    return false;
  return (
    value['workspaces'].every(
      (space: unknown) =>
        validData(space) &&
        isObject(space) &&
        hasStrings(space, ['id', 'name', 'description']) &&
        Array.isArray(space['members']) &&
        space['members'].every((m: unknown) => hasStrings(m, ['id', 'name', 'email', 'role'])) &&
        Array.isArray(space['invitations']) &&
        space['invitations'].every((i: unknown) => hasStrings(i, ['id', 'email', 'role'])) &&
        Array.isArray(space['integrations']) &&
        space['integrations'].every((i: unknown) =>
          hasStrings(i, ['provider', 'url', 'destination']),
        ) &&
        Array.isArray(space['notifications']) &&
        space['notifications'].every(
          (n: unknown) =>
            hasStrings(n, ['id', 'title', 'description', 'category', 'path']) &&
            isObject(n) &&
            typeof n['read'] === 'boolean',
        ),
    ) && value['workspaces'].some((space) => space.id === value['activeWorkspaceId'])
  );
}

@Injectable({ providedIn: 'root' })
export class WorkspaceDirectory {
  readonly storageNotice = signal('');
  private readonly state = signal<DirectoryState>(this.load());
  readonly workspaces = computed(() => this.state().workspaces);
  readonly active = computed(() =>
    this.workspaces().find((space) => space.id === this.state().activeWorkspaceId)!,
  );
  readonly profile = computed(() => this.state().profile);
  readonly preferences = computed(() => this.state().preferences);
  readonly unreadCount = computed(
    () => this.active().notifications.filter((item) => !item.read).length,
  );
  readonly initials = computed(() =>
    this.profile()
      .name.split(/\s+/)
      .filter(Boolean)
      .map((word) => word[0])
      .slice(0, 2)
      .join('')
      .toUpperCase(),
  );

  constructor() {
    this.persist();
  }

  path(path = '/home', workspaceId = this.active().id): string {
    return '/w/' + encodeURIComponent(workspaceId) + (path.startsWith('/') ? path : '/' + path);
  }

  activate(id: string): boolean {
    if (!this.workspaces().some((space) => space.id === id)) return false;
    this.state.update((state) => ({ ...state, activeWorkspaceId: id }));
    this.persist();
    return true;
  }

  updateActive(update: (space: Workspace) => Workspace): void {
    const id = this.active().id;
    this.state.update((state) => ({
      ...state,
      workspaces: state.workspaces.map((space) => (space.id === id ? update(space) : space)),
    }));
    this.persist();
  }

  createWorkspace(name: string, description: string): Workspace | undefined {
    if (!name.trim() || name.trim().length > 80 || description.length > 500) return undefined;
    const space = makeWorkspace(
      crypto.randomUUID(),
      name.trim(),
      description.trim(),
      this.profile(),
    );
    this.state.update((state) => ({
      ...state,
      workspaces: [...state.workspaces, space],
      activeWorkspaceId: space.id,
    }));
    this.persist();
    return space;
  }

  saveGeneral(name: string, description: string): boolean {
    if (!name.trim() || name.trim().length > 80 || description.length > 500) return false;
    this.updateActive((space) => ({
      ...space,
      name: name.trim(),
      description: description.trim(),
    }));
    return true;
  }

  invite(email: string, role: MemberRole): string | undefined {
    const normalized = email.trim().toLowerCase();
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(normalized) || normalized.length > 254)
      return 'Enter a valid email address.';
    if (!roles.includes(role)) return 'Choose a listed role.';
    const space = this.active();
    if (
      [...space.members, ...space.invitations].some(
        (person) => person.email.toLowerCase() === normalized,
      )
    ) {
      return 'This person is already a member or has a pending invitation.';
    }
    this.updateActive((current) => ({
      ...current,
      invitations: [...current.invitations, { id: crypto.randomUUID(), email: normalized, role }],
    }));
    return undefined;
  }

  cancelInvitation(id: string): void {
    this.updateActive((space) => ({
      ...space,
      invitations: space.invitations.filter((invitation) => invitation.id !== id),
    }));
  }
  saveMemberRole(id: string, role: MemberRole): void {
    if (!roles.includes(role)) return;
    this.updateActive((space) => ({
      ...space,
      members: space.members.map((member) => (member.id === id ? { ...member, role } : member)),
    }));
  }
  removeMember(id: string): void {
    if (id === 'self') return;
    this.updateActive((space) => ({
      ...space,
      members: space.members.filter((member) => member.id !== id),
    }));
  }

  saveIntegration(settings: IntegrationSettings): string | undefined {
    try {
      const url = new URL(settings.url);
      if (url.protocol !== 'https:' || url.username || url.password || url.search || url.hash)
        throw new Error();
    } catch {
      return 'Use an HTTPS address without credentials, query parameters, or fragments.';
    }
    if (!['jira', 'teams'].includes(settings.provider)) return 'Choose a supported integration.';
    if (
      !settings.destination.trim() ||
      settings.destination.length > 100 ||
      settings.url.length > 500
    )
      return 'Add a destination of up to 100 characters and an address of up to 500 characters.';
    this.updateActive((space) => ({
      ...space,
      integrations: [
        ...space.integrations.filter((item) => item.provider !== settings.provider),
        { ...settings, url: settings.url.trim(), destination: settings.destination.trim() },
      ],
    }));
    return undefined;
  }
  removeIntegration(provider: string): void {
    this.updateActive((space) => ({
      ...space,
      integrations: space.integrations.filter((item) => item.provider !== provider),
    }));
  }

  saveProfile(profile: AccountProfile): boolean {
    if (
      !profile.name.trim() ||
      profile.name.length > 80 ||
      profile.jobTitle.length > 100 ||
      profile.bio.length > 500 ||
      !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(profile.email.trim()) ||
      profile.email.length > 254
    )
      return false;
    const updated = {
      name: profile.name.trim(),
      email: profile.email.trim(),
      jobTitle: profile.jobTitle.trim(),
      bio: profile.bio.trim(),
    };
    this.state.update((state) => ({
      ...state,
      profile: updated,
      workspaces: state.workspaces.map((space) => ({
        ...space,
        members: space.members.map((member): WorkspaceMember =>
          member.id === 'self' ? { ...member, name: updated.name, email: updated.email } : member,
        ),
      })),
    }));
    this.persist();
    return true;
  }
  savePreferences(preferences: NotificationPreferences): void {
    this.state.update((state) => ({ ...state, preferences: { ...preferences } }));
    this.persist();
  }
  markRead(id?: string): void {
    this.updateActive((space) => ({
      ...space,
      notifications: space.notifications.map((item) =>
        !id || item.id === id ? { ...item, read: true } : item,
      ),
    }));
  }

  private load(): DirectoryState {
    let data: WorkspaceData = createSeed();
    try {
      const saved = globalThis.sessionStorage?.getItem(DIRECTORY_KEY);
      if (saved) {
        const parsed: unknown = JSON.parse(saved);
        if (validDirectory(parsed)) return parsed;
        this.storageNotice.set('Saved sample data could not be read. A fresh sample is available.');
      }
      const legacy = globalThis.sessionStorage?.getItem(LEGACY_KEY);
      if (legacy) {
        const parsed: unknown = JSON.parse(legacy);
        if (validData(parsed) && isObject(parsed) && parsed['version'] === 2) data = parsed;
      }
    } catch {
      this.storageNotice.set(
        'Saved sample data is unavailable. Changes may only last until this page closes.',
      );
    }
    const product = makeWorkspace(
      'product-team',
      'Product team',
      'A shared place to review meeting outcomes and keep the evidence close.',
      initialProfile,
      data,
    );
    product.members.push(
      { id: 'loc', name: 'Huu Loc', email: 'loc@example.com', role: 'Manager' },
      { id: 'mai', name: 'Mai Nguyen', email: 'mai@example.com', role: 'Member' },
      { id: 'an', name: 'An Pham', email: 'an@example.com', role: 'Viewer' },
    );
    return {
      version: 3,
      activeWorkspaceId: product.id,
      workspaces: [product],
      profile: { ...initialProfile },
      preferences: { review: true, activity: true },
    };
  }

  private persist(): void {
    try {
      if (!globalThis.sessionStorage) throw new Error();
      globalThis.sessionStorage.setItem(DIRECTORY_KEY, JSON.stringify(this.state()));
    } catch {
      this.storageNotice.set(
        'Browser storage is unavailable. Changes are kept temporarily and will be lost when this page closes.',
      );
    }
  }
}
