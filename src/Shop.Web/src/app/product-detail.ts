import { Component, computed, inject, input, linkedSignal } from '@angular/core';
import { httpResource } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { ProductDetail as Product } from './catalog';
import { I18n } from './i18n';
import { MoneyPipe } from './money.pipe';

const unique = <T,>(xs: T[]) => [...new Set(xs)];

@Component({
  selector: 'app-product-detail',
  imports: [RouterLink, MoneyPipe],
  template: `
    @if (product.hasValue()) {
      @let p = product.value();
      <nav class="crumbs">
        <a routerLink="/">{{ i18n.t('home') }}</a> /
        <a [routerLink]="['/c', p.category.slug]">{{ i18n.name(p.category) }}</a> /
        {{ i18n.name(p) }}
      </nav>

      <div class="detail">
        <img [src]="p.images[0] ?? '/img/oprema.svg'" [alt]="i18n.name(p)" width="400" height="400" />

        <div>
          <h1>{{ i18n.name(p) }}</h1>
          <p class="price big">{{ (selected()?.priceFening ?? p.priceFening) | money }}</p>
          <p class="muted small">{{ i18n.t('priceInclVat') }}</p>

          @if (colors().length > 1 || colors()[0]) {
            <fieldset class="picker">
              <legend>{{ i18n.t('color') }}: {{ i18n.color(color()) }}</legend>
              @for (c of colors(); track c) {
                <button type="button" class="chip" [class.active]="c === color()" [attr.aria-pressed]="c === color()" (click)="color.set(c)">
                  <span class="swatch" [attr.data-color]="c"></span>{{ i18n.color(c) }}
                </button>
              }
            </fieldset>
          }

          @if (sizes()[0]) {
            <fieldset class="picker">
              <legend>{{ i18n.t('size') }}</legend>
              @for (s of sizes(); track s) {
                <button type="button" class="chip" [class.active]="s === size()" [class.soldout]="!availableIn(s)" [attr.aria-pressed]="s === size()" (click)="size.set(s)">{{ s }}</button>
              }
            </fieldset>
          }

          @let v = selected();
          @if (v) {
            @if (v.available === 0) {
              <p class="badge out">{{ i18n.t('outOfStock') }}</p>
            } @else if (v.available <= 3) {
              <p class="badge low">{{ i18n.t('lowStock') }} {{ v.available }} {{ i18n.t('pieces') }}</p>
            } @else {
              <p class="badge in">{{ i18n.t('inStock') }}</p>
            }
            <p class="muted small">SKU {{ v.sku }}</p>
          }

          <p class="description">{{ i18n.pick(p.descriptionBs, p.descriptionEn) }}</p>
        </div>
      </div>
    } @else if (product.error()) {
      <p class="muted">{{ notFound() ? i18n.t('notFound') : i18n.t('loadError') }}</p>
      <a routerLink="/">{{ i18n.t('home') }}</a>
    } @else {
      <p class="muted">{{ i18n.t('loading') }}</p>
    }
  `,
})
export class ProductDetail {
  readonly slug = input.required<string>();
  protected readonly i18n = inject(I18n);

  protected readonly product = httpResource<Product>(() => `/api/products/${encodeURIComponent(this.slug())}`);
  protected readonly notFound = computed(() => (this.product.error() as { status?: number } | undefined)?.status === 404);

  private readonly variants = computed(() => (this.product.hasValue() ? this.product.value().variants : []));
  protected readonly colors = computed(() => unique(this.variants().map(v => v.color)));
  protected readonly sizes = computed(() => unique(this.variants().map(v => v.size)));

  // Start on the first variant that is in stock; reset when another product loads.
  private readonly initial = computed(() => this.variants().find(v => v.available > 0) ?? this.variants()[0]);
  protected readonly color = linkedSignal(() => this.initial()?.color ?? null);
  protected readonly size = linkedSignal(() => this.initial()?.size ?? null);

  protected readonly selected = computed(() =>
    this.variants().find(v => v.color === this.color() && v.size === this.size()));

  protected availableIn(size: string | null): boolean {
    return this.variants().some(v => v.color === this.color() && v.size === size && v.available > 0);
  }
}
