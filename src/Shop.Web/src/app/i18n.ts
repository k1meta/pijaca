import { Injectable, effect, signal } from '@angular/core';

export type Lang = 'bs' | 'en';

// UI strings as [bs, en]. Product text comes from the API in both languages.
// ponytail: plain dictionary; Angular's $localize is build-time per locale and can't do a live toggle.
const strings = {
  home: ['Početna', 'Home'],
  search: ['Pretraga', 'Search'],
  searchPlaceholder: ['Traži proizvode…', 'Search products…'],
  searchResults: ['Rezultati pretrage', 'Search results'],
  allProducts: ['Svi proizvodi', 'All products'],
  categories: ['Kategorije', 'Categories'],
  featured: ['Izdvojeno', 'Featured'],
  heroTitle: ['Oprema za planine i grad', 'Gear for the mountains and the city'],
  heroText: ['Jakne, obuća i oprema za Bjelašnicu, Jahorinu i sve između.', 'Jackets, footwear and gear for Bjelašnica, Jahorina and everything in between.'],
  from: ['od', 'from'],
  outOfStock: ['Nema na stanju', 'Out of stock'],
  inStock: ['Na stanju', 'In stock'],
  lowStock: ['Još samo', 'Only'],
  pieces: ['kom.', 'left'],
  color: ['Boja', 'Color'],
  size: ['Veličina', 'Size'],
  priceInclVat: ['Cijena sa PDV-om', 'Price incl. VAT'],
  noResults: ['Nema proizvoda.', 'No products found.'],
  notFound: ['Proizvod nije pronađen.', 'Product not found.'],
  loadError: ['Greška pri učitavanju. Pokušajte ponovo.', 'Could not load. Please try again.'],
  loading: ['Učitavanje…', 'Loading…'],
  prev: ['Prethodna', 'Previous'],
  next: ['Sljedeća', 'Next'],
  page: ['Stranica', 'Page'],
  of: ['od', 'of'],
} satisfies Record<string, [string, string]>;

const colors: Record<string, [string, string]> = {
  black: ['crna', 'black'],
  white: ['bijela', 'white'],
  grey: ['siva', 'grey'],
  red: ['crvena', 'red'],
  navy: ['tamnoplava', 'navy'],
  blue: ['plava', 'blue'],
  green: ['zelena', 'green'],
  olive: ['maslinasta', 'olive'],
  yellow: ['žuta', 'yellow'],
  orange: ['narandžasta', 'orange'],
  beige: ['bež', 'beige'],
  brown: ['smeđa', 'brown'],
};

@Injectable({ providedIn: 'root' })
export class I18n {
  readonly lang = signal<Lang>(localStorage.getItem('lang') === 'en' ? 'en' : 'bs');

  constructor() {
    effect(() => {
      localStorage.setItem('lang', this.lang());
      document.documentElement.lang = this.lang();
    });
  }

  t(key: keyof typeof strings): string {
    return strings[key][this.lang() === 'bs' ? 0 : 1];
  }

  pick<T>(bs: T, en: T): T {
    return this.lang() === 'bs' ? bs : en;
  }

  name(x: { nameBs: string; nameEn: string }): string {
    return this.pick(x.nameBs, x.nameEn);
  }

  color(key: string | null): string {
    const c = key ? colors[key] : undefined;
    return c ? this.pick(c[0], c[1]) : (key ?? '');
  }
}
