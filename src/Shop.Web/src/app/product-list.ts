import { Component, computed, inject, input } from '@angular/core';
import { httpResource } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { Categories, PagedResult, ProductListItem } from './catalog';
import { I18n } from './i18n';
import { ProductCard } from './product-card';

const pageSize = 12;

/** Category page (/c/:slug) and search results (/search?q=), both paged with ?page=. */
@Component({
  selector: 'app-product-list',
  imports: [RouterLink, ProductCard],
  template: `
    <nav class="crumbs"><a routerLink="/">{{ i18n.t('home') }}</a> / {{ title() }}</nav>
    <h1>{{ title() }}</h1>

    @if (products.hasValue()) {
      @let result = products.value();
      @if (result.items.length === 0) {
        <p class="muted">{{ i18n.t('noResults') }}</p>
      } @else {
        <div class="grid">
          @for (p of result.items; track p.slug) {
            <app-product-card [product]="p" />
          }
        </div>
        @if (pages() > 1) {
          <nav class="pager">
            <a class="btn" [class.disabled]="pageNo() <= 1" [routerLink]="[]" [queryParams]="{ page: pageNo() - 1 }" queryParamsHandling="merge">{{ i18n.t('prev') }}</a>
            <span>{{ i18n.t('page') }} {{ pageNo() }} {{ i18n.t('of') }} {{ pages() }}</span>
            <a class="btn" [class.disabled]="pageNo() >= pages()" [routerLink]="[]" [queryParams]="{ page: pageNo() + 1 }" queryParamsHandling="merge">{{ i18n.t('next') }}</a>
          </nav>
        }
      }
    } @else if (products.error()) {
      <p class="muted">{{ i18n.t('loadError') }}</p>
    } @else {
      <p class="muted">{{ i18n.t('loading') }}</p>
    }
  `,
})
export class ProductList {
  // Bound from the route param and query params (withComponentInputBinding).
  readonly slug = input<string>();
  readonly q = input<string>();
  readonly page = input<string>();

  protected readonly i18n = inject(I18n);
  private readonly categories = inject(Categories);

  protected readonly pageNo = computed(() => Math.max(1, Number(this.page()) || 1));

  protected readonly products = httpResource<PagedResult<ProductListItem>>(() => {
    const params: Record<string, string | number> = { page: this.pageNo(), pageSize };
    const slug = this.slug();
    const q = this.q()?.trim();
    if (slug) params['category'] = slug;
    if (q) params['q'] = q;
    return { url: '/api/products', params };
  });

  protected readonly pages = computed(() => {
    const r = this.products.hasValue() ? this.products.value() : undefined;
    return r ? Math.ceil(r.total / r.pageSize) : 0;
  });

  protected readonly title = computed(() => {
    if (this.q()) return `${this.i18n.t('searchResults')}: „${this.q()}“`;
    const c = this.categories.bySlug(this.slug());
    return c ? this.i18n.name(c) : this.i18n.t('allProducts');
  });
}
