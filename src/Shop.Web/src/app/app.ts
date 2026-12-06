import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Auth } from './auth';
import { Cart } from './cart';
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
  protected readonly auth = inject(Auth);
  protected readonly cart = inject(Cart);
  private readonly router = inject(Router);

  protected async logout(): Promise<void> {
    await this.auth.logout();
    this.cart.reload(); // a guest starts with an empty cart
    await this.router.navigateByUrl('/');
  }

  protected search(event: Event, q: string): void {
    event.preventDefault();
    if (q.trim()) this.router.navigate(['/search'], { queryParams: { q: q.trim() } });
  }
}
