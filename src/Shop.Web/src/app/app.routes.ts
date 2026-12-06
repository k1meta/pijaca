import { Routes } from '@angular/router';
import { Home } from './home';
import { ProductDetail } from './product-detail';
import { ProductList } from './product-list';

export const routes: Routes = [
  { path: '', component: Home },
  { path: 'c/:slug', component: ProductList },
  { path: 'search', component: ProductList },
  { path: 'p/:slug', component: ProductDetail },
  { path: '**', redirectTo: '' },
];
