import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { IntakeApi } from './intake-api';
import { API_ORIGIN } from '../../core/auth/auth';

describe('IntakeApi', () => {
  let api: IntakeApi;
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_ORIGIN, useValue: 'https://localhost:7080' },
      ],
    });
    api = TestBed.inject(IntakeApi);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('reads persisted data with cookie credentials', async () => {
    const pending = api.read('/abc/meetings');
    const request = http.expectOne('https://localhost:7080/api/workspaces/abc/meetings');
    expect(request.request.withCredentials).toBe(true);
    request.flush([]);
    expect(await pending).toEqual([]);
  });
  it('obtains a fresh CSRF token before each mutation', async () => {
    const body = new FormData();
    body.append('expectedVersion', '2');
    const pending = api.write('/abc/meetings/m/transcript-revisions', body);
    http
      .expectOne('https://localhost:7080/api/auth/csrf')
      .flush({ token: 'fresh-token', headerName: 'X-CSRF-Token' });
    await Promise.resolve();
    const upload = http.expectOne(
      'https://localhost:7080/api/workspaces/abc/meetings/m/transcript-revisions',
    );
    expect(upload.request.headers.get('X-CSRF-Token')).toBe('fresh-token');
    expect(upload.request.body).toBe(body);
    expect(upload.request.withCredentials).toBe(true);
    upload.flush({ revisionNo: 2 });
    expect(await pending).toEqual({ revisionNo: 2 });
  });
  it('rejects unexpected CSRF headers instead of sending a mutation', async () => {
    const pending = api.write('/abc/meetings', {});
    http
      .expectOne('https://localhost:7080/api/auth/csrf')
      .flush({ token: 'token', headerName: 'Authorization' });
    await expect(pending).rejects.toThrow('Could not prepare request.');
  });
});
