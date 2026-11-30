import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Accessible loading indicator: a status message with optional placeholder rows. */
@Component({
  selector: 'app-loading',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<div class="loading" role="status">
    <p class="label"><span class="spinner" aria-hidden="true"></span>{{ label() }}</p>
    @if (rows() > 0) {
      <ul class="rows" aria-hidden="true">
        @for (row of placeholders(); track $index) {
          <li>
            <span class="block icon"></span>
            <span class="lines"
              ><span class="block line"></span><span class="block line short"></span
            ></span>
          </li>
        }
      </ul>
    }
  </div>`,
  styles: `
    :host {
      display: block;
    }
    .loading {
      padding: 16px clamp(12px, 3vw, 22px);
    }
    .label {
      display: flex;
      align-items: center;
      gap: 10px;
      margin: 0;
      color: var(--body);
      font-size: 14px;
    }
    .spinner {
      width: 16px;
      height: 16px;
      flex-shrink: 0;
      border: 2px solid var(--line);
      border-top-color: var(--teal);
      border-radius: 50%;
      animation: spin 0.8s linear infinite;
    }
    .rows {
      display: grid;
      gap: 18px;
      margin: 18px 0 0;
      padding: 0;
      list-style: none;
    }
    li {
      display: flex;
      align-items: center;
      gap: 14px;
    }
    .lines {
      display: grid;
      flex: 1;
      gap: 8px;
    }
    .block {
      display: block;
      border-radius: 6px;
      background: linear-gradient(90deg, var(--wash) 25%, var(--line) 50%, var(--wash) 75%);
      background-size: 200% 100%;
      animation: shimmer 1.4s ease-in-out infinite;
    }
    .icon {
      width: 34px;
      height: 34px;
      flex-shrink: 0;
      border-radius: 9px;
    }
    .line {
      height: 12px;
      width: min(320px, 70%);
    }
    .short {
      width: min(160px, 40%);
    }
    @keyframes spin {
      to {
        transform: rotate(360deg);
      }
    }
    @keyframes shimmer {
      from {
        background-position: 200% 0;
      }
      to {
        background-position: -200% 0;
      }
    }
    @media (prefers-reduced-motion: reduce) {
      .spinner,
      .block {
        animation: none;
      }
    }
  `,
})
export class Loading {
  readonly label = input('Loading…');
  /** Number of skeleton rows shown under the message; 0 shows only the message. */
  readonly rows = input(0);
  protected placeholders(): number[] {
    return Array.from({ length: Math.min(Math.max(this.rows(), 0), 8) });
  }
}
