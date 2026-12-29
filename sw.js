/* پل — service worker
   Caches the complete app shell so the app opens and transfers with no internet connection.
   It never proxies file transfers: those go directly between devices over WebRTC data channels. */

const VERSION = 'pul-shell-v7';
const SHARE_INBOX = 'pul-share-inbox';

const APP_SHELL = [
  '/index.html',
  '/styles.css',
  '/app.js',
  '/manifest.webmanifest',
  '/vendor/qrcode.js',
  '/vendor/jsQR.js',
  '/vendor/fonts/vazirmatn-arabic.woff2',
  '/vendor/fonts/vazirmatn-latin.woff2',
  '/icons/icon.svg',
  '/icons/icon-192.png',
  '/icons/icon-512.png',
  '/icons/icon-maskable-512.png',
];

self.addEventListener('install', (event) => {
  event.waitUntil(
    caches.open(VERSION)
      // Bypass the HTTP cache so a new service worker never fills the new cache with old files.
      .then((cache) => cache.addAll(APP_SHELL.map((url) => new Request(url, { cache: 'reload' }))))
      .then(() => self.skipWaiting())
  );
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches.keys()
      .then((keys) => Promise.all(
        keys
          .filter((key) => key !== VERSION && key !== SHARE_INBOX)
          .map((key) => caches.delete(key))
      ))
      .then(() => self.clients.claim())
  );
});

async function handleShareTarget(request) {
  const fallback = new URL('/?shared=0', self.location.origin).href;
  try {
    const form = await request.formData();
    const files = form.getAll('files').filter((file) => file && typeof file === 'object' && typeof file.arrayBuffer === 'function' && typeof file.name === 'string');
    if (!files.length) return Response.redirect(fallback, 303);

    const cache = await caches.open(SHARE_INBOX);
    const entries = [];
    for (let i = 0; i < files.length; i += 1) {
      const file = files[i];
      const token = `${Date.now()}-${i}-${Math.random().toString(36).slice(2, 9)}`;
      const key = `/__share__/${token}`;
      await cache.put(key, new Response(file, {
        headers: {
          'Content-Type': file.type || 'application/octet-stream',
          'X-File-Name': encodeURIComponent(file.name || `file-${i + 1}`),
        },
      }));
      entries.push({
        key,
        name: file.name || `file-${i + 1}`,
        type: file.type || 'application/octet-stream',
        lastModified: file.lastModified || Date.now(),
      });
    }
    await cache.put('/__share__/index', new Response(JSON.stringify(entries), {
      headers: { 'Content-Type': 'application/json' },
    }));
    return Response.redirect(new URL('/?shared=1', self.location.origin).href, 303);
  } catch (err) {
    return Response.redirect(fallback, 303);
  }
}

self.addEventListener('fetch', (event) => {
  const request = event.request;
  const url = new URL(request.url);

  if (url.origin !== self.location.origin) return;

  if (request.method === 'POST' && url.pathname === '/share-target') {
    event.respondWith(handleShareTarget(request));
    return;
  }

  if (request.method !== 'GET') return;

  // The app is a single page: every navigation gets the cached shell, even for /?action=host or /?c=...
  if (request.mode === 'navigate') {
    event.respondWith(
      caches.match('/index.html').then((cached) => cached || fetch(request)).catch(() => caches.match('/index.html'))
    );
    return;
  }

  event.respondWith(
    caches.match(request, { ignoreSearch: true }).then((cached) => {
      if (cached) return cached;
      return fetch(request).then((response) => {
        if (response && response.ok) {
          const copy = response.clone();
          caches.open(VERSION).then((cache) => cache.put(request, copy)).catch(() => {});
        }
        return response;
      }).catch(() => {
        if (request.destination === 'document') return caches.match('/index.html');
        return Response.error();
      });
    })
  );
});
