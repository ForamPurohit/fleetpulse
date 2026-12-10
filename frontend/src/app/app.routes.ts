import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', loadComponent: () => import('./features/console.component').then(m => m.ConsoleComponent), title: 'Dispatch · FleetPulse' },
  { path: 'track', loadComponent: () => import('./features/track.component').then(m => m.TrackComponent), title: 'Track a delivery' },
  { path: 'track/:code', loadComponent: () => import('./features/track.component').then(m => m.TrackComponent), title: 'Track a delivery' },
  { path: '**', redirectTo: '' },
];
