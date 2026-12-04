import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SampleWorkspace } from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { TranscriptPicker } from '../../../../shared/ui/transcript-picker/transcript-picker';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { Button } from '../../../../shared/ui/button';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Feedback, EmptyState, TranscriptPicker, PageHeader, Button, Icon, RouterLink],
  selector: 'app-transcript-page',
  styleUrl: './transcript-page.scss',
  templateUrl: './transcript-page.html',
})
export class TranscriptPage {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly workspace = inject(SampleWorkspace);
  private readonly routeData = toSignal(this.route.data, {
    initialValue: this.route.snapshot.data,
  });
  private readonly params = toSignal(this.route.paramMap, {
    initialValue: this.route.snapshot.paramMap,
  });
  protected readonly previewMode = computed(() => this.routeData()['mode'] === 'preview');
  protected readonly meeting = computed(() =>
    this.workspace.meeting(this.params().get('meetingId') ?? ''),
  );
  protected readonly imported = computed(() => {
    const transcript = this.workspace.importedTranscript();
    return transcript?.id === this.params().get('meetingId') ? transcript : undefined;
  });
  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected readonly selectedFile = signal<File | null>(null);

  protected async previewTranscript(): Promise<void> {
    const file = this.selectedFile();
    if (!file || this.busy()) return;

    this.error.set('');
    this.busy.set(true);
    try {
      const text = await file.text();
      if (!text.trim())
        return this.error.set('The transcript is empty. Choose a file containing text.');
      this.workspace.setImportedTranscript({ id: 'import-preview', name: file.name, text });
      await this.router.navigateByUrl(this.workspace.path('/meetings/import-preview/transcript'));
    } catch {
      this.error.set('This file could not be read. Choose the transcript again.');
    } finally {
      this.busy.set(false);
    }
  }
}
