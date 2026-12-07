import { Component, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { httpResource } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { Auth } from './auth';
import { Order } from './cart';
import { I18n } from './i18n';
import { MoneyPipe } from './money.pipe';

/** "My orders" (/orders) for a logged-in user. */
@Component({
  selector: 'app-orders',
  imports: [RouterLink, MoneyPipe, DatePipe],
  template: `
    <h1>{{ i18n.t('myOrders') }}</h1>
    @if (!auth.user()) {
      <p class="muted">
        {{ i18n.t('loginToSeeOrders') }} <a routerLink="/login" [queryParams]="{ returnUrl: '/orders' }">{{ i18n.t('login') }}</a>
      </p>
    } @else if (orders.hasValue()) {
      @if (orders.value().length === 0) {
        <p class="muted">{{ i18n.t('noOrders') }}</p>
      } @else {
        <ul class="lines">
          @for (o of orders.value(); track o.id) {
            <li class="line">
              <div class="line-info">
                <a [routerLink]="['/order', o.id]">{{ o.number }}</a>
                <span class="muted small">{{ o.createdAt | date: 'dd.MM.yyyy. HH:mm' }}</span>
              </div>
              <span class="badge" [class]="badgeClass(o.status)">{{ i18n.status(o.status) }}</span>
              <span class="price">{{ o.totalFening | money }}</span>
            </li>
          }
        </ul>
      }
    } @else if (orders.error()) {
      <p class="muted">{{ i18n.t('loadError') }}</p>
    } @else {
      <p class="muted">{{ i18n.t('loading') }}</p>
    }
  `,
})
export class Orders {
  protected readonly i18n = inject(I18n);
  protected readonly auth = inject(Auth);
  protected readonly orders = httpResource<Order[]>(() => (this.auth.user() ? '/api/orders' : undefined));
  protected readonly badgeClass = badgeClass;
}

/** Badge color for an order status: green when it's going well, red when it ended without a sale. */
export function badgeClass(status: string): string {
  return ['Paid', 'Shipped', 'Delivered'].includes(status) ? 'in' : ['Cancelled', 'Refunded'].includes(status) ? 'out' : '';
}
