import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/icon/icon';
import { Button } from '../../../../shared/ui/button';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Button, EmptyState, Icon, RouterLink],
  selector: 'app-system-page',
  host: {
    '[attr.id]': 'standalone() ? "main" : null',
    '[attr.role]': 'standalone() ? "main" : null',
    '[attr.tabindex]': 'standalone() ? -1 : null',
  },
  styles: `
    :host {
      display: grid;
      min-height: 60vh;
      place-items: center;
    }
    app-empty-state {
      inline-size: min(100%, 520px);
    }
  `,
  template: `
    <app-empty-state
      icon="shield"
      [pageHeading]="true"
      [title]="content().title"
      [description]="content().message"
    >
      <a ttButton routerLink="/workspaces">View workspaces <app-icon name="arrow" /></a>
    </app-empty-state>
  `,
})
export class SystemPage {
  private readonly route = inject(ActivatedRoute);
  private readonly data = toSignal(this.route.data, { initialValue: this.route.snapshot.data });
  protected readonly standalone = computed(() => this.data()['mode'] === 'not-found');
  protected readonly content = computed(() =>
    this.data()['mode'] === 'workspace-unavailable'
      ? {
          title: 'Workspace not found',
          message:
            'This workspace is not available in this browser tab. Choose one of your available workspaces.',
        }
      : this.data()['mode'] === 'access-denied'
        ? {
            title: 'Access is not available',
            message:
              'This sample does not define workspace permissions. Return to the available workspace pages.',
          }
        : {
            title: 'Page not found',
            message: 'The page may have moved or the link is incomplete.',
          },
  );
}
