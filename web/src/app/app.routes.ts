import { Routes } from '@angular/router';
import { roleGuard } from './core/auth.guard';

export const routes: Routes = [
  { path: 'login', loadComponent: () => import('./pages/login.component').then(m => m.LoginComponent) },
  {
    path: 'dispatcher',
    canActivate: [roleGuard('Dispatcher')],
    loadComponent: () => import('./pages/dispatcher.component').then(m => m.DispatcherComponent)
  },
  {
    path: 'technician',
    canActivate: [roleGuard('Technician')],
    loadComponent: () => import('./pages/technician.component').then(m => m.TechnicianComponent)
  },
  { path: '', pathMatch: 'full', redirectTo: 'login' },
  { path: '**', redirectTo: 'login' }
];
