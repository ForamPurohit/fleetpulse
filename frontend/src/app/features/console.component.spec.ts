import { HttpErrorResponse } from '@angular/common/http';
import { Component, input, output, signal } from '@angular/core';
import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { FleetStreamService, LinkState } from '../core/fleet-stream.service';
import { Alert, Shipment, TrailPoint, VehicleLive } from '../core/models';
import { FakeApi, FakeAuth, alert, fakeApi, scorecard, shipment, text, trailPoint, vehicle, zone } from '../testing/fakes';
import { ConsoleComponent } from './console.component';
import { FleetMapComponent } from './fleet-map.component';

/** Same selector, inputs and outputs as the real map, without Leaflet. */
@Component({ selector: 'fp-fleet-map', standalone: true, template: '' })
class StubMapComponent {
  readonly vehicles = input<VehicleLive[]>([]);
  readonly geofences = input<unknown[]>([]);
  readonly shipments = input<Shipment[]>([]);
  readonly selectedId = input<string | null>(null);
  readonly trail = input<TrailPoint[]>([]);
  readonly replayPoint = input<TrailPoint | null>(null);
  readonly drawing = input(false);
  readonly draft = input<[number, number][]>([]);
  readonly vehicleSelected = output<string>();
  readonly pointAdded = output<[number, number]>();
}

class FakeStream {
  vehicles = signal<VehicleLive[]>([]);
  alerts = signal<Alert[]>([]);
  shipments = signal<Shipment[]>([]);
  link = signal<LinkState>('live');
  unseenAlerts = signal(0);
  start = jest.fn();
  markAlertsSeen = jest.fn(() => this.unseenAlerts.set(0));
  upsertShipment = jest.fn((s: Shipment) => this.shipments.update(l => l.map(x => (x.id === s.id ? s : x))));
}

