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
  // Cart and checkout
  cart: ['Korpa', 'Cart'],
  cartEmpty: ['Korpa je prazna.', 'Your cart is empty.'],
  addToCart: ['Dodaj u korpu', 'Add to cart'],
  added: ['Dodano u korpu', 'Added to cart'],
  viewCart: ['Pogledaj korpu', 'View cart'],
  quantity: ['Količina', 'Quantity'],
  remove: ['Ukloni', 'Remove'],
  total: ['Ukupno', 'Total'],
  vatIncluded: ['Od toga PDV 17%', 'Incl. 17% VAT'],
  available: ['Dostupno', 'Available'],
  continueShopping: ['Nastavi kupovinu', 'Continue shopping'],
  checkout: ['Plati karticom', 'Pay by card'],
  orderFor: ['Narudžba za', 'Order for'],
  guestNote: ['Kupujete kao gost. Imate račun?', 'Checking out as a guest. Have an account?'],
  notEnoughStock: ['Nema dovoljno na stanju', 'Not enough in stock'],
  invalidEmail: ['Unesite ispravnu email adresu.', 'Please enter a valid email address.'],
  checkoutFailed: ['Plaćanje trenutno nije moguće. Pokušajte ponovo.', 'Payment is not available right now. Please try again.'],
  // Orders
  order: ['Narudžba', 'Order'],
  myOrders: ['Moje narudžbe', 'My orders'],
  noOrders: ['Još nemate narudžbi.', 'You have no orders yet.'],
  loginToSeeOrders: ['Prijavite se da vidite svoje narudžbe.', 'Log in to see your orders.'],
  thanks: ['Hvala na kupovini!', 'Thank you for your order!'],
  confirmationSent: ['Potvrda ide na', 'A confirmation goes to'],
  paymentPending: ['Čekamo potvrdu plaćanja…', 'Waiting for payment confirmation…'],
  orderCancelled: ['Narudžba je otkazana jer plaćanje nije završeno.', 'The order was cancelled because payment was not completed.'],
  demoPayment: ['Demo trgovina: pravo plaćanje nije uključeno, ništa se ne naplaćuje.', 'Demo shop: real payment is off and nothing is charged.'],
  payDemo: ['Plati (demo)', 'Pay (demo)'],
  orderNotFound: ['Narudžba nije pronađena.', 'Order not found.'],
  orderShipped: ['Narudžba je poslana i stiže uskoro.', 'Your order has shipped and is on its way.'],
  orderDelivered: ['Narudžba je isporučena.', 'Your order was delivered.'],
  orderRefunded: ['Novac za ovu narudžbu je vraćen.', 'This order was refunded.'],
  // Account
  login: ['Prijava', 'Log in'],
  register: ['Registracija', 'Sign up'],
  logout: ['Odjava', 'Log out'],
  email: ['Email', 'Email'],
  password: ['Lozinka', 'Password'],
  passwordRules: ['Najmanje 6 znakova, s velikim i malim slovom, brojem i simbolom.', 'At least 6 characters with upper and lower case, a digit and a symbol.'],
  loginFailed: ['Pogrešan email ili lozinka.', 'Wrong email or password.'],
  haveAccount: ['Već imate račun?', 'Already have an account?'],
  noAccount: ['Nemate račun?', 'No account yet?'],
  // Admin
  admin: ['Administracija', 'Admin'],
  orders: ['Narudžbe', 'Orders'],
  products: ['Proizvodi', 'Products'],
  allStatuses: ['Svi statusi', 'All statuses'],
  needsRefund: ['Treba vratiti novac', 'Needs refund'],
  searchOrders: ['Broj narudžbe ili email', 'Order number or email'],
  date: ['Datum', 'Date'],
  status: ['Status', 'Status'],
  customer: ['Kupac', 'Customer'],
  guest: ['gost', 'guest'],
  account: ['račun', 'account'],
  paidAt: ['Plaćeno', 'Paid at'],
  history: ['Historija statusa', 'Status history'],
  changedBy: ['Promijenio', 'Changed by'],
  shippingByCourier: ['Slanje i isporuku javlja kurir.', 'Shipping and delivery are reported by the courier.'],
  refund: ['Vrati novac', 'Refund'],
  confirmRefund: ['Vratiti novac za ovu narudžbu?', 'Refund this order?'],
  back: ['Nazad', 'Back'],
  newProduct: ['Novi proizvod', 'New product'],
  editProduct: ['Uredi proizvod', 'Edit product'],
  edit: ['Uredi', 'Edit'],
  save: ['Sačuvaj', 'Save'],
  saved: ['Sačuvano.', 'Saved.'],
  hide: ['Sakrij', 'Hide'],
  hidden: ['Skriveno', 'Hidden'],
  hiddenHint: ['Skriveni proizvod se ne prikazuje u trgovini.', 'A hidden product is not shown in the shop.'],
  nameBs: ['Naziv (BS)', 'Name (BS)'],
  nameEn: ['Naziv (EN)', 'Name (EN)'],
  descriptionBs: ['Opis (BS)', 'Description (BS)'],
  descriptionEn: ['Opis (EN)', 'Description (EN)'],
  slug: ['Slug (dio URL-a)', 'Slug (URL part)'],
  category: ['Kategorija', 'Category'],
  priceKm: ['Cijena (KM, sa PDV-om)', 'Price (KM, incl. VAT)'],
  priceOverrideKm: ['Posebna cijena (KM)', 'Price override (KM)'],
  images: ['Slike (jedan URL po redu)', 'Images (one URL per line)'],
  variants: ['Varijante', 'Variants'],
  addVariant: ['Dodaj varijantu', 'Add variant'],
  stock: ['Stanje', 'Stock'],
  reserved: ['Rezervisano', 'Reserved'],
  filter: ['Filtriraj', 'Filter'],
  erpManaged: ['Stanje i cijene postojećih artikala vodi ERP; ovdje se ne mijenjaju.', 'The ERP manages stock and prices of existing items; they can\'t be changed here.'],
  integration: ['Integracija', 'Integration'],
  outbox: ['Narudžbe poslane u ERP', 'Orders sent to the ERP'],
  inbound: ['Primljeni webhookovi (ERP i kurir)', 'Webhooks received (ERP and courier)'],
  attempts: ['Pokušaji', 'Attempts'],
  lastError: ['Zadnja greška', 'Last error'],
  nextAttempt: ['Sljedeći pokušaj', 'Next attempt'],
  retry: ['Pokušaj ponovo', 'Retry'],
  refresh: ['Osvježi', 'Refresh'],
  eventType: ['Vrsta', 'Type'],
  details: ['Detalji', 'Details'],
  nothingYet: ['Još ništa.', 'Nothing yet.'],
} satisfies Record<string, [string, string]>;

const statuses: Record<string, [string, string]> = {
  PendingPayment: ['Čeka plaćanje', 'Awaiting payment'],
  Paid: ['Plaćeno', 'Paid'],
  Shipped: ['Poslano', 'Shipped'],
  Delivered: ['Isporučeno', 'Delivered'],
  Cancelled: ['Otkazano', 'Cancelled'],
  Refunded: ['Novac vraćen', 'Refunded'],
  // Integration log
  Pending: ['Na čekanju', 'Pending'],
  Sent: ['Poslano', 'Sent'],
  Failed: ['Neuspjelo', 'Failed'],
  Processed: ['Obrađeno', 'Processed'],
  Rejected: ['Odbijeno', 'Rejected'],
};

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

  /** "crna / XL" for a cart or order line. */
  variant(x: { color: string | null; size: string | null }): string {
    return [this.color(x.color), x.size].filter(Boolean).join(' / ');
  }

  status(key: string): string {
    const s = statuses[key];
    return s ? this.pick(s[0], s[1]) : key;
  }
}
