# Workspace and account UI

The Angular sample now supports multiple workspaces, workspace settings, people,
integration configuration previews, personal settings, notifications, search, and
help. These additions implement the approved UI proposal; they do not establish
new mandatory product requirements or completed backend capabilities.

## Navigation

- `/workspaces`: find, create, and open a workspace.
- `/w/:workspaceId/home`: the selected workspace's next review action.
- `/w/:workspaceId/settings/general`: name and description.
- `/w/:workspaceId/settings/members`: members and sample invitations.
- `/w/:workspaceId/settings/integrations`: Jira and Teams configuration previews.
- `/w/:workspaceId/notifications`: workspace notifications and read state.
- `/w/:workspaceId/search?q=...`: local meetings, outcomes, and history search.
- `/demo/account/profile`, `/demo/account/notifications`, `/demo/account/security`: sample personal settings.
- `/account/profile`, `/account/security`: separate real sign-in identity and logout; require a session.
- `/account/notifications`: redirects to the real account profile. Demo notification preferences live at `/demo/account/notifications`.
- `/help`: guidance for the transcript, review, confirmation, and handoff workflow.

Existing meeting, review, confirmed, handoff, and history routes now live under
the workspace prefix. Legacy links redirect to `product-team`. An unknown
workspace displays an unavailable state rather than silently selecting another
workspace. Account settings apply across workspaces.

Opening the account from the production sidebar shows Profile and Security in a side panel over the current page. Close or Escape returns to the same search, draft and scroll position. Direct account URLs still open the standalone view with a link to Workspaces.

## Interaction and components

Preserve the existing light canvas, teal primary action, Manrope headings, and DM
Sans body. The primary action is unique to the active page or dialog. Less common
actions appear through contextual menus; workspace settings and personal settings
have separate navigation. The settings navigation becomes a select on mobile.

Shared presentation components provide buttons, page headers, form fields,
settings sections, list toolbars, filter groups, feedback, empty states, disclosure
menus, and native modal dialogs. They accept inputs and emit events, without
depending on feature state. Native controls retain keyboard operation and labels.

## Data and preview boundaries

`WorkspaceDirectory` owns the v3 browser-session directory, profile, preferences,
and active workspace. `SampleWorkspace` exposes review operations for the active
workspace. Meetings, confirmed records, audit events, members, invitations,
integrations, and notifications are stored separately for each workspace.

The v2 session is migrated into Product team. Its original storage key is retained
as a backup. New changes persist under `teamtrace-sample-workspace-v3`. Storage
failure leaves the application usable in memory and displays a temporary-data
notice. Imported transcript text is held in memory per workspace and is never
included in the directory's stored data.

Role labels do not implement a permission matrix. Invitations do not send email.
Integration previews accept non-secret configuration only, reject URLs containing
credentials or query parameters, and do not connect to Jira or Teams. Profile
changes do not change a real sign-in address. Real sign-in and logout live under `/account/*`; sample settings never update that identity. Password management stays with Microsoft/Google, and cross-device session revocation is not implemented.

Review evidence and existing history are preserved. Saving a draft does not
confirm it; only confirmed tasks can enter a handoff preview. A clipboard copy
does not create external tasks. Notification preferences affect new sample
notifications; existing notifications remain visible. There is no email, push,
or real-time notification delivery.

## Verification

Run from the repository root with the Angular-compatible Node and pinned pnpm:

```powershell
pnpm --dir src/frontend exec ng test --watch=false
pnpm --dir src/frontend build
pnpm --dir src/frontend exec prettier --check "src/**/*.{ts,html,scss}"
git diff --check
```

`src/frontend/scripts/qa-workspaces.cjs` exercises browser interactions and four
viewport widths. It needs Playwright supplied by the local runtime, without adding
it to the application's runtime dependencies. Set `NODE_PATH` to the directory
containing that package. Start the application on port 4300, then run:

```powershell
node src/frontend/scripts/qa-workspaces.cjs
```

Optional environment variables: `TEAMTRACE_BASE_URL`, `TEAMTRACE_BROWSER_PATH`, and
`TEAMTRACE_QA_DIR`. The default report and screenshots directory is the parent
workspace's `artifacts/teamtrace-workspaces`. The browser script records results
in `verification.json`; inspect its `passed` field instead of assuming completion.

Design references: [Jira navigation](https://support.atlassian.com/jira-software-cloud/docs/what-is-the-new-navigation-in-jira/)
and [personal settings](https://support.atlassian.com/jira-software-cloud/docs/manage-your-jira-personal-settings/).

## Delivery validation status

The original workspace delivery passed 20 tests and an initial browser smoke test.
The full business-interaction script was stopped at the user's request and remains
unverified.

The September 26 UI polish passes 26 unit/routing tests, the production build, and
a separate presentation/keyboard check across 23 routes at five viewport widths.
This new check does not rerun the entire workspace business-interaction script.
See [UI accessibility notes](accessibility-polish.md) for changes and verification.
