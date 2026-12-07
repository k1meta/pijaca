import { Routes } from '@angular/router';
import { Account } from './account';
import { CartPage } from './cart-page';
import { Home } from './home';
import { OrderPage } from './order';
import { Orders } from './orders';
import { ProductDetail } from './product-detail';
import { ProductList } from './product-list';

export const routes: Routes = [
  { path: '', component: Home },
  { path: 'c/:slug', component: ProductList },
  { path: 'search', component: ProductList },
  { path: 'p/:slug', component: ProductDetail },
  { path: 'cart', component: CartPage },
  { path: 'order/:id', component: OrderPage },
  { path: 'orders', component: Orders },
  { path: 'login', component: Account, data: { mode: 'login' } },
  { path: 'register', component: Account, data: { mode: 'register' } },
  { path: 'admin', loadChildren: () => import('./admin').then(m => m.adminRoutes) },
  { path: '**', redirectTo: '' },
];
