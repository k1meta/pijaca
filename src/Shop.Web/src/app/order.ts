import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { HttpClient, httpResource } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { RouterLink } from '@angular/router';
import { Cart, Order } from './cart';
import { I18n } from './i18n';
import { MoneyPipe } from './money.pipe';

const pollEveryMs = 2000;
const maxPolls = 15;

/** Order confirmation (/order/:id), Stripe's success URL. With ?demo=1 (no Stripe configured) it takes a demo payment. */
@Component({
  selector: 'app-order',
  imports: [RouterLink, MoneyPipe],
  template: `
    @if (order.hasValue()) {
      @let o = order.value();
      <h1>{{ i18n.t('order') }} {{ o.number }}</h1>
      @switch (o.status) {
        @case ('Paid') { <p class="notice ok">{{ i18n.t('thanks') }} {{ i18n.t('confirmationSent') }} {{ o.email }}.</p> }
        @case ('PendingPayment') {
          @if (demo()) {
            <div class="notice">
              <p>{{ i18n.t('demoPayment') }}</p>
              <button class="btn" type="button" [disabled]="paying()" (click)="pay()">{{ i18n.t('payDemo') }}</button>
            </div>
          } @else {
            <p class="notice" role="status">{{ i18n.t('paymentPending') }}</p>
          }
        }
        @case ('Shipped') { <p class="notice ok">{{ i18n.t('orderShipped') }}</p> }
        @case ('Delivered') { <p class="notice ok">{{ i18n.t('orderDelivered') }}</p> }
        @case ('Cancelled') { <p class="notice bad">{{ i18n.t('orderCancelled') }}</p> }
        @case ('Refunded') { <p class="notice">{{ i18n.t('orderRefunded') }}</p> }
      }

      <ul class="lines">
        @for (l of o.lines; track l.sku) {
          <li class="line">
            <div class="line-info">
              <span>{{ i18n.name(l) }}</span>
              <span class="muted small">{{ i18n.variant(l) }} · SKU {{ l.sku }}</span>
            </div>
            <span>{{ l.quantity }} × {{ l.unitPriceFening | money }}</span>
            <span class="price">{{ l.unitPriceFening * l.quantity | money }}</span>
          </li>
        }
      </ul>
      <div class="summary">
        <p class="total"><span>{{ i18n.t('total') }}</span> <span class="price big">{{ o.totalFening | money }}</span></p>
        <p class="muted small">{{ i18n.t('vatIncluded') }}: {{ o.vatFening | money }}</p>
      </div>
      <a class="btn" routerLink="/">{{ i18n.t('continueShopping') }}</a>
    } @else if (order.error()) {
      <p class="muted">{{ notFound() ? i18n.t('orderNotFound') : i18n.t('loadError') }}</p>
    } @else {
      <p class="muted">{{ i18n.t('loading') }}</p>
    }
  `,
})
export class OrderPage {
  readonly id = input.required<string>();
  readonly demo = input<string>();
  protected readonly i18n = inject(I18n);
  protected readonly paying = signal(false);
  private readonly cart = inject(Cart);
  private readonly http = inject(HttpClient);

  protected readonly order = httpResource<Order>(() => `/api/orders/${encodeURIComponent(this.id())}`);
  protected readonly notFound = computed(() => (this.order.error() as { status?: number } | undefined)?.status === 404);
  private polls = 0;

  constructor() {
    // Stripe redirects here before (or right after) its webhook arrives, so poll briefly until the payment is confirmed.
    effect(onCleanup => {
      if (!this.order.hasValue()) return;
      if (this.order.value().status === 'Paid') this.cart.reload(); // the webhook emptied the cart
      if (this.order.value().status !== 'PendingPayment' || this.demo() || this.polls >= maxPolls) return;
      const timer = setTimeout(() => {
        this.polls++;
        this.order.reload();
      }, pollEveryMs);
      onCleanup(() => clearTimeout(timer));
    });
  }

  protected async pay(): Promise<void> {
    this.paying.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/orders/${encodeURIComponent(this.id())}/demo-pay`, null));
    } catch {
      // 409: no longer pending (paid in another tab, or expired); the reload below shows the real status
    }
    this.paying.set(false);
    this.order.reload();
  }
}
