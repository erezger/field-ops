import { Component, inject, signal } from '@angular/core';
import { Router, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';
import { PushService } from './core/push.service';
import { RealtimeService } from './core/realtime.service';
import { ToastContainerComponent } from './core/toast-container.component';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, ToastContainerComponent],
  template: `
    <header>
      <strong>FieldOps</strong>
      @if (auth.user(); as u) {
        <span class="who">{{ u.displayName }} ({{ u.role }}) · {{ rt.connected() ? 'live' : 'offline' }}</span>
        @if (push.state() === 'off') { <button (click)="enablePush()">Enable notifications</button> }
        @if (push.state() === 'on') { <span class="ok">notifications on</span> }
        @if (pushError()) { <span class="bad">{{ pushError() }}</span> }
        <button (click)="logout()">Logout</button>
      }
    </header>
    <app-toasts />
    <main><router-outlet /></main>
  `,
  styles: [`
    header { display:flex; gap:1rem; align-items:center; padding:.75rem 1.25rem; background:#12324a; color:#fff }
    .who { margin-left:auto; font-size:.9rem; opacity:.85 } .ok { color:#7ee2a0; font-size:.85rem } .bad { color:#ffb3b3; font-size:.85rem }
    main { padding:1.25rem; max-width:1100px; margin:auto }
  `]
})
export class AppComponent {
  auth = inject(AuthService);
  rt = inject(RealtimeService);
  push = inject(PushService);
  pushError = signal('');
  private router = inject(Router);

  async enablePush() {
    try { await this.push.enable(); this.pushError.set(''); }
    catch (e: any) { this.pushError.set(e?.message ?? 'Could not enable notifications'); }
  }

  logout() {
    this.rt.stop();
    this.auth.logout();
    this.router.navigateByUrl('/login');
  }
}
