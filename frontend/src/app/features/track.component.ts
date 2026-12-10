import { DatePipe } from '@angular/common';
import { Component, OnDestroy, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { ApiService, describeError } from '../core/api.service';
import { PublicTracking } from '../core/models';

/** Public, no-login page a customer opens from a delivery link. Refreshes every 30 seconds. */
@Component({
  selector: 'fp-track',
  standalone: true,
  imports: [DatePipe, FormsModule],
  template: `
    <main class="track">
      <p class="brand">FleetPulse delivery tracking</p>

      @if (!code()) {
        <form (ngSubmit)="go()" class="lookup">
          <label for="code">Tracking code</label>
          <div class="row">
            <input id="code" name="code" [(ngModel)]="entered" placeholder="FP7K2M9Q" autocomplete="off" required />
            <button type="submit" [disabled]="!entered.trim()">Track delivery</button>
          </div>
        </form>
      }

      @if (error()) { <p class="late" role="alert">{{ error() }}</p> }

      @if (data(); as d) {
        <h1>{{ headline(d) }}</h1>
        <p class="dest">{{ d.destinationName }}, for {{ d.customerName }}</p>
        <ol class="steps" aria-label="Delivery progress">
          <li [class.done]="true">Order scheduled</li>
          <li [class.done]="d.status !== 'Scheduled'">Out for delivery</li>
          <li [class.done]="d.status === 'Delivered'">Delivered</li>
        </ol>
        <dl>
          <div><dt>Promised by</dt><dd>{{ d.promisedBy | date: 'MMM d, h:mm a' }}</dd></div>
          @if (d.deliveredAt) {
            <div><dt>Delivered at</dt><dd>{{ d.deliveredAt | date: 'MMM d, h:mm a' }}</dd></div>
          } @else if (d.estimatedArrival) {
            <div><dt>Estimated arrival</dt><dd [class.late]="d.status === 'Delayed'">{{ d.estimatedArrival | date: 'h:mm a' }}</dd></div>
          }
        </dl>
        <p class="muted small">Updated {{ updatedAt() | date: 'h:mm:ss a' }}. This page refreshes on its own.</p>
      }
    </main>
  `,
  styles: [`
    :host { display: block; min-height: 100vh; background: var(--concrete); color: var(--asphalt); }
    .track { max-width: 34rem; margin: 0 auto; padding: 3rem 1.5rem; }
    .brand { font-weight: 600; color: var(--depot); margin: 0 0 2.5rem; }
    h1 { font-size: 2.4rem; line-height: 1.1; margin-bottom: 0.5rem; }
    .dest { font-size: 1.1rem; margin: 0 0 2rem; }
    .lookup { display: grid; gap: 0.4rem; margin-bottom: 2rem; }
    .lookup .row { display: flex; gap: 0.5rem; }
    .lookup input { flex: 1; background: var(--lane); color: var(--asphalt); border-color: #c9cdc6; text-transform: uppercase; }
    .steps { list-style: none; padding: 0; margin: 0 0 2rem; display: grid; grid-template-columns: repeat(3, 1fr); gap: 0.5rem; }
    .steps li { border-top: 6px solid #c9cdc6; padding-top: 0.5rem; font-size: 0.9rem; color: var(--depot); }
    .steps li.done { border-top-color: var(--signal); color: var(--asphalt); font-weight: 600; }
    dl { display: grid; gap: 0.75rem; margin: 0 0 1.5rem; }
    dl div { display: flex; justify-content: space-between; border-bottom: 1px solid #c9cdc6; padding-bottom: 0.5rem; }
    dt { color: var(--depot); }
    dd { margin: 0; font-weight: 600; }
    .small { font-size: 0.85rem; }
    .muted { color: var(--depot); }
  `],
})
export class TrackComponent implements OnDestroy {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  readonly code = input<string>('');   // bound from the :code route parameter
  readonly data = signal<PublicTracking | null>(null);
  readonly error = signal('');
  readonly updatedAt = signal(new Date());
  entered = '';
  private timer?: ReturnType<typeof setInterval>;

  constructor() {
    effect(() => {
      const c = this.code();
      clearInterval(this.timer);
      if (!c) return;
      this.load(c);
      this.timer = setInterval(() => this.load(c), 30_000);
    }, { allowSignalWrites: true });   // load() may set data synchronously (e.g. from a cache)
  }

  ngOnDestroy(): void { clearInterval(this.timer); }

  go(): void { this.router.navigate(['/track', this.entered.trim().toUpperCase()]); }

  headline(d: PublicTracking): string {
    switch (d.status) {
      case 'Delivered': return 'Your delivery has arrived';
      case 'Delayed': return 'Your delivery is running late';
      case 'InTransit': return 'Your delivery is on its way';
      default: return 'Your delivery is scheduled';
    }
  }

  private load(code: string): void {
    this.api.track(code).subscribe({
      next: d => { this.data.set(d); this.error.set(''); this.updatedAt.set(new Date()); },
      error: e => { this.data.set(null); this.error.set(describeError(e)); },
    });
  }
}
