import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import {
  ActivatedRoute,
  NavigationEnd,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { filter, map, startWith } from 'rxjs';
import { WorkspaceSession } from '../../core/state/workspace-session';
import { WorkspaceDirectory } from '../../core/state/workspace-directory';
import { PageHeader } from '../../shared/ui/page-header/page-header';
import { Icon } from '../../shared/icon/icon';
@Component({
  selector: 'app-settings-shell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, RouterLinkActive, RouterOutlet, PageHeader, Icon],
  template: `
    <app-page-header
      [eyebrow]="
        account ? 'Demo account' : (session?.workspace()?.name ?? directory?.active()?.name ?? '')
      "
      [title]="account ? 'Demo profile settings' : 'Workspace settings'"
    />
    <div class="settings-layout">
      <nav
        class="settings-nav"
        [attr.aria-label]="account ? 'Account settings' : 'Workspace settings'"
      >
        <p>{{ account ? 'Personal' : 'Workspace' }}</p>
        @for (item of links(); track item.path) {
          <a [routerLink]="item.path" routerLinkActive="active" ariaCurrentWhenActive="page"
            ><app-icon [name]="item.icon" />{{ item.label }}</a
          >
        }
        <a
          class="return-link"
          [routerLink]="session ? session.route() + '/meetings' : directory?.path('/home')"
          ><app-icon name="back" />Back to workspace</a
        >
      </nav>
      <div class="mobile-settings">
        <label class="sr-only" for="settings-section">Settings section</label
        ><select
          id="settings-section"
          class="tt-input"
          [value]="selected()"
          (change)="open($any($event.target).value)"
        >
          @for (item of links(); track item.path) {
            <option [value]="item.path" [selected]="selected() === item.path">
              {{ item.label }}
            </option>
          }
        </select>
      </div>
      <div class="settings-content"><router-outlet /></div>
    </div>
  `,
  styles: `
    .settings-layout {
      display: grid;
      grid-template-columns: 174px minmax(0, 1fr);
      gap: 32px;
    }
    .settings-nav {
      padding-top: 4px;
    }
    .settings-nav p {
      margin: 0 12px 14px;
      font-size: 10px;
      color: var(--muted);
      text-transform: uppercase;
      letter-spacing: 0.13em;
      font-weight: 700;
    }
    .settings-nav a {
      display: flex;
      align-items: center;
      gap: 10px;
      padding: 12px;
      min-height: 46px;
      margin-bottom: 5px;
      color: var(--body);
      font-size: 13px;
      border-radius: 7px;
      text-decoration: none;
    }
    .settings-nav app-icon {
      width: 17px;
      height: 17px;
    }
    .settings-nav .active {
      background: var(--tint);
      color: var(--teal);
      font-weight: 650;
    }
    .settings-nav a:hover {
      background: var(--wash);
    }
    .settings-nav .return-link {
      margin-top: 24px;
      font-size: 12px;
    }
    .settings-content {
      min-width: 0;
    }
    .mobile-settings {
      display: none;
    }
    @media (max-width: 1000px) {
      .settings-layout {
        grid-template-columns: 144px minmax(0, 1fr);
        gap: 20px;
      }
    }
    @media (max-width: 1100px) {
      .settings-layout {
        display: block;
      }
      .settings-nav {
        display: none;
      }
      .mobile-settings {
        display: block;
        margin-bottom: 24px;
      }
    }
  `,
})
export class SettingsShell {
  protected readonly session = inject(WorkspaceSession, { optional: true });
  protected readonly directory = this.session ? null : inject(WorkspaceDirectory);
  private readonly router = inject(Router);
  protected readonly account = inject(ActivatedRoute).snapshot.data['scope'] === 'account';
  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map(() => this.router.url),
      startWith(this.router.url),
    ),
    { initialValue: this.router.url },
  );
  protected readonly links = computed(() =>
    this.account
      ? [
          { label: 'Profile', path: '/demo/account/profile', icon: 'user' as const },
          { label: 'Notifications', path: '/demo/account/notifications', icon: 'bell' as const },
          { label: 'Security', path: '/demo/account/security', icon: 'shield' as const },
        ]
      : [
          {
            label: 'General',
            path: this.session
              ? this.session.route() + '/settings/general'
              : this.directory!.path('/settings/general'),
            icon: 'settings' as const,
          },
          {
            label: 'People',
            path: this.session
              ? this.session.route() + '/settings/members'
              : this.directory!.path('/settings/members'),
            icon: 'users' as const,
          },
          ...(this.session
            ? []
            : [
                {
                  label: 'Integrations',
                  path: this.directory!.path('/settings/integrations'),
                  icon: 'link' as const,
                },
              ]),
        ],
  );
  protected readonly selected = computed(
    () => this.links().find((item) => this.url().startsWith(item.path))?.path ?? '',
  );
  protected open(path: string): void {
    void this.router.navigateByUrl(path);
  }
}
