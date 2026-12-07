import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { HttpClient, httpResource } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import type { IntegrationLog, OutboxMessage } from './admin';
import { problemText } from './admin';
import { I18n } from './i18n';

const badge = (status: string) =>
  ['Sent', 'Processed'].includes(status) ? 'in' : ['Failed', 'Rejected'].includes(status) ? 'out' : 'low';

/** /admin/integration: orders sent to the ERP (outbox) and webhooks received from the ERP and courier. */
@Component({
  selector: 'app-admin-integration',
  imports: [DatePipe],
  template: `
    <div class="filters">
      <button class="btn" type="button" (click)="log.reload()">{{ i18n.t('refresh') }}</button>
    </div>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (log.hasValue()) {
      @let l = log.value();
      <h2>{{ i18n.t('outbox') }}</h2>
      <table class="table">
        <thead>
          <tr><th>{{ i18n.t('order') }}</th><th>{{ i18n.t('status') }}</th><th class="num">{{ i18n.t('attempts') }}</th><th>{{ i18n.t('date') }}</th><th>{{ i18n.t('lastError') }}</th><th></th></tr>
        </thead>
        <tbody>
          @for (m of l.outbox; track m.id) {
            <tr>
              <td>{{ m.key }}</td>
              <td><span class="badge" [class]="badge(m.status)">{{ i18n.status(m.status) }}</span></td>
              <td class="num">{{ m.attempts }}</td>
              <td>
                {{ m.createdAt | date: 'dd.MM.yyyy. HH:mm:ss' }}
                @if (m.sentAt) { <div class="muted small">{{ i18n.status('Sent') }} {{ m.sentAt | date: 'HH:mm:ss' }}</div> }
                @else if (m.status === 'Pending' && m.attempts > 0) { <div class="muted small">{{ i18n.t('nextAttempt') }} {{ m.nextAttemptAt | date: 'HH:mm:ss' }}</div> }
              </td>
              <td class="muted small">{{ m.lastError }}</td>
              <td>
                @if (m.status === 'Failed') {
                  <button class="link" type="button" [disabled]="busy()" (click)="retry(m)">{{ i18n.t('retry') }}</button>
                }
              </td>
            </tr>
          } @empty {
            <tr><td colspan="6" class="muted">{{ i18n.t('nothingYet') }}</td></tr>
          }
        </tbody>
      </table>

      <h2>{{ i18n.t('inbound') }}</h2>
      <table class="table">
        <thead>
          <tr><th>{{ i18n.t('date') }}</th><th>{{ i18n.t('eventType') }}</th><th>{{ i18n.t('status') }}</th><th>{{ i18n.t('details') }}</th></tr>
        </thead>
        <tbody>
          @for (w of l.inbound; track w.id) {
            <tr>
              <td>{{ w.receivedAt | date: 'dd.MM.yyyy. HH:mm:ss' }}</td>
              <td><code>{{ w.type }}</code></td>
              <td><span class="badge" [class]="badge(w.status)">{{ i18n.status(w.status) }}</span></td>
              <td class="small">
                <code>{{ w.payload }}</code>
                @if (w.error) { <div class="error">{{ w.error }}</div> }
              </td>
            </tr>
          } @empty {
            <tr><td colspan="4" class="muted">{{ i18n.t('nothingYet') }}</td></tr>
          }
        </tbody>
      </table>
    } @else if (log.error()) {
      <p class="muted">{{ i18n.t('loadError') }}</p>
    } @else {
      <p class="muted">{{ i18n.t('loading') }}</p>
    }
  `,
})
export class AdminIntegration {
  protected readonly i18n = inject(I18n);
  protected readonly badge = badge;
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly log = httpResource<IntegrationLog>(() => '/api/admin/integration');
  private readonly http = inject(HttpClient);

  protected async retry(m: OutboxMessage): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.http.post(`/api/admin/integration/outbox/${m.id}/retry`, null));
    } catch (e) {
      this.error.set(problemText(e, this.i18n.t('loadError')));
    } finally {
      this.busy.set(false);
      this.log.reload();
    }
  }
}
