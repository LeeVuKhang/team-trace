import { ChangeDetectionStrategy, Component, input, model, signal } from '@angular/core';
import { Icon } from '../../icon/icon';
import { FormField } from '../form-field/form-field';

const maxBytes = 2 * 1024 * 1024;

@Component({
  selector: 'app-transcript-picker',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormField, Icon],
  templateUrl: './transcript-picker.html',
  styleUrl: './transcript-picker.scss',
})
export class TranscriptPicker {
  readonly label = input.required<string>();
  readonly accept = input.required<string>();
  readonly formats = input.required<string>();
  readonly disabled = input(false);
  readonly file = model<File | null>(null);

  protected readonly dragging = signal(false);
  protected readonly error = signal('');

  protected choose(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.select(input.files);
    // The selected file is tracked by the form, so the same filename can be picked again.
    input.value = '';
  }

  protected dragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(!this.disabled() && !!event.dataTransfer?.types.includes('Files'));
  }

  protected dragLeave(event: DragEvent): void {
    const target = event.relatedTarget;
    if (!(target instanceof Node) || !(event.currentTarget as HTMLElement).contains(target)) {
      this.dragging.set(false);
    }
  }

  protected drop(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    this.select(event.dataTransfer?.files);
  }

  private select(files: FileList | null | undefined): void {
    if (this.disabled() || !files?.length) return;
    if (files.length > 1) {
      this.error.set('Choose one transcript at a time.');
      return;
    }

    const file = files.item(0)!;
    if (
      !this.accept()
        .split(',')
        .some((extension) => file.name.toLowerCase().endsWith(extension))
    ) {
      this.error.set('Choose a supported file: ' + this.formats() + '.');
    } else if (!file.size) {
      this.error.set('The transcript is empty. Choose a file containing text.');
    } else if (file.size > maxBytes) {
      this.error.set('This file is too large. Choose a transcript of at most 2 MiB.');
    } else {
      this.error.set('');
      this.file.set(file);
    }
  }
}
