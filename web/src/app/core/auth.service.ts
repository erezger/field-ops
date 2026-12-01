import { Injectable, signal, computed } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { inject } from '@angular/core';
import { tap } from 'rxjs';

export const API = 'http://localhost:5199';

export interface UserSession { token: string; userId: string; displayName: string; role: 'Dispatcher' | 'Technician'; }

/** Session lives in sessionStorage (cleared when the tab closes). The server enforces roles; this is UX only. */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private http = inject(HttpClient);
  private _user = signal<UserSession | null>(this.load());
  user = computed(() => this._user());

  login(username: string, password: string) {
    return this.http.post<any>(`${API}/api/auth/login`, { username, password }).pipe(
      tap(r => {
        const s: UserSession = { token: r.token, userId: r.userId, displayName: r.displayName, role: r.role };
        sessionStorage.setItem('session', JSON.stringify(s));
        this._user.set(s);
      }));
  }

  logout() { sessionStorage.removeItem('session'); this._user.set(null); }
  token() { return this._user()?.token ?? null; }

  private load(): UserSession | null {
    try { return JSON.parse(sessionStorage.getItem('session') ?? 'null'); } catch { return null; }
  }
}
