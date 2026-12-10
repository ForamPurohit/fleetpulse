import { ComponentFixture, TestBed } from '@angular/core/testing';
import * as L from 'leaflet';
import { trailPoint, vehicle, shipment, zone } from '../testing/fakes';
import { FleetMapComponent, escapeHtml } from './fleet-map.component';

describe('FleetMapComponent', () => {
  let fixture: ComponentFixture<FleetMapComponent>;
  let map: FleetMapComponent;
  let el: HTMLElement;

  // Private Leaflet state is inspected directly: jsdom can't render SVG, but layer bookkeeping is what matters.
  const internals = () => map as unknown as {
    map: L.Map; markers: Map<string, L.Marker>; fenceLayer: L.LayerGroup; destLayer: L.LayerGroup;
    trailLine?: L.Polyline; replayMarker?: L.Marker; draftLayer?: L.Polyline;
  };

  beforeEach(() => {
    fixture = TestBed.createComponent(FleetMapComponent);
    map = fixture.componentInstance;
    el = fixture.nativeElement;
    fixture.detectChanges();
  });

  afterEach(() => fixture.destroy());

  const set = (inputs: Record<string, unknown>) => {
    for (const [k, v] of Object.entries(inputs)) fixture.componentRef.setInput(k, v);
    fixture.detectChanges();
  };

  it('starts centred on the Greater Toronto Area', () => {
    const centre = internals().map.getCenter();
    expect(centre.lat).toBeCloseTo(43.7);
    expect(centre.lng).toBeCloseTo(-79.5);
  });

  it('draws one labelled marker per vehicle, rotated to its heading', () => {
    set({ vehicles: [vehicle({ id: 'a', code: 'TRK-101', heading: 45 }), vehicle({ id: 'b', code: 'TRK-102' })] });

    const markers = el.querySelectorAll('.veh');
    expect(markers).toHaveLength(2);
    expect(markers[0].textContent).toBe('TRK-101');
    expect((markers[0] as HTMLElement).style.getPropertyValue('--h')).toBe('45deg');
  });

  it('moves existing markers instead of creating new ones', () => {
    set({ vehicles: [vehicle({ id: 'a', lat: 43.6, lng: -79.4 })] });
    const marker = internals().markers.get('a')!;

    set({ vehicles: [vehicle({ id: 'a', lat: 43.7, lng: -79.3, heading: 180 })] });

    expect(internals().markers.size).toBe(1);
    expect(internals().markers.get('a')).toBe(marker);
    expect(marker.getLatLng()).toEqual(L.latLng(43.7, -79.3));
    expect((el.querySelector('.veh') as HTMLElement).style.getPropertyValue('--h')).toBe('180deg');
  });

  it('highlights the selected vehicle', () => {
    set({ vehicles: [vehicle({ id: 'a' }), vehicle({ id: 'b', code: 'TRK-102' })], selectedId: 'b' });

    const [a, b] = Array.from(el.querySelectorAll('.veh'));
    expect(a.classList).not.toContain('selected');
    expect(b.classList).toContain('selected');
  });

  it('reports clicks on a vehicle', () => {
    const selected = jest.fn();
    map.vehicleSelected.subscribe(selected);
    set({ vehicles: [vehicle({ id: 'a' })] });

    internals().markers.get('a')!.fire('click');

    expect(selected).toHaveBeenCalledWith('a');
  });

  it('draws geofences and replaces them when the list changes', () => {
    set({ geofences: [zone(), zone({ id: 'g2', kind: 'Restricted' })] });
    expect(internals().fenceLayer.getLayers()).toHaveLength(2);

    set({ geofences: [zone()] });
    expect(internals().fenceLayer.getLayers()).toHaveLength(1);
  });

  it('marks destinations only for deliveries still on the way', () => {
    set({ shipments: [shipment({ id: '1' }), shipment({ id: '2', status: 'Delivered' }), shipment({ id: '3', status: 'Scheduled' })] });
    expect(internals().destLayer.getLayers()).toHaveLength(2);
  });

  it('draws the selected vehicle trail and removes it when cleared', () => {
    set({ trail: [trailPoint(0), trailPoint(1), trailPoint(2)] });
    expect(internals().trailLine!.getLatLngs()).toHaveLength(3);

    set({ trail: [trailPoint(0)] });   // a single point is not a line
    expect(internals().trailLine).toBeDefined();
    expect(internals().map.hasLayer(internals().trailLine!)).toBe(false);
  });

  it('shows a ghost truck during replay and hides it afterwards', () => {
    set({ replayPoint: { ...trailPoint(3), heading: 270 } });
    const ghost = internals().replayMarker!;
    expect(ghost.getLatLng().lat).toBeCloseTo(43.603);
    expect((el.querySelector('.veh.ghost') as HTMLElement).style.getPropertyValue('--h')).toBe('270deg');

    set({ replayPoint: null });
    expect(internals().replayMarker).toBeUndefined();
    expect(el.querySelector('.veh.ghost')).toBeNull();
  });

  describe('zone drawing', () => {
    const clickMap = (lat: number, lng: number) =>
      internals().map.fire('click', { latlng: L.latLng(lat, lng) } as L.LeafletMouseEvent);

    it('ignores map clicks unless drawing', () => {
      const added = jest.fn();
      map.pointAdded.subscribe(added);

      clickMap(43.7, -79.4);

      expect(added).not.toHaveBeenCalled();
    });

    it('emits rounded points and shows a crosshair while drawing', () => {
      const added = jest.fn();
      map.pointAdded.subscribe(added);
      set({ drawing: true });

      clickMap(43.123456789, -79.987654321);

      expect(added).toHaveBeenCalledWith([43.123457, -79.987654]);
      expect(el.querySelector('.map')!.classList).toContain('drawing');
    });

    it('previews the outline as a line, then as a polygon from three points', () => {
      set({ drawing: true, draft: [[43.7, -79.4], [43.7, -79.39]] });
      expect(internals().draftLayer).toBeInstanceOf(L.Polyline);
      expect(internals().draftLayer).not.toBeInstanceOf(L.Polygon);

      set({ draft: [[43.7, -79.4], [43.7, -79.39], [43.69, -79.39]] });
      expect(internals().draftLayer).toBeInstanceOf(L.Polygon);

      set({ drawing: false });
      expect(internals().draftLayer).toBeUndefined();
      expect(el.querySelector('.map')!.classList).not.toContain('drawing');
    });
  });

  describe('untrusted text from the API', () => {
    const payload = '<img src=x onerror="window.__xss=1">';

    beforeEach(() => delete (window as unknown as { __xss?: number }).__xss);

    const openTooltips = (group: L.LayerGroup) =>
      group.getLayers().forEach(l => (l as L.Path).openTooltip(L.latLng(43.64, -79.7)));

    it('renders zone names as text, never as HTML (zone names are typed by dispatchers)', () => {
      set({ geofences: [zone({ name: payload })] });
      openTooltips(internals().fenceLayer);

      expect(el.querySelector('img:not(.leaflet-tile)')).toBeNull();
      expect(el.querySelector('.leaflet-tooltip')!.textContent).toBe(payload);
    });

    it('renders destination names and vehicle codes as text', () => {
      set({ shipments: [shipment({ destinationName: payload })], vehicles: [vehicle({ code: payload })] });
      internals().destLayer.getLayers().forEach(l => (l as L.Marker).openTooltip());

      expect(el.querySelector('img:not(.leaflet-tile)')).toBeNull();
      expect(el.querySelector('.veh span')!.textContent).toBe(payload);
      expect(el.querySelector('.leaflet-tooltip')!.textContent).toContain(payload);
    });
  });

  it('escapeHtml neutralises every HTML-significant character', () => {
    expect(escapeHtml(`<a href="x" title='y'>&</a>`)).toBe('&lt;a href=&quot;x&quot; title=&#39;y&#39;&gt;&amp;&lt;/a&gt;');
    expect(escapeHtml('TRK-101')).toBe('TRK-101');
  });
});