describe('ConsoleComponent', () => {
  let api: FakeApi;
  let stream: FakeStream;
  let fixture: ComponentFixture<ConsoleComponent>;
  let c: ConsoleComponent;
  let el: HTMLElement;

  function render(auth = FakeAuth.dispatcher()) {
    TestBed.configureTestingModule({
      imports: [ConsoleComponent],
      providers: [
        provideRouter([]),
        { provide: ApiService, useValue: api },
        { provide: AuthService, useValue: auth },
        { provide: FleetStreamService, useValue: stream },
      ],
    });
    TestBed.overrideComponent(ConsoleComponent, { remove: { imports: [FleetMapComponent] }, add: { imports: [StubMapComponent] } });
    fixture = TestBed.createComponent(ConsoleComponent);
    c = fixture.componentInstance;
    el = fixture.nativeElement;
    fixture.detectChanges();
  }

  const map = () => fixture.debugElement.query(By.directive(StubMapComponent)).componentInstance as StubMapComponent;
  const tab = (name: string) => {
    const button = Array.from(el.querySelectorAll('[role=tab]')).find(b => text(b).startsWith(name)) as HTMLButtonElement;
    button.click();
    fixture.detectChanges();
  };
  const buttonByText = (label: string) =>
    Array.from(el.querySelectorAll('button')).find(b => text(b) === label) as HTMLButtonElement | undefined;

  beforeEach(() => {
    api = fakeApi();
    stream = new FakeStream();
  });

  afterEach(() => fixture?.destroy());

  describe('shell', () => {
    it('starts the live stream and loads zones', () => {
      api.geofences.mockReturnValue(of([zone()]));
      render();

      expect(stream.start).toHaveBeenCalled();
      expect(map().geofences()).toHaveLength(1);
    });

    it.each<[LinkState, string]>([['connecting', 'Connecting'], ['live', 'Live'], ['reconnecting', 'Reconnecting'], ['offline', 'Offline']])(
      'shows the %s connection state', (state, label) => {
        stream.link.set(state);
        render();
        const status = el.querySelector('[role=status]')!;
        expect(text(status)).toBe(label);
        expect(status.classList).toContain(state);
      });

    it('counts open deliveries and unseen alerts on the tabs', () => {
      stream.shipments.set([shipment({ id: '1' }), shipment({ id: '2', status: 'Delivered' })]);
      stream.unseenAlerts.set(3);
      render();

      const tabs = Array.from(el.querySelectorAll('[role=tab]')).map(text);
      expect(tabs).toEqual(['Vehicles', 'Deliveries 1', 'Alerts 3', 'Zones', 'Drivers']);
    });

    it('marks alerts as seen when the alerts tab opens', () => {
      stream.unseenAlerts.set(2);
      render();
      tab('Alerts');
      expect(stream.markAlertsSeen).toHaveBeenCalled();
      expect(el.querySelector('.badge')).toBeNull();
    });

    it('signs out', () => {
      const auth = FakeAuth.dispatcher();
      render(auth);
      buttonByText('Sign out')!.click();
      expect(auth.logout).toHaveBeenCalled();
    });
  });

  describe('vehicles and trip replay', () => {
    beforeEach(() => stream.vehicles.set([vehicle({ id: 'v1' }), vehicle({ id: 'v2', code: 'TRK-105', speedKph: 121 })]));

    it('lists vehicles and flags speeding ones', () => {
      render();
      const rows = el.querySelectorAll('.row');
      expect(rows).toHaveLength(2);
      expect(text(rows[1])).toContain('TRK-105');
      expect(rows[1].querySelector('.speed')!.classList).toContain('late');
      expect(rows[0].querySelector('.speed')!.classList).not.toContain('late');
    });

    it('shows a hint when nothing is reporting', () => {
      stream.vehicles.set([]);
      render();
      expect(text(el.querySelector('.body'))).toContain('Start the simulator');
    });

    it('selecting a vehicle loads an hour of trail and tells the map', () => {
      api.trail.mockReturnValue(of([trailPoint(0), trailPoint(1)]));
      render();

      (el.querySelector('.row') as HTMLButtonElement).click();
      fixture.detectChanges();

      expect(api.trail).toHaveBeenCalledWith('v1', 60);
      expect(map().selectedId()).toBe('v1');
      expect(map().trail()).toHaveLength(2);
    });

    it('selecting from the map works the same way, and a second click deselects', () => {
      api.trail.mockReturnValue(of([trailPoint(0), trailPoint(1)]));
      render();

      map().vehicleSelected.emit('v2');
      fixture.detectChanges();
      expect(c.selectedId()).toBe('v2');

      map().vehicleSelected.emit('v2');
      fixture.detectChanges();
      expect(c.selectedId()).toBeNull();
      expect(map().trail()).toEqual([]);
    });

    it('explains when there is not enough travel to replay', () => {
      api.trail.mockReturnValue(of([trailPoint(0)]));
      render();
      c.select('v1');
      fixture.detectChanges();
      expect(text(el.querySelector('.replay'))).toBe('Not enough recent travel to replay yet.');
    });

    it('plays the trip at the chosen speed and stops at the end', fakeAsync(() => {
      api.trail.mockReturnValue(of([trailPoint(0), trailPoint(1), trailPoint(2)]));
      render();
      c.select('v1');
      c.speed.set(4);                       // 2000 ms / 4 = one step every 500 ms
      fixture.detectChanges();
      expect(map().replayPoint()).toBeNull();

      buttonByText('Replay trip')!.click();
      fixture.detectChanges();
      expect(map().replayPoint()).toEqual(trailPoint(0));
      expect(buttonByText('Pause')).toBeDefined();

      tick(500);
      fixture.detectChanges();
      expect(map().replayPoint()).toEqual(trailPoint(1));
      expect(text(el.querySelector('.replay p'))).toContain('41 km/h');

      tick(1000);                           // reaches the last point and pauses
      fixture.detectChanges();
      expect(c.replayIndex()).toBe(2);
      expect(c.playing()).toBe(false);

      c.togglePlay();                       // playing again restarts from the beginning
      expect(c.replayIndex()).toBe(0);
      c.togglePlay();
    }));

    it('scrubbing jumps to a point and pauses', fakeAsync(() => {
      api.trail.mockReturnValue(of([trailPoint(0), trailPoint(1), trailPoint(2)]));
      render();
      c.select('v1');
      c.togglePlay();

      c.scrub({ target: { value: '2' } } as unknown as Event);
      fixture.detectChanges();

      expect(c.playing()).toBe(false);
      expect(map().replayPoint()).toEqual(trailPoint(2));
      tick(5000);
      expect(c.replayIndex()).toBe(2);
    }));

    it('selecting another vehicle stops the replay', fakeAsync(() => {
      api.trail.mockReturnValue(of([trailPoint(0), trailPoint(1)]));
      render();
      c.select('v1');
      c.togglePlay();

      c.select('v2');

      expect(c.playing()).toBe(false);
      expect(c.replayPoint()).toBeNull();
    }));
  });

  describe('deliveries', () => {
    beforeEach(() => stream.shipments.set([
      shipment({ id: 'a', status: 'InTransit' }),
      shipment({ id: 'b', trackingCode: 'FP5W2N6B', status: 'Delayed' }),
      shipment({ id: 'c', trackingCode: 'FP8Q1Z4K', status: 'Scheduled', vehicleId: null, estimatedArrival: null }),
      shipment({ id: 'd', status: 'Delivered' }),
    ]));

    it('lists undelivered shipments with plain-language status', () => {
      render();
      tab('Deliveries');

      const items = Array.from(el.querySelectorAll('.item'));
      expect(items).toHaveLength(3);
      expect(items.map(i => text(i.querySelector('.item-head span:last-child')))).toEqual(['On time', 'Running late', 'Not assigned']);
      expect(items[1].querySelector('.item-head span:last-child')!.classList).toContain('late');
      expect(text(items[0])).toContain('arriving about');
      expect(text(items[2])).not.toContain('arriving about');
    });

    it('links each delivery to its public tracking page', () => {
      render();
      tab('Deliveries');
      expect(el.querySelector('.share')!.getAttribute('href')).toBe('/track/FP7K2M9Q');
    });

    it('suggests the nearest vehicles and assigns the chosen one', () => {
      api.nearest.mockReturnValue(of([
        { id: 'v4', code: 'TRK-104', name: '', driverName: '', distanceKm: 1.24 },
        { id: 'v6', code: 'TRK-106', name: '', driverName: '', distanceKm: 6.5 },
      ]));
      api.assign.mockReturnValue(of(shipment({ id: 'c', trackingCode: 'FP8Q1Z4K', status: 'InTransit', vehicleId: 'v4' })));
      render();
      tab('Deliveries');

      buttonByText('Find nearest vehicle')!.click();
      fixture.detectChanges();

      expect(api.nearest).toHaveBeenCalledWith(43.6453, -79.3806, 5);
      expect(Array.from(el.querySelectorAll('.inline option')).map(text)).toEqual(['TRK-104, 1.2 km away', 'TRK-106, 6.5 km away']);
      expect(c.chosenVehicle).toBe('v4');

      buttonByText('Assign')!.click();
      fixture.detectChanges();

      expect(api.assign).toHaveBeenCalledWith('c', 'v4');
      expect(stream.upsertShipment).toHaveBeenCalled();
      expect(c.assigning()).toBeNull();
    });

    it('can cancel an assignment', () => {
      render();
      tab('Deliveries');
      buttonByText('Find nearest vehicle')!.click();
      fixture.detectChanges();
      buttonByText('Cancel')!.click();
      fixture.detectChanges();
      expect(buttonByText('Find nearest vehicle')).toBeDefined();
    });

    it('shows why an assignment failed', () => {
      api.nearest.mockReturnValue(of([{ id: 'v4', code: 'TRK-104', name: '', driverName: '', distanceKm: 1 }]));
      api.assign.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { error: 'This shipment was already delivered.' } })));
      render();
      tab('Deliveries');
      buttonByText('Find nearest vehicle')!.click();
      fixture.detectChanges();

      buttonByText('Assign')!.click();
      fixture.detectChanges();

      expect(text(el.querySelector('.body .late'))).toBe('This shipment was already delivered.');
    });

    it('viewers cannot assign', () => {
      render(FakeAuth.viewer());
      tab('Deliveries');
      expect(buttonByText('Find nearest vehicle')).toBeUndefined();
    });
  });

  describe('alerts', () => {
    it('lists alerts newest first with a type class for colouring', () => {
      stream.alerts.set([alert({ id: 2, type: 'RestrictedZone', message: 'TRK-105 entered Pearson airside (restricted)' }), alert({ id: 1 })]);
      render();
      tab('Alerts');

      const items = el.querySelectorAll('li.alert');
      expect(items).toHaveLength(2);
      expect(items[0].classList).toContain('RestrictedZone');
      expect(text(items[0])).toContain('Pearson airside');
    });

    it('has an empty state', () => {
      render();
      tab('Alerts');
      expect(text(el.querySelector('.body'))).toContain('No alerts.');
    });
  });

  describe('zones', () => {
    beforeEach(() => api.geofences.mockReturnValue(of([zone(), zone({ id: 'g2', name: 'Pearson airside', kind: 'Restricted' })])));

    it('lists zones with their type', () => {
      render();
      tab('Zones');
      const heads = Array.from(el.querySelectorAll('.item .item-head'));
      expect(heads.map(h => Array.from(h.querySelectorAll('span')).map(text))).toEqual([['Mississauga depot', 'Depot'], ['Pearson airside', 'Restricted']]);
      expect(heads[1].querySelector('.kind')!.classList).toContain('Restricted');
    });

    it('draws a zone point by point on the map and saves it', () => {
      api.createGeofence.mockReturnValue(of({ id: 'g3' }));
      render();
      tab('Zones');

      buttonByText('Draw a new zone')!.click();
      fixture.detectChanges();
      expect(map().drawing()).toBe(true);

      map().pointAdded.emit([43.70, -79.40]);
      map().pointAdded.emit([43.70, -79.39]);
      fixture.detectChanges();
      expect(buttonByText('Save zone')!.disabled).toBe(true);   // needs 3 points and a name

      map().pointAdded.emit([43.69, -79.39]);
      c.zoneName = 'Brampton yard';
      c.zoneKind = 'Restricted';
      fixture.detectChanges();
      expect(text(el.querySelector('.draw p'))).toContain('3 points so far');
      expect(map().draft()).toHaveLength(3);

      buttonByText('Save zone')!.click();
      fixture.detectChanges();

      expect(api.createGeofence).toHaveBeenCalledWith({
        name: 'Brampton yard', kind: 'Restricted', coordinates: [[43.70, -79.40], [43.70, -79.39], [43.69, -79.39]],
      });
      expect(c.drawing()).toBe(false);
      expect(api.geofences).toHaveBeenCalledTimes(2);
    });

    it('can undo the last point or cancel drawing', () => {
      render();
      tab('Zones');
      c.startDrawing();
      c.addPoint([1, 1]);
      c.addPoint([2, 2]);

      c.undoPoint();
      expect(c.draft()).toEqual([[1, 1]]);

      c.cancelDrawing();
      expect(c.drawing()).toBe(false);
      expect(c.draft()).toEqual([]);
    });

    it('leaving the tab abandons a half-drawn zone', () => {
      render();
      tab('Zones');
      c.startDrawing();
      c.addPoint([1, 1]);

      tab('Vehicles');

      expect(c.drawing()).toBe(false);
    });

    it('shows the server error when a zone is rejected', () => {
      api.createGeofence.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 400, error: { detail: 'The geofence outline crosses itself.' } })));
      render();
      tab('Zones');
      c.startDrawing();
      [[1, 1], [2, 2], [1, 2]].forEach(p => c.addPoint(p as [number, number]));
      c.zoneName = 'Bow tie';

      c.saveZone();
      fixture.detectChanges();

      expect(text(el.querySelector('.body .late'))).toBe('The geofence outline crosses itself.');
      expect(c.drawing()).toBe(true);   // the drawing is kept so it can be fixed
    });

    it('asks for confirmation before deleting a zone', () => {
      api.deleteGeofence.mockReturnValue(of(undefined));
      render();
      tab('Zones');

      (el.querySelector('.item button.small') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(text(el.querySelector('.item'))).toContain('Delete this zone?');
      expect(api.deleteGeofence).not.toHaveBeenCalled();

      buttonByText('Delete zone')!.click();
      fixture.detectChanges();

      expect(api.deleteGeofence).toHaveBeenCalledWith('g1');
      expect(el.querySelectorAll('.item')).toHaveLength(1);
    });

    it('viewers can see zones but not change them', () => {
      render(FakeAuth.viewer());
      tab('Zones');
      expect(el.querySelectorAll('.item')).toHaveLength(2);
      expect(buttonByText('Draw a new zone')).toBeUndefined();
      expect(el.querySelector('.item button')).toBeNull();
    });
  });

  describe('driver scorecards', () => {
    it('loads the last 24 hours and colours each score', () => {
      api.drivers.mockReturnValue(of([
        scorecard({ vehicleId: '1', score: 45, rating: 'At risk', notes: ['12 min above 100 km/h', '3 safety alerts'] }),
        scorecard({ vehicleId: '2', score: 78, rating: 'Good' }),
        scorecard({ vehicleId: '3', score: 100 }),
      ]));
      render();
      tab('Drivers');

      expect(api.drivers).toHaveBeenCalledWith(24);
      const gauges = Array.from(el.querySelectorAll('.gauge'));
      expect(gauges.map(text)).toEqual(['45', '78', '100']);
      expect(gauges.map(g => ['good', 'fair', 'poor'].find(k => g.classList.contains(k)))).toEqual(['poor', 'fair', 'good']);
      expect(text(el.querySelector('.score'))).toContain('At risk: 12 min above 100 km/h, 3 safety alerts');
    });

    it('reloads when the period changes', () => {
      render();
      tab('Drivers');
      c.setHours(168);
      expect(api.drivers).toHaveBeenLastCalledWith(168);
    });

    it.each([[90, 'good'], [89, 'fair'], [60, 'fair'], [59, 'poor']])('score %i is %s', (score, cls) => {
      render();
      expect(c.gaugeClass(score)).toBe(cls);
    });
  });
});
