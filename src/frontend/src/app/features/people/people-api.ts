import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, timeout } from 'rxjs';
import { API_ORIGIN } from '../../core/auth/auth';
import { CsrfResponse } from '../../core/auth/auth-models';

export type InviteRole = 'Manager' | 'Member' | 'Viewer';
export type WorkspaceRole = 'Owner' | InviteRole;
export const inviteRoles: readonly InviteRole[] = ['Manager', 'Member', 'Viewer'];
export const workspaceRoles: readonly WorkspaceRole[] = ['Owner', 'Manager', 'Member', 'Viewer'];

export interface WorkspacePerson {
  id: string;
  userId: string;
  displayName: string | null;
  email: string | null;
  role: WorkspaceRole;
  status: 'Active' | 'Inactive';
  version: number;
  joinedAt: string;
  isYou: boolean;
}
export interface Invitation {
  id: string;
  email: string;
  role: InviteRole;
  status: string;
  createdAt: string;
  expiresAt: string;
  invitedBy: string | null;
}
export interface WorkspacePeople {
  canManage: boolean;
  members: WorkspacePerson[];
  invitations: Invitation[];
}
export interface CreatedInvitation {
  invitation: Invitation;
  token: string;
}
export interface InvitationPreview {
  workspaceName: string;
  role: InviteRole;
  invitedBy: string | null;
  expiresAt: string;
  status: 'pending' | 'accepted' | 'revoked' | 'expired' | 'archived';
  alreadyMember: boolean;
  emailMismatch: boolean;
}

/** Builds the browser link for an invitation. The token stays in the fragment, so it never reaches server logs. */
export function invitationLink(origin: string, token: string): string {
  return `${origin}/app/invitation#${encodeURIComponent(token)}`;
}

export function peopleError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    const code = typeof error.error?.code === 'string' ? error.error.code : '';
    const messages: Record<string, string> = {
      InvalidEmail: 'Enter a valid email address.',
      InvalidRole: 'Invite people as Manager, Member or Viewer.',
      AlreadyMember: 'This person is already a member of the workspace.',
      InvitationLimitReached: 'Too many open invitations. Revoke some first.',
      InvitationClosed: 'This invitation is no longer open.',
      InvitationUnavailable: 'This invitation link is not valid.',
      InvitationEmailMismatch:
        'This invitation was sent to a different email. Sign in with the invited account.',
      InvitationExpired: 'This invitation has expired. Ask the workspace owner for a new link.',
      InvitationRevoked: 'This invitation was revoked. Ask the workspace owner for a new link.',
      InvitationAccepted: 'This invitation has already been used.',
      InvitationArchived: 'This workspace has been archived.',
      CannotRemoveSelf: 'You cannot remove yourself. Ask another owner.',
    };
    if (messages[code]) return messages[code];
    if (error.status === 401) return 'Your session ended. Sign in again to continue.';
    if (error.status === 403) return 'Only workspace owners can manage people.';
    if (error.status === 409)
      return typeof error.error?.title === 'string'
        ? error.error.title
        : 'Membership changed. Reload and try again.';
    if (error.status === 422 && typeof error.error?.title === 'string') return error.error.title;
  }
  return 'The request could not be completed. Please try again.';
}

@Injectable({ providedIn: 'root' })
export class PeopleApi {
  private readonly http = inject(HttpClient);
  private readonly origin = inject(API_ORIGIN);

  people(workspacePath: string): Promise<WorkspacePeople> {
    return this.read(`/api/workspaces${workspacePath}/people`);
  }

  invite(workspacePath: string, email: string, role: InviteRole): Promise<CreatedInvitation> {
    return this.send('POST', `/api/workspaces${workspacePath}/invitations`, { email, role });
  }

  revoke(workspacePath: string, invitationId: string): Promise<void> {
    return this.send(
      'POST',
      `/api/workspaces${workspacePath}/invitations/${encodeURIComponent(invitationId)}/revoke`,
      {},
    );
  }

  changeMember(
    workspacePath: string,
    person: WorkspacePerson,
    role: WorkspaceRole,
    status: 'Active' | 'Inactive',
  ): Promise<void> {
    return this.send(
      'PATCH',
      `/api/workspaces${workspacePath}/people/${encodeURIComponent(person.id)}`,
      { role, status, expectedVersion: person.version },
    );
  }

  preview(token: string): Promise<InvitationPreview> {
    return this.send('POST', '/api/invitations/preview', { token });
  }

  accept(token: string): Promise<{ workspaceId: string }> {
    return this.send('POST', '/api/invitations/accept', { token });
  }

  private read<T>(path: string): Promise<T> {
    return firstValueFrom(
      this.http.get<T>(this.origin + path, { withCredentials: true }).pipe(timeout(20000)),
    );
  }

  private async send<T>(method: 'POST' | 'PATCH', path: string, body: unknown): Promise<T> {
    const csrf = await this.read<CsrfResponse>('/api/auth/csrf');
    if (csrf.headerName !== 'X-CSRF-Token' || !csrf.token) throw new Error('Invalid request token');
    return firstValueFrom(
      this.http
        .request<T>(method, this.origin + path, {
          body,
          withCredentials: true,
          headers: { [csrf.headerName]: csrf.token },
        })
        .pipe(timeout(20000)),
    );
  }
}
