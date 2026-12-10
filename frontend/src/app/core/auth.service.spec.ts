import { TestBed } from '@angular/core/testing';
import { AuthService } from './auth.service';

const kc = {
  init: jest.fn().mockResolvedValue(true),
  updateToken: jest.fn().mockResolvedValue(true),
  logout: jest.fn(),
  token: 'jwt-1' as string | undefined,
  tokenParsed: { preferred_username: 'dispatch', roles: ['fleet-dispatcher'] } as Record<string, unknown> | undefined,
};
jest.mock('keycloak-js', () => ({ __esModule: true, default: jest.fn().mockImplementation(() => kc) }));

describe('AuthService', () => {
  let auth: AuthService;
  const setPath = (path: string) => window.history.pushState({}, '', path);

  beforeEach(() => {
    jest.clearAllMocks();
    kc.tokenParsed = { preferred_username: 'dispatch', roles: ['fleet-dispatcher'] };
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => setPath('/'));

  it('requires login for the dispatch console', async () => {
    setPath('/');
    await auth.init();
    expect(kc.init).toHaveBeenCalledWith({ onLoad: 'login-required', pkceMethod: 'S256', checkLoginIframe: false });
  });

  it('skips login on the public tracking page and sends no token', async () => {
    setPath('/track/FP7K2M9Q');
    await auth.init();

    expect(kc.init).not.toHaveBeenCalled();
    await expect(auth.token()).resolves.toBe('');
    expect(kc.updateToken).not.toHaveBeenCalled();
  });

  it('refreshes and returns the token once signed in', async () => {
    await auth.init();
    await expect(auth.token()).resolves.toBe('jwt-1');
    expect(kc.updateToken).toHaveBeenCalledWith(30);
  });

  it('knows dispatchers from viewers', () => {
    expect(auth.canDispatch).toBe(true);
    kc.tokenParsed = { roles: ['fleet-viewer'] };
    expect(auth.canDispatch).toBe(false);
    kc.tokenParsed = undefined;
    expect(auth.canDispatch).toBe(false);
    expect(auth.username).toBe('');
  });

  it('logs out back to the console', () => {
    auth.logout();
    expect(kc.logout).toHaveBeenCalledWith({ redirectUri: window.location.origin });
  });
});
