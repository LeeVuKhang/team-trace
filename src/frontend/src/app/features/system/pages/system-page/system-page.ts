import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Icon } from '../../../../shared/icon/icon';
import { Button } from '../../../../shared/ui/button';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Button, Icon, RouterLink],
  selector: 'app-system-page',
  styles: `
    :host {
      display: grid;
      min-height: 60vh;
      place-items: center;
      text-align: center;
    }
    section {
      max-width: 520px;
      padding: 40px 24px;
    }
    app-icon {
      width: 40px;
      height: 40px;
      margin: 0 auto 20px;
      color: var(--teal);
    }
    h1 {
      margin: 0;
      font-size: 31px;
    }
    p {
      margin: 12px 0 26px;
      color: var(--muted);
      line-height: 1.65;
    }
  `,
  template: `
    <section>
      <app-icon name="shield" />
      <h1>{{ content().title }}</h1>
      <p>{{ content().message }}</p>
      <a ttButton routerLink="/workspaces">View workspaces <app-icon name="arrow" /></a>
    </section>
  `,
})
export class SystemPage {
  private readonly route = inject(ActivatedRoute);
  private readonly data = toSignal(this.route.data, { initialValue: this.route.snapshot.data });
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
