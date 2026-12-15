import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { API_ORIGIN } from '../../core/auth/auth';
import { PeopleApi, invitationLink, peopleError } from './people-api';

describe('PeopleApi', () => {
  it('sends invitation tokens only in request bodies, with the CSRF header', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_ORIGIN, useValue: 'https://api.test' },
      ],
    });
    const api = TestBed.inject(PeopleApi);
    const http = TestBed.inject(HttpTestingController);
    const accepted = api.accept('secret-token');
    http
      .expectOne('https://api.test/api/auth/csrf')
      .flush({ headerName: 'X-CSRF-Token', token: 't' });
    await Promise.resolve();
    const request = http.expectOne('https://api.test/api/invitations/accept');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ token: 'secret-token' });
    expect(request.request.headers.get('X-CSRF-Token')).toBe('t');
    expect(request.request.urlWithParams).not.toContain('secret-token');
    request.flush({ workspaceId: 'w' });
    expect(await accepted).toEqual({ workspaceId: 'w' });
    http.verify();
  });

  it('keeps the token in the link fragment and explains invitation errors', () => {
    expect(invitationLink('https://app.test', 'a_b-c')).toBe(
      'https://app.test/app/invitation#a_b-c',
    );
    const mismatch = new HttpErrorResponse({
      status: 403,
      error: { code: 'InvitationEmailMismatch' },
    });
    expect(peopleError(mismatch)).toContain('different email');
    expect(peopleError(new HttpErrorResponse({ status: 403 }))).toBe(
      'Only workspace owners can manage people.',
    );
  });
});
