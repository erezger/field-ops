// Service worker skeleton for Web Push (works while the browser window is closed).
self.addEventListener('push', event => {
  const data = event.data ? event.data.json() : { title: 'FieldOps', body: '', url: '/' };
  event.waitUntil(self.registration.showNotification(data.title, { body: data.body, data: { url: data.url } }));
});

// Clicking the notification opens (or focuses) the relevant screen directly.
self.addEventListener('notificationclick', event => {
  event.notification.close();
  const url = event.notification.data?.url ?? '/';
  event.waitUntil(clients.matchAll({ type: 'window', includeUncontrolled: true }).then(list => {
    for (const c of list) { if ('focus' in c) { c.navigate(url); return c.focus(); } }
    return clients.openWindow(url);
  }));
});
