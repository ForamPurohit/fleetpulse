import { Injectable, computed, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { environment } from '../../environments/environment';
import { ApiService } from './api.service';
import { AuthService } from './auth.service';
import { Alert, Shipment, VehicleLive } from './models';

export type LinkState = 'connecting' | 'live' | 'reconnecting' | 'offline';

/**
 * Single source of truth for live fleet state. Loads a snapshot over REST, then applies
 * SignalR pushes (positions, alerts, shipment updates) as they arrive.
 */
@Injectable({ providedIn: 'root' })
export class FleetStreamService {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private hub?: HubConnection;

  private readonly vehicleMap = signal(new Map<string, VehicleLive>());
  readonly vehicles = computed(() => [...this.vehicleMap().values()].sort((a, b) => a.code.localeCompare(b.code)));
  readonly alerts = signal<Alert[]>([]);
  readonly shipments = signal<Shipment[]>([]);
  readonly link = signal<LinkState>('connecting');
  readonly unseenAlerts = signal(0);

  async start(): Promise<void> {
    if (this.hub) return;

    this.api.live().subscribe(v => this.applyPositions(v));
    this.api.alerts().subscribe(a => this.alerts.set(a));
    this.api.shipments().subscribe(s => this.shipments.set(s));

    this.hub = new HubConnectionBuilder()
      .withUrl(environment.hubUrl, { accessTokenFactory: () => this.auth.token() })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(LogLevel.Warning)
      .build();

    this.hub.on('positions', (batch: VehicleLive[]) => this.applyPositions(batch));
    this.hub.on('alert', (alert: Alert) => {
      this.alerts.update(list => [alert, ...list].slice(0, 200));
      this.unseenAlerts.update(n => n + 1);
    });
    this.hub.on('shipment', (s: Shipment) => this.upsertShipment(s));
    this.hub.onreconnecting(() => this.link.set('reconnecting'));
    this.hub.onreconnected(() => this.link.set('live'));
    this.hub.onclose(() => this.link.set('offline'));

    try {
      await this.hub.start();
      this.link.set(this.hub.state === HubConnectionState.Connected ? 'live' : 'offline');
    } catch {
      this.link.set('offline');
    }
  }

  upsertShipment(s: Shipment): void {
    this.shipments.update(list => {
      const i = list.findIndex(x => x.id === s.id);
      return i < 0 ? [...list, s] : list.map(x => (x.id === s.id ? s : x));
    });
  }

  markAlertsSeen(): void { this.unseenAlerts.set(0); }

  private applyPositions(batch: VehicleLive[]): void {
    this.vehicleMap.update(current => {
      const next = new Map(current);
      for (const v of batch) next.set(v.id, v);
      return next;
    });
  }
}
