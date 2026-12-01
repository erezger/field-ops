import { Component, inject } from '@angular/core';
import { Router, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';
import { RealtimeService } from './core/realtime.service';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: `
    <header>
      <strong>FieldOps</strong>
      @if (auth.user(); as u) {
        <span class="who">{{ u.displayName }} ({{ u.role }}) · {{ rt.connected() ? 'live' : 'offline' }}</span>
        <button (click)="logout()">Logout</button>
      }
    </header>
    <main><router-outlet /></main>
  `,
  styles: [`
    header { display:flex; gap:1rem; align-items:center; padding:.75rem 1.25rem; background:#12324a; color:#fff }
    .who { margin-left:auto; font-size:.9rem; opacity:.85 }
    main { padding:1.25rem; max-width:1100px; margin:auto }
  `]
})
export class AppComponent {
  auth = inject(AuthService);
  rt = inject(RealtimeService);
  private router = inject(Router);

  logout() {
    this.rt.stop();
    this.auth.logout();
    this.router.navigateByUrl('/login');
  }
}
