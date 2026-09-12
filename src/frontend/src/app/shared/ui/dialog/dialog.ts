import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  inject,
  input,
  output,
  viewChild,
} from '@angular/core';
import { Button } from '../button';
import { Icon } from '../../icon/icon';
@Component({
  selector: 'app-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Button, Icon],
  template: `<dialog #dialog [attr.aria-labelledby]="headingId" (cancel)="cancel($event)">
    <header>
      <div>
        <h2 [id]="headingId">{{ title() }}</h2>
        @if (description()) {
          <p>{{ description() }}</p>
        }
      </div>
      <button ttButton="quiet" type="button" aria-label="Close dialog" (click)="closed.emit()">
        <app-icon name="close" />
      </button>
    </header>
    <ng-content />
  </dialog>`,
  styles: `
    dialog {
      width: min(520px, calc(100vw - 32px));
      max-height: calc(100dvh - 40px);
      padding: 28px;
      border: 1px solid var(--line);
      border-radius: 16px;
      background: var(--surface);
      color: var(--ink);
      box-shadow: 0 24px 100px #203b372a;
    }
    dialog::backdrop {
      background: #182e2966;
    }
    header {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 16px;
      margin-bottom: 25px;
    }
    header button {
      padding: 10px;
      margin: -8px -10px 0 0;
    }
    h2 {
      font-size: 23px;
      margin: 0;
    }
    p {
      margin: 9px 0 0;
      color: var(--body);
      font-size: 13px;
    }
    @media (max-width: 600px) {
      dialog {
        padding: 24px 20px;
      }
    }
  `,
})
export class Dialog {
  readonly title = input.required<string>();
  readonly description = input('');
  readonly closed = output<void>();
  readonly headingId = 'dialog-' + crypto.randomUUID();
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  constructor() {
    let previous: HTMLElement | null = null;
    afterNextRender(() => {
      previous = document.activeElement as HTMLElement;
      this.dialog().nativeElement.showModal();
    });
    inject(DestroyRef).onDestroy(() => {
      this.dialog().nativeElement.close();
      queueMicrotask(() => {
        if (previous?.isConnected) previous.focus();
        else document.getElementById('main')?.focus();
      });
    });
  }
  protected cancel(event: Event): void {
    event.preventDefault();
    this.closed.emit();
  }
}
