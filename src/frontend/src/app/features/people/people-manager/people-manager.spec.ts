import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { PeopleApi, WorkspacePeople, WorkspacePerson } from '../people-api';
import { PeopleManager } from './people-manager';

const person = (overrides: Partial<WorkspacePerson>): WorkspacePerson => ({
  id: 'm1',
  userId: 'u1',
  displayName: 'Hữu Lộc Võ',
  email: 'owner@example.test',
  role: 'Owner',
  status: 'Active',
  version: 1,
  joinedAt: '2026-12-01T00:00:00Z',
  isYou: true,
  ...overrides,
});
const flushAsync = () => new Promise((resolve) => setTimeout(resolve));

describe('PeopleManager', () => {
  function setup(people: WorkspacePeople) {
    const api = {
      people: vi.fn().mockResolvedValue(people),
      invite: vi.fn().mockResolvedValue({
        invitation: { id: 'i', email: 'new@example.test', role: 'Member' },
        token: 'a'.repeat(43),
      }),
      revoke: vi.fn().mockResolvedValue(undefined),
      changeMember: vi.fn().mockResolvedValue({}),
    };
    TestBed.configureTestingModule({
      providers: [
        { provide: PeopleApi, useValue: api },
        {
          provide: WorkspaceSession,
          useValue: { path: signal('/w'), workspace: signal({ name: 'Mobile App Team' }) },
        },
      ],
    });
    const fixture = TestBed.createComponent(PeopleManager);
    fixture.detectChanges();
    return { fixture, api };
  }

  it('lets owners create a fragment invite link and change roles', async () => {
    const teammate = person({
      id: 'm2',
      userId: 'u2',
      displayName: 'Lan',
      role: 'Member',
      isYou: false,
      email: 'lan@example.test',
    });
    const { fixture, api } = setup({
      canManage: true,
      members: [person({}), teammate],
      invitations: [],
    });
    await flushAsync();
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.textContent).toContain('lan@example.test');
    // Let ngModel write its initial values before typing.
    await fixture.whenStable();

    const email = element.querySelector<HTMLInputElement>('#invite-email')!;
    email.value = 'new@example.test';
    email.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    element.querySelector<HTMLFormElement>('.invite-form')!.dispatchEvent(new Event('submit'));
    await flushAsync();
    fixture.detectChanges();
    expect(api.invite).toHaveBeenCalledWith('/w', 'new@example.test', 'Member');
    const link = element.querySelector<HTMLInputElement>('input[aria-label="Invite link"]')!;
    expect(link.value).toMatch(/\/app\/invitation#a{43}$/);

    await fixture.whenStable();
    const role = element.querySelector<HTMLSelectElement>('#role-m2')!;
    role.value = 'Viewer';
    role.dispatchEvent(new Event('change'));
    await flushAsync();
    expect(api.changeMember).toHaveBeenCalledWith('/w', teammate, 'Viewer', 'Active');
    // The owner cannot remove themselves from the list.
    const removeButtons = [...element.querySelectorAll<HTMLButtonElement>('button')].filter(
      (b) => b.textContent?.trim() === 'Remove',
    );
    expect(removeButtons[0].disabled).toBe(true);
    expect(removeButtons[1].disabled).toBe(false);
  });

  it('shows a read-only list without emails or controls to other roles', async () => {
    const { fixture } = setup({
      canManage: false,
      members: [person({ email: null, role: 'Member' })],
      invitations: [],
    });
    await flushAsync();
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.querySelector('#invite-email')).toBeNull();
    expect(element.querySelector('select')).toBeNull();
    expect(element.textContent).toContain('Member');
  });
});
