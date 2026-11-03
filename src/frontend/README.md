# TeamTrace Web

The Angular application is organized by responsibility:

```text
src/app/
  core/       Singleton configuration, auth state, HTTP interceptors
  layout/     Application shell and router outlets
  features/   Lazy-loaded business areas
  shared/     Reusable presentational code with no feature dependencies
```

Run the application:

```powershell
pnpm install --frozen-lockfile
pnpm start
```

Verify changes:

```powershell
pnpm exec ng test --watch=false
pnpm build
```

Use Angular CLI generators for new components and services so naming and project configuration remain consistent.


The workspace UI and `/demo/account/*` settings use local sample data. Real sign-in at `/login` and read-only account pages at `/account/profile` and `/account/security` use backend cookie sessions. They do not grant workspace permissions. Start at `/workspaces`, or use
`/w/product-team/home` for the original sample. See
[workspace UI notes](../../docs/ui/workspaces.md) for routes, reusable components,
storage migration, preview boundaries, and browser QA instructions.

## Authentication development

From the repository root, follow [authentication setup](../../docs/architecture/authentication.md)
to prepare HTTPS certificates and provider settings, then run the API HTTPS profile and
`pnpm --dir src/frontend start:auth`. Pass the certificate/key arguments documented there.
The normal `pnpm start` remains HTTP development against `http://localhost:8080`;
`start:auth` uses `https://localhost:7080`. Production requests use the same origin.

`core/auth` owns external identity in memory. It does not read or write the sample
workspace stores or persist auth payloads in browser storage. Cookies are managed
by the backend. The real account guard rechecks `/me` on entry; the account page
rechecks on window focus and visibility. A 401 means signed out; network errors
show a retry state. Sign-out obtains a new CSRF token and requires a 204 response.

The unit suite mocks HTTP, while backend tests exercise synthetic OIDC providers.
Neither establishes a successful Microsoft/Google login with registered applications.

## Persisted analysis and review

`/app/workspaces` now links real meeting/run/outcome URLs under `/app/workspaces/:workspaceId/meetings/:meetingId`. They support analysis, exact evidence, immutable correction, member assignment, review and history independently of sample stores. See [persisted review routes/testing](../../docs/ui/persisted-review.md) for API additions, conflict/session behavior and the real API/DB/broker/worker browser harness. Synthetic OIDC/model validation does not establish real provider consent or model quality.
