import { Component, inject, input, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Router, RouterLink } from '@angular/router';
import { Auth } from './auth';
import { Cart } from './cart';
import { I18n } from './i18n';

/** /login and /register (route data `mode`), optional ?returnUrl=. */
@Component({
  selector: 'app-account',
  imports: [RouterLink],
  template: `
    <div class="narrow">
      <h1>{{ i18n.t(mode()) }}</h1>
      <form class="form" (submit)="submit($event, email.value, password.value)">
        <label>
          {{ i18n.t('email') }}
          <input #email type="email" name="email" autocomplete="email" required />
        </label>
        <label>
          {{ i18n.t('password') }}
          <input #password type="password" name="password" required
                 [attr.autocomplete]="mode() === 'login' ? 'current-password' : 'new-password'" />
        </label>
        @if (mode() === 'register') {
          <p class="muted small">{{ i18n.t('passwordRules') }}</p>
        }
        @if (error()) {
          <p class="error" role="alert">{{ error() }}</p>
        }
        <button class="btn" type="submit" [disabled]="busy()">{{ i18n.t(mode()) }}</button>
      </form>

      @if (mode() === 'login') {
        <p>{{ i18n.t('noAccount') }} <a routerLink="/register" [queryParams]="{ returnUrl: returnUrl() }">{{ i18n.t('register') }}</a></p>
      } @else {
        <p>{{ i18n.t('haveAccount') }} <a routerLink="/login" [queryParams]="{ returnUrl: returnUrl() }">{{ i18n.t('login') }}</a></p>
      }
    </div>
  `,
})
export class Account {
  readonly mode = input<'login' | 'register'>('login');
  readonly returnUrl = input<string>();

  protected readonly i18n = inject(I18n);
  private readonly auth = inject(Auth);
  private readonly cart = inject(Cart);
  private readonly router = inject(Router);

  protected readonly busy = signal(false);
  protected readonly error = signal('');

  protected async submit(event: Event, email: string, password: string): Promise<void> {
    event.preventDefault();
    this.busy.set(true);
    this.error.set('');
    try {
      if (this.mode() === 'login') await this.auth.login(email, password);
      else await this.auth.register(email, password);
      this.cart.reload(); // the server merges the guest cart into the account's cart
      // Only same-site paths, so ?returnUrl= can't send the user to another site.
      const target = this.returnUrl();
      await this.router.navigateByUrl(target?.startsWith('/') && !target.startsWith('//') ? target : '/');
    } catch (e) {
      this.error.set(this.message(e));
    } finally {
      this.busy.set(false);
    }
  }

  private message(e: unknown): string {
    if (e instanceof HttpErrorResponse) {
      if (e.status === 401) return this.i18n.t('loginFailed');
      // Identity's validation messages (password rules, duplicate email) are English only.
      const errors = e.error?.errors as Record<string, string[]> | undefined;
      if (errors) return Object.values(errors).flat().join(' ');
    }
    return this.i18n.t('loadError');
  }
}
