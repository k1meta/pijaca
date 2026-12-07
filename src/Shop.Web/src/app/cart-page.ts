import { Component, computed, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Auth } from './auth';
import { Cart, CartLine, OutOfStock, maxQuantity } from './cart';
import { I18n } from './i18n';
import { MoneyPipe } from './money.pipe';

type CheckoutError = { kind: 'stock'; item: OutOfStock } | { kind: 'email' } | { kind: 'other' };

@Component({
  selector: 'app-cart-page',
  imports: [RouterLink, MoneyPipe],
  template: `
    <h1>{{ i18n.t('cart') }}</h1>

    @let c = cart.value();
    @if (c.lines.length === 0) {
      <p class="muted">{{ i18n.t('cartEmpty') }}</p>
      <a class="btn" routerLink="/">{{ i18n.t('continueShopping') }}</a>
    } @else {
      <ul class="lines">
        @for (l of c.lines; track l.variantId) {
          <li class="line">
            <img [src]="l.imageUrl ?? '/img/oprema.svg'" alt="" width="72" height="72" />
            <div class="line-info">
              <a [routerLink]="['/p', l.productSlug]">{{ i18n.name(l) }}</a>
              <span class="muted small">{{ i18n.variant(l) }} · SKU {{ l.sku }}</span>
              @if (l.quantity > l.available) {
                <span class="badge out">{{ i18n.t('available') }}: {{ l.available }}</span>
              }
            </div>
            <input class="qty" type="number" min="1" [max]="maxQuantity" [value]="l.quantity"
                   [attr.aria-label]="i18n.t('quantity')" (change)="setQuantity(l, $any($event.target).value)" />
            <span class="price">{{ l.unitPriceFening * l.quantity | money }}</span>
            <button type="button" class="link" (click)="setQuantity(l, 0)">{{ i18n.t('remove') }}</button>
          </li>
        }
      </ul>

      <div class="summary">
        <p class="total"><span>{{ i18n.t('total') }}</span> <span class="price big">{{ c.totalFening | money }}</span></p>
        <p class="muted small">{{ i18n.t('vatIncluded') }}: {{ c.vatFening | money }}</p>

        <form class="form" (submit)="checkout($event)">
          @if (auth.user(); as user) {
            <p class="muted small">{{ i18n.t('orderFor') }} {{ user.email }}</p>
          } @else {
            <label>
              {{ i18n.t('email') }}
              <input type="email" name="email" autocomplete="email" required (input)="email.set($any($event.target).value)" />
            </label>
            <p class="muted small">
              {{ i18n.t('guestNote') }} <a routerLink="/login" [queryParams]="{ returnUrl: '/cart' }">{{ i18n.t('login') }}</a>
            </p>
          }
          @if (error(); as e) {
            <p class="error" role="alert">
              @switch (e.kind) {
                @case ('stock') { {{ i18n.t('notEnoughStock') }}: {{ stockItem() }} }
                @case ('email') { {{ i18n.t('invalidEmail') }} }
                @default { {{ i18n.t('checkoutFailed') }} }
              }
            </p>
          }
          <button class="btn" type="submit" [disabled]="busy()">{{ i18n.t('checkout') }}</button>
        </form>
      </div>
    }
  `,
})
export class CartPage {
  protected readonly i18n = inject(I18n);
  protected readonly cart = inject(Cart);
  protected readonly auth = inject(Auth);
  private readonly http = inject(HttpClient);
  protected readonly maxQuantity = maxQuantity;

  protected readonly email = signal(''); // guests only; a logged-in order uses the account email
  protected readonly busy = signal(false);
  protected readonly error = signal<CheckoutError | null>(null);
  protected readonly stockItem = computed(() => {
    const e = this.error();
    return e?.kind === 'stock' ? `${this.i18n.name(e.item)} (${this.i18n.t('available')}: ${e.item.available})` : '';
  });

  protected async setQuantity(line: CartLine, value: string | number): Promise<void> {
    const q = Math.min(Math.max(Math.trunc(Number(value)) || 0, 0), maxQuantity);
    await this.cart.setQuantity(line.variantId, q);
  }

  protected async checkout(event: Event): Promise<void> {
    event.preventDefault();
    this.busy.set(true);
    this.error.set(null);
    try {
      const { url } = await firstValueFrom(this.http.post<{ url: string }>('/api/checkout', { email: this.auth.user() ? null : this.email() }));
      location.href = url; // Stripe's hosted payment page, or the order page in demo-payment mode
    } catch (e) {
      this.busy.set(false);
      if (e instanceof HttpErrorResponse && e.status === 409) {
        this.error.set({ kind: 'stock', item: e.error as OutOfStock });
        this.cart.reload(); // show current availability
      } else if (e instanceof HttpErrorResponse && e.status === 400 && e.error?.errors?.email) {
        this.error.set({ kind: 'email' });
      } else {
        this.error.set({ kind: 'other' });
      }
    }
  }
}
