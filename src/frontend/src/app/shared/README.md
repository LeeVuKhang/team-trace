# Shared UI

Reusable presentation belongs here. Shared code must not import feature code or application stores. Pages own validation, routing, state updates, permissions and API calls.

## Components

| Component             | Use                                                | Contract                                                                                                                                                                                                                                                                   |
| --------------------- | -------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Button` (`ttButton`) | Native buttons and action links                    | Default is `primary`; alternatives are `secondary`, `quiet`, and `danger`. Set `type="button"` or `type="submit"` explicitly. Keep disabled state, events and router links at the call site.                                                                               |
| `PageHeader`          | Main heading, description and page action          | Required `title`; optional `description`. Set `eyebrow=""` to omit the default TeamTrace label. Project rich/dynamic description content with `pageDescription`; other projected content is the action.                                                                    |
| `FormField`           | Label, optional marker, hint, validation message   | Required `fieldId` must match the native control's `id`. Style the control with `tt-input`. Connect `aria-describedby` to `<fieldId>-hint` / `<fieldId>-error` when present and bind `aria-invalid` at the call site. Project a secondary label action with `fieldAction`. |
| `Feedback`            | Transient success/error messages                   | `message` controls content. `tone="error"` uses an alert; default uses status. Keep the component mounted for live updates. Project extra details, such as a list. Opt into `focusOnShow` only for a blocking error summary that should receive focus after rendering.     |
| `EmptyState`          | Explanation and next action when content is absent | Required `title` and `description`; optional `icon`. Default `appearance="plain"`; use `appearance="panel"` for a standalone bordered panel. Project the action.                                                                                                           |

Use one primary action per screen. `Button` emits the `.primary` marker for hierarchy checks and page layout overrides; templates should use `ttButton` instead of setting that class directly. The directive retains native button/link semantics.

`FormField` does not create or validate a form control. Angular signal forms and ordinary native inputs both work as projected content. Import it as `UiFormField` when the page also imports Angular's signal-form `FormField` directive. Template references remain on the native input/textarea so the owning page can still read or focus them.

## Example

```html
<app-page-header title="Edit profile" description="Review your display details.">
  <button ttButton type="submit" form="profile-form">Save changes</button>
</app-page-header>

<form id="profile-form" class="tt-form" (submit)="save(); $event.preventDefault()">
  <app-form-field fieldId="display-name" label="Display name" [error]="nameError()">
    <input
      id="display-name"
      class="tt-input"
      [attr.aria-invalid]="nameError() ? 'true' : null"
      [attr.aria-describedby]="nameError() ? 'display-name-error' : null"
    />
  </app-form-field>
</form>
<app-feedback [message]="feedback()" />
```

## Shared styles

`src/_workspace-ui.scss` owns button variants, input styling and presentation utilities. `src/styles.scss` owns theme tokens, typography and global keyboard focus. Feature styles should contain page-specific layout and content styling.

- `tt-form`, `tt-form-pair`, `tt-actions`: form and action spacing.
- `tt-field-action`: secondary action beside a field label.
- `tt-feedback-list`: details projected into feedback.
- `tt-panel`, `tt-list`, `tt-row`, `tt-row-main`: general settings/content lists.
- `tt-record-list`, `tt-record-row`, `tt-record-icon`, `tt-record-copy`, `tt-record-meta`: compact navigable meeting/review rows.

The record-row pattern is shared by Meetings and the review inbox. Home retains its compact, embedded list layout. Landing and account entry screens retain their distinct heading layouts while using the shared buttons and fields.

## Verification

See [component standardization notes](../../../../../docs/ui/component-standardization.md) for changed pages, preserved boundaries and repeatable checks.
