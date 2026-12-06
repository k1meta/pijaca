import { Component, inject } from '@angular/core';
import { httpResource } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { Categories, PagedResult, ProductListItem } from './catalog';
import { I18n } from './i18n';
import { ProductCard } from './product-card';

@Component({
  selector: 'app-home',
  imports: [RouterLink, ProductCard],
  template: `
    <section class="hero">
      <h1>{{ i18n.t('heroTitle') }}</h1>
      <p>{{ i18n.t('heroText') }}</p>
    </section>

    <h2>{{ i18n.t('categories') }}</h2>
    <div class="grid categories">
      @for (c of categories.all.value(); track c.slug) {
        <a class="card category" [routerLink]="['/c', c.slug]">
          <img [src]="'/img/' + c.slug + '.svg'" alt="" width="400" height="400" />
          <span>{{ i18n.name(c) }}</span>
        </a>
      }
    </div>

    <h2>{{ i18n.t('featured') }}</h2>
    @if (featured.hasValue()) {
      <div class="grid">
        @for (p of featured.value().items; track p.slug) {
          <app-product-card [product]="p" />
        }
      </div>
    } @else if (featured.error()) {
      <p class="muted">{{ i18n.t('loadError') }}</p>
    }
  `,
})
export class Home {
  protected readonly i18n = inject(I18n);
  protected readonly categories = inject(Categories);
  // ponytail: "featured" = first 8 products by name; add a Featured flag when an admin needs to pick them.
  protected readonly featured = httpResource<PagedResult<ProductListItem>>(() => '/api/products?pageSize=8');
}
