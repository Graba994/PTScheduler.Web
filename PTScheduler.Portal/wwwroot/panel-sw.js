// Service worker panelu admina (zakres /panel). Niczego z panelu nie trzyma w pamięci —
// dane zawsze idą z serwera. Gdy nie ma sieci, pokazuje prostą stronę offline.
const CACHE = 'hantly-panel-v1';
const OFFLINE = '/panel-offline.html';

self.addEventListener('install', e => {
  e.waitUntil(caches.open(CACHE).then(c => c.addAll([OFFLINE, '/brand/panel-favicon.svg'])).then(() => self.skipWaiting()));
});

self.addEventListener('activate', e => {
  e.waitUntil(caches.keys()
    .then(keys => Promise.all(keys.filter(k => k.startsWith('hantly-panel-') && k !== CACHE).map(k => caches.delete(k))))
    .then(() => self.clients.claim()));
});

self.addEventListener('fetch', e => {
  if (e.request.mode !== 'navigate') return;
  e.respondWith(fetch(e.request).catch(() => caches.match(OFFLINE)));
});
