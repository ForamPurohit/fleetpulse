import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiService, describeError } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { FleetStreamService } from '../core/fleet-stream.service';
import { DriverScorecard, Geofence, NearbyVehicle, Shipment, TrailPoint } from '../core/models';
import { FleetMapComponent } from './fleet-map.component';

type Tab = 'vehicles' | 'shipments' | 'alerts' | 'zones' | 'drivers';

@Component({
  selector: 'fp-console',
  standalone: true,
  imports: [FleetMapComponent, DatePipe, DecimalPipe, FormsModule, RouterLink],
  template: `
    <div class="shell">
      <aside class="panel">
        <header class="top">
          <h1>FleetPulse</h1>
          <span [class]="'link ' + stream.link()" role="status">{{ linkLabel() }}</span>
        </header>

        <nav class="tabs" role="tablist" aria-label="Panels">
          <button role="tab" type="button" [attr.aria-selected]="tab() === 'vehicles'" (click)="go('vehicles')">Vehicles</button>
          <button role="tab" type="button" [attr.aria-selected]="tab() === 'shipments'" (click)="go('shipments')">
            Deliveries <span class="num">{{ openShipments().length }}</span>
          </button>
          <button role="tab" type="button" [attr.aria-selected]="tab() === 'alerts'" (click)="go('alerts')">
            Alerts @if (stream.unseenAlerts() > 0) { <span class="badge num">{{ stream.unseenAlerts() }}</span> }
          </button>
          <button role="tab" type="button" [attr.aria-selected]="tab() === 'zones'" (click)="go('zones')">Zones</button>
          <button role="tab" type="button" [attr.aria-selected]="tab() === 'drivers'" (click)="go('drivers')">Drivers</button>
        </nav>

        <div class="body">
          @if (error()) { <p class="late pad">{{ error() }}</p> }

          @switch (tab()) {
            @case ('vehicles') {
              @if (stream.vehicles().length === 0) {
                <p class="muted pad">No vehicles reporting yet. Start the simulator to see trucks appear here.</p>
              }
              <ul class="list">
                @for (v of stream.vehicles(); track v.id) {
                  <li>
                    <button type="button" class="row" [class.on]="v.id === selectedId()" (click)="select(v.id)">
                      <span class="code">{{ v.code }}</span>
                      <span class="who">{{ v.driverName }}<br><span class="muted">{{ v.name }}</span></span>
                      <span class="speed num" [class.late]="v.speedKph > 100">{{ v.speedKph | number: '1.0-0' }}<small> km/h</small></span>
                    </button>
                    @if (v.id === selectedId()) {
                      <div class="replay">
                        @if (trail().length < 2) {
                          <p class="muted">Not enough recent travel to replay yet.</p>
                        } @else {
                          <div class="replay-controls">
                            <button type="button" (click)="togglePlay()" [attr.aria-label]="playing() ? 'Pause replay' : 'Play replay'">
                              {{ playing() ? 'Pause' : 'Replay trip' }}
                            </button>
                            <select [ngModel]="speed()" (ngModelChange)="speed.set(+$event)" aria-label="Replay speed">
                              <option [value]="1">1x</option><option [value]="4">4x</option><option [value]="10">10x</option>
                            </select>
                          </div>
                          <input type="range" min="0" [max]="trail().length - 1" [value]="replayIndex()"
                                 (input)="scrub($event)" aria-label="Replay position" />
                          @if (replayPoint(); as p) {
                            <p class="muted num">{{ p.recordedAt | date: 'h:mm:ss a' }}, {{ p.speedKph | number: '1.0-0' }} km/h</p>
                          }
                        }
                      </div>
                    }
                  </li>
                }
              </ul>
            }

            @case ('shipments') {
              <ul class="list">
                @for (s of openShipments(); track s.id) {
                  <li class="item">
                    <div class="item-head">
                      <span class="code">{{ s.trackingCode }}</span>
                      <span [class]="statusClass(s)">{{ statusLabel(s) }}</span>
                    </div>
                    <div>{{ s.destinationName }} <span class="muted">for {{ s.customerName }}</span></div>
                    <div class="muted">
                      Promised {{ s.promisedBy | date: 'shortTime' }}@if (s.estimatedArrival) {, arriving about {{ s.estimatedArrival | date: 'shortTime' }}}
                    </div>
                    @if (s.status === 'Scheduled' && auth.canDispatch) {
                      @if (assigning() === s.id) {
                        <div class="inline">
                          <select [(ngModel)]="chosenVehicle" aria-label="Vehicle to assign">
                            @for (n of nearby(); track n.id) {
                              <option [value]="n.id">{{ n.code }}, {{ n.distanceKm | number: '1.1-1' }} km away</option>
                            }
                          </select>
                          <button type="button" [disabled]="!chosenVehicle" (click)="assign(s)">Assign</button>
                          <button type="button" class="ghost" (click)="assigning.set(null)">Cancel</button>
                        </div>
                      } @else {
                        <button type="button" class="ghost" (click)="startAssign(s)">Find nearest vehicle</button>
                      }
                    }
                    <a class="muted share" [routerLink]="['/track', s.trackingCode]" target="_blank">Customer tracking page</a>
                  </li>
                }
              </ul>
            }

            @case ('alerts') {
              @if (stream.alerts().length === 0) { <p class="muted pad">No alerts. Geofence, speeding and delay alerts will show up here.</p> }
              <ul class="list">
                @for (a of stream.alerts(); track a.id) {
                  <li [class]="'alert ' + a.type">
                    <span>{{ a.message }}</span>
                    <time class="muted num">{{ a.at | date: 'mediumTime' }}</time>
                  </li>
                }
              </ul>
            }

            @case ('zones') {
              @if (auth.canDispatch) {
                @if (drawing()) {
                  <div class="item draw">
                    <p>Click the map to outline the zone. {{ draft().length }} points so far; at least 3 are needed.</p>
                    <label>Name <input [(ngModel)]="zoneName" placeholder="Brampton warehouse" /></label>
                    <label>Type
                      <select [(ngModel)]="zoneKind">
                        <option value="Depot">Depot</option>
                        <option value="Customer">Customer area</option>
                        <option value="Restricted">Restricted (alerts on entry)</option>
                      </select>
                    </label>
                    <div class="inline">
                      <button type="button" [disabled]="draft().length < 3 || !zoneName.trim()" (click)="saveZone()">Save zone</button>
                      <button type="button" class="ghost" [disabled]="draft().length === 0" (click)="undoPoint()">Undo point</button>
                      <button type="button" class="ghost" (click)="cancelDrawing()">Cancel</button>
                    </div>
                  </div>
                } @else {
                  <div class="pad"><button type="button" (click)="startDrawing()">Draw a new zone</button></div>
                }
              }
              <ul class="list">
                @for (g of geofences(); track g.id) {
                  <li class="item">
                    <div class="item-head">
                      <span>{{ g.name }}</span>
                      <span [class]="'kind ' + g.kind">{{ g.kind }}</span>
                    </div>
                    @if (auth.canDispatch) {
                      @if (confirmDelete() === g.id) {
                        <div class="inline">
                          <span class="muted">Delete this zone? Vehicles inside it will stop raising alerts.</span>
                          <button type="button" class="danger" (click)="deleteZone(g)">Delete zone</button>
                          <button type="button" class="ghost" (click)="confirmDelete.set(null)">Keep</button>
                        </div>
                      } @else {
                        <button type="button" class="ghost small" (click)="confirmDelete.set(g.id)">Delete</button>
                      }
                    }
                  </li>
                }
              </ul>
            }

            @case ('drivers') {
              <div class="pad inline">
                <label class="inline">Period
                  <select [ngModel]="hours()" (ngModelChange)="setHours(+$event)">
                    <option [value]="8">Last 8 hours</option>
                    <option [value]="24">Last 24 hours</option>
                    <option [value]="168">Last 7 days</option>
                  </select>
                </label>
              </div>
              <p class="muted pad explain">Scores start at 100. Time above 100 km/h, safety alerts and idling beyond 30 minutes lower them.</p>
              <ul class="list">
                @for (d of drivers(); track d.vehicleId) {
                  <li class="item score">
                    <span class="gauge num" [class]="'gauge num ' + gaugeClass(d.score)">{{ d.score }}</span>
                    <div>
                      <div class="item-head"><span>{{ d.driverName }}</span><span class="code">{{ d.code }}</span></div>
                      <div class="muted">{{ d.rating }}: {{ d.notes.join(', ') }}</div>
                      <div class="stats num">
                        <span>{{ d.distanceKm | number: '1.0-1' }} km</span>
                        <span>{{ d.drivingMinutes | number: '1.0-0' }} min driving</span>
                        <span>top {{ d.maxSpeedKph | number: '1.0-0' }} km/h</span>
                      </div>
                    </div>
                  </li>
                }
              </ul>
            }
          }
        </div>

        <footer class="foot muted">
          <span>{{ auth.username }}</span>
          <button type="button" class="ghost" (click)="auth.logout()">Sign out</button>
        </footer>
      </aside>

      <fp-fleet-map class="map"
        [vehicles]="stream.vehicles()" [geofences]="geofences()" [shipments]="stream.shipments()"
        [selectedId]="selectedId()" [trail]="trail()" [replayPoint]="replayPoint()"
        [drawing]="drawing()" [draft]="draft()"
        (vehicleSelected)="select($event)" (pointAdded)="addPoint($event)" />
    </div>
  `,
  styles: [`
    .shell { display: grid; grid-template-columns: 380px 1fr; height: 100vh; }
    .panel { display: flex; flex-direction: column; background: var(--asphalt); border-right: 1px solid var(--asphalt-line); min-height: 0; }
    .top { display: flex; justify-content: space-between; align-items: center; padding: 1rem 1.25rem 0.75rem; }
    .top h1 { font-size: 1.35rem; }
    .link { font-size: 0.85rem; display: inline-flex; align-items: center; gap: 0.4rem; color: var(--muted); }
    .link::before { content: ''; width: 8px; height: 8px; border-radius: 50%; background: var(--muted); }
    .link.live::before { background: var(--ontime); }
    .link.reconnecting::before { background: var(--signal); }
    .link.offline::before { background: var(--late); }
    .tabs { display: flex; border-bottom: 1px solid var(--asphalt-line); padding: 0 0.5rem; overflow-x: auto; }
    .tabs button { flex: 1 0 auto; background: none; border: 0; border-bottom: 3px solid transparent; border-radius: 0; color: var(--muted); padding: 0.6rem 0.5rem; font-weight: 500; font-size: 0.92rem; }
    .tabs button[aria-selected='true'] { color: var(--lane); border-bottom-color: var(--signal); }
    .badge { background: var(--late); color: var(--lane); border-radius: 9px; padding: 0 6px; margin-left: 2px; }
    .body { flex: 1; overflow-y: auto; padding: 0.5rem 0; }
    .pad { padding: 0.75rem 1.25rem; margin: 0; }
    .explain { font-size: 0.85rem; padding-top: 0; }
    .list { list-style: none; margin: 0; padding: 0; }
    .row { display: grid; grid-template-columns: 70px 1fr auto; gap: 0.75rem; align-items: center; width: 100%; text-align: left;
           background: none; border: 0; border-radius: 0; color: var(--lane); padding: 0.65rem 1.25rem; font-weight: 400; border-left: 3px solid transparent; }
    .row:hover { background: var(--asphalt-2); }
    .row.on { background: var(--asphalt-2); border-left-color: var(--signal); }
    .row .code { font-size: 1.1rem; color: var(--signal); }
    .who { font-size: 0.9rem; line-height: 1.3; }
    .speed { font-size: 1.2rem; }
    .speed small { font-size: 0.75rem; color: var(--muted); }
    .replay { background: var(--asphalt-2); padding: 0.25rem 1.25rem 0.9rem calc(1.25rem + 3px); display: grid; gap: 0.5rem; border-left: 3px solid var(--signal); }
    .replay p { margin: 0; font-size: 0.85rem; }
    .replay-controls { display: flex; gap: 0.5rem; }
    .replay input[type='range'] { width: 100%; accent-color: var(--signal); padding: 0; border: 0; background: none; }
    .item, .alert { padding: 0.75rem 1.25rem; border-bottom: 1px solid var(--asphalt-line); display: grid; gap: 0.3rem; font-size: 0.92rem; }
    .item-head { display: flex; justify-content: space-between; gap: 0.5rem; }
    .item-head .code { font-size: 1.05rem; }
    .item > button { justify-self: start; margin-top: 0.25rem; }
    .inline { display: flex; gap: 0.5rem; flex-wrap: wrap; align-items: center; }
    .inline select { flex: 1; min-width: 0; }
    .draw { background: var(--asphalt-2); border-left: 3px solid var(--signal); }
    .draw p { margin: 0; }
    .draw label { display: grid; gap: 0.2rem; color: var(--muted); font-size: 0.85rem; }
    .kind { font-size: 0.85rem; color: var(--muted); }
    .kind.Restricted { color: var(--late); }
    .kind.Customer { color: var(--ontime); }
    button.small { padding: 0.2rem 0.6rem; font-size: 0.85rem; }
    button.danger { background: var(--late); border-color: var(--late); color: var(--lane); }
    .share { font-size: 0.85rem; }
    .alert { grid-template-columns: 1fr auto; border-left: 3px solid var(--depot); }
    .alert.RestrictedZone, .alert.Speeding, .alert.Delay { border-left-color: var(--late); }
    .alert.GeofenceEnter { border-left-color: var(--ontime); }
    .score { grid-template-columns: 52px 1fr; align-items: start; gap: 0.9rem; }
    .gauge { font-size: 1.9rem; line-height: 1; text-align: center; padding-top: 0.1rem; }
    .gauge.good { color: var(--ontime); }
    .gauge.fair { color: var(--signal); }
    .gauge.poor { color: var(--late); }
    .stats { display: flex; gap: 0.9rem; flex-wrap: wrap; color: var(--muted); font-size: 0.9rem; }
    .foot { display: flex; justify-content: space-between; align-items: center; padding: 0.75rem 1.25rem; border-top: 1px solid var(--asphalt-line); font-size: 0.9rem; }
    .map { min-height: 0; }
    @media (max-width: 800px) {
      .shell { grid-template-columns: 1fr; grid-template-rows: 55vh 1fr; height: auto; min-height: 100vh; }
      .map { order: -1; }
      .panel { border-right: 0; }
    }
  `],
})
export class ConsoleComponent implements OnInit, OnDestroy {
  readonly stream = inject(FleetStreamService);
  readonly auth = inject(AuthService);
  private readonly api = inject(ApiService);

