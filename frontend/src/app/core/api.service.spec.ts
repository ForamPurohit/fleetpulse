import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Observable } from 'rxjs';
import { ApiService, describeError } from './api.service';

const API = 'http://localhost:5000/api';

describe('ApiService', () => {
  let api: ApiService;
  let backend: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(ApiService);
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => backend.verify());

  it.each([
    ['live', () => api.live(), `${API}/vehicles/live`],
    ['trail (default 30 min)', () => api.trail('v1'), `${API}/vehicles/v1/trail?minutes=30`],
    ['trail (custom)', () => api.trail('v1', 60), `${API}/vehicles/v1/trail?minutes=60`],
    ['nearest', () => api.nearest(43.6, -79.4, 5), `${API}/vehicles/nearest?lat=43.6&lng=-79.4&take=5`],
    ['geofences', () => api.geofences(), `${API}/geofences`],
    ['alerts', () => api.alerts(), `${API}/alerts`],
    ['shipments', () => api.shipments(), `${API}/shipments`],
    ['drivers', () => api.drivers(168), `${API}/reports/drivers?hours=168`],
    ['track (encoded)', () => api.track('FP 1/2'), `${API}/track/FP%201%2F2`],
  ] as [string, () => Observable<unknown>, string][])('GET %s', (_, call, url) => {
    call().subscribe();
    backend.expectOne({ method: 'GET', url }).flush([]);
  });

  it('creates and deletes zones', () => {
    const zone = { name: 'Yard', kind: 'Depot' as const, coordinates: [[43.7, -79.4], [43.7, -79.39], [43.69, -79.39]] as [number, number][] };
    api.createGeofence(zone).subscribe();
    api.deleteGeofence('g1').subscribe();

    expect(backend.expectOne({ method: 'POST', url: `${API}/geofences` }).request.body).toEqual(zone);
    backend.expectOne({ method: 'DELETE', url: `${API}/geofences/g1` }).flush(null);
    backend.match(() => true).forEach(r => r.flush({}));
  });

  it('assigns a shipment to a vehicle', () => {
    api.assign('s1', 'v9').subscribe();
    const req = backend.expectOne({ method: 'POST', url: `${API}/shipments/s1/assign` });
    expect(req.request.body).toEqual({ vehicleId: 'v9' });
    req.flush({});
  });
});

describe('describeError', () => {
  const err = (status: number, error: unknown = null) => new HttpErrorResponse({ status, error });

  it.each([
    [err(0), 'The FleetPulse API is unreachable. Check that the api container is running.'],
    [err(404, { error: 'No shipment found with that tracking code.' }), 'No shipment found with that tracking code.'],
    [err(404), 'Not found.'],
    [err(403), 'Only dispatchers can do this.'],
    [err(429), 'Too many lookups. Wait a minute and try again.'],
    [err(400, { detail: 'The geofence outline crosses itself.' }), 'The geofence outline crosses itself.'],
    [err(409, { error: 'This shipment was already delivered.' }), 'This shipment was already delivered.'],
    [err(500), 'Something went wrong. Try again in a moment.'],
  ])('%p', (input, expected) => expect(describeError(input)).toBe(expected));
});
