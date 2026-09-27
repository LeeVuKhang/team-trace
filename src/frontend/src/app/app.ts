import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';

@Component({
  imports: [RouterOutlet],
  selector: 'app-root',
  styleUrl: './app.scss',
  templateUrl: './app.html',
})
export class App {
  protected skipToContent(event: Event): void {
    const main = document.getElementById('main');
    if (!main) return;
    event.preventDefault();
    main.focus();
  }
}
