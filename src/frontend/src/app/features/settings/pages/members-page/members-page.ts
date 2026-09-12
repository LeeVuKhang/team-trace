import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import {
  FormField as SignalField,
  form,
  email,
  required,
  maxLength,
  submit,
} from '@angular/forms/signals';
import { WorkspaceDirectory } from '../../../../core/state/workspace-directory';
import { MemberRole, WorkspaceMember } from '../../../../core/state/workspace-models';
import { Button } from '../../../../shared/ui/button';
import { FormField } from '../../../../shared/ui/form-field/form-field';
import { Dialog } from '../../../../shared/ui/dialog/dialog';
import { Tabs } from '../../../../shared/ui/tabs/tabs';
import { Menu } from '../../../../shared/ui/menu/menu';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { ListToolbar } from '../../../../shared/ui/list-toolbar/list-toolbar';
import { Icon } from '../../../../shared/icon/icon';
@Component({
  selector: 'app-members-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    SignalField,
    Button,
    FormField,
    Dialog,
    Tabs,
    Menu,
    Feedback,
    EmptyState,
    ListToolbar,
    Icon,
  ],
  template: `
    <div class="section-top">
      <div>
        <h2>People</h2>
        <p>Keep the right people in the conversation.</p>
      </div>
      <button [ttButton]="dialog() ? 'secondary' : 'primary'" type="button" (click)="openInvite()">
        <app-icon name="plus" /> Invite people
      </button>
    </div>
    <app-list-toolbar
      ><app-tabs
        [options]="tabs()"
        [value]="tab()"
        label="People list"
        (changed)="tab.set($event)"
      /><span class="tt-caption">Sample membership</span></app-list-toolbar
    >
    <div class="tt-search member-search">
      <label class="sr-only" for="people-search">Find a person</label
      ><app-icon name="search" /><input
        id="people-search"
        type="search"
        class="tt-input"
        placeholder="Find by name or email"
        [value]="query()"
        (input)="query.set($any($event.target).value)"
      />
    </div>
    <div class="people-panel">
      @if (tab() === 'members') {
        <ul class="tt-list">
          @for (person of members(); track person.id) {
            <li class="tt-row member-row">
              <span class="tt-monogram">{{ initials(person.name) }}</span>
              <div class="tt-row-main">
                <h3>
                  {{ person.name }}
                  @if (person.id === 'self') {
                    <span class="you">You</span>
                  }
                </h3>
                <p>{{ person.email }}</p>
                <div class="tt-meta">
                  <span class="tt-tag">{{ person.role }}</span>
                </div>
              </div>
              <app-menu [label]="'Actions for ' + person.name"
                ><button type="button" (click)="editRole(person)">Change role label</button>
                @if (person.id !== 'self') {
                  <button type="button" (click)="remove(person)">Remove member</button>
                }
              </app-menu>
            </li>
          }
        </ul>
        @if (!members().length) {
          <app-empty-state
            title="No matching people"
            description="Try a different name or email address."
            icon="users"
          />
        }
      } @else {
        <ul class="tt-list">
          @for (invitation of invitations(); track invitation.id) {
            <li class="tt-row">
              <span class="tt-monogram"><app-icon name="mail" /></span>
              <div class="tt-row-main">
                <h3>{{ invitation.email }}</h3>
                <p>{{ invitation.role }} · Pending preview</p>
                <div class="tt-meta">No email has been sent.</div>
              </div>
              <button
                ttButton="quiet"
                type="button"
                [attr.aria-label]="'Cancel invitation for ' + invitation.email"
                (click)="cancelInvite(invitation.id)"
              >
                Cancel invitation
              </button>
            </li>
          }
        </ul>
        @if (!invitations().length) {
          <app-empty-state
            [title]="query() ? 'No matching invitations' : 'No pending invitations'"
            description="Prepare a sample invitation when someone new joins the conversation."
            icon="mail"
          />
        }
      }
    </div>
    <app-feedback [message]="message()" />
    <p class="tt-caption">
      Role labels help preview membership. They do not grant permissions in this sample.
    </p>
    @if (dialog() === 'invite') {
      <app-dialog
        title="Invite someone"
        description="Prepare a sample invitation. No email will be sent."
        (closed)="dialog.set(null)"
      >
        <form class="tt-form" (submit)="invite($event)" novalidate>
          <app-form-field fieldId="invite-email" label="Email address" [error]="emailError()"
            ><input
              id="invite-email"
              class="tt-input"
              type="email"
              [formField]="inviteForm.email"
              placeholder="name@example.com"
              autofocus
              [attr.aria-invalid]="!!emailError()"
              [attr.aria-describedby]="emailError() ? 'invite-email-error' : null"
          /></app-form-field>
          <app-form-field fieldId="invite-role" label="Role label"
            ><select id="invite-role" class="tt-input" [formField]="inviteForm.role">
              @for (role of roles; track role) {
                <option [value]="role">{{ role }}</option>
              }
            </select></app-form-field
          >
          <div class="tt-actions">
            <button ttButton type="submit">Create sample invitation</button
            ><button ttButton="quiet" type="button" (click)="dialog.set(null)">Cancel</button>
          </div>
        </form>
      </app-dialog>
    }
    @if (dialog() === 'role' && selected(); as person) {
      <app-dialog
        title="Change role label"
        [description]="person.name + ' · This only updates sample membership.'"
        (closed)="dialog.set(null)"
      >
        <app-form-field fieldId="member-role" label="Role label"
          ><select
            id="member-role"
            class="tt-input"
            [value]="role()"
            (change)="role.set($any($event.target).value)"
          >
            @for (item of roles; track item) {
              <option [value]="item">{{ item }}</option>
            }
          </select></app-form-field
        >
        <div class="tt-actions">
          <button ttButton type="button" (click)="saveRole()">Save role label</button
          ><button ttButton="quiet" type="button" (click)="dialog.set(null)">Cancel</button>
        </div>
      </app-dialog>
    }
    @if (dialog() === 'remove' && selected(); as person) {
      <app-dialog
        title="Remove this member?"
        [description]="
          person.name +
          ' will be removed from this sample workspace. Their meeting evidence and review history will remain.'
        "
        (closed)="dialog.set(null)"
      >
        <div class="tt-actions">
          <button ttButton="danger" type="button" (click)="confirmRemove()">Remove member</button
          ><button ttButton="quiet" type="button" (click)="dialog.set(null)">Keep member</button>
        </div>
      </app-dialog>
    }
  `,
  styles: `
    .section-top {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 16px;
      margin-bottom: 25px;
    }
    h2 {
      margin: 0;
      font-size: 22px;
    }
    .section-top p {
      margin: 7px 0 0;
      font-size: 13px;
      color: var(--body);
    }
    .member-search {
      width: 100%;
      margin-bottom: 20px;
    }
    .people-panel {
      background: var(--surface);
      border: 1px solid var(--line);
      border-radius: 12px;
    }
    .tt-row {
      padding: 20px 18px;
      gap: 12px;
    }
    .tt-row h3 {
      font-size: 14px;
    }
    .tt-row p {
      font-size: 12px;
    }
    .tt-monogram {
      width: 38px;
      height: 38px;
      border-radius: 50%;
      font-size: 12px;
    }
    .you {
      font: 400 11px var(--font);
      color: var(--muted);
      margin-left: 5px;
    }
    .member-row {
      flex-wrap: nowrap;
    }
    .member-row .tt-row-main {
      flex-basis: auto;
    }
    @media (max-width: 1000px) {
      .section-top {
        align-items: flex-start;
        flex-direction: column;
      }
    }
  `,
})
export class MembersPage {
  protected readonly directory = inject(WorkspaceDirectory);
  protected readonly roles: MemberRole[] = ['Owner', 'Manager', 'Member', 'Viewer'];
  protected readonly tab = signal('members');
  protected readonly query = signal('');
  protected readonly message = signal('');
  protected readonly dialog = signal<'invite' | 'role' | 'remove' | null>(null);
  protected readonly selected = signal<WorkspaceMember | null>(null);
  protected readonly role = signal<MemberRole>('Member');
  private readonly inviteError = signal('');
  private readonly attempted = signal(false);
  protected readonly model = signal({ email: '', role: 'Member' as MemberRole });
  protected readonly inviteForm = form(this.model, (fields) => {
    required(fields.email, { message: 'Enter an email address.' });
    email(fields.email, { message: 'Enter a valid email address.' });
    maxLength(fields.email, 254);
  });
  protected readonly emailError = computed(
    () =>
      this.inviteError() ||
      (this.attempted() ? (this.inviteForm.email().errors()[0]?.message ?? '') : ''),
  );
  protected readonly tabs = computed(() => [
    { value: 'members', label: 'Members', count: this.directory.active().members.length },
    {
      value: 'invitations',
      label: 'Invitations',
      count: this.directory.active().invitations.length,
    },
  ]);
  protected readonly members = computed(() =>
    this.directory
      .active()
      .members.filter((person) =>
        (person.name + ' ' + person.email)
          .toLowerCase()
          .includes(this.query().trim().toLowerCase()),
      ),
  );
  protected readonly invitations = computed(() =>
    this.directory
      .active()
      .invitations.filter((person) =>
        person.email.toLowerCase().includes(this.query().trim().toLowerCase()),
      ),
  );
  protected initials(name: string): string {
    return name
      .split(/\s+/)
      .map((word) => word[0])
      .slice(0, 2)
      .join('');
  }
  protected openInvite(): void {
    this.model.set({ email: '', role: 'Member' });
    this.attempted.set(false);
    this.inviteError.set('');
    this.dialog.set('invite');
  }
  protected invite(event: Event): void {
    event.preventDefault();
    this.attempted.set(true);
    this.inviteError.set('');
    submit(this.inviteForm, async () => {
      const error = this.directory.invite(this.model().email, this.model().role);
      if (error) {
        this.inviteError.set(error);
        document.getElementById('invite-email')?.focus();
        return;
      }
      this.dialog.set(null);
      this.tab.set('invitations');
      this.query.set('');
      this.message.set('Sample invitation created. No email was sent.');
    });
    if (this.inviteForm().invalid()) document.getElementById('invite-email')?.focus();
  }
  protected cancelInvite(id: string): void {
    this.directory.cancelInvitation(id);
    this.message.set('Sample invitation cancelled.');
  }
  protected editRole(person: WorkspaceMember): void {
    this.selected.set(person);
    this.role.set(person.role);
    this.dialog.set('role');
  }
  protected saveRole(): void {
    const person = this.selected();
    if (!person) return;
    this.directory.saveMemberRole(person.id, this.role());
    this.dialog.set(null);
    this.message.set('Role label updated. Sample permissions are unchanged.');
  }
  protected remove(person: WorkspaceMember): void {
    this.selected.set(person);
    this.dialog.set('remove');
  }
  protected confirmRemove(): void {
    const person = this.selected();
    if (!person) return;
    this.directory.removeMember(person.id);
    this.dialog.set(null);
    this.message.set(person.name + ' removed from this sample workspace.');
  }
}