  readonly tab = signal<Tab>('vehicles');
  readonly error = signal('');
  readonly geofences = signal<Geofence[]>([]);

  // Vehicle selection and trip replay
  readonly selectedId = signal<string | null>(null);
  readonly trail = signal<TrailPoint[]>([]);
  readonly replayIndex = signal(0);
  readonly playing = signal(false);
  readonly replaying = signal(false);
  readonly speed = signal(4);
  readonly replayPoint = computed(() => (this.replaying() ? this.trail()[this.replayIndex()] ?? null : null));
  private replayTimer?: ReturnType<typeof setInterval>;

  // Delivery assignment
  readonly assigning = signal<string | null>(null);
  readonly nearby = signal<NearbyVehicle[]>([]);
  chosenVehicle = '';

  // Geofence drawing
  readonly drawing = signal(false);
  readonly draft = signal<[number, number][]>([]);
  readonly confirmDelete = signal<string | null>(null);
  zoneName = '';
  zoneKind: Geofence['kind'] = 'Customer';

  // Driver scorecards
  readonly drivers = signal<DriverScorecard[]>([]);
  readonly hours = signal(24);

  readonly openShipments = computed(() => this.stream.shipments().filter(s => s.status !== 'Delivered'));
  readonly linkLabel = computed(() => ({
    connecting: 'Connecting', live: 'Live', reconnecting: 'Reconnecting', offline: 'Offline',
  })[this.stream.link()]);

