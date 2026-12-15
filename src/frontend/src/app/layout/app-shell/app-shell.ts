import { Location } from '@angular/common';
import {
  Component,
  DestroyRef,
  effect,
  ElementRef,
  HostListener,
  Injector,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import {
  ActivatedRoute,
  NavigationEnd,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from '@angular/router';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { filter, map, startWith, timer } from 'rxjs';
import { AuthService } from '../../core/auth/auth';
import { AccountSection, accountReturnUrl, accountSection } from '../../core/auth/auth-models';
import { WorkspaceSession } from '../../core/state/workspace-session';
import { Button } from '../../shared/ui/button';
import { EmptyState } from '../../shared/ui/empty-state/empty-state';
import { SampleWorkspace } from '../../core/state/sample-workspace';
import { Icon, IconName } from '../../shared/icon/icon';
import { SessionAccountPanel } from '../../features/auth/session-account-panel/session-account-panel';
import { NotificationBell } from '../../features/notifications/notification-bell/notification-bell';
import { Dialog } from '../../shared/ui/dialog/dialog';
import { Menu } from '../../shared/ui/menu/menu';
import { Feedback } from '../../shared/ui/feedback/feedback';
import { Loading } from '../../shared/ui/loading/loading';
@Component({
  imports: [
    Icon,
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
    Menu,
    Feedback,
    Loading,
    Button,
    EmptyState,
    Dialog,
    SessionAccountPanel,
    NotificationBell,
  ],
  selector: 'app-shell',
  styleUrl: './app-shell.scss',
  templateUrl: './app-shell.html',
})
export class AppShell {
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);
  private readonly location = inject(Location);
  private readonly injector = inject(Injector);
  private readonly route = inject(ActivatedRoute);
  protected readonly production = this.route.snapshot.data['production'] === true;
  protected readonly session = inject(WorkspaceSession, { optional: true });
  protected readonly auth = inject(AuthService);
  protected readonly sample = this.production ? null : inject(SampleWorkspace);
  protected readonly directory = this.sample?.directory;
  protected readonly directoryPath = this.production ? '/app/workspaces' : '/workspaces';
  protected readonly profileName = computed(() =>
    this.production
      ? this.auth.identity()?.name || 'Your account'
      : (this.directory?.profile().name ?? ''),
  );
  protected readonly initials = computed(() =>
    this.production
      ? this.profileName()
          .trim()
          .split(/\s+/)
          .slice(0, 2)
          .map((word) => word[0])
          .join('')
          .toUpperCase()
      : (this.directory?.initials() ?? ''),
  );
  protected readonly signedOut = computed(
    () =>
      this.production &&
      (this.auth.signingOut() || ['anonymous', 'expired'].includes(this.auth.session().status)),
  );
  protected readonly signInReturn = computed(() => accountReturnUrl(this.currentUrl()));
  private readonly menuButton = viewChild<ElementRef<HTMLButtonElement>>('menuButton');
  private readonly sidebar = viewChild<ElementRef<HTMLElement>>('sidebar');
  private mediaQuery?: MediaQueryList;
  private navigationHadFocus = false;
  protected readonly menuOpen = signal(false);
  protected readonly mobile = signal(false);
  private readonly currentUrl = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
      startWith(this.router.url),
    ),
    { initialValue: this.router.url },
  );
  protected readonly panelSection = computed(() =>
    this.production
      ? accountSection(this.router.parseUrl(this.currentUrl()).queryParams['account'])
      : null,
  );
  protected readonly visiblePanel = computed(() =>
    !this.session || this.session.workspace() ? this.panelSection() : null,
  );
  protected readonly profileLink = computed(() =>
    this.production ? this.accountUrl('profile') : this.router.parseUrl('/demo/account/profile'),
  );
  protected readonly profileHistory = { accountOpenedHere: true };

  protected readonly pageLabel = computed(() => {
    const current = this.currentUrl().split(/[?#]/)[0];
    if (this.production) {
      if (current.endsWith('/home')) return 'Home';
      if (current.endsWith('/review')) return 'Review inbox';
      if (current.includes('/integrations')) return 'Integrations';
      if (current.includes('/settings')) return 'Workspace settings';
      if (current.endsWith('/decisions')) return 'Decision Ledger';
      if (current.endsWith('/calendar')) return 'Team calendar';
      if (current.endsWith('/history')) return 'History';
      if (current.endsWith('/transcript')) return 'Transcript';
      if (current.includes('/outcomes/')) return 'Outcome review';
      if (/\/meetings\/./.test(current)) return 'Analysis';
      return this.session ? 'Meetings' : 'Workspaces';
    }
    const url = current.replace(/^\/w\/[^/]+/, '').split('?')[0];
    if (url.startsWith('/demo/account')) return 'Personal settings';
    if (url.startsWith('/workspaces')) return 'Workspaces';
    if (url.startsWith('/settings')) return 'Workspace settings';
    if (url.startsWith('/notifications')) return 'Notifications';
    if (url.startsWith('/search')) return 'Search';
    if (url.startsWith('/help')) return 'Help';
    if (url.startsWith('/review/')) return 'Review meeting';
    if (url === '/review') return 'Review inbox';
    if (url.startsWith('/meetings/import')) return 'Add transcript';
    if (url.includes('/transcript')) return 'Transcript';
    if (url.startsWith('/meetings')) return 'Meetings';
    if (url.startsWith('/confirmed')) return 'Confirmed';
    if (url.startsWith('/handoff')) return 'Handoff';
    if (url.startsWith('/history')) return 'History';
    return 'Home';
  });
  protected readonly navigation = computed<
    Array<{ label: string; path: string; icon: IconName; count?: number }>
  >(() => {
    if (this.production) {
      const base = this.session?.route();
      return base
        ? [
            { label: 'Home', path: base + '/home', icon: 'home' },
            { label: 'Meetings', path: base + '/meetings', icon: 'meeting' },
            { label: 'Review inbox', path: base + '/review', icon: 'inbox' },
            { label: 'Decision Ledger', path: base + '/decisions', icon: 'checkCircle' },
            { label: 'Team calendar', path: base + '/calendar', icon: 'calendar' },
            { label: 'History', path: base + '/history', icon: 'clock' },
            { label: 'Integrations', path: base + '/integrations', icon: 'link' },
          ]
        : [{ label: 'Workspaces', path: this.directoryPath, icon: 'grid' }];
    }
    const workspace = this.sample!;
    return [
      { label: 'Home', path: workspace.path('/home'), icon: 'home' },
      { label: 'Meetings', path: workspace.path('/meetings'), icon: 'meeting' },
      {
        label: 'Review inbox',
        path: workspace.path('/review'),
        icon: 'inbox',
        count: workspace.pendingMeetings().length,
      },
      { label: 'Confirmed', path: workspace.path('/confirmed'), icon: 'checkCircle' },
      { label: 'History', path: workspace.path('/history'), icon: 'clock' },
    ];
  });
  constructor() {
    if (this.session) {
      const session = this.session;
      this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
        const id = params.get('workspaceId');
        if (id) session.open(id);
      });
    }
    if (this.production) {
      effect(() => {
        if (this.signedOut()) this.menuOpen.set(false);
      });
      effect(() => {
        if (this.auth.session().status === 'expired' && !this.router.currentNavigation()) {
          void this.router.navigate(['/session-ended'], {
            queryParams: { returnUrl: this.signInReturn() },
            replaceUrl: true,
          });
        }
      });
      timer(30000, 30000)
        .pipe(takeUntilDestroyed())
        .subscribe(() => {
          if (document.visibilityState === 'visible') this.checkSession(true);
        });
      effect(() => {
        const section = this.panelSection();
        if (section && this.session?.error() && !this.signedOut()) {
          void this.router.navigate(['/app/workspaces'], {
            queryParams: { account: section },
            replaceUrl: true,
          });
        }
      });
    }
    let previousPath = this.router.url.split(/[?#]/)[0];
    let previousPanel = this.panelSection();
    this.router.events
      .pipe(
        filter((event): event is NavigationEnd => event instanceof NavigationEnd),
        takeUntilDestroyed(),
      )
      .subscribe((event) => {
        const path = event.urlAfterRedirects.split(/[?#]/)[0];
        const panel = this.panelSection();
        if (previousPanel && !panel && path === previousPath && this.mobile()) {
          this.focusAfterRender('trigger');
        }
        previousPanel = panel;
        if (path === previousPath) return;
        previousPath = path;
        this.menuOpen.set(false);
        this.focusAfterRender('main');
      });
    afterNextRender(() => {
      this.mediaQuery = window.matchMedia('(max-width: 960px)');
      const update = () => {
        const focusWasInNavigation = this.navigationHadFocus || this.menuOpen();
        const nextMobile = this.mediaQuery?.matches ?? false;
        const changed = nextMobile !== this.mobile();
        this.mobile.set(nextMobile);
        if (!nextMobile) this.menuOpen.set(false);
        if (changed && focusWasInNavigation) this.focusAfterRender(nextMobile ? 'trigger' : 'main');
      };
      this.mediaQuery.addEventListener('change', update);
      this.destroyRef.onDestroy(() => this.mediaQuery?.removeEventListener('change', update));
      update();
    });
  }
  @HostListener('window:focus')
  protected onWindowFocus(): void {
    this.checkSession();
  }

  @HostListener('document:visibilitychange')
  protected onVisibility(): void {
    if (document.visibilityState === 'visible') this.checkSession();
  }

  @HostListener('window:pageshow', ['$event'])
  protected onPageShow(event: PageTransitionEvent): void {
    if (event.persisted) this.checkSession();
  }

  private checkSession(background = false): void {
    if (
      this.production &&
      !this.auth.signingOut() &&
      !['expired', 'anonymous'].includes(this.auth.session().status)
    ) {
      void this.auth.refreshSession({ background });
    }
  }

  protected openProfile(event: MouseEvent): void {
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    if (this.production) this.menuOpen.set(false);
    else this.closeMenu();
  }

  protected selectAccountSection(section: AccountSection): void {
    void this.router.navigateByUrl(this.accountUrl(section), {
      replaceUrl: true,
      state: this.openedAccountHere() ? this.profileHistory : undefined,
    });
  }

  protected closeAccount(): void {
    if (this.openedAccountHere()) {
      this.location.back();
    } else {
      void this.router.navigateByUrl(this.accountUrl(null), { replaceUrl: true });
    }
  }

  private accountUrl(section: AccountSection | null) {
    const url = this.router.parseUrl(this.currentUrl());
    if (this.session && !this.session.workspace()) {
      return this.router.createUrlTree(['/app/workspaces'], { queryParams: { account: section } });
    }
    if (section) url.queryParams['account'] = section;
    else delete url.queryParams['account'];
    return url;
  }

  private openedAccountHere(): boolean {
    return (
      (this.location.getState() as { accountOpenedHere?: boolean } | null)?.accountOpenedHere ===
      true
    );
  }

  protected toggleMenu(): void {
    this.menuOpen.update((open) => !open);
    if (this.menuOpen()) this.focusAfterRender('navigation');
  }
  protected closeMenu(restoreFocus = false): void {
    if (!this.menuOpen()) return;
    this.menuOpen.set(false);
    this.focusAfterRender(restoreFocus ? 'trigger' : 'main');
  }
  private focusAfterRender(target: 'navigation' | 'trigger' | 'main'): void {
    afterNextRender(
      () => {
        const element =
          target === 'navigation'
            ? this.sidebar()?.nativeElement.querySelector<HTMLElement>('.sidebar-close')
            : target === 'trigger'
              ? this.menuButton()?.nativeElement
              : document.getElementById('main');
        element?.focus({ preventScroll: true });
      },
      { injector: this.injector },
    );
  }
  @HostListener('document:focusin', ['$event']) protected trackNavigationFocus(
    event: FocusEvent,
  ): void {
    this.navigationHadFocus =
      this.sidebar()?.nativeElement.contains(event.target as Node) === true ||
      event.target === this.menuButton()?.nativeElement;
  }
  @HostListener('document:keydown', ['$event']) protected handleKeydown(
    event: KeyboardEvent,
  ): void {
    if (!this.menuOpen() || event.defaultPrevented) return;
    if (event.key === 'Escape') {
      event.preventDefault();
      this.closeMenu(true);
      return;
    }
    if (event.key !== 'Tab') return;
    const controls = Array.from(
      this.sidebar()?.nativeElement.querySelectorAll<HTMLElement>(
        'a, button, select, input, [tabindex="0"]',
      ) ?? [],
    ).filter((item) => item.getClientRects().length && !item.hasAttribute('disabled'));
    const first = controls.at(0),
      last = controls.at(-1);
    if (!first || !last) return;
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first.focus();
    }
  }
}
