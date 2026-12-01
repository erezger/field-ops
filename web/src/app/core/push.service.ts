import { Injectable, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { API } from './auth.service';

/**
 * Web Push for when the browser is closed.
 *   1. register /push-sw.js (service worker)
 *   2. ask for notification permission (once - the browser remembers the answer)
 *   3. subscribe with the server's VAPID public key
 *   4. POST the subscription to /api/push/subscribe (stored per user in SQL Server)
 *
 * The permission and the push subscription live in the BROWSER, so they survive a page refresh. init() runs at every
 * start-up of a signed-in session: if permission was already granted it silently (re)registers the subscription
 * with the server for the CURRENT user, so the state is restored after a refresh and a different user signing in
 * on the same browser gets the notifications instead of the previous one. On logout the binding is removed.
 * While a window is open and visible the service worker stays silent: SignalR already updated the UI.
 */
@Injectable({ providedIn: 'root' })
export class PushService {
  private http = inject(HttpClient);
  state = signal<'unsupported' | 'off' | 'on' | 'denied'>(this.initial());

  private initial() {
    if (!('serviceWorker' in navigator) || !('PushManager' in window) || !('Notification' in window)) return 'unsupported';
    return Notification.permission === 'denied' ? 'denied' : 'off';
  }

  /** Restores the state after a refresh / new login. Never prompts the user. */
  async init(): Promise<void> {
    if (this.state() === 'unsupported') return;
    if (Notification.permission === 'denied') { this.state.set('denied'); return; }
    if (Notification.permission !== 'granted') { this.state.set('off'); return; }
    try { await this.subscribeAndRegister(); }
    catch (e) { console.warn('Push could not be restored', e); this.state.set('off'); }
  }

  /** User pressed "Enable notifications". */
  async enable(): Promise<void> {
    if (this.state() === 'unsupported') throw new Error('Push is not supported in this browser');
    const permission = await Notification.requestPermission();
    if (permission !== 'granted') { this.state.set('denied'); return; }
    await this.subscribeAndRegister();
  }

  /** Called on logout: the next user of this browser must not inherit this user's notifications. */
  async unregister(): Promise<void> {
    if (this.state() !== 'on') return;
    try {
      const reg = await navigator.serviceWorker.getRegistration('/push-sw.js');
      const sub = await reg?.pushManager.getSubscription();
      if (sub) await firstValueFrom(this.http.post(`${API}/api/push/unsubscribe`, { endpoint: sub.endpoint }));
    } catch { /* best effort */ }
    this.state.set('off');
  }

  private async subscribeAndRegister(): Promise<void> {
    const reg = await navigator.serviceWorker.register('/push-sw.js');
    await navigator.serviceWorker.ready;
    const { publicKey } = await firstValueFrom(this.http.get<{ publicKey: string }>(`${API}/api/push/public-key`));
    const key = this.toKey(publicKey);

    let sub = await reg.pushManager.getSubscription();
    if (!sub) {
      sub = await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: key });
    }
    const json = sub.toJSON();
    await firstValueFrom(this.http.post(`${API}/api/push/subscribe`,
      { endpoint: json.endpoint, p256dh: json.keys!['p256dh'], auth: json.keys!['auth'] }));
    this.state.set('on');
  }

  private toKey(b64url: string): Uint8Array<ArrayBuffer> {
    const pad = '='.repeat((4 - (b64url.length % 4)) % 4);
    const raw = atob((b64url + pad).replace(/-/g, '+').replace(/_/g, '/'));
    const out = new Uint8Array(new ArrayBuffer(raw.length));
    for (let i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
    return out;
  }
}
