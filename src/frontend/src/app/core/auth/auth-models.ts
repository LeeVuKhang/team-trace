export type AuthProviderId = 'microsoft' | 'google';
export interface AuthProvider {
  id: AuthProviderId;
  loginUrl: string;
}
export interface ExternalIdentity {
  provider: AuthProviderId;
  issuer: string;
  subject: string;
  name: string | null;
  email: string | null;
  microsoftGraphEnabled?: boolean;
}
export type AuthSession =
  | { status: 'unknown' | 'checking' | 'anonymous' | 'expired' | 'unavailable' }
  | { status: 'authenticated'; identity: ExternalIdentity };
export interface CsrfResponse {
  token: string;
  headerName: string;
}
export type AccountSection = 'profile' | 'security';

export function accountSection(value: string | null | undefined): AccountSection | null {
  return value === 'profile' || value === 'security' ? value : null;
}

export function accountReturnUrl(value: string | null | undefined): string {
  if (
    value === '/account/profile' ||
    value === '/account/security' ||
    value === '/app/workspaces' ||
    value === '/app/invitation'
  )
    return value;
  if (!value || /[\s%\\]/u.test(value)) return '/account/profile';
  const id = '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}';
  const root = '/app/workspaces/' + id;
  const [path, query] = value.split('?');
  if (path === '/app/workspaces' || new RegExp('^' + root + '(?:/|$)').test(path)) {
    const section = accountSection(new URLSearchParams(query).get('account'));
    // The OIDC return allowlist already accepts the legacy account entry points.
    if (section) return '/account/' + section;
  }
  const meeting = 'meetings/' + id;
  const revision = '(?:\\?revision=' + id + ')?';
  const deep = new RegExp(
    '^' +
      root +
      '(?:/home|/review|/meetings|/calendar|/history|/settings(?:/(?:general|members|integrations))?' +
      '|/integrations(?:/[a-z][a-z0-9-]{0,63})?' +
      '|/decisions(?:\\?meetingId=' +
      id +
      ')?' +
      '|/' +
      meeting +
      '(?:/transcript' +
      '(?:\\?revision=' +
      id +
      '(?:&segment=[1-9][0-9]{0,6})?)?' +
      '|/runs/' +
      id +
      '|/outcomes/' +
      id +
      revision +
      ')?' +
      ')?$',
  );
  return deep.test(value) ? value : '/account/profile';
}
export function providerLabel(id: AuthProviderId): string {
  return id === 'microsoft' ? 'Microsoft' : 'Google';
}