  ngOnInit(): void {
    this.stream.start();
    this.loadZones();
  }

  ngOnDestroy(): void { this.stopReplay(); }

  go(tab: Tab): void {
    this.error.set('');
    this.tab.set(tab);
    if (tab === 'alerts') this.stream.markAlertsSeen();
    if (tab === 'drivers') this.loadDrivers();
    if (tab !== 'zones') this.cancelDrawing();
  }

  // ---- Vehicles & replay ----
  select(id: string): void {
    this.stopReplay();
    if (this.selectedId() === id) { this.selectedId.set(null); this.trail.set([]); return; }
    this.selectedId.set(id);
    this.tab.set('vehicles');
    this.api.trail(id, 60).subscribe(t => { this.trail.set(t); this.replayIndex.set(0); });
  }

  togglePlay(): void {
    if (this.playing()) { this.pause(); return; }
    if (this.replayIndex() >= this.trail().length - 1) this.replayIndex.set(0);
    this.replaying.set(true);
    this.playing.set(true);
    // Pings arrive every ~2 s; at 1x the replay steps through them at that pace.
    this.replayTimer = setInterval(() => {
      const next = this.replayIndex() + 1;
      if (next >= this.trail().length) { this.pause(); return; }
      this.replayIndex.set(next);
    }, 2000 / this.speed());
  }

