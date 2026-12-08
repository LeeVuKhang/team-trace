import { Button } from '../../../shared/ui/button';
import {
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  model,
  signal,
} from '@angular/core';
import { formatTimestamp } from '../../../shared/format-timestamp';
import { FormsModule } from '@angular/forms';
import { Subject, switchMap, catchError, EMPTY, takeUntil } from 'rxjs';
import { DraftContent, Kind, Member, Purpose, Segment } from '../review-models';
import { ReviewContext } from '../review-context';
import { part } from '../review-api';
import { MemberPicker } from '../member-picker/member-picker';
@Component({
  selector: 'app-draft-editor',
  imports: [Button, FormsModule, MemberPicker],
  templateUrl: './draft-editor.html',
  styleUrls: ['../review-ui.scss', './draft-editor.scss'],
})
export class DraftEditor {
  readonly context = inject(ReviewContext);
  readonly content = model.required<DraftContent>();
  readonly kind = input<Kind>('Task');
  readonly sourceId = input.required<string>();
  readonly owner = input<Member | null>(null);
  readonly disabled = input(false);
  readonly cues = signal<Segment[]>([]);
  readonly segmentsById = computed(() => new Map(this.cues().map((cue) => [cue.id, cue])));
  readonly loading = signal(false);
  readonly error = signal('');
  readonly page = signal(0);
  readonly hasMore = signal(false);
  readonly appliedSearch = signal('');
  searchText = '';
  readonly purposes: Purpose[] = ['Content', 'Owner', 'DueDate'];
  readonly purposeLabels: Record<Purpose, string> = {
    Content: 'Content',
    Owner: 'Owner',
    DueDate: 'Due date',
  };
  readonly timestamp = formatTimestamp;
  private readonly pages = new Subject<{ source: string; page: number; search: string }>();
  constructor() {
    const sub = this.pages
      .pipe(
        switchMap((request) => {
          const scope = this.context.scope();
          if (!scope) return EMPTY;
          this.loading.set(true);
          this.error.set('');
          return this.context.api
            .get<{ items: Segment[]; hasMore: boolean }>(
              `${scope.path}/transcript-revisions/${part(request.source)}/segments`,
              { page: request.page, ...(request.search ? { search: request.search } : {}) },
            )
            .pipe(
              takeUntil(this.context.reset),
              catchError((e) => {
                this.loading.set(false);
                this.error.set(this.context.fail(e));
                return EMPTY;
              }),
            );
        }),
      )
      .subscribe((result) => {
        this.cues.set(result.items);
        this.hasMore.set(result.hasMore);
        this.loading.set(false);
      });
    effect(() => {
      const source = this.sourceId();
      if (source && this.context.scope()) {
        this.page.set(0);
        this.cues.set([]);
        this.hasMore.set(false);
        this.searchText = '';
        this.appliedSearch.set('');
        this.pages.next({ source, page: 0, search: '' });
      }
    });
    inject(DestroyRef).onDestroy(() => sub.unsubscribe());
  }
  patch(patch: Partial<DraftContent>) {
    this.content.update((value) => ({ ...value, ...patch }));
  }
  next(delta: number) {
    this.page.update((p) => Math.max(0, p + delta));
    this.cues.set([]);
    this.hasMore.set(false);
    this.pages.next({ source: this.sourceId(), page: this.page(), search: this.appliedSearch() });
  }
  search(value: string) {
    this.searchText = value;
    this.appliedSearch.set(value.trim());
    this.page.set(0);
    this.next(0);
  }
  checked(id: string, purpose: Purpose) {
    return this.content().evidence.some((e) => e.segmentId === id && e.purpose === purpose);
  }
  toggle(id: string, purpose: Purpose) {
    const evidence = this.content().evidence;
    this.patch({
      evidence: this.checked(id, purpose)
        ? evidence.filter((e) => !(e.segmentId === id && e.purpose === purpose))
        : [...evidence, { segmentId: id, purpose }],
    });
  }
}
