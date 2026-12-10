import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { FakeApi, FakeAuth, alert, fakeApi, shipment, vehicle } from '../testing/fakes';
import { ApiService } from './api.service';
import { AuthService } from './auth.service';
import { FleetStreamService } from './fleet-stream.service';

type Handler = (...args: never[]) => void;
const mockHandlers: Record<string, Handler> = {};
const mockConnection = {
  state: 'Connected',
  on: jest.fn((name: string, fn: Handler) => { mockHandlers[name] = fn; }),
  onreconnecting: jest.fn((fn: Handler) => { mockHandlers['reconnecting'] = fn; }),
  onreconnected: jest.fn((fn: Handler) => { mockHandlers['reconnected'] = fn; }),
  onclose: jest.fn((fn: Handler) => { mockHandlers['close'] = fn; }),
  start: jest.fn().mockResolvedValue(undefined),
};
const mockBuilder = {
  withUrl: jest.fn().mockReturnThis(),
  withAutomaticReconnect: jest.fn().mockReturnThis(),
  configureLogging: jest.fn().mockReturnThis(),
  build: jest.fn(() => mockConnection),
};
jest.mock('@microsoft/signalr', () => ({
  HubConnectionBuilder: jest.fn(() => mockBuilder),
  HubConnectionState: { Connected: 'Connected', Disconnected: 'Disconnected' },
  LogLevel: { Warning: 3 },
}));

describe('FleetStreamService', () => {
  let api: FakeApi;
  let auth: FakeAuth;
  let stream: FleetStreamService;

  const fire = (name: string, ...args: unknown[]) => (mockHandlers[name] as (...a: unknown[]) => void)(...args);

  beforeEach(() => {
    jest.clearAllMocks();
    mockConnection.state = 'Connected';
    mockConnection.start.mockResolvedValue(undefined);
    api = fakeApi();
    auth = new FakeAuth();
    TestBed.configureTestingModule({ providers: [{ provide: ApiService, useValue: api }, { provide: AuthService, useValue: auth }] });
    stream = TestBed.inject(FleetStreamService);
  });

  it('loads a REST snapshot, then goes live over SignalR', async () => {
    api.live.mockReturnValue(of([vehicle({ id: 'b', code: 'TRK-102' }), vehicle({ id: 'a', code: 'TRK-101' })]));
    api.alerts.mockReturnValue(of([alert()]));
    api.shipments.mockReturnValue(of([shipment()]));

    await stream.start();

    expect(stream.vehicles().map(v => v.code)).toEqual(['TRK-101', 'TRK-102']);   // sorted by code
    expect(stream.alerts()).toHaveLength(1);
    expect(stream.shipments()).toHaveLength(1);
    expect(stream.link()).toBe('live');
    expect(mockBuilder.withUrl).toHaveBeenCalledWith('http://localhost:5000/hubs/fleet', expect.any(Object));
    expect(mockBuilder.withAutomaticReconnect).toHaveBeenCalledWith([0, 2000, 5000, 10000, 30000]);
  });

  it('authenticates the hub with the current access token', async () => {
    await stream.start();
    const options = mockBuilder.withUrl.mock.calls[0][1] as { accessTokenFactory: () => Promise<string> };
    await expect(options.accessTokenFactory()).resolves.toBe('test-token');
  });

  it('only connects once', async () => {
    await stream.start();
    await stream.start();
    expect(mockBuilder.build).toHaveBeenCalledTimes(1);
    expect(api.live).toHaveBeenCalledTimes(1);
  });

  it('applies pushed positions on top of the snapshot', async () => {
    api.live.mockReturnValue(of([vehicle({ id: 'a', lat: 1 })]));
    await stream.start();

    fire('positions', [vehicle({ id: 'a', lat: 2 }), vehicle({ id: 'c', code: 'TRK-103' })]);

    expect(stream.vehicles()).toHaveLength(2);
    expect(stream.vehicles().find(v => v.id === 'a')!.lat).toBe(2);
  });

  it('prepends new alerts, counts unseen ones and keeps the latest 200', async () => {
    await stream.start();

    for (let i = 0; i < 205; i++) fire('alert', alert({ id: i }));

    expect(stream.alerts()).toHaveLength(200);
    expect(stream.alerts()[0].id).toBe(204);
    expect(stream.unseenAlerts()).toBe(205);
    stream.markAlertsSeen();
    expect(stream.unseenAlerts()).toBe(0);
  });

  it('updates existing shipments and adds new ones', async () => {
    api.shipments.mockReturnValue(of([shipment({ id: 's1', status: 'InTransit' })]));
    await stream.start();

    fire('shipment', shipment({ id: 's1', status: 'Delayed' }));
    fire('shipment', shipment({ id: 's2' }));

    expect(stream.shipments().map(s => [s.id, s.status])).toEqual([['s1', 'Delayed'], ['s2', 'InTransit']]);
  });

  it('tracks the connection state through reconnects', async () => {
    await stream.start();

    fire('reconnecting');
    expect(stream.link()).toBe('reconnecting');
    fire('reconnected');
    expect(stream.link()).toBe('live');
    fire('close');
    expect(stream.link()).toBe('offline');
  });

  it('reports offline when the hub cannot be reached', async () => {
    mockConnection.start.mockRejectedValue(new Error('401'));
    await stream.start();
    expect(stream.link()).toBe('offline');
  });

  it('reports offline if start returns without connecting', async () => {
    mockConnection.state = 'Disconnected';
    await stream.start();
    expect(stream.link()).toBe('offline');
  });
});
