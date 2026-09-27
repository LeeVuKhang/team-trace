# Shared presentation components

Updated: 2026-09-27.

## Changes

- Move legacy primary/quiet actions in Landing, Auth, Home, Meetings, Review, Handoff, History and system pages onto the existing `ttButton` directive. Remove the duplicate global primary-button implementation.
- Use `PageHeader` for the meeting/review/handoff/history pages and Home, including missing-record states. Descriptions can project dynamic content; an empty eyebrow is omitted.
- Use `FormField` in Auth, transcript import and outcome editing. Keep native controls, existing signal-form bindings, validation conditions, template references and handlers. Connect errors/hints to controls and allow a secondary action beside the label.
- Use `Feedback` for Auth error summaries, transcript errors, draft errors and handoff status. An explicit `focusOnShow` option gives the Auth error summary focus after it renders.
- Use `EmptyState` with its panel appearance for Home, the review inbox and confirmed outcomes.
- Consolidate duplicated meeting/review list styles, headings, buttons and form styles. Keep page-specific layouts and the light green theme.

The [shared UI guide](../../src/frontend/src/app/shared/README.md) describes the component contracts and usage.

## Boundaries

The work preserves the earlier responsive and keyboard changes. No dependencies, routes, business rules, API contracts, stores, backend files, schema or database configuration were changed in this refactor. A before/after source comparison found all 23 feature class bodies and all 38 captured backend/core files unchanged. Feature TypeScript changes register presentation imports only.

The browser checks use a fresh, disposable session. Their draft edits, confirmation and transcript preview affect only synthetic sample data in that session. They do not establish backend persistence, real authentication, AI processing or external handoff.

## Verification

- All 26 unit/routing tests pass; production build passes.
- The existing accessibility check passes for 23 routes at five widths (320, 375, 768, 1024 and 1440px), including focus, named controls, overflow and one-primary-action checks. Its session data remains unchanged.
- Component integration checks cover signup error labels/descriptions and focus; password visibility; the projected password-reset link; task and non-task draft editing; file validation and original-text preview; confirmation and handoff selection/status. Saved drafts remain pending and keep their original source evidence. No runtime errors or data-submission requests were recorded.
- Mobile Auth errors, mobile draft editing and desktop Home screenshots were visually inspected.
- Four existing component-style budget warnings remain; the 8 kB error limits were not changed. Auth styles fell from about 6.03 to 5.00 kB and Home from 5.63 to 5.03 kB.
- Changed-file formatting and whitespace checks pass. The repository-wide formatting check still reports the previously existing issue in the untouched `search-page.ts`.

This is focused Edge/Chromium verification, not manual screen-reader or cross-browser certification. The older full workspace interaction script was not rerun.

## Reproduce

From the repository root:

```powershell
pnpm --dir src/frontend exec ng test --watch=false
pnpm --dir src/frontend build
git diff --check
```

With the frontend running on port 4300 and the local Playwright package available through `NODE_PATH`:

```powershell
node src/frontend/scripts/qa-accessibility.cjs
node src/frontend/scripts/qa-components.cjs
```

Both scripts accept `TEAMTRACE_BASE_URL`, `TEAMTRACE_BROWSER_PATH` and `TEAMTRACE_QA_DIR`. The component script writes to `artifacts/teamtrace-component-standardization/forms` in the parent workspace by default. Inspect `verification.json` and its `passed` field; a screenshot alone is not evidence of a successful run.
