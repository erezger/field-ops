import { Component, effect, inject, signal, untracked } from '@angular/core';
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
        <span class="who">{{ u.displayName }} ({{ u.role }}) · {{ rt.connected() ? 'live' : 'reconnecting…' }}</span>
        @if (push.state() === 'off') { <button (click)="enablePush()">🔔 Enable notifications</button> }
        @if (push.state() === 'on') { <span class="ok" title="This browser will get notifications even when it is closed">🔔 notifications on</span> }
        @if (push.state() === 'denied') { <span class="bad" title="Allow notifications for this site in the browser settings">🔕 notifications blocked</span> }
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

  constructor() {
    // Whenever a user is signed in (also after a page refresh), restore this browser's push subscription for that user.
    effect(() => { if (this.auth.user()) untracked(() => this.push.init()); });
  }

  async enablePush() {
    try { await this.push.enable(); this.pushError.set(''); }
    catch (e: any) { this.pushError.set(e?.message ?? 'Could not enable notifications'); }
  }

  async logout() {
    this.rt.stop();
    await this.push.unregister();   // needs the token, so before logging out
    this.auth.logout();
    this.router.navigateByUrl('/login');
  }
}
