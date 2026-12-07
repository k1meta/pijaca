import { Injectable, computed, inject } from '@angular/core';
import { HttpClient, httpResource } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';

export interface User {
  email: string;
  isAdmin: boolean;
}

/** Cookie session through ASP.NET Core Identity's built-in endpoints under /api/auth. */
@Injectable({ providedIn: 'root' })
export class Auth {
  private readonly http = inject(HttpClient);

  // 401 for guests, so "no value" means "not logged in".
  private readonly info = httpResource<User>(() => '/api/auth/me');
  readonly user = computed(() => (this.info.hasValue() ? this.info.value() : null));
  readonly isAdmin = computed(() => this.user()?.isAdmin ?? false);

  async login(email: string, password: string): Promise<void> {
    await firstValueFrom(this.http.post('/api/auth/login', { email, password }, { params: { useCookies: true } }));
    this.info.reload();
  }

  async register(email: string, password: string): Promise<void> {
    await firstValueFrom(this.http.post('/api/auth/register', { email, password }));
    await this.login(email, password);
  }

  async logout(): Promise<void> {
    await firstValueFrom(this.http.post('/api/auth/logout', {}));
    this.info.reload();
  }
}
