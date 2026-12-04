import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  HostListener,
  afterRenderEffect,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { Button } from '../button';
import { Icon } from '../../icon/icon';
@Component({
  selector: 'app-menu',
  imports: [Button, Icon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<button
      #trigger
      ttButton="quiet"
      type="button"
      [attr.aria-label]="label()"
      [attr.aria-expanded]="open()"
      [attr.aria-controls]="menuId"
      [class.full-width]="!compact()"
      (click)="toggle()"
    >
      <ng-content select="[menuTrigger]" /><app-icon [name]="compact() ? 'more' : 'chevron'" />
    </button>
    <div
      class="menu-panel"
      [class.full-width]="!compact()"
      [id]="menuId"
      [hidden]="!open()"
      (click)="activate($event)"
    >
      <ng-content />
    </div>`,
  styles: `
    :host {
      display: inline-block;
      position: relative;
      flex-shrink: 0;
    }
    .menu-panel {
      position: absolute;
      right: 0;
      top: calc(100% + 6px);
      z-index: 35;
      min-width: 210px;
      max-width: calc(100vw - 48px);
      max-height: min(320px, 50dvh);
      overflow-y: auto;
      overscroll-behavior: contain;
      padding: 6px;
      background: var(--surface);
      border: 1px solid var(--strong-line);
      border-radius: 9px;
      box-shadow: var(--overlay-shadow);
    }
    button.full-width {
      width: 100%;
      justify-content: space-between;
      background: var(--menu-trigger-background, transparent);
      border-color: var(--menu-trigger-border, transparent);
      color: var(--menu-trigger-color, var(--body));
    }
    button.full-width:hover {
      background: var(--menu-trigger-hover, var(--wash));
    }
    .menu-panel.full-width {
      left: 0;
      right: 0;
      min-width: 0;
    }
  `,
})
export class Menu {
  readonly label = input.required<string>();
  readonly compact = input(true);
  readonly menuId = 'menu-' + crypto.randomUUID();
  protected readonly open = signal(false);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  constructor() {
    afterRenderEffect(() => {
      if (this.open())
        this.host.nativeElement
          .querySelector<HTMLElement>('.menu-panel a[href], .menu-panel button:not(:disabled)')
          ?.focus();
    });
  }
  protected toggle(): void {
    this.open.update((value) => !value);
  }
  protected close(restoreFocus = false): void {
    if (this.open()) {
      this.open.set(false);
      if (restoreFocus) this.trigger().nativeElement.focus();
    }
  }
  protected activate(event: MouseEvent): void {
    if ((event.target as HTMLElement).closest('a[href], button:not(:disabled)')) this.close(true);
  }
  @HostListener('keydown.escape', ['$event']) protected escape(event: Event): void {
    if (!this.open()) return;
    event.preventDefault();
    event.stopPropagation();
    this.close(true);
  }
  @HostListener('document:click', ['$event']) protected outside(event: Event): void {
    if (!this.host.nativeElement.contains(event.target as Node)) this.close();
  }
  @HostListener('focusout', ['$event']) protected blur(event: FocusEvent): void {
    if (event.relatedTarget && !this.host.nativeElement.contains(event.relatedTarget as Node))
      this.close();
  }
}
