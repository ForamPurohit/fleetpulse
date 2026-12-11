import { AfterViewInit, Component, ElementRef, OnDestroy, effect, input, output, signal, viewChild } from '@angular/core';
import * as L from 'leaflet';
import { Geofence, Shipment, TrailPoint, VehicleLive } from '../core/models';

const CHEVRON = `<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 2 L20 21 L12 16 L4 21 Z" fill="#f2b705" stroke="#23282d" stroke-width="1.6" stroke-linejoin="round"/></svg>`;
/**
 * Leaflet inserts icon HTML and tooltip strings with innerHTML, outside Angular's sanitiser,
 * so every value that comes from the API (zone names typed by dispatchers, destinations,
 * vehicle codes) is escaped before it reaches Leaflet.
 */
export function escapeHtml(value: string): string {
  return value.replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]!);
}

const FENCE_STYLE: Record<Geofence['kind'], L.PathOptions> = {
  Depot: { color: '#5c6b7a', weight: 2, dashArray: '6 4', fillOpacity: 0.08 },
  Customer: { color: '#4c9a68', weight: 2, fillOpacity: 0.1 },
  Restricted: { color: '#d2533a', weight: 2, fillOpacity: 0.16 },
};

/** Leaflet map that renders live vehicles, geofences, delivery destinations and the selected vehicle's trail. */
@Component({
  selector: 'fp-fleet-map',
  standalone: true,
  template: `<div #host class="map" role="application" aria-label="Live fleet map"></div>`,
  styles: [`:host { display: block; height: 100%; } .map { height: 100%; width: 100%; background: #e5e7e2; } .map.drawing { cursor: crosshair; }`],
})
export class FleetMapComponent implements AfterViewInit, OnDestroy {
  readonly vehicles = input<VehicleLive[]>([]);
  readonly geofences = input<Geofence[]>([]);
  readonly shipments = input<Shipment[]>([]);
  readonly selectedId = input<string | null>(null);
  readonly trail = input<TrailPoint[]>([]);
  /** Position of the replay "ghost" truck, or null when no replay is running. */
  readonly replayPoint = input<TrailPoint | null>(null);
  /** When true, clicks on the map add points to a new geofence instead of doing nothing. */
  readonly drawing = input(false);
  readonly draft = input<[number, number][]>([]);
  readonly vehicleSelected = output<string>();
  readonly pointAdded = output<[number, number]>();

  private readonly host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private readonly ready = signal(false);
  private map?: L.Map;
  private readonly markers = new Map<string, L.Marker>();
  private readonly fenceLayer = L.layerGroup();
  private readonly destLayer = L.layerGroup();
  private trailLine?: L.Polyline;
  private replayMarker?: L.Marker;
  private draftLayer?: L.Polyline | L.Polygon;

  constructor() {
    effect(() => { if (this.ready()) this.renderVehicles(this.vehicles(), this.selectedId()); });
    effect(() => { if (this.ready()) this.renderFences(this.geofences()); });
    effect(() => { if (this.ready()) this.renderDestinations(this.shipments()); });
    effect(() => { if (this.ready()) this.renderTrail(this.trail()); });
    effect(() => { if (this.ready()) this.renderReplay(this.replayPoint()); });
    effect(() => { if (this.ready()) this.renderDraft(this.drawing(), this.draft()); });
  }

  ngAfterViewInit(): void {
    this.map = L.map(this.host().nativeElement, { zoomControl: true }).setView([43.70, -79.50], 10);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors',
    }).addTo(this.map);
    this.fenceLayer.addTo(this.map);
    this.destLayer.addTo(this.map);
    this.map.on('click', e => {
      if (this.drawing()) this.pointAdded.emit([+e.latlng.lat.toFixed(6), +e.latlng.lng.toFixed(6)]);
    });
    this.ready.set(true);
    // The map is laid out inside a flex/grid container; recompute size once it has settled.
    setTimeout(() => this.map?.invalidateSize(), 0);
  }

  ngOnDestroy(): void { this.map?.remove(); }

  private renderVehicles(vehicles: VehicleLive[], selected: string | null): void {
    for (const v of vehicles) {
      let marker = this.markers.get(v.id);
      if (!marker) {
        marker = L.marker([v.lat, v.lng], {
          icon: L.divIcon({ className: 'veh-icon', html: `<div class="veh">${CHEVRON}<span>${escapeHtml(v.code)}</span></div>`, iconSize: [28, 28], iconAnchor: [14, 14] }),
          keyboard: true,
          title: `${v.code}, ${v.driverName}`,
        }).addTo(this.map!);
        marker.on('click', () => this.vehicleSelected.emit(v.id));
        this.markers.set(v.id, marker);
      } else {
        marker.setLatLng([v.lat, v.lng]);
      }
      // Update rotation and selection in place instead of rebuilding the icon on every ping.
      const el = marker.getElement()?.querySelector<HTMLElement>('.veh');
      if (el) {
        el.style.setProperty('--h', `${v.heading}deg`);
        el.classList.toggle('selected', v.id === selected);
      }
    }
  }

  private renderFences(fences: Geofence[]): void {
    this.fenceLayer.clearLayers();
    for (const f of fences) {
      L.polygon(f.coordinates, FENCE_STYLE[f.kind]).bindTooltip(escapeHtml(f.name), { sticky: true }).addTo(this.fenceLayer);
    }
  }

  private renderDestinations(shipments: Shipment[]): void {
    this.destLayer.clearLayers();
    for (const s of shipments.filter(x => x.status !== 'Delivered')) {
      L.marker([s.destLat, s.destLng], {
        icon: L.divIcon({ className: 'dest-icon', html: '<div class="dest"></div>', iconSize: [12, 12], iconAnchor: [6, 6] }),
        title: `${s.trackingCode}: ${s.destinationName}`,
      }).bindTooltip(escapeHtml(`${s.destinationName} (${s.trackingCode})`)).addTo(this.destLayer);
    }
  }

  private renderReplay(p: TrailPoint | null): void {
    if (!p) { this.replayMarker?.remove(); this.replayMarker = undefined; return; }
    if (!this.replayMarker) {
      this.replayMarker = L.marker([p.lat, p.lng], {
        icon: L.divIcon({ className: 'veh-icon', html: `<div class="veh ghost">${CHEVRON}</div>`, iconSize: [28, 28], iconAnchor: [14, 14] }),
        interactive: false,
        zIndexOffset: 1000,
      }).addTo(this.map!);
    }
    this.replayMarker.setLatLng([p.lat, p.lng]);
    this.replayMarker.getElement()?.querySelector<HTMLElement>('.veh')?.style.setProperty('--h', `${p.heading}deg`);
  }

  private renderDraft(drawing: boolean, points: [number, number][]): void {
    this.draftLayer?.remove();
    this.draftLayer = undefined;
    this.host().nativeElement.classList.toggle('drawing', drawing);
    if (!drawing || points.length === 0) return;
    const style: L.PolylineOptions = { color: '#23282d', weight: 2, dashArray: '4 4', fillColor: '#f2b705', fillOpacity: 0.2 };
    this.draftLayer = (points.length >= 3 ? L.polygon(points, style) : L.polyline(points, style)).addTo(this.map!);
  }

  private renderTrail(points: TrailPoint[]): void {
    this.trailLine?.remove();
    if (points.length < 2) return;
    this.trailLine = L.polyline(points.map(p => [p.lat, p.lng] as L.LatLngTuple), { color: '#23282d', weight: 3, opacity: 0.7 }).addTo(this.map!);
  }
}
