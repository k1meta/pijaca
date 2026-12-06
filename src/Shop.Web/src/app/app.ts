import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Categories } from './catalog';
import { I18n } from './i18n';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './app.html',
})
export class App {
  protected readonly i18n = inject(I18n);
  protected readonly categories = inject(Categories);
  private readonly router = inject(Router);

  protected search(event: Event, q: string): void {
    event.preventDefault();
    if (q.trim()) this.router.navigate(['/search'], { queryParams: { q: q.trim() } });
  }
}
