import { Injectable, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { API } from './auth.service';

/**
 * Web Push for when the browser is closed.
 *   1. register /push-sw.js (service worker)
 *   2. ask for notification permission
 *   3. subscribe with the server's VAPID public key
 *   4. POST the subscription to /api/push/subscribe (stored per user in SQL Server)
 * While a window is open and visible the service worker stays silent: SignalR already updated the UI.
 */
@Injectable({ providedIn: 'root' })
export class PushService {
  private http = inject(HttpClient);
  state = signal<'unsupported' | 'off' | 'on' | 'denied'>(this.initial());

  private initial() {
    if (!('serviceWorker' in navigator) || !('PushManager' in window)) return 'unsupported';
    return Notification.permission === 'denied' ? 'denied' : 'off';
  }

  async enable(): Promise<void> {
    if (this.state() === 'unsupported') throw new Error('Push is not supported in this browser');
    const permission = await Notification.requestPermission();
    if (permission !== 'granted') { this.state.set('denied'); return; }

    const reg = await navigator.serviceWorker.register('/push-sw.js');
    await navigator.serviceWorker.ready;
    const { publicKey } = await firstValueFrom(this.http.get<{ publicKey: string }>(`${API}/api/push/public-key`));
    const sub = (await reg.pushManager.getSubscription()) ??
      await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: this.toKey(publicKey) });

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