  scrub(event: Event): void {
    this.pause();
    this.replaying.set(true);
    this.replayIndex.set(+(event.target as HTMLInputElement).value);
  }

  private pause(): void {
    clearInterval(this.replayTimer);
    this.playing.set(false);
  }

  private stopReplay(): void {
    this.pause();
    this.replaying.set(false);
  }

  // ---- Deliveries ----
  // PostGIS nearest-neighbour lookup suggests which truck to send.
  startAssign(s: Shipment): void {
    this.assigning.set(s.id);
    this.api.nearest(s.destLat, s.destLng, 5).subscribe({
      next: n => { this.nearby.set(n); this.chosenVehicle = n[0]?.id ?? ''; },
      error: e => this.error.set(describeError(e)),
    });
  }

  assign(s: Shipment): void {
    this.api.assign(s.id, this.chosenVehicle).subscribe({
      next: updated => { this.stream.upsertShipment(updated); this.assigning.set(null); },
      error: e => this.error.set(describeError(e)),
    });
  }

  statusLabel(s: Shipment): string {
    return { Scheduled: 'Not assigned', InTransit: 'On time', Delayed: 'Running late', Delivered: 'Delivered' }[s.status];
  }
  statusClass(s: Shipment): string {
    return s.status === 'Delayed' ? 'late' : s.status === 'InTransit' ? 'ontime' : 'muted';
  }

