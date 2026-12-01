import { CanActivateFn, Router } from '@angular/router';
import { inject } from '@angular/core';
import { AuthService } from './auth.service';

export const roleGuard = (role: 'Dispatcher' | 'Technician'): CanActivateFn => () => {
  const u = inject(AuthService).user();
  return u?.role === role ? true : inject(Router).createUrlTree(['/login']);
};
