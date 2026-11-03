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
}
export type AuthSession =
  | { status: 'unknown' | 'checking' | 'anonymous' | 'unavailable' }
  | { status: 'authenticated'; identity: ExternalIdentity };
export interface CsrfResponse {
  token: string;
  headerName: string;
}
export function accountReturnUrl(value: string | null | undefined): string {
  if (value === '/account/profile' || value === '/account/security' || value === '/app/workspaces')
    return value;
  if (!value || /[\s%\\]/u.test(value)) return '/account/profile';
  const id = '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}';
  const deep = new RegExp(
    `^/app/workspaces/${id}/meetings/${id}(?:/runs/${id}|/outcomes/${id}(?:\\?revision=${id})?)?$`,
  );
  return value && deep.test(value) ? value : '/account/profile';
}
export function providerLabel(id: AuthProviderId): string {
  return id === 'microsoft' ? 'Microsoft' : 'Google';
}
