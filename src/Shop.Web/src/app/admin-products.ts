import { Component, effect, inject, input, signal } from '@angular/core';
import { HttpClient, httpResource } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import type { AdminProduct } from './admin';
import { problemText } from './admin';
import { Categories } from './catalog';
import { I18n } from './i18n';
import { MoneyPipe } from './money.pipe';

/** /admin/products: the stock view. Stock, reserved (open orders) and available per variant. */
@Component({
  selector: 'app-admin-products',
  imports: [RouterLink, MoneyPipe],
  template: `
    <div class="filters">
      <input type="search" [placeholder]="i18n.t('searchPlaceholder')" [attr.aria-label]="i18n.t('search')" (input)="q.set(f.value)" #f />
      <a class="btn" routerLink="new">{{ i18n.t('newProduct') }}</a>
    </div>
    @if (products.hasValue()) {
      <table class="table">
        <thead>
          <tr><th>{{ i18n.t('products') }}</th><th class="num">{{ i18n.t('priceInclVat') }}</th><th>{{ i18n.t('variants') }}: {{ i18n.t('stock') }} / {{ i18n.t('reserved') }} / {{ i18n.t('available') }}</th><th></th></tr>
        </thead>
        <tbody>
          @for (p of filtered(); track p.id) {
            <tr [class.muted]="p.isHidden">
              <td>
                <a [routerLink]="[p.id]">{{ i18n.name(p) }}</a>
                <div class="muted small">{{ p.categorySlug }} · {{ p.slug }}</div>
                @if (p.isHidden) { <span class="badge out">{{ i18n.t('hidden') }}</span> }
              </td>
              <td class="num">{{ p.priceFening | money }}</td>
              <td>
                <ul class="stock">
                  @for (v of p.variants; track v.id) {
                    <li [class.bad]="v.stock - v.reserved <= 0">
                      <code>{{ v.sku }}</code> {{ v.stock }} / {{ v.reserved }} / <strong>{{ v.stock - v.reserved }}</strong>
                    </li>
                  }
                </ul>
              </td>
              <td>
                @if (!p.isHidden) {
                  <button class="link" type="button" (click)="hide(p)">{{ i18n.t('hide') }}</button>
                }
              </td>
            </tr>
          }
        </tbody>
      </table>
    } @else if (products.error()) {
      <p class="muted">{{ i18n.t('loadError') }}</p>
    } @else {
      <p class="muted">{{ i18n.t('loading') }}</p>
    }
  `,
})
export class AdminProducts {
  protected readonly i18n = inject(I18n);
  protected readonly q = signal('');
  protected readonly products = httpResource<AdminProduct[]>(() => '/api/admin/products');
  private readonly http = inject(HttpClient);

  // ponytail: filtered in the browser; the admin list is the whole catalog anyway.
  protected filtered(): AdminProduct[] {
    const q = this.q().trim().toLowerCase();
    const all = this.products.value() ?? [];
    return q ? all.filter(p => [p.nameBs, p.nameEn, p.slug, ...p.variants.map(v => v.sku)].some(s => s.toLowerCase().includes(q))) : all;
  }

  protected async hide(p: AdminProduct): Promise<void> {
    await firstValueFrom(this.http.delete(`/api/admin/products/${p.id}`));
    this.products.reload();
  }
}

// The form edits prices in KM; the API takes fening.
interface FormVariant {
  id: number | null;
  sku: string;
  size: string;
  color: string;
  overrideKm: number | null;
  stock: number;
  reserved: number;
}

interface FormModel {
  id: number | null;
  slug: string;
  categorySlug: string;
  nameBs: string;
  nameEn: string;
  descriptionBs: string;
  descriptionEn: string;
  priceKm: number;
  isHidden: boolean;
  images: string;
  variants: FormVariant[];
}

const blankVariant = (): FormVariant => ({ id: null, sku: '', size: '', color: '', overrideKm: null, stock: 0, reserved: 0 });

const toKm = (fening: number) => fening / 100;
const toFening = (km: number) => Math.round(km * 100);

/**
 * /admin/products/new and /admin/products/:id. Variants can be added and edited, not removed (orders reference them).
 * Stock and prices are entered only for new products and variants; after that the ERP owns them and the API ignores them.
 */
