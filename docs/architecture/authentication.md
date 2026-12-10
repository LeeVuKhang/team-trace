# Backend sign-in with Microsoft and Google

Updated: 2026-11-03 (internal account/membership status aligned with merged intake; provider verification remains credential-dependent).

## Scope

The backend implements OpenID Connect (OIDC) sign-in for Microsoft and Google using the ASP.NET Core handler, Authorization Code flow and PKCE. A successful callback creates an encrypted, signed browser session cookie. This follows the [ASP.NET Core OIDC guidance](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-oidc-web-authentication?view=aspnetcore-8.0).

Both providers are disabled by default. Enable either or both through configuration. Disabled providers need no credentials and make no discovery or token requests. Changing provider registration requires restarting the API.

With persistence configured, external sign-in maps issuer+subject to an internal database account and `/api/auth/me` includes `userId`; it grants no TeamTrace workspace role. Active workspace membership is managed separately by the persisted intake slice; see [its runbook](data-model/intake-development.md). Without persistence configuration, the foundation external-identity flow remains available. Angular `/login` and `/account/*` connect to these endpoints. Sample profile/preferences/security pages live under `/demo/account/*` and remain independent of real identity. Password registration/reset, account linking, server-side session revocation, and bearer-token APIs remain unimplemented.

### Microsoft account scope

