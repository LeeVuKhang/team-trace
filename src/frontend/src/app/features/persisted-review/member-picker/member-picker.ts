import { Button } from '../../../shared/ui/button';
import { uniqueRecords } from '../review-models';
import { Component, DestroyRef, effect, inject, input, model, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Subject, Subscription, switchMap, takeUntil, timer, catchError, EMPTY } from 'rxjs';
import { ReviewContext } from '../review-context';
import { Member, Page } from '../review-models';
import { part } from '../review-api';
@Component({
  selector: 'app-member-picker',
  imports: [Button, FormsModule],
  templateUrl: './member-picker.html',
  styleUrls: ['../review-ui.scss'],
})
export class MemberPicker {
  readonly context = inject(ReviewContext);
  readonly value = model<string | null>(null);
  readonly initialOwner = input<Member | null>(null);
  readonly disabled = input(false);
  readonly label = input('Assigned workspace member');
  readonly emptyLabel = input('Unassigned');
  readonly members = signal<Member[]>([]);
  readonly cursor = signal<string | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  search = '';
  private readonly searches = new Subject<string>();
  private more?: Subscription;
  private generation = 0;
  constructor() {
    const sub = this.searches
      .pipe(
        switchMap((q) => {
          const scope = this.context.scope();
          if (!scope) return [];
          this.loading.set(true);
          this.error.set('');
          return timer(200).pipe(
            switchMap(() =>
              this.context.api.get<Page<Member>>(`/${part(scope.workspaceId)}/review-members`, {
                search: q,
              }),
            ),
            takeUntil(this.context.reset),
            catchError((e) => {
              this.loading.set(false);
              this.error.set(this.context.fail(e));
              return EMPTY;
            }),
          );
        }),
      )
      .subscribe({
        next: (page) => {
          this.members.set(page.items);
          this.cursor.set(page.nextCursor);
          this.loading.set(false);
        },
        error: (e) => {
          this.loading.set(false);
          this.error.set(this.context.fail(e));
        },
      });
    // Keep a separate search subscription after errors; explicit retry uses load().
    effect(() => {
      if (this.context.scope()) this.load();
      else this.members.set([]);
    });
    inject(DestroyRef).onDestroy(() => {
      sub.unsubscribe();
      this.more?.unsubscribe();
    });
  }
  load() {
    const scope = this.context.scope();
    if (!scope) return;
    const gen = ++this.generation;
    this.more?.unsubscribe();
    this.loading.set(true);
    this.error.set('');
    this.more = this.context.api
      .get<Page<Member>>(`/${part(scope.workspaceId)}/review-members`, { search: this.search })
      .pipe(takeUntil(this.context.reset))
      .subscribe({
        next: (page) => {
          if (gen !== this.generation) return;
          this.members.set(page.items);
          this.cursor.set(page.nextCursor);
          this.loading.set(false);
        },
        error: (e) => {
          this.loading.set(false);
          this.error.set(this.context.fail(e));
        },
      });
  }
  hasInitialOwner() {
    const owner = this.initialOwner();
    return owner && !this.members().some((m) => m.id === owner.id);
  }
  searchChanged(value: string) {
    this.search = value;
    this.generation++;
    this.more?.unsubscribe();
    this.members.set([]);
    this.cursor.set(null);
    this.searches.next(value);
  }
  next() {
    const scope = this.context.scope();
    const cursor = this.cursor();
    if (!scope || !cursor || this.loading()) return;
    const gen = this.generation;
    this.loading.set(true);
    this.more = this.context.api
      .get<Page<Member>>(`/${part(scope.workspaceId)}/review-members`, {
        search: this.search,
        cursor,
      })
      .pipe(takeUntil(this.context.reset))
      .subscribe({
        next: (p) => {
          if (gen !== this.generation) return;
          this.members.update((rows) => uniqueRecords([...rows, ...p.items]));
          this.cursor.set(p.nextCursor);
          this.loading.set(false);
        },
        error: (e) => {
          this.loading.set(false);
          this.error.set(this.context.fail(e));
        },
      });
  }
}
