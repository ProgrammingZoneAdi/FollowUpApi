const CACHE_NAME = "followup-shell-v36";
const APP_SHELL = [
  "./",
  "./index.html",
  "./manifest.webmanifest",
  "./assets/icons/app-icon.svg",
  "./assets/css/tokens.css",
  "./assets/css/app.css",
  "./assets/css/polish.css",
  "./vendor/jquery/jquery.min.js",
  "./assets/js/config.js",
  "./assets/js/core/html.js",
  "./assets/js/core/storage.js",
  "./assets/js/core/api-client.js",
  "./assets/js/core/router.js",
  "./assets/js/components/toast.js",
  "./assets/js/components/app-shell.js",
  "./assets/js/features/auth/auth.service.js",
  "./assets/js/features/auth/auth.view.js",
  "./assets/js/features/auth/onboard.view.js",
  "./assets/js/features/auth/profile.view.js",
  "./assets/js/features/auth/profile-editor.js",
  "./assets/js/features/auth/change-password.js",
  "./assets/js/features/company/company-details.js",
  "./assets/js/features/company/company-editor.js",
  "./assets/js/features/dashboard/dashboard.view.js",
  "./assets/js/features/leads/leads.data.js",
  "./assets/js/features/leads/leads.view.js",
  "./assets/js/features/shared/feature-pages.js",
  "./assets/js/features/team/team.service.js",
  "./assets/js/features/team/team-list.js",
  "./assets/js/features/team/team.view.js",
  "./assets/js/features/courses/courses.service.js",
  "./assets/js/features/courses/courses.view.js",
  "./assets/js/features/courses/course-list.js",
  "./assets/js/features/courses/course-editor.js",
  "./assets/js/features/sources/sources.service.js",
  "./assets/js/features/sources/sources.view.js",
  "./assets/js/features/sources/source-list.js",
  "./assets/js/features/sources/source-editor.js",
  "./assets/js/features/leads/lead-create.js",
  "./assets/js/features/leads/lead-list.js",
  "./assets/js/features/leads/lead-details.js",
  "./assets/js/features/leads/lead-editor.js",
  "./assets/js/features/leads/lead-assignment.js",
  "./assets/js/features/leads/lead-status.js",
  "./assets/js/features/leads/lead-followup.js",
  "./assets/js/features/leads/followup-history.js",
  "./assets/js/features/leads/followup-agenda.js",
  "./assets/js/app.js"
];

self.addEventListener("install", (event) => {
  event.waitUntil(caches.open(CACHE_NAME).then((cache) => cache.addAll(APP_SHELL)));
  self.skipWaiting();
});

self.addEventListener("activate", (event) => {
  event.waitUntil(
    caches
      .keys()
      .then((keys) =>
        Promise.all(keys.filter((key) => key.startsWith("followup-shell-") && key !== CACHE_NAME).map((key) => caches.delete(key)))
      )
  );
  self.clients.claim();
});

self.addEventListener("fetch", (event) => {
  if (event.request.method !== "GET") return;

  const requestUrl = new URL(event.request.url);
  if (requestUrl.origin !== self.location.origin || requestUrl.pathname.startsWith("/api/")) return;
  const shellUrls = APP_SHELL.map(path => new URL(path, self.registration.scope).href);
  if (event.request.mode !== "navigate" && !shellUrls.includes(requestUrl.href)) return;

  event.respondWith(
    fetch(event.request)
      .then((response) => {
        if (response.ok && response.type !== "opaque") {
          const copy = response.clone();
          event.waitUntil(caches.open(CACHE_NAME).then(cache => cache.put(event.request, copy)).catch(() => {}));
        }
        return response;
      })
      .catch(async () => (await caches.match(event.request))
        || (event.request.mode === "navigate" ? await caches.match("./index.html") : null)
        || Response.error())
  );
});
