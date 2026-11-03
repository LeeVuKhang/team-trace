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
  return value === '/account/security' || value === '/app/workspaces' ? value : '/account/profile';
}
export function providerLabel(id: AuthProviderId): string {
  return id === 'microsoft' ? 'Microsoft' : 'Google';
}
