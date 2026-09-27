# UI polish and keyboard access

Updated: 2026-09-26.

## Changes

- Use the navigation drawer through 960px and the compact settings selector through 1100px. This gives content room on tablets. The drawer has a visible close button.
- Keep evidence previews visible in the stacked mobile Home layout. Allow headings, shared page actions, review columns, and the transcript file picker to fit narrow screens.
- Darken secondary text and input borders while retaining the light green theme and one primary action per screen.
- Let Tab leave disclosure menus and outside clicks keep their target's focus. Escape and action selection restore the trigger. The workspace menu stays within the sidebar.
- Keep Tab and Shift+Tab inside dialogs; expose their descriptions and restore focus on closing. A nested menu handles its own Escape before the drawer closes.
- Make Skip to content focus the current page without navigating to the base URL. Page navigation focuses the main content; query-only changes keep search focus. Announce active navigation links.
- Preserve visible focus when crossing a navigation breakpoint. Keep reduced-motion support and focus outlines for scrollable transcript regions.

Only presentation, focus management, and their checks changed. Routes, business decisions, role rules, frontend stores, API contracts, backend code, and database configuration are unchanged. No new dependencies were added.

## Verification

- 26 unit/routing tests pass, including menu-focus and skip-link regressions.
- Prettier passes for every changed file, and the diff has no whitespace errors. The repository-wide formatting check still flags the unchanged search-page.ts; its HEAD version has the same formatting issue.
- Production build passes. Four component-style warnings remain (auth, landing, shell, Home); all are below the existing 8 kB error limit. Budget limits were not changed.
- Edge/Chromium browser checks pass for 23 routes at 320, 375, 768, 1024, and 1440 CSS pixels: 115 page/viewport combinations. No horizontal page overflow, unnamed visible controls, or competing primary actions were found in these sample views.
- Keyboard checks cover menu entry/exit, forward and reverse dialog/drawer traversal, nested Escape, trigger restoration, skip link, route focus, search focus, and breakpoint changes.
- Shared secondary text measures 4.88–5.53:1 against its four backgrounds; input borders measure 3.82:1 against white.
- Browser verification leaves session data byte-for-byte unchanged and records no runtime errors or data-submission requests.
- Screenshots were visually inspected for tablet People, mobile Home and outcome review, and desktop Home and People.

This is focused presentation and keyboard verification in Edge/Chromium. It is not a complete WCAG audit, manual screen-reader test, or cross-browser certification. The older full workspace interaction script has not been rerun.

## Reproduce

From the repository root:

```powershell
pnpm --dir src/frontend exec ng test --watch=false
pnpm --dir src/frontend build
pnpm --dir src/frontend exec prettier --check "src/**/*.{ts,html,scss}" scripts/qa-accessibility.cjs
git diff --check
```

Start the frontend on port 4300 and make the existing local Playwright package available through `NODE_PATH`, as with `qa-workspaces.cjs`. Then run:

```powershell
node src/frontend/scripts/qa-accessibility.cjs
```

Optional environment variables: `TEAMTRACE_BASE_URL`, `TEAMTRACE_BROWSER_PATH`, `TEAMTRACE_QA_DIR`. Reports and screenshots default to `artifacts/teamtrace-ui-accessibility` in the parent workspace. Read the `passed` flag in `verification.json`; output files from a failed run do not establish success.

## Implementation references

- [W3C disclosure navigation pattern](https://www.w3.org/WAI/ARIA/apg/patterns/disclosure/examples/disclosure-navigation/): retain native links/buttons, support Tab and Escape, and expose expansion/current-page state.
- [Angular afterRenderEffect](https://angular.dev/api/core/afterRenderEffect): focus menu content after Angular has rendered its expanded state.