@Component({
  selector: 'app-admin-product-form',
  imports: [FormsModule, RouterLink],
  template: `
    <a routerLink="/admin/products">← {{ i18n.t('back') }}</a>
    @if (model(); as m) {
      <h1>{{ m.id ? i18n.t('editProduct') : i18n.t('newProduct') }}</h1>
      <form class="form wide" (ngSubmit)="save(m)">
        <div class="row">
          <label>{{ i18n.t('nameBs') }} <input name="nameBs" [(ngModel)]="m.nameBs" required maxlength="150" /></label>
          <label>{{ i18n.t('nameEn') }} <input name="nameEn" [(ngModel)]="m.nameEn" required maxlength="150" /></label>
        </div>
        @if (m.id) { <p class="notice">{{ i18n.t('erpManaged') }}</p> }
        <div class="row">
          <label>{{ i18n.t('slug') }} <input name="slug" [(ngModel)]="m.slug" required pattern="[a-z0-9]+(-[a-z0-9]+)*" maxlength="150" /></label>
          <label>{{ i18n.t('category') }}
            <select name="category" [(ngModel)]="m.categorySlug" required>
              @for (c of categories.all.value(); track c.slug) {
                <option [value]="c.slug">{{ i18n.name(c) }}</option>
              }
            </select>
          </label>
          <label>{{ i18n.t('priceKm') }} <input name="price" type="number" min="0.01" step="0.01" [(ngModel)]="m.priceKm" required [disabled]="!!m.id" /></label>
        </div>
        <label>{{ i18n.t('descriptionBs') }} <textarea name="descBs" rows="4" [(ngModel)]="m.descriptionBs" required maxlength="2000"></textarea></label>
        <label>{{ i18n.t('descriptionEn') }} <textarea name="descEn" rows="4" [(ngModel)]="m.descriptionEn" required maxlength="2000"></textarea></label>
        <label>{{ i18n.t('images') }} <textarea name="images" rows="2" [(ngModel)]="m.images"></textarea></label>
        <label class="check"><input name="hidden" type="checkbox" [(ngModel)]="m.isHidden" /> {{ i18n.t('hidden') }} <span class="muted small">{{ i18n.t('hiddenHint') }}</span></label>

        <fieldset>
          <legend>{{ i18n.t('variants') }}</legend>
          <table class="table">
            <thead>
              <tr><th>SKU</th><th>{{ i18n.t('size') }}</th><th>{{ i18n.t('color') }}</th><th>{{ i18n.t('priceOverrideKm') }}</th><th>{{ i18n.t('stock') }}</th><th>{{ i18n.t('reserved') }}</th></tr>
            </thead>
            <tbody>
              @for (v of m.variants; track $index; let i = $index) {
                <tr>
                  <td><input [name]="'sku' + i" [(ngModel)]="v.sku" required maxlength="50" aria-label="SKU" /></td>
                  <td><input [name]="'size' + i" [(ngModel)]="v.size" maxlength="20" [attr.aria-label]="i18n.t('size')" /></td>
                  <td><input [name]="'color' + i" [(ngModel)]="v.color" maxlength="50" [attr.aria-label]="i18n.t('color')" /></td>
                  <td><input [name]="'override' + i" type="number" min="0.01" step="0.01" [(ngModel)]="v.overrideKm" [disabled]="!!v.id" [attr.aria-label]="i18n.t('priceOverrideKm')" /></td>
                  <td><input [name]="'stock' + i" type="number" [min]="v.reserved" step="1" [(ngModel)]="v.stock" required [disabled]="!!v.id" [attr.aria-label]="i18n.t('stock')" /></td>
                  <td class="num">{{ v.reserved }}</td>
                </tr>
              }
            </tbody>
          </table>
          <button class="link" type="button" (click)="m.variants.push(blankVariant())">+ {{ i18n.t('addVariant') }}</button>
        </fieldset>

        @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
        @if (saved()) { <p class="notice ok" role="status">{{ i18n.t('saved') }}</p> }
        <button class="btn" type="submit" [disabled]="busy()">{{ i18n.t('save') }}</button>
      </form>
    } @else if (error()) {
      <p class="muted">{{ error() }}</p>
    } @else {
      <p class="muted">{{ i18n.t('loading') }}</p>
    }
  `,
})
export class AdminProductForm {
  readonly id = input<string>(); // undefined on /new
  protected readonly i18n = inject(I18n);
  protected readonly categories = inject(Categories);
  protected readonly model = signal<FormModel | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly saved = signal(false);
  protected readonly blankVariant = blankVariant;
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  constructor() {
    effect(async () => {
      const id = this.id();
      this.saved.set(false);
      if (!id) {
        this.model.set({
          id: null, slug: '', categorySlug: '', nameBs: '', nameEn: '', descriptionBs: '', descriptionEn: '',
          priceKm: 0, isHidden: false, images: '', variants: [blankVariant()],
        });
        return;
      }
      try {
        this.model.set(toForm(await firstValueFrom(this.http.get<AdminProduct>(`/api/admin/products/${encodeURIComponent(id)}`))));
      } catch {
        this.error.set(this.i18n.t('notFound'));
      }
    });
  }

  protected async save(m: FormModel): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.saved.set(false);
    const body: AdminProduct = {
      id: m.id, slug: m.slug.trim(), categorySlug: m.categorySlug, nameBs: m.nameBs, nameEn: m.nameEn,
      descriptionBs: m.descriptionBs, descriptionEn: m.descriptionEn, priceFening: toFening(m.priceKm), isHidden: m.isHidden,
      images: m.images.split('\n').map(s => s.trim()).filter(Boolean),
      variants: m.variants.map(v => ({
        id: v.id, sku: v.sku, size: v.size || null, color: v.color || null,
        priceOverrideFening: v.overrideKm ? toFening(v.overrideKm) : null, stock: v.stock, reserved: v.reserved,
      })),
    };
    try {
      const saved = m.id
        ? await firstValueFrom(this.http.put<AdminProduct>(`/api/admin/products/${m.id}`, body))
        : await firstValueFrom(this.http.post<AdminProduct>('/api/admin/products', body));
      if (m.id) this.model.set(toForm(saved));
      else await this.router.navigate(['/admin/products', saved.id]);
      this.saved.set(true);
    } catch (e) {
      this.error.set(problemText(e, this.i18n.t('loadError')));
    } finally {
      this.busy.set(false);
    }
  }
}

function toForm(p: AdminProduct): FormModel {
  return {
    ...p,
    priceKm: toKm(p.priceFening),
    images: p.images.join('\n'),
    variants: p.variants.map(v => ({
      ...v, size: v.size ?? '', color: v.color ?? '',
      overrideKm: v.priceOverrideFening === null ? null : toKm(v.priceOverrideFening),
    })),
  };
}
