# Workspace Overview design handoff

This standalone React/Vite prototype is the visual reference for TeamTrace's
Workspace Overview. It uses sample data, has no backend, and is not the Angular
app in [`src/frontend`](../../src/frontend/README.md).

## Open the reference

From the repository root, with Node.js 24:

```sh
cd design/workspace-home
npm ci
npm run dev
```

Open the local URL printed by Vite at `/`. For a production preview, run
`npm run build` and then `npx vite preview`. The featured meeting, search and
meeting rows open sample dialogs; the transcript picker does not upload data.

## Recreate the visual system

| Area | Reference |
| --- | --- |
| Typography | Plus Jakarta Sans Variable; use the heading, label and supporting-copy hierarchy in [overview.css](src/overview.css). |
| Colors | Canvas `#f6f8fc`; sidebar `#101b32`; white surfaces; primary `#244fd4`; text `#14213b`; secondary text `#52627c`; border `#e1e7f0`. Use readable status labels as well as color. |
| Shell | Desktop navigation is 240px wide, with breadcrumb, search and one primary action in the topbar. At 1024px the sidebar shrinks to 190px and panels stack; at 720px navigation wraps above content. |
| Page | Keep the order: heading and date, featured meeting, three compact metrics, then recent meetings and activity. The heading and action should describe the actual page elsewhere in the app, not repeat overview content. |
| Components | Reference the button, card, tabs, status tag, table, modal and focus styles in [overview.jsx](src/overview.jsx), [overview.css](src/overview.css) and [base.css](src/base.css). Banner artwork is in [trace-ribbon.jpg](public/trace-ribbon.jpg). |

## Apply to Angular without changing behavior

1. Port colors, type, spacing and focus styles to Angular's shared presentation
   layer. Reuse [existing shared components](../../src/frontend/src/app/shared/README.md);
   do not transplant React, Ant Design or the fixture data.
2. Start with the authenticated workspace shell and its Home page, then apply
   the shared patterns to meetings, review inbox, outcome detail, decisions,
   history, integrations, settings and account surfaces. Keep each page's
   information hierarchy and existing primary action.
3. Preserve real routes, permissions, transcript and evidence links, loading,
   empty and error states, unsaved edits, revision conflicts and actual
   confirm/reject and handoff behavior. See the
   [persisted review contract](../../docs/ui/persisted-review.md).
   The featured banner and counts must reflect real data or be omitted;
   prototype labels are not new product requirements.
4. Compare the Angular result against the reference at 1440px, 1024px, 768px
   and 375px. Check keyboard focus, small-screen overflow, long titles,
   loading/empty/error states and the authorized meeting-to-review flow.

This guide does not claim that the Angular migration has been implemented.
