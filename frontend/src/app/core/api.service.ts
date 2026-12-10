import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { Alert, DriverScorecard, Geofence, NearbyVehicle, PublicTracking, Shipment, TrailPoint, VehicleLive } from './models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = environment.apiUrl;

  live(): Observable<VehicleLive[]> { return this.http.get<VehicleLive[]>(`${this.base}/vehicles/live`); }
  trail(id: string, minutes = 30): Observable<TrailPoint[]> {
    return this.http.get<TrailPoint[]>(`${this.base}/vehicles/${id}/trail`, { params: { minutes } });
  }
  nearest(lat: number, lng: number, take = 3): Observable<NearbyVehicle[]> {
    return this.http.get<NearbyVehicle[]>(`${this.base}/vehicles/nearest`, { params: new HttpParams().set('lat', lat).set('lng', lng).set('take', take) });
  }
  geofences(): Observable<Geofence[]> { return this.http.get<Geofence[]>(`${this.base}/geofences`); }
  createGeofence(body: { name: string; kind: Geofence['kind']; coordinates: [number, number][] }): Observable<{ id: string }> {
    return this.http.post<{ id: string }>(`${this.base}/geofences`, body);
  }
  deleteGeofence(id: string): Observable<void> { return this.http.delete<void>(`${this.base}/geofences/${id}`); }
  drivers(hours: number): Observable<DriverScorecard[]> {
    return this.http.get<DriverScorecard[]>(`${this.base}/reports/drivers`, { params: { hours } });
  }
  alerts(): Observable<Alert[]> { return this.http.get<Alert[]>(`${this.base}/alerts`); }
  shipments(): Observable<Shipment[]> { return this.http.get<Shipment[]>(`${this.base}/shipments`); }
  assign(shipmentId: string, vehicleId: string): Observable<Shipment> {
    return this.http.post<Shipment>(`${this.base}/shipments/${shipmentId}/assign`, { vehicleId });
  }
  track(code: string): Observable<PublicTracking> {
    return this.http.get<PublicTracking>(`${this.base}/track/${encodeURIComponent(code)}`);
  }
}

export function describeError(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    if (err.status === 0) return 'The FleetPulse API is unreachable. Check that the api container is running.';
    if (err.status === 404) return (err.error as { error?: string } | null)?.error ?? 'Not found.';
    if (err.status === 403) return 'Only dispatchers can do this.';
    if (err.status === 429) return 'Too many lookups. Wait a minute and try again.';
    const body = err.error as { error?: string; detail?: string } | null;
    if (body?.error || body?.detail) return (body.error ?? body.detail)!;
  }
  return 'Something went wrong. Try again in a moment.';
}
