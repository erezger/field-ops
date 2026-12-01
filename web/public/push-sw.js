// Service worker for Web Push (works while the browser window is closed).
self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', e => e.waitUntil(self.clients.claim()));

self.addEventListener('push', event => {
  const data = event.data ? event.data.json() : { title: 'FieldOps', body: '', url: '/' };
  event.waitUntil((async () => {
    // If the user is looking at the app, SignalR already updated the screen: do not show a duplicate.
    const windows = await clients.matchAll({ type: 'window', includeUncontrolled: true });
    if (windows.some(w => w.visibilityState === 'visible')) return;
    await self.registration.showNotification(data.title, {
      body: data.body, data: { url: data.url }, tag: data.url   // same event => one notification
    });
  })());
});

// Clicking the notification opens (or focuses) the relevant screen directly.
self.addEventListener('notificationclick', event => {
  event.notification.close();
  const url = new URL(event.notification.data?.url ?? '/', self.location.origin).href;
  event.waitUntil(clients.matchAll({ type: 'window', includeUncontrolled: true }).then(list => {
    for (const c of list) { if ('focus' in c) { c.navigate(url); return c.focus(); } }
    return clients.openWindow(url);
  }));
});
