import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { FakeAuth } from '../testing/fakes';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

describe('authInterceptor', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let auth: FakeAuth;

  beforeEach(() => {
    auth = new FakeAuth();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting(), { provide: AuthService, useValue: auth }],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => backend.verify());

  it('adds the bearer token to dispatcher API calls', async () => {
    http.get('http://localhost:5000/api/shipments').subscribe();
    await Promise.resolve();
    const req = backend.expectOne('http://localhost:5000/api/shipments');
    expect(req.request.headers.get('Authorization')).toBe('Bearer test-token');
    req.flush([]);
  });

  it('never sends a token to the public tracking endpoint', () => {
    http.get('http://localhost:5000/api/track/FP1').subscribe();
    const req = backend.expectOne('http://localhost:5000/api/track/FP1');
    expect(req.request.headers.has('Authorization')).toBe(false);
    expect(auth.token).not.toHaveBeenCalled();
    req.flush({});
  });

  it('sends the request unchanged when there is no token', async () => {
    auth.token.mockResolvedValue('');
    http.get('http://localhost:5000/api/alerts').subscribe();
    await Promise.resolve();
    const req = backend.expectOne('http://localhost:5000/api/alerts');
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush([]);
  });

  it('ignores map tiles and other hosts', () => {
    http.get('https://a.basemaps.cartocdn.com/light_all/1/1/1.png').subscribe();
    backend.expectOne(() => true).flush('');
    expect(auth.token).not.toHaveBeenCalled();
  });
});
