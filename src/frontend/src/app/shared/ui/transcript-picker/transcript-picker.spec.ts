import { TestBed } from '@angular/core/testing';
import { TranscriptPicker } from './transcript-picker';

function fileList(...files: File[]): FileList {
  return { length: files.length, item: (index: number) => files[index] ?? null } as FileList;
}

describe('TranscriptPicker', () => {
  async function setup(accept = '.vtt', formats = 'WebVTT (.vtt)') {
    const fixture = TestBed.createComponent(TranscriptPicker);
    fixture.componentRef.setInput('label', 'Meeting transcript');
    fixture.componentRef.setInput('accept', accept);
    fixture.componentRef.setInput('formats', formats);
    await fixture.whenStable();
    const root: HTMLElement = fixture.nativeElement;
    const input = root.querySelector<HTMLInputElement>('input[type="file"]')!;
    const zone = root.querySelector<HTMLElement>('.drop-zone')!;

    function choose(...files: File[]) {
      Object.defineProperty(input, 'files', { configurable: true, value: fileList(...files) });
      input.dispatchEvent(new Event('change'));
    }

    function drop(...files: File[]) {
      const event = new Event('drop', { cancelable: true });
      Object.defineProperty(event, 'dataTransfer', { value: { files: fileList(...files) } });
      zone.dispatchEvent(event);
      expect(event.defaultPrevented).toBe(true);
    }

    return { fixture, root, input, choose, drop };
  }

  it('uses the native input label and retains the selected name for change-file controls', async () => {
    const { fixture, root, input, choose } = await setup();
    expect(input.labels?.[0].textContent?.trim()).toBe('Meeting transcript');
    expect(input.accept).toBe('.vtt');
    expect(root.querySelector('.tt-button')?.getAttribute('data-variant')).toBe('primary');
    const chosen = new File(['WEBVTT'], 'reference.VTT');
    choose(chosen);
    await fixture.whenStable();
    expect(fixture.componentInstance.file()).toBe(chosen);
    expect(root.querySelector('[role=status]')?.textContent?.trim()).toBe('reference.VTT');
    expect(root.querySelector('.tt-button')?.getAttribute('data-variant')).toBe('secondary');
    expect(input.getAttribute('aria-describedby')).toContain('transcript-file-selection');
  });

  it('rejects multiple, empty, oversized and unsupported files while keeping a valid draft', async () => {
    const { fixture, root, input, choose, drop } = await setup();
    const original = new File(['WEBVTT'], 'original.vtt');
    drop(original);
    const alert = () => root.querySelector('[role=alert]')?.textContent;
    for (const [files, message] of [
      [[original, original], 'Choose one transcript at a time.'],
      [[new File([], 'empty.vtt')], 'The transcript is empty.'],
      [[new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'large.vtt')], 'This file is too large.'],
      [[new File(['text'], 'wrong.txt')], 'Choose a supported file'],
    ] as const) {
      drop(...files);
      await fixture.whenStable();
      expect(alert()).toContain(message);
      expect(input.getAttribute('aria-invalid')).toBe('true');
      expect(fixture.componentInstance.file()).toBe(original);
    }
    const replacement = new File(['WEBVTT'], 'original.vtt');
    choose(replacement);
    await fixture.whenStable();
    expect(alert()).toBe('');
    expect(fixture.componentInstance.file()).toBe(replacement);
  });

  it('applies the demo file rules to a drop and blocks changes while disabled', async () => {
    const { fixture, input, drop } = await setup('.txt,.vtt,.srt', 'TXT, VTT, or SRT');
    const original = new File(['subtitle'], 'sample.srt');
    drop(original);
    await fixture.whenStable();
    expect(fixture.componentInstance.file()).toBe(original);
    fixture.componentRef.setInput('disabled', true);
    await fixture.whenStable();
    expect(input.disabled).toBe(true);
    drop(new File(['different text'], 'sample.txt'));
    expect(fixture.componentInstance.file()).toBe(original);
  });
});
