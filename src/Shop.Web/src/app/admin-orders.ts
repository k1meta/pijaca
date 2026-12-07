import { Component, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { HttpClient, httpResource } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import type { AdminOrderDetail, AdminOrderListItem, OrderAction } from './admin';
import { problemText } from './admin';
import { OrderStatus } from './cart';
import { PagedResult } from './catalog';
import { I18n } from './i18n';
import { MoneyPipe } from './money.pipe';
import { badgeClass } from './orders';

const statuses: OrderStatus[] = ['PendingPayment', 'Paid', 'Shipped', 'Delivered', 'Cancelled', 'Refunded'];

/** /admin/orders: all orders, filtered by status, number/email, or "needs refund". */
@Component({
  selector: 'app-admin-orders',
  imports: [RouterLink, MoneyPipe, DatePipe],
  template: `
    <form class="filters" (submit)="search($event, q.value)">
      <select [attr.aria-label]="i18n.t('status')" (change)="status.set(sel.value); page.set(1)" #sel>
        <option value="">{{ i18n.t('allStatuses') }}</option>
        @for (s of statuses; track s) {
          <option [value]="s" [selected]="status() === s">{{ i18n.status(s) }}</option>
        }
      </select>
      <input #q type="search" [placeholder]="i18n.t('searchOrders')" [attr.aria-label]="i18n.t('searchOrders')" />
      <label><input type="checkbox" [checked]="needsRefund()" (change)="needsRefund.set(!needsRefund()); page.set(1)" /> {{ i18n.t('needsRefund') }}</label>
      <button class="btn" type="submit">{{ i18n.t('filter') }}</button>
    </form>

    @if (orders.hasValue()) {
      @let r = orders.value();
      @if (r.items.length === 0) {
        <p class="muted">{{ i18n.t('noOrders') }}</p>
      } @else {
        <table class="table">
          <thead>
            <tr><th>{{ i18n.t('order') }}</th><th>{{ i18n.t('date') }}</th><th>{{ i18n.t('customer') }}</th><th>{{ i18n.t('status') }}</th><th class="num">{{ i18n.t('total') }}</th></tr>
          </thead>
          <tbody>
            @for (o of r.items; track o.id) {
              <tr>
                <td><a [routerLink]="[o.id]">{{ o.number }}</a></td>
                <td>{{ o.createdAt | date: 'dd.MM.yyyy. HH:mm' }}</td>
                <td>{{ o.email }}</td>
                <td>
                  <span class="badge" [class]="badgeClass(o.status)">{{ i18n.status(o.status) }}</span>
                  @if (o.needsRefund) { <span class="badge low">{{ i18n.t('needsRefund') }}</span> }
                </td>
                <td class="num">{{ o.totalFening | money }}</td>
              </tr>
            }
          </tbody>
        </table>
        @if (r.total > r.pageSize) {
          <nav class="pager">
            <button class="btn" type="button" [disabled]="r.page <= 1" (click)="page.set(r.page - 1)">{{ i18n.t('prev') }}</button>
            <span>{{ i18n.t('page') }} {{ r.page }} {{ i18n.t('of') }} {{ pages(r) }}</span>
            <button class="btn" type="button" [disabled]="r.page >= pages(r)" (click)="page.set(r.page + 1)">{{ i18n.t('next') }}</button>
          </nav>
        }
      }
    } @else if (orders.error()) {
      <p class="muted">{{ i18n.t('loadError') }}</p>
    } @else {
      <p class="muted">{{ i18n.t('loading') }}</p>
    }
  `,
})
export class AdminOrders {
  protected readonly i18n = inject(I18n);
  protected readonly statuses = statuses;
  protected readonly badgeClass = badgeClass;
  protected readonly status = signal('');
  protected readonly q = signal('');
  protected readonly needsRefund = signal(false);
  protected readonly page = signal(1);

  protected readonly orders = httpResource<PagedResult<AdminOrderListItem>>(() => ({
    url: '/api/admin/orders',
    params: { status: this.status(), q: this.q(), needsRefund: this.needsRefund(), page: this.page() },
  }));

  protected search(event: Event, q: string): void {
    event.preventDefault();
    this.q.set(q.trim());
    this.page.set(1);
  }

  protected pages(r: PagedResult<unknown>): number {
    return Math.ceil(r.total / r.pageSize);
  }
}

/** /admin/orders/:id: lines, status history and the actions the server says are allowed now (refund). */
@Component({
  selector: 'app-admin-order',
  imports: [RouterLink, MoneyPipe, DatePipe],
  template: `
    <a routerLink="/admin/orders">← {{ i18n.t('back') }}</a>
    @if (order.hasValue()) {
      @let o = order.value();
      <h1>{{ i18n.t('order') }} {{ o.number }} <span class="badge" [class]="badgeClass(o.status)">{{ i18n.status(o.status) }}</span></h1>
      @if (o.needsRefund) { <p class="notice">{{ i18n.t('needsRefund') }}</p> }
      <p>
        {{ o.email }} ({{ o.hasAccount ? i18n.t('account') : i18n.t('guest') }})
        · {{ o.createdAt | date: 'dd.MM.yyyy. HH:mm' }}
        @if (o.paidAt) { · {{ i18n.t('paidAt') }} {{ o.paidAt | date: 'dd.MM.yyyy. HH:mm' }} }
        · <a [routerLink]="['/order', o.publicId]">{{ i18n.t('customer') }} ↗</a>
      </p>

      <div class="buy">
        @for (a of o.actions; track a) {
          <button class="btn" type="button" [disabled]="busy()" (click)="act(a)">{{ i18n.t(a) }}</button>
        }
      </div>
      @if (o.status === 'Paid' || o.status === 'Shipped') { <p class="muted small">{{ i18n.t('shippingByCourier') }}</p> }
      @if (error()) { <p class="error" role="alert">{{ error() }}</p> }

      <h2>{{ i18n.t('products') }}</h2>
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

      <h2>{{ i18n.t('history') }}</h2>
      <table class="table">
        <thead><tr><th>{{ i18n.t('date') }}</th><th>{{ i18n.t('status') }}</th><th>{{ i18n.t('changedBy') }}</th><th></th></tr></thead>
        <tbody>
          @for (h of o.history; track $index) {
            <tr>
              <td>{{ h.at | date: 'dd.MM.yyyy. HH:mm:ss' }}</td>
              <td>{{ h.from ? i18n.status(h.from) + ' → ' : '' }}{{ i18n.status(h.to) }}</td>
              <td>{{ h.changedBy }}</td>
              <td class="muted small">{{ h.note }}</td>
            </tr>
          }
        </tbody>
      </table>
    } @else if (order.error()) {
      <p class="muted">{{ i18n.t('orderNotFound') }}</p>
    } @else {
      <p class="muted">{{ i18n.t('loading') }}</p>
    }
  `,
})
export class AdminOrder {
  readonly id = input.required<string>();
  protected readonly i18n = inject(I18n);
  protected readonly badgeClass = badgeClass;
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  private readonly http = inject(HttpClient);

  protected readonly order = httpResource<AdminOrderDetail>(() => `/api/admin/orders/${encodeURIComponent(this.id())}`);

  protected async act(action: OrderAction): Promise<void> {
    if (action === 'refund' && !confirm(this.i18n.t('confirmRefund'))) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const updated = await firstValueFrom(this.http.post<AdminOrderDetail>(`/api/admin/orders/${this.id()}/${action}`, null));
      this.order.set(updated);
    } catch (e) {
      this.error.set(problemText(e, this.i18n.t('loadError')));
      this.order.reload(); // 409: someone else changed it; show the current state
    } finally {
      this.busy.set(false);
    }
  }
}
