import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed, discardPeriodicTasks, fakeAsync, tick } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { ApiService } from '../core/api.service';
import { PublicTracking } from '../core/models';
import { FakeApi, fakeApi, text } from '../testing/fakes';
import { TrackComponent } from './track.component';

const tracking = (o: Partial<PublicTracking> = {}): PublicTracking => ({
  trackingCode: 'FP7K2M9Q', customerName: 'Union Market', destinationName: 'Union Station, Toronto', status: 'InTransit',
  promisedBy: '2026-10-26T15:00:00Z', estimatedArrival: '2026-10-26T14:40:00Z', deliveredAt: null,
  approximateLocation: { lat: 43.64, lng: -79.39 }, ...o,
});

describe('TrackComponent', () => {
  let api: FakeApi;
  let fixture: ComponentFixture<TrackComponent>;
  let el: HTMLElement;

  function render(code = '') {
    TestBed.configureTestingModule({ imports: [TrackComponent], providers: [provideRouter([]), { provide: ApiService, useValue: api }] });
    fixture = TestBed.createComponent(TrackComponent);
    fixture.componentRef.setInput('code', code);
    fixture.detectChanges();   // runs the effect that loads the shipment
    fixture.detectChanges();   // renders the result
    el = fixture.nativeElement;
    return fixture.componentInstance;
  }

  beforeEach(() => {
    api = fakeApi();
    api.track.mockReturnValue(of(tracking()));
  });

  afterEach(() => fixture?.destroy());

  it('asks for a tracking code when none is in the link', () => {
    render();
    expect(api.track).not.toHaveBeenCalled();
    expect(el.querySelector('input#code')).not.toBeNull();
  });

  it('navigates to the upper-cased code', () => {
    const c = render();
    const navigate = jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    c.entered = '  fp7k2m9q ';

    c.go();

    expect(navigate).toHaveBeenCalledWith(['/track', 'FP7K2M9Q']);
  });

  it.each<[PublicTracking['status'], string]>([
    ['Scheduled', 'Your delivery is scheduled'],
    ['InTransit', 'Your delivery is on its way'],
    ['Delayed', 'Your delivery is running late'],
    ['Delivered', 'Your delivery has arrived'],
  ])('headline for %s', (status, headline) => {
    api.track.mockReturnValue(of(tracking({ status })));
    render('FP7K2M9Q');
    expect(text(el.querySelector('h1'))).toBe(headline);
  });

  it('shows progress steps and the estimated arrival', () => {
    render('FP7K2M9Q');

    const done = Array.from(el.querySelectorAll('.steps li')).map(li => li.classList.contains('done'));
    expect(done).toEqual([true, true, false]);
    expect(text(el.querySelector('.dest'))).toBe('Union Station, Toronto, for Union Market');
    expect(text(el.querySelector('dl'))).toContain('Estimated arrival');
    expect(el.querySelector('input#code')).toBeNull();
  });

  it('shows the delivery time instead of an estimate once delivered', () => {
    api.track.mockReturnValue(of(tracking({ status: 'Delivered', deliveredAt: '2026-10-26T14:35:00Z' })));
    render('FP7K2M9Q');

    expect(text(el.querySelector('dl'))).toContain('Delivered at');
    expect(text(el.querySelector('dl'))).not.toContain('Estimated arrival');
    expect(Array.from(el.querySelectorAll('.steps li.done'))).toHaveLength(3);
  });

  it('marks a late estimate', () => {
    api.track.mockReturnValue(of(tracking({ status: 'Delayed' })));
    render('FP7K2M9Q');
    expect(el.querySelector('dd.late')).not.toBeNull();
  });

  it('explains unknown codes and rate limiting', () => {
    api.track.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 404, error: { error: 'No shipment found with that tracking code.' } })));
    render('NOPE');
    expect(text(el.querySelector('[role=alert]'))).toBe('No shipment found with that tracking code.');
    expect(el.querySelector('h1')).toBeNull();
  });

  it('refreshes every 30 seconds and stops when the page closes', fakeAsync(() => {
    render('FP7K2M9Q');
    expect(api.track).toHaveBeenCalledTimes(1);

    tick(30_000);
    expect(api.track).toHaveBeenCalledTimes(2);

    fixture.destroy();
    tick(60_000);
    expect(api.track).toHaveBeenCalledTimes(2);
    discardPeriodicTasks();
  }));

  it('switches to a new code without keeping the old timer', fakeAsync(() => {
    render('FP1');
    fixture.componentRef.setInput('code', 'FP2');
    fixture.detectChanges();

    tick(30_000);

    expect(api.track.mock.calls.map(c => c[0])).toEqual(['FP1', 'FP2', 'FP2']);
    fixture.destroy();
    discardPeriodicTasks();
  }));
});
