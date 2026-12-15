import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DOCUMENT,
  DestroyRef,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { Icon } from '../../../shared/icon/icon';
import { Button } from '../../../shared/ui/button';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { FormField } from '../../../shared/ui/form-field/form-field';
import { SettingsSection } from '../../../shared/ui/settings-section/settings-section';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import {
  InviteRole,
  PeopleApi,
  WorkspacePeople,
  WorkspacePerson,
  WorkspaceRole,
  inviteRoles,
  invitationLink,
  peopleError,
  workspaceRoles,
} from '../people-api';

const roleHelp: Record<WorkspaceRole, string> = {
  Owner: 'Full control, including people and integrations',
  Manager: 'Review, confirm and hand off outcomes',
  Member: 'Add meetings and edit drafts',
  Viewer: 'Read-only access',
};

/** Workspace people: invite links, roles and access. Only owners see management controls. */
@Component({
  selector: 'app-people-manager',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, FormsModule, Icon, Button, Feedback, FormField, SettingsSection, StatusTag],
  templateUrl: './people-manager.html',
  styleUrl: './people-manager.scss',
})
export class PeopleManager {
  private readonly api = inject(PeopleApi);
  private readonly document = inject(DOCUMENT);
  private readonly destroy = inject(DestroyRef);
  protected readonly space = inject(WorkspaceSession);
  protected readonly roles = workspaceRoles;
  protected readonly inviteRoles = inviteRoles;
  protected readonly roleHelp = roleHelp;

  protected readonly people = signal<WorkspacePeople | null>(null);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected readonly email = signal('');
  protected readonly role = signal<InviteRole>('Member');
  protected readonly link = signal<{ email: string; url: string } | null>(null);
  protected readonly copied = signal(false);
  protected readonly search = signal('');

  protected readonly members = computed(() => {
    const term = this.search().trim().toLowerCase();
    const all = this.people()?.members ?? [];
    return term
      ? all.filter((m) =>
          [m.displayName, m.email].some((value) => value?.toLowerCase().includes(term)),
        )
      : all;
  });
  protected readonly activeCount = computed(
    () => this.people()?.members.filter((m) => m.status === 'Active').length ?? 0,
  );

  constructor() {
    effect(() => {
      const path = this.space.path();
      untracked(() => void this.load(path));
    });
  }

  protected async load(path = this.space.path()): Promise<void> {
    // Messages from the last action stay visible while the list reloads.
    this.loading.set(true);
    try {
      const people = await this.api.people(path);
      if (!this.destroy.destroyed && path === this.space.path()) this.people.set(people);
    } catch (error) {
      this.error.set(peopleError(error));
    } finally {
      this.loading.set(false);
    }
  }

  protected async invite(): Promise<void> {
    const email = this.email().trim();
    if (this.busy() || !email) return;
    await this.run(async () => {
      const created = await this.api.invite(this.space.path(), email, this.role());
      this.link.set({
        email: created.invitation.email,
        url: invitationLink(this.document.location.origin, created.token),
      });
      this.copied.set(false);
      this.email.set('');
      this.notice.set(`Invite link created for ${created.invitation.email}.`);
    });
  }

  protected async copy(url: string): Promise<void> {
    try {
      await this.document.defaultView?.navigator.clipboard.writeText(url);
      this.copied.set(true);
    } catch {
      this.error.set('Copy failed. Select the link and copy it manually.');
    }
  }

  protected mailto(email: string, url: string): string {
    const name = this.space.workspace()?.name ?? 'our workspace';
    const subject = `Join ${name} on TeamTrace`;
    const body = `You're invited to join ${name} on TeamTrace.\n\nOpen this link and sign in with ${email}:\n${url}\n\nThe link works once and expires in 7 days.`;
    return `mailto:${encodeURIComponent(email)}?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(body)}`;
  }

  protected async revoke(id: string, email: string): Promise<void> {
    await this.run(async () => {
      await this.api.revoke(this.space.path(), id);
      if (this.link()?.email === email) this.link.set(null);
      this.notice.set(`Invitation for ${email} revoked.`);
    });
  }

  protected async changeRole(person: WorkspacePerson, role: string): Promise<void> {
    if (role === person.role) return;
    await this.run(async () => {
      await this.api.changeMember(this.space.path(), person, role as WorkspaceRole, person.status);
      this.notice.set(`${this.name(person)} is now ${role}.`);
    });
  }

  protected async setActive(person: WorkspacePerson, active: boolean): Promise<void> {
    await this.run(async () => {
      await this.api.changeMember(
        this.space.path(),
        person,
        person.role,
        active ? 'Active' : 'Inactive',
      );
      this.notice.set(
        active
          ? `${this.name(person)} can access the workspace again.`
          : `${this.name(person)} was removed.`,
      );
    });
  }

  protected name(person: WorkspacePerson): string {
    return person.displayName || person.email || 'Workspace member';
  }

  protected initials(person: WorkspacePerson): string {
    return (
      this.name(person)
        .trim()
        .split(/\s+/)
        .slice(0, 2)
        .map((word) => word[0])
        .join('')
        .toUpperCase() || '–'
    );
  }

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.notice.set('');
    try {
      await action();
      await this.load();
    } catch (error) {
      this.error.set(peopleError(error));
      // Reload so a stale version or role is replaced by the stored state.
      await this.load();
    } finally {
      this.busy.set(false);
    }
  }
}
