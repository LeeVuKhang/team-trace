import {
  Component,
  DestroyRef,
  ElementRef,
  HostListener,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { filter, map, startWith } from 'rxjs';
import { SampleWorkspace } from '../../core/state/sample-workspace';
import { Icon, IconName } from '../../shared/icon/icon';

@Component({
  imports: [Icon, RouterLink, RouterLinkActive, RouterOutlet],
  selector: 'app-shell',
  styleUrl: './app-shell.scss',
  templateUrl: './app-shell.html',
})
export class AppShell {
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);
  protected readonly workspace = inject(SampleWorkspace);
  private readonly menuButton = viewChild<ElementRef<HTMLButtonElement>>('menuButton');
  private readonly sidebar = viewChild<ElementRef<HTMLElement>>('sidebar');
  private mediaQuery?: MediaQueryList;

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

  protected readonly pageLabel = computed(() => {
    const url = this.currentUrl();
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
    const items: Array<{ label: string; path: string; icon: IconName; count?: number }> = [
      { label: 'Home', path: '/home', icon: 'home' },
    ];
    const pendingCount = this.workspace.pendingMeetings().length;
    items.push({ label: 'Review inbox', path: '/review', icon: 'inbox', count: pendingCount });
    items.push({ label: 'Meetings', path: '/meetings', icon: 'meeting' });
    items.push({ label: 'Confirmed', path: '/confirmed', icon: 'checkCircle' });
    items.push({ label: 'History', path: '/history', icon: 'clock' });
    return items;
  });

  constructor() {
    afterNextRender(() => {
      this.mediaQuery = window.matchMedia('(max-width: 760px)');
      const update = () => {
        this.mobile.set(this.mediaQuery?.matches ?? false);
        if (!this.mobile()) this.menuOpen.set(false);
      };
      this.mediaQuery.addEventListener('change', update);
      this.destroyRef.onDestroy(() => this.mediaQuery?.removeEventListener('change', update));
      update();
    });
  }

  protected toggleMenu(): void {
    this.menuOpen.update((open) => !open);
    if (this.menuOpen()) {
      queueMicrotask(() => this.sidebar()?.nativeElement.querySelector<HTMLElement>('a')?.focus());
    }
  }

  protected closeMenu(restoreFocus = false): void {
    if (!this.menuOpen()) return;
    this.menuOpen.set(false);
    if (restoreFocus) queueMicrotask(() => this.menuButton()?.nativeElement.focus());
  }

  @HostListener('document:keydown', ['$event'])
  protected handleKeydown(event: KeyboardEvent): void {
    if (!this.menuOpen()) return;
    if (event.key === 'Escape') {
      event.preventDefault();
      this.closeMenu(true);
      return;
    }
    if (event.key !== 'Tab') return;

    const links = Array.from(
      this.sidebar()?.nativeElement.querySelectorAll<HTMLElement>('a') ?? [],
    );
    const first = links.at(0);
    const last = links.at(-1);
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
