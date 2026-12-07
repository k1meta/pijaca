import { Component, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { CanActivateFn, Router, RouterLink, RouterLinkActive, RouterOutlet, Routes } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AdminIntegration } from './admin-integration';
import { AdminOrder, AdminOrders } from './admin-orders';
import { AdminProductForm, AdminProducts } from './admin-products';
import { User } from './auth';
import { OrderLine, OrderStatus } from './cart';
import { I18n } from './i18n';

// Mirrors the DTOs in Shop.Api/Admin/*.cs.
export interface AdminOrderListItem {
  id: number;
  number: string;
  status: OrderStatus;
  email: string;
  createdAt: string;
  totalFening: number;
  needsRefund: boolean;
}

export interface StatusChange {
  from: OrderStatus | null;
  to: OrderStatus;
  changedBy: string;
  note: string | null;
  at: string;
}

// Shipped and Delivered come from the courier, so refund is the only admin action.
export type OrderAction = 'refund';

export interface AdminOrderDetail extends Omit<AdminOrderListItem, 'id'> {
  id: number;
  publicId: string;
  hasAccount: boolean;
  paidAt: string | null;
  vatFening: number;
  actions: OrderAction[];
  lines: OrderLine[];
  history: StatusChange[];
}

export interface AdminVariant {
  id: number | null;
  sku: string;
  size: string | null;
  color: string | null;
  priceOverrideFening: number | null;
  stock: number;
  reserved: number;
}

export interface AdminProduct {
  id: number | null;
  slug: string;
  categorySlug: string;
  nameBs: string;
  nameEn: string;
  descriptionBs: string;
  descriptionEn: string;
  priceFening: number;
  isHidden: boolean;
  images: string[];
  variants: AdminVariant[];
}

export interface OutboxMessage {
  id: number;
  type: string;
  key: string;
  status: 'Pending' | 'Sent' | 'Failed';
  attempts: number;
  lastError: string | null;
  createdAt: string;
  nextAttemptAt: string;
  sentAt: string | null;
}

export interface InboundWebhook {
  id: number;
  eventId: string;
  type: string;
  status: 'Processed' | 'Rejected';
  error: string | null;
  payload: string;
  receivedAt: string;
}

export interface IntegrationLog {
  outbox: OutboxMessage[];
  inbound: InboundWebhook[];
}

/** The server enforces the Admin role on /api/admin; this only keeps other users out of the pages. */
const adminGuard: CanActivateFn = async (_, state) => {
  const router = inject(Router);
  try {
    const me = await firstValueFrom(inject(HttpClient).get<User>('/api/auth/me'));
    return me.isAdmin ? true : router.parseUrl('/');
  } catch {
    return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
  }
};

/** Error text from an API ProblemDetails / ValidationProblem response. */
export function problemText(e: unknown, fallback: string): string {
  const body = (e as { error?: { detail?: string; errors?: Record<string, string[]> } })?.error;
  if (body?.errors) return Object.values(body.errors).flat().join(' ');
  return body?.detail ?? fallback;
}

@Component({
  selector: 'app-admin',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <nav class="tabs">
      <a routerLink="orders" routerLinkActive="active">{{ i18n.t('orders') }}</a>
      <a routerLink="products" routerLinkActive="active">{{ i18n.t('products') }}</a>
      <a routerLink="integration" routerLinkActive="active">{{ i18n.t('integration') }}</a>
    </nav>
    <router-outlet />
  `,
})
class AdminShell {
  protected readonly i18n = inject(I18n);
}

export const adminRoutes: Routes = [
  {
    path: '',
    component: AdminShell,
    canActivate: [adminGuard],
    children: [
      { path: '', redirectTo: 'orders', pathMatch: 'full' },
      { path: 'orders', component: AdminOrders },
      { path: 'orders/:id', component: AdminOrder },
      { path: 'products', component: AdminProducts },
      { path: 'products/new', component: AdminProductForm },
      { path: 'products/:id', component: AdminProductForm },
      { path: 'integration', component: AdminIntegration },
    ],
  },
];
