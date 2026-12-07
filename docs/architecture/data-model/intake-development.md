# Persisted workspace and VTT intake

Implemented slice: EF Core 8.0.11/Npgsql 8.0.11, PostgreSQL 16, eight tables, internal OIDC accounts, workspace membership, meeting archive, immutable VTT revisions and human activity records. The authenticated frontend starts at `/app/workspaces` (also linked from the real account page). Existing sample workspace screens remain separate demonstrations. Analysis/queue processing and draft persistence are now implemented in [phase 2A](../analysis-development.md) with synthetic validation; real-model inference, outcome review and handoff remain subsequent gates.

## Database and startup

From the repository root, use the pinned SDK in `global.json`:

```bash
dotnet tool restore
dotnet restore TeamTrace.sln
dotnet build TeamTrace.sln --configuration Release
```

Start PostgreSQL using the existing Compose service with your local `.env` values. Supply `ConnectionStrings__Database` securely to the API process; direct `dotnet run` does not load `.env`. The host connection uses localhost and the published PostgreSQL port, while Compose uses `Host=postgres` and port 5432. Keep database passwords out of version control and command logs.

Apply migrations explicitly (do not run competing migration commands):

```bash
dotnet run --project src/backend/TeamTrace.Api --configuration Release --no-build --no-launch-profile -- --migrate
```

Alternatively use `dotnet ef database update --project src/backend/TeamTrace.Infrastructure` with the same connection configuration. The two original intake migrations create eight tables and harden versions; later analysis/review/handoff/ledger migrations bring the current schema to 15 tables. Reapplying migrations is safe. API/worker startup does not mutate the schema automatically. `/health` is liveness; `/health/ready` requires a reachable configured database and no pending migrations.

Follow [authentication setup](../authentication.md) for Microsoft/Google and trusted HTTPS. On first successful login with persistence configured, issuer+subject maps to one internal user. `/api/auth/me` adds `userId`; it grants no workspace membership. Cookies issued before persistence was enabled need one new sign-in. A disabled internal user cannot access an existing session.

Without a database connection configured, the existing foundation/auth-only workflow remains available for scaffold work; workspace data APIs cannot be used. A configured but unreachable DB is a service failure, not an anonymous fallback or a source of sample data.

## Workspace creation and membership

An active signed-in user can create a workspace at `/app/workspaces`. The API takes a name and a client-generated UUID as `requestId` at `POST /api/workspaces` with the existing session and CSRF token. The workspace, its first active Owner membership, and its creation activity commit together. Sending the same name and request ID again returns the same workspace.

Each account can create up to two workspaces through the app. The API counts workspaces created for that account, including administrative bootstrap workspaces. Membership in a workspace created by someone else does not count. A new request at the limit returns `409 WorkspaceCreationLimitReached`.

After the selected Owner signs in, take their internal `userId` from `/api/auth/me`. Set `Bootstrap__OwnerId` and `Bootstrap__WorkspaceName` securely in the local process, then run:

```bash
dotnet run --project src/backend/TeamTrace.Api --configuration Release --no-build --no-launch-profile -- --bootstrap
```

This administrative command atomically creates a workspace, its Owner membership and activity event, printing the workspace ID. It creates a new workspace each time it runs. Owner membership comes from explicit creation or assignment. Invitation emails remain outside this slice.

All active members can read workspace data. Owner/Manager/Member can create meetings and import sources; only Owner/Manager can archive meetings; Owner manages memberships. Owners may add an already provisioned internal user with `POST /api/workspaces/{workspaceId}/members` and JSON `{ "userId": "...", "role": 2, "status": 0 }`. Role enum values are Owner=0, Manager=1, Member=2, Viewer=3; status Active=0, Inactive=1. PATCH the member URL with the same fields plus `expectedVersion` to change/reactivate a membership. The last active Owner cannot be removed or downgraded. No email-based identity matching is performed.

Mutation requests need the session cookie and a fresh token from `/api/auth/csrf` in `X-CSRF-Token`, including multipart uploads. Browser HTTP development with Secure cookies is not a substitute for the HTTPS auth profile.

## Intake API and supported VTT

The workspace API exposes workspace/member lists, activity, meeting creation/list/detail, archive, transcript-revision list and exact revision content. Lists accept a zero-based `page` (50 rows; revision content has 200 segments per page). Stable ordering uses timestamp plus ID, or segment/revision sequence. Clients must paginate and must not interpret a page as the whole dataset.

Upload `file`, `expectedVersion` (the meeting version), and `reason` as multipart to `/api/workspaces/{workspaceId}/meetings/{meetingId}/transcript-revisions`. File limit: 2 MiB; request limits allow multipart overhead. UTF-8 only; optional UTF-8 BOM is removed. Raw source preserves newline characters; SHA-256 covers the persisted UTF-8 source without BOM. Further revisions require a nonempty reason of at most 1000 characters. A stale meeting version returns 409, including after a lost upload response: reopen the meeting and inspect the latest revision before retrying.

The parser accepts a WEBVTT header followed by a blank line, optional cue IDs, `mm:ss.mmm` / `hh:mm:ss.mmm` ranges, multiline cue content, overlapping cues and voice labels. Missing speaker remains unknown. NOTE, STYLE and REGION blocks are retained in raw source but ignored for speech extraction; cue layout settings are ignored. Cue markup is removed and entities decoded for plain-text display, with raw source retained. This is an intake subset, not a complete WebVTT renderer. Empty speech, invalid ranges/header/encoding and numeric overflow are rejected. Unsupported/malformed input is not logged with its source content.

Meeting creation and upload are separate: a failed upload can leave a valid meeting with no transcript. Import commits revision, segments, meeting version and activity together. Source revisions are append-only through application operations. Archive preserves history and blocks new imports. There are no hard-delete APIs. Phase 5 supplies [tested runtime-role grants and deployment instructions](../../verification/demo-runbook.md) that deny mutation of immutable snapshots/history; provisioning an appropriately restricted login and retention/purge remain deployment decisions. Scoped FKs/Restrict do not turn a database owner/superuser into an append-only user.

## Verification

Set `TEAMTRACE_TEST_DATABASE` to an isolated PostgreSQL database that tests may populate. CI starts a PostgreSQL service and supplies that configuration. Analysis tests additionally require a test-only PostgreSQL role permitted to create isolated temporary test databases and `TEAMTRACE_TEST_RABBITMQ_HOST`; see the analysis runbook. The suite fails rather than silently skipping if PostgreSQL or RabbitMQ is unavailable. It does not drop user databases/tables; analysis fixtures drop only the uniquely named databases they created.

```bash
dotnet build TeamTrace.sln --configuration Release --no-restore -warnaserror
dotnet test TeamTrace.sln --configuration Release --no-build
dotnet format TeamTrace.sln --no-restore --verify-no-changes
pnpm --dir src/frontend exec ng test --watch=false
pnpm --dir src/frontend build
```

For browser validation, build the frontend, start the **test-only** harness, then run the helper in a second terminal:

```bash
dotnet run --project scripts/IntakeBrowserHarness
node scripts/verify-intake-ui.cjs
```

The helper uses an installed Playwright package (`NODE_PATH` may select its installation) and Chromium at `/usr/bin/chromium`, overridable with `CHROME_BIN`. It tests the production frontend against real API handlers/PostgreSQL, creation/upload/read/reload, responsive widths and runtime errors. The harness uses synthetic OIDC and a loopback bridge on port 18899; it is not a deployment server or a production authentication feature. It exits when the helper finishes. Real provider consent, browser sign-in and production TLS remain credential-dependent verification.
