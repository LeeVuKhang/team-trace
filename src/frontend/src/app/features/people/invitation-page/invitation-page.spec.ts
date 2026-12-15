import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from '../../../core/auth/auth';
import { PeopleApi } from '../people-api';
import { InvitationPage, pendingInvitationKey } from './invitation-page';

const token = 'T'.repeat(43);
const flushAsync = () => new Promise((resolve) => setTimeout(resolve));

describe('InvitationPage', () => {
  afterEach(() => {
    sessionStorage.removeItem(pendingInvitationKey);
    history.replaceState(null, '', '/');
  });

  function setup(status: 'authenticated' | 'anonymous') {
    const api = {
      preview: vi.fn().mockResolvedValue({
        workspaceName: 'Mobile App Team',
        role: 'Member',
        invitedBy: 'Hữu Lộc Võ',
        expiresAt: '2026-12-21T00:00:00Z',
        status: 'pending',
        alreadyMember: false,
        emailMismatch: false,
      }),
      accept: vi.fn().mockResolvedValue({ workspaceId: 'w1' }),
    };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: PeopleApi, useValue: api },
        {
          provide: AuthService,
          useValue: { refreshSession: vi.fn().mockResolvedValue({ status }) },
        },
      ],
    });
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    return { api, navigate };
  }

  it('keeps the token across sign-in without leaving it in the address bar', async () => {
    history.replaceState(null, '', '/app/invitation#' + token);
    const { api } = setup('anonymous');
    const fixture = TestBed.createComponent(InvitationPage);
    await flushAsync();
    fixture.detectChanges();
    expect(location.hash).toBe('');
    expect(sessionStorage.getItem(pendingInvitationKey)).toBe(token);
    expect(fixture.nativeElement.textContent).toContain('Sign in to continue');
    expect(api.preview).not.toHaveBeenCalled();
  });

  it('accepts a stored invitation after sign-in and opens the workspace', async () => {
    sessionStorage.setItem(pendingInvitationKey, token);
    const { api, navigate } = setup('authenticated');
    const fixture = TestBed.createComponent(InvitationPage);
    await flushAsync();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Join Mobile App Team');
    fixture.nativeElement.querySelector('button').click();
    await flushAsync();
    expect(api.accept).toHaveBeenCalledWith(token);
    expect(navigate).toHaveBeenCalledWith(['/app/workspaces', 'w1', 'home']);
    expect(sessionStorage.getItem(pendingInvitationKey)).toBeNull();
  });
});
