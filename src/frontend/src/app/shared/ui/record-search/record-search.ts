import { ChangeDetectionStrategy, Component, input, model } from '@angular/core';
import { Icon } from '../../icon/icon';

@Component({
  selector: 'app-record-search',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  template: `
    <label class="sr-only" [for]="fieldId()">{{ label() }}</label>
    <div class="control">
      <app-icon name="search" class="search-icon" />
      <input
        #field
        class="tt-input"
        [id]="fieldId()"
        type="search"
        maxlength="200"
        autocomplete="off"
        [placeholder]="label()"
        [value]="query()"
        (input)="query.set(field.value)"
      />
      @if (query()) {
        <button type="button" (click)="query.set(''); field.focus()" aria-label="Clear search">
          <app-icon name="close" />
        </button>
      }
    </div>
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
    }
    .control {
      position: relative;
    }
    .tt-input {
      padding-inline: 39px 44px;
    }
    input::-webkit-search-cancel-button {
      display: none;
    }
    .search-icon {
      position: absolute;
      inset-block-start: 50%;
      inset-inline-start: 13px;
      transform: translateY(-50%);
      color: var(--muted);
    }
    app-icon {
      width: 17px;
      height: 17px;
    }
    button {
      position: absolute;
      inset-block-start: 1px;
      inset-inline-end: 1px;
      display: grid;
      place-items: center;
      width: 44px;
      height: 44px;
      background: transparent;
      border-radius: 7px;
      color: var(--muted);
    }
    button:hover {
      background: var(--wash);
    }
  `,
})
export class RecordSearch {
  readonly fieldId = input.required<string>();
  readonly label = input.required<string>();
  readonly query = model('');
}
