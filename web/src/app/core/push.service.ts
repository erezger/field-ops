import { Injectable } from '@angular/core';

/**
 * SKELETON - Web Push for users whose browser is closed.
 * Planned flow:
 *   1. register /push-sw.js (service worker, see public/push-sw.js)
 *   2. Notification.requestPermission()
 *   3. registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: <VAPID public key> })
 *   4. POST the subscription (endpoint, p256dh, auth) to /api/push/subscribe  -> stored per user in SQL Server
 * The server then sends VAPID-signed pushes (IPushNotifier) whenever the user has no live SignalR connection.
 */
@Injectable({ providedIn: 'root' })
export class PushService {
  async enable(): Promise<void> {
    throw new Error('Web Push is not implemented in this delivery (skeleton). See docs/ARCHITECTURE.md section 6.');
  }
}
