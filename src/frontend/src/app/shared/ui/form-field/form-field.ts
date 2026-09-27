import { ChangeDetectionStrategy, Component, input } from '@angular/core';
@Component({
  selector: 'app-form-field',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<div class="field-heading">
      <label [for]="fieldId()"
        >{{ label() }}
        @if (optional()) {
          <span>Optional</span>
        }</label
      ><ng-content select="[fieldAction]" />
    </div>
    <ng-content />
    @if (hint()) {
      <p [id]="fieldId() + '-hint'">{{ hint() }}</p>
    }
    @if (error()) {
      <p class="error" [id]="fieldId() + '-error'">{{ error() }}</p>
    }`,
  styles: `
    :host {
      display: block;
      min-width: 0;
    }
    .field-heading {
      display: flex;
      align-items: baseline;
      justify-content: space-between;
      gap: 12px;
      margin-bottom: 8px;
    }
    label {
      flex: 1;
      min-width: 0;
      display: flex;
      justify-content: space-between;
      gap: 12px;
      margin: 0;
      color: var(--ink);
      font-size: 13px;
      font-weight: 650;
    }
    span {
      color: var(--muted);
      font-size: 12px;
      font-weight: 400;
    }
    p {
      margin: 7px 0 0;
      color: var(--muted);
      font-size: 12px;
    }
    .error {
      color: var(--danger);
    }
  `,
})
export class FormField {
  readonly fieldId = input.required<string>();
  readonly label = input.required<string>();
  readonly optional = input(false);
  readonly hint = input('');
  readonly error = input('');
}
