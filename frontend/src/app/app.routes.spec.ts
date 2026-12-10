import { TestBed } from '@angular/core/testing';
import { AppComponent } from './app.component';
import { routes } from './app.routes';

describe('routes', () => {
  it('has the console, the public tracking pages and a fallback', async () => {
    expect(routes.map(r => r.path)).toEqual(['', 'track', 'track/:code', '**']);
    expect(routes.at(-1)!.redirectTo).toBe('');
    for (const r of routes.filter(r => r.loadComponent)) await expect(r.loadComponent!()).resolves.toBeDefined();
  });

  it('the root component is just a router outlet', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('router-outlet')).not.toBeNull();
  });
});
