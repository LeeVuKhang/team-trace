import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { API_ORIGIN } from '../../../core/auth/auth';
import {
  NotificationBell,
  NotificationItem,
  notificationLink,
  notificationText,
} from './notification-bell';

const item = (overrides: Partial<NotificationItem>): NotificationItem => ({
  id: 'n1',
  workspaceId: 'w',
  workspaceName: 'Mobile App Team',
  action: 'AnalysisSucceeded',
  actorName: null,
  meetingId: 'm',
  meetingTitle: 'Sprint planning',
  outcomeId: null,
  occurredAt: '2026-12-14T08:00:00Z',
  unread: true,
  ...overrides,
});
const flushAsync = () => new Promise((resolve) => setTimeout(resolve));

describe('NotificationBell', () => {
  it('words automatic results and teammate actions and links to their source', () => {
    expect(notificationText(item({}))).toBe('AI drafts are ready for review');
    expect(notificationText(item({ action: 'OutcomeConfirmed', actorName: 'Lan' }))).toBe(
      'Lan confirmed an outcome',
    );
    expect(notificationLink(item({ outcomeId: 'o' }))).toEqual([
      '/app/workspaces',
      'w',
      'meetings',
      'm',
      'outcomes',
      'o',
    ]);
    expect(notificationLink(item({ action: 'InvitationAccepted', meetingId: null }))).toEqual([
      '/app/workspaces',
      'w',
      'settings',
      'members',
    ]);
  });

  it('shows the unread badge and marks the feed seen when opened', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: API_ORIGIN, useValue: 'https://api.test' },
      ],
    });
    const fixture = TestBed.createComponent(NotificationBell);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    await flushAsync();
    http
      .expectOne('https://api.test/api/notifications')
      .flush({ unreadCount: 3, items: [item({})] });
    await flushAsync();
    fixture.detectChanges();
    const button = fixture.nativeElement.querySelector('button.bell') as HTMLButtonElement;
    expect(button.getAttribute('aria-label')).toBe('Notifications, 3 unread');
    expect(fixture.nativeElement.querySelector('.badge').textContent.trim()).toBe('3');

    button.click();
    http
      .expectOne('https://api.test/api/notifications')
      .flush({ unreadCount: 3, items: [item({})] });
    await flushAsync();
    http
      .expectOne('https://api.test/api/auth/csrf')
      .flush({ headerName: 'X-CSRF-Token', token: 't' });
    await flushAsync();
    const seen = http.expectOne('https://api.test/api/notifications/seen');
    expect(seen.request.headers.get('X-CSRF-Token')).toBe('t');
    seen.flush(null);
    await flushAsync();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.badge')).toBeNull();
    expect(fixture.nativeElement.querySelector('.panel').textContent).toContain(
      'AI drafts are ready for review',
    );
    fixture.destroy();
    http.verify();
  });
});
