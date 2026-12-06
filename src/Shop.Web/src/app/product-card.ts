import { Component, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ProductListItem } from './catalog';
import { I18n } from './i18n';
import { MoneyPipe } from './money.pipe';

@Component({
  selector: 'app-product-card',
  imports: [RouterLink, MoneyPipe],
  template: `
    @let p = product();
    <a class="card" [routerLink]="['/p', p.slug]">
      <img [src]="p.imageUrl ?? '/img/oprema.svg'" [alt]="i18n.name(p)" width="400" height="400" loading="lazy" />
      <div class="card-body">
        <h3>{{ i18n.name(p) }}</h3>
        <p class="price">{{ i18n.t('from') }} {{ p.fromPriceFening | money }}</p>
        @if (!p.inStock) {
          <p class="badge out">{{ i18n.t('outOfStock') }}</p>
        }
      </div>
    </a>
  `,
})
export class ProductCard {
  readonly product = input.required<ProductListItem>();
  protected readonly i18n = inject(I18n);
}
