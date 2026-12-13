const cacheName = `@@APP_SLUG@@-shell-@@PUBLISHED_VERSION_JSON@@`;
const cachePrefix = `@@APP_SLUG@@-shell-`;
const publicRuntimeFiles = new Set(['/runtime-config.json', '/application.json']);

self.addEventListener('install', event => {
  event.waitUntil(caches.open(cacheName).then(cache => cache.add('/')).then(() => self.skipWaiting()));
});

self.addEventListener('activate', event => {
  event.waitUntil(caches.keys().then(keys => Promise.all(keys
    .filter(key => key.startsWith(cachePrefix) && key !== cacheName)
    .map(key => caches.delete(key)))).then(() => self.clients.claim()));
});

self.addEventListener('fetch', event => {
  const request = event.request;
  const url = new URL(request.url);
  if (request.method !== 'GET' || url.origin !== self.location.origin ||
      url.pathname.startsWith('/api/') || url.pathname.startsWith('/auth/')) return;

  if (request.mode === 'navigate') {
    event.respondWith(fetch(request).catch(async () => (await caches.match('/')) || Response.error()));
    return;
  }

  const isStaticBundle = /^\/(?:main|chunk|polyfills|styles)-[^/]+\.(?:js|css)$/.test(url.pathname);
  const isTemplateFont = /^\/media\/[^/]+\.(?:woff2?|ttf)$/.test(url.pathname);
  const cacheable = publicRuntimeFiles.has(url.pathname) || isStaticBundle || isTemplateFont || url.pathname === '/app-icon.svg';
  if (!cacheable) return;
  event.respondWith(caches.match(request).then(cached => cached || fetch(request).then(response => {
    if (response.ok && response.type === 'basic' && !/no-store|private/i.test(response.headers.get('cache-control') || '')) {
      const copy = response.clone();
      void caches.open(cacheName).then(cache => cache.put(request, copy));
    }
    return response;
  })));
});
