import { of } from 'rxjs';
import { Alert, DriverScorecard, Geofence, NearbyVehicle, Shipment, TrailPoint, VehicleLive } from '../core/models';

export class FakeAuth {
  username = 'dispatch';
  canDispatch = true;
  logout = jest.fn();
  token = jest.fn().mockResolvedValue('test-token');
  init = jest.fn().mockResolvedValue(undefined);

  static dispatcher(): FakeAuth { return new FakeAuth(); }
  static viewer(): FakeAuth { const a = new FakeAuth(); a.username = 'viewer'; a.canDispatch = false; return a; }
}

export function fakeApi() {
  return {
    live: jest.fn().mockReturnValue(of([] as VehicleLive[])),
    trail: jest.fn().mockReturnValue(of([] as TrailPoint[])),
    nearest: jest.fn().mockReturnValue(of([] as NearbyVehicle[])),
    geofences: jest.fn().mockReturnValue(of([] as Geofence[])),
    createGeofence: jest.fn(),
    deleteGeofence: jest.fn(),
    drivers: jest.fn().mockReturnValue(of([] as DriverScorecard[])),
    alerts: jest.fn().mockReturnValue(of([] as Alert[])),
    shipments: jest.fn().mockReturnValue(of([] as Shipment[])),
    assign: jest.fn(),
    track: jest.fn(),
  };
}
export type FakeApi = ReturnType<typeof fakeApi>;

export const vehicle = (o: Partial<VehicleLive> = {}): VehicleLive => ({
  id: 'v1', code: 'TRK-101', name: 'Freightliner M2', driverName: 'Priya Sharma',
  lat: 43.65, lng: -79.38, speedKph: 62, heading: 90, at: '2026-10-26T14:00:00Z', ...o,
});

export const shipment = (o: Partial<Shipment> = {}): Shipment => ({
  id: 's1', trackingCode: 'FP7K2M9Q', customerName: 'Union Market', destinationName: 'Union Station, Toronto',
  destLat: 43.6453, destLng: -79.3806, vehicleId: 'v1', status: 'InTransit',
  promisedBy: '2026-10-26T15:00:00Z', estimatedArrival: '2026-10-26T14:40:00Z', deliveredAt: null, ...o,
});

export const alert = (o: Partial<Alert> = {}): Alert => ({
  id: 1, vehicleId: 'v1', vehicleCode: 'TRK-101', type: 'Speeding', message: 'TRK-101 is doing 120 km/h',
  at: '2026-10-26T14:01:00Z', ...o,
});

export const zone = (o: Partial<Geofence> = {}): Geofence => ({
  id: 'g1', name: 'Mississauga depot', kind: 'Depot',
  coordinates: [[43.648, -79.708], [43.648, -79.69], [43.638, -79.69], [43.638, -79.708], [43.648, -79.708]], ...o,
});

export const trailPoint = (i: number): TrailPoint => ({
  lat: 43.6 + i * 0.001, lng: -79.4, speedKph: 40 + i, heading: 0, recordedAt: `2026-10-26T14:00:${String(i * 2).padStart(2, '0')}Z`,
});

export const scorecard = (o: Partial<DriverScorecard> = {}): DriverScorecard => ({
  vehicleId: 'v1', code: 'TRK-101', driverName: 'Priya Sharma', distanceKm: 42.3, maxSpeedKph: 98,
  drivingMinutes: 75, idleMinutes: 10, speedingMinutes: 0, safetyAlerts: 0, score: 100, rating: 'Excellent', notes: ['No issues'], ...o,
});

export const text = (el: Element | null) => (el?.textContent ?? '').replace(/\s+/g, ' ').trim();