Microsoft sign-in uses the explicit directory GUID in `Authentication:Microsoft:TenantId`. Configure an app registration for that directory and register the callback as a **Web** redirect URI. With a GUID the implementation validates that tenant-specific issuer only; `common` is the one supported multi-tenant option (below), and `organizations`, `consumers` or arbitrary authority URLs are rejected. A Microsoft directory is not automatically a TeamTrace workspace. See [Microsoft's OIDC authority documentation](https://learn.microsoft.com/en-us/entra/identity-platform/v2-protocols-oidc).

**`common` (user-selected, 2026-12-07).** `Authentication:Microsoft:TenantId=common` accepts personal Microsoft accounts and work/school accounts from any directory; the app registration must use the "Accounts in any organizational directory and personal Microsoft accounts" audience (`AzureADandPersonalMicrosoftAccount`). Discovery for `common` publishes an issuer template, so the API does not trust it: every ID token must carry a GUID `tid` claim, and its `iss` must equal exactly `https://login.microsoftonline.com/{tid}/v2.0` (personal accounts use Microsoft's fixed consumer tenant `9188040d-6c67-4c5b-b112-36a304b66dad`). Signature, audience, lifetime, nonce, state and PKCE checks are unchanged. The stored identity key stays issuer + subject, so the same person in two tenants gets two internal accounts. Signing in still grants no workspace membership; there is currently no tenant allow-list, so any Microsoft account can create an empty internal account. Other values (`organizations`, `consumers`, paths) are rejected; a directory GUID keeps the original single-directory behaviour.

Google uses its fixed discovery authority, `https://accounts.google.com`. Its two documented issuer spellings are validated and normalized to the HTTPS form. Register a **Web application** OAuth client and complete the consent-screen/test-user setup described in [Google's OIDC guide](https://developers.google.com/identity/openid-connect/openid-connect).

## HTTP contract

All `/api/auth` responses carry `Cache-Control: no-store` and `Referrer-Policy: no-referrer`. Errors use the existing ProblemDetails format and `traceId`.

| Method and route | Result |
| --- | --- |
| `GET /api/auth/providers` | Enabled providers and their relative login URLs; an empty array when both are disabled. |
| `GET /api/auth/login/google?returnUrl=/account` | Browser redirect to Google. Only a relative path on the configured frontend origin is accepted. |
| `GET /api/auth/login/microsoft?returnUrl=/account` | Browser redirect to the configured Microsoft directory. |
| `GET /api/auth/callback/google` | Protocol callback handled by the OIDC middleware. |
| `GET /api/auth/callback/microsoft` | Protocol callback handled by the OIDC middleware. |
| `GET /api/auth/me` | Authenticated identity: `provider`, `issuer`, `subject`, optional `name` and `email`; otherwise JSON 401. |
| `GET /api/auth/csrf` | Authenticated request token and header name for logout; sets an HttpOnly antiforgery cookie. |
| `POST /api/auth/logout` | Requires the session cookie and `X-CSRF-Token`; deletes the local session cookie and returns 204. |

The login route returns 404 for an unknown provider, 503 for a known but disabled provider, 400 for an unsafe return path, and 429 after the configured login rate limit. For JSON clients, a denied consent callback returns 403 and invalid callbacks return a generic 400. Callback requests explicitly accepting `text/html` with nonzero quality instead redirect to the configured frontend `/login?error=cancelled` or `/login?error=failed`. Only fixed error codes are included; no provider descriptions, authorization codes, state, or request Host are forwarded. Discovery/network failures use the existing generic server-error handling. No provider error description is returned to the caller.

An absent `returnUrl` defaults to `/`. Absolute URLs, protocol-relative URLs, backslashes, control characters and paths longer than 2,048 characters are rejected. The callback origin comes from configuration, not the request's Host or forwarded headers.

The existing empty processing hub now requires authentication, including its negotiation endpoint. Authentication alone must never authorize future workspace data, confirmation, or handoff operations; those need the still-unresolved membership and permission checks.

## Configuration

Use environment variables with `__` between sections, or .NET development user secrets. The API project has `UserSecretsId=TeamTrace.Api-development`. Do not put secrets into tracked settings. Standard .NET configuration does not automatically read the repository's `.env` file.

| Key | Value |
| --- | --- |
| `Authentication:PublicOrigin` | Browser-facing API HTTPS origin, for example `https://localhost:7080`; no trailing slash or path. |
| `Authentication:FrontendOrigin` | Trusted frontend HTTPS origin, for example `https://localhost:4200`; no trailing slash or path. |
| `Authentication:SessionMinutes` | Fixed session lifetime, default 60; supported range 5–480 minutes. No sliding renewal. |
| `Authentication:LoginAttemptsPerMinute` | Default 20 login requests per remote IP per minute; range 1–1,000. |
| `Authentication:Google:Enabled` | `true` to register Google. |
| `Authentication:Google:ClientId` | Google Web application client ID. |
| `Authentication:Google:ClientSecret` | Supply through a secret store or environment variable. |
| `Authentication:Microsoft:Enabled` | `true` to register Microsoft. |
| `Authentication:Microsoft:TenantId` | Explicit directory GUID (that directory only), or `common` (personal + any directory; see above). |
| `Authentication:Microsoft:ClientId` | Microsoft Web application client ID. |
| `Authentication:Microsoft:ClientSecret` | Supply through a secret store or environment variable. |
| `Cors:AllowedOrigins` | Include the exact frontend origin when API requests cross origins. |

The timeouts and limits above are configurable technical defaults, not product requirements. Invalid enabled-provider settings fail startup and identify the bad configuration key without printing its value.

### Local setup

1. Register the two applications in your Microsoft and Google developer consoles. Obtain their client IDs and secrets. Microsoft also requires the directory GUID.
2. Register these exact Web redirect URIs:
   - Microsoft: `https://localhost:7080/api/auth/callback/microsoft`
   - Google: `https://localhost:7080/api/auth/callback/google`
3. Supply the configuration keys above. Keep client secrets in development user secrets or environment variables. Enable each provider only once its values are present.
4. Ensure the local ASP.NET Core development HTTPS certificate is trusted. Run `dotnet dev-certs https --trust` if needed; this is a local certificate trust change for the developer to perform.
5. Start the API from the repository root:

   ```powershell
   dotnet run --project src/backend/TeamTrace.Api --launch-profile https
   ```

6. Serve the frontend over HTTPS on the same site using the setup below. A basic backend-only smoke test can instead set both origins to `https://localhost:7080` and navigate to `https://localhost:7080/api/auth/login/google?returnUrl=/api/auth/me` (or the Microsoft route). The post-login page then displays the authenticated identity directly.

The original HTTP launch profile remains the default for work with both providers disabled.

### Teammate quick start (shared Microsoft app registration)

The team's Microsoft app registration uses `TenantId=common` and already lists `https://localhost:7080/api/auth/callback/microsoft`, so any developer machine can use it without changing the registration.

1. `copy .env.example .env` if `.env` is absent. Set `MICROSOFT_CLIENT_ID` and `MICROSOFT_CLIENT_SECRET`, getting the secret privately from the registration owner. Keep `MICROSOFT_TENANT_ID=common`.
2. Run `powershell -File scripts/set-local-auth-secrets.ps1`. It copies the values into the API's user secrets, together with `PublicOrigin=https://localhost:7080`, `FrontendOrigin=https://localhost:4200` and the CORS origin. It never prints secret values. Re-run it whenever `.env` changes.
3. Trust the development certificate (`dotnet dev-certs https --trust`), then run `dotnet run --project src/backend/TeamTrace.Api --launch-profile https` and `pnpm --dir src/frontend start:auth`. Open `https://localhost:4200` and choose **Sign in with Microsoft**.
4. Persisted features (workspaces, Outlook) also need `DATABASE_CONNECTION_STRING`. Note that `compose.yaml` attaches PostgreSQL and RabbitMQ only to the `internal` backend network, so their host ports are not reachable from `dotnet run`. For local runs, either use the disposable acceptance stack (`docker compose -f compose.acceptance.yaml up -d`, PostgreSQL on 55435, RabbitMQ on 5675) and point the connection string and `RabbitMq:*` settings at it, or use your own PostgreSQL. Then apply migrations as described in the intake runbook.

With `common`, Outlook connection (`MicrosoftGraph:Enabled=true`) accepts the signed-in account's own verified tenant (`tid`) rather than one configured directory. It still requires the Graph consent to come from the same issuer and subject as the TeamTrace sign-in. Token refresh uses the `common` token endpoint.

### Frontend integration contract

Initiate sign-in by navigating the browser to the API login URL. Do not fetch that redirect with AJAX. After returning to the frontend, fetch `/api/auth/me` with credentials included. Treat 401 as signed out. The frontend may display provider name/email but must not infer TeamTrace permissions from them.

To sign out:

```javascript
const csrfResponse = await fetch(`${apiOrigin}/api/auth/csrf`, { credentials: 'include' });
if (!csrfResponse.ok) throw new Error('Could not prepare sign-out');
const csrf = await csrfResponse.json();
const logoutResponse = await fetch(`${apiOrigin}/api/auth/logout`, {
  method: 'POST',
  credentials: 'include',
  headers: { [csrf.headerName]: csrf.token },
});
if (!logoutResponse.ok) throw new Error('Could not sign out');
```

API and frontend must use HTTPS and share the same site for the current cookie policy. Different localhost HTTPS ports work. An unrelated cross-site frontend is unsupported by this cookie design, even if its origin is listed in CORS.

## Session and deployment behavior

- The `__Host-TeamTrace.Session` cookie is HttpOnly, Secure, has path `/`, no Domain attribute, and SameSite=Lax. It is a browser session cookie with a fixed server-validated expiry. OIDC nonce/correlation cookies use SameSite=None and Secure to survive the provider callback. The antiforgery cookie uses SameSite=Strict.
- The handler verifies the provider signature, issuer, audience, lifetime, nonce, state and correlation cookie. PKCE binds the authorization code to the initiating request. Callback code replay fails after correlation cookies are consumed.
- Provider, issuer, subject, available display fields and, when persistence is configured, the mapped `internal_user_id` enter the session. The external identity key is issuer plus subject. Email is optional display data and never links two accounts. Provider roles/groups are discarded. Persisted sessions validate internal user activity; enabling persistence requires a new sign-in for older cookies without the internal ID.
- Tokens are not persisted in the cookie or sent to the frontend. Scopes are only `openid profile email`; the application does not request offline access, Teams/Graph data, Gmail or Drive access.
- Logout ends this browser's TeamTrace session. It does not sign the user out of Microsoft/Google, revoke the upstream grant, or invalidate a copied cookie on another device. Such a copy can remain valid until expiry. Central session revocation requires a separate server-side store/design.
- On a restarted host with a provider disabled, sessions belonging to that disabled provider are rejected. Other configuration changes also require a restart.
- ASP.NET Core Data Protection protects session/state cookies. A deployment must persist and protect its key ring, and share it across API replicas using the same application discriminator. Ephemeral containers can otherwise invalidate sessions on restart or across replicas. The intake database does not replace the Data Protection key ring or provide central session revocation.
- The stock development Compose stack serves HTTP and is not an OAuth deployment. For TLS termination at a proxy, configure trusted forwarded headers so ASP.NET Core sees the real HTTPS scheme (needed by antiforgery), and expose only the intended ingress. The authentication implementation does not trust arbitrary forwarded headers. The external callback origin remains explicitly configured.
- The rate limiter uses the remote IP seen by ASP.NET Core. Without trusted proxy configuration, clients behind one proxy share its quota. This limiter is per API process, not a distributed quota.
- Framework authentication payload logs are filtered; the application logs only the provider and trace ID on sign-in failure. Do not enable request-query/body logging at the reverse proxy for callback URLs, which carry authorization codes and state.

## Verification

The final Release build passes with zero warnings/errors; all 89 backend tests pass (85 API integration, 3 domain, 1 application), and formatting verification passes. NuGet's configured advisory source reports no known vulnerable packages for the API, including transitive dependencies.

The integration tests exercise the real ASP.NET Core OIDC and cookie handlers against synthetic RSA-signed provider responses. They verify successful code exchange for both providers, PKCE verification, cookie creation, identity fields, CSRF-protected logout, callback replay, cross-provider state rejection, invalid issuer/audience/signature/nonce/expiry, redirect validation, session expiry/tampering, optional profile fields, disabled providers, login rate limits, protected endpoints and startup validation. Tests require no provider credentials or external services.

```powershell
dotnet restore TeamTrace.sln
dotnet build TeamTrace.sln --configuration Release --no-restore -warnaserror
dotnet test TeamTrace.sln --configuration Release --no-build
dotnet format TeamTrace.sln --no-restore --verify-no-changes
dotnet list src/backend/TeamTrace.Api/TeamTrace.Api.csproj package --include-transitive --vulnerable
```

Real Microsoft/Google browser sign-in, consent settings and deployed TLS/proxy behavior have not been verified. Frontend integration is covered by mocked HTTP tests and the browser checks described below. They require registered applications and deployment configuration. The only new package is `Microsoft.AspNetCore.Authentication.OpenIdConnect` 8.0.30, matching the existing ASP.NET Core package/runtime line; no custom token cryptography or identity-provider SDK was added to application code.

## Angular setup and behavior

The normal HTTP dev command remains available for demo work. To use actual provider
sign-in locally, serve Angular and the API over HTTPS on localhost. From the repository
root, prepare a local development certificate (do not commit certificates or private keys):

```powershell
New-Item -ItemType Directory -Force secrets
# Trust changes are performed by the developer on their own machine.
dotnet dev-certs https --trust
dotnet dev-certs https --export-path ./secrets/localhost.pem --format PEM --no-password
```

In separate terminals, after supplying provider settings through environment variables
or .NET user secrets:

```powershell
dotnet run --project src/backend/TeamTrace.Api --launch-profile https
pnpm --dir src/frontend start:auth --ssl-cert ../../secrets/localhost.pem --ssl-key ../../secrets/localhost.key
```

Set `Authentication:PublicOrigin=https://localhost:7080`,
`Authentication:FrontendOrigin=https://localhost:4200`, and
`Cors:AllowedOrigins:0=https://localhost:4200`. Register the provider callback URIs
listed above. The `.env` file is not loaded automatically by `dotnet run`. Client
secrets belong only on the API; no frontend environment contains credentials.

Frontend API origins are build configuration values: development uses
`http://localhost:8080`, auth uses `https://localhost:7080`, and production uses
relative `/api/auth/*` URLs. The existing HTTP Compose stack remains a demo/development
stack. Production authentication still requires trusted TLS/proxy and Data Protection
configuration as described above.

- `/login` shows enabled providers, a provider choice and one Continue action. An empty
  list means sign-in is not configured; a failed request offers retry.
- After sign-in, the default destination is `/account/profile`. The frontend retains
  allowlisted account and workspace destinations.
- Real profile fields are read-only and may be absent. Provider identity grants no
  membership or workspace permission. No account record is created.
- `/me` checks are coalesced. Protected route entry, focus, visibility and an HTTP 401
  from a session-protected request verify the session. A visible workspace also checks
  in the background every 30 seconds. A confirmed expiry replaces the current view
  with `/session-ended`, which links to sign-in and redirects there after five seconds.
  The return destination is validated again. Foreground network failures offer retry.
- Logout fetches a fresh CSRF token and sends it in `X-CSRF-Token`. Only 204 confirms
  logout; 401 means the session has already ended. Other failures offer retry. A late
  pre-logout `/me` response cannot restore signed-in state.
- `/signup` and `/signup-ready` redirect to sign-in guidance; `/forgot-password` and
  `/reset-ready` explain that passwords are managed at the provider.
- `/workspaces`, `/w/:workspaceId/*`, and `/demo/account/*` remain usable without
  authentication or a reachable API. Demo profile edits never modify real identity.
  `/account/notifications` redirects to demo notification preferences.

### Credential-dependent acceptance

Once an application is registered, verify each enabled provider on the trusted HTTPS
origins: successful login, denied consent, page reload, profile/security navigation,
logout and a subsequent `/me` returning 401. Confirm the provider-disabled empty state
and expired-session sign-in message. Do not mark this checklist complete based on
synthetic provider tests or mocked browser responses.

### Verification for the Angular connection

The September 28 run passed 63 frontend tests, 89 backend tests, production and auth
configuration builds, backend formatting, changed-frontend formatting, and `git diff --check`. The full frontend formatting check reports a pre-existing issue in `features/search/pages/search-page/search-page.ts`; that file is unchanged.
The production build retains three existing SCSS budget warnings in dashboard, landing,
and app shell; the new auth styles remain within budget.

[The browser check](../../scripts/verify-auth-ui.cjs) uses an installed Playwright package
and Microsoft Edge. With the production frontend already built, start a dedicated API
with both providers disabled, then run from the repository root:

```powershell
# Terminal 1: these settings affect this process only.
$env:Authentication__Google__Enabled='false'
$env:Authentication__Microsoft__Enabled='false'
dotnet run --project src/backend/TeamTrace.Api --configuration Release --no-build --no-launch-profile -- --urls http://127.0.0.1:8088 --environment Production

# Terminal 2: make an installed Playwright package resolvable by Node.
# If it is outside the project, set NODE_PATH to its parent node_modules directory.
node scripts/verify-auth-ui.cjs
```

The helper starts an ephemeral loopback static server, verifies the actual disabled-provider
API, then intercepts HTTP with synthetic identity/session responses. It checks keyboard
selection, reload, navigation, failed logout/retry, CSRF, unavailable/expired sessions,
legacy redirects, error focus, and demo storage preservation. Login and account screenshots
at 320/768/1440px, plus a JSON report, are written to the ignored
`tests/frontend/TestResults/auth-ui/` directory. The run passed with no JavaScript runtime
errors or horizontal overflow. These checks do not validate real provider consent,
secure cookies in a browser, screen-reader coverage, or production deployment.

For optional personal calendar import and Outlook exports, see the separate [Microsoft Outlook consent and operations runbook](microsoft-outlook.md).
