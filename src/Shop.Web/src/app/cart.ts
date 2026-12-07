import { Injectable, computed, inject } from '@angular/core';
import { HttpClient, httpResource } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';

// Mirrors the DTOs in Shop.Api/Cart/CartEndpoints.cs and Shop.Api/Orders/OrderEndpoints.cs.
export interface CartLine {
  variantId: number;
  sku: string;
  productSlug: string;
  nameBs: string;
  nameEn: string;
  size: string | null;
  color: string | null;
  imageUrl: string | null;
  unitPriceFening: number;
  quantity: number;
  available: number;
}

export interface CartDto {
  lines: CartLine[];
  totalFening: number;
  vatFening: number;
}

export interface OutOfStock {
  sku: string;
  nameBs: string;
  nameEn: string;
  available: number;
}

export interface OrderLine {
  sku: string;
  nameBs: string;
  nameEn: string;
  size: string | null;
  color: string | null;
  unitPriceFening: number;
  quantity: number;
}

export type OrderStatus = 'PendingPayment' | 'Paid' | 'Shipped' | 'Delivered' | 'Cancelled' | 'Refunded';

export interface Order {
  id: string;
  number: string;
  status: OrderStatus;
  email: string;
  createdAt: string;
  totalFening: number;
  vatFening: number;
  lines: OrderLine[];
}

export const maxQuantity = 20; // CartEndpoints.MaxQuantity

const empty: CartDto = { lines: [], totalFening: 0, vatFening: 0 };

/** The server-side cart (keyed by login or the cart_id cookie), shared by the header and pages. */
@Injectable({ providedIn: 'root' })
export class Cart {
  private readonly http = inject(HttpClient);
  private readonly resource = httpResource<CartDto>(() => '/api/cart');

  readonly value = computed(() => (this.resource.hasValue() ? this.resource.value() : empty));
  readonly count = computed(() => this.value().lines.reduce((n, l) => n + l.quantity, 0));

  quantityOf(variantId: number): number {
    return this.value().lines.find(l => l.variantId === variantId)?.quantity ?? 0;
  }

  /** Sets the absolute quantity of a line; 0 removes it. */
  async setQuantity(variantId: number, quantity: number): Promise<void> {
    const cart = await firstValueFrom(this.http.put<CartDto>(`/api/cart/items/${variantId}`, { quantity }));
    this.resource.set(cart);
  }

  /** After login or logout the server returns another (possibly merged) cart. */
  reload(): void {
    this.resource.reload();
  }
}