  // ---- Zones ----
  startDrawing(): void { this.drawing.set(true); this.draft.set([]); this.zoneName = ''; }
  addPoint(p: [number, number]): void { this.draft.update(d => [...d, p]); }
  undoPoint(): void { this.draft.update(d => d.slice(0, -1)); }
  cancelDrawing(): void { this.drawing.set(false); this.draft.set([]); }

  saveZone(): void {
    this.api.createGeofence({ name: this.zoneName.trim(), kind: this.zoneKind, coordinates: this.draft() }).subscribe({
      next: () => { this.cancelDrawing(); this.loadZones(); },
      error: e => this.error.set(describeError(e)),
    });
  }

  deleteZone(g: Geofence): void {
    this.api.deleteGeofence(g.id).subscribe({
      next: () => { this.confirmDelete.set(null); this.geofences.update(list => list.filter(x => x.id !== g.id)); },
      error: e => this.error.set(describeError(e)),
    });
  }

  private loadZones(): void {
    this.api.geofences().subscribe({ next: g => this.geofences.set(g), error: e => this.error.set(describeError(e)) });
  }

  // ---- Drivers ----
  setHours(h: number): void { this.hours.set(h); this.loadDrivers(); }

  gaugeClass(score: number): string { return score >= 90 ? 'good' : score >= 60 ? 'fair' : 'poor'; }

  private loadDrivers(): void {
    this.api.drivers(this.hours()).subscribe({ next: d => this.drivers.set(d), error: e => this.error.set(describeError(e)) });
  }
}
