import { Injectable } from '@angular/core';
import Keycloak from 'keycloak-js';
import { environment } from '../../environments/environment';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly kc = new Keycloak(environment.keycloak);
  private ready = false;

  /** The public tracking page works without signing in, so login is only forced for the console. */
  async init(): Promise<void> {
    if (window.location.pathname.startsWith('/track')) return;
    await this.kc.init({ onLoad: 'login-required', pkceMethod: 'S256', checkLoginIframe: false });
    this.ready = true;
  }

  async token(): Promise<string> {
    if (!this.ready) return '';
    await this.kc.updateToken(30);
    return this.kc.token ?? '';
  }

  get username(): string { return (this.kc.tokenParsed?.['preferred_username'] as string | undefined) ?? ''; }

  get canDispatch(): boolean {
    return ((this.kc.tokenParsed?.['roles'] as string[] | undefined) ?? []).includes('fleet-dispatcher');
  }

  logout(): void { this.kc.logout({ redirectUri: window.location.origin }); }
}
