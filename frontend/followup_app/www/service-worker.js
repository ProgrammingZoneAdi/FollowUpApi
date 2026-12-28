const CACHE_NAME = "followup-shell-v74";
// Push contains only a short-lived opaque receipt. Resolve current eligibility
// immediately before display; never display stale cached student information.
self.addEventListener("push", event => {
  event.waitUntil((async () => {
    try {
      const payload = event.data?.json();
      const url = new URL(payload.resolveUrl);
      if (url.protocol !== "https:" || url.pathname !== "/api/reminders/push/resolve" || !payload.receipt) return;
      const resolve = displayed => fetch(url.href, { method: "POST", headers: { "Content-Type": "application/json" }, credentials: "omit", cache: "no-store", body: JSON.stringify({ receipt: payload.receipt, displayed }) });
      const response = await resolve(false);
      if (!response.ok || response.status === 204) return;
      const current = await response.json();
      await self.registration.showNotification(current.title, { body: current.body, tag: current.tag, renotify: false, icon: "./assets/icons/app-icon.svg", data: { route: "#/notifications" } });
      await resolve(true);
    } catch { /* Network failures never create a false delivery acknowledgement. In-app tasks remain. */ }
  })());
});
self.addEventListener("notificationclick", event => {
  event.notification.close();
  event.waitUntil((async () => {
    const url = new URL("./", self.registration.scope); url.hash = "/notifications";
    const windows = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
    const client = windows.find(c => new URL(c.url).origin === url.origin);
    if (client) { await client.navigate(url.href); await client.focus(); }
    else await self.clients.openWindow(url.href);
  })());
});
const APP_SHELL = [
  "./",
  "./index.html",
  "./manifest.webmanifest",
  "./assets/icons/app-icon.svg",
  "./assets/fonts/files/inter-latin-wght-normal-B-_oQOMI.woff2",
  "./assets/css/tokens.css",
  "./assets/css/app.css",
  "./assets/icons/campus.svg",
  "./assets/css/today.css",
  "./assets/css/enquiries.css",
  "./assets/css/reports.css",
  "./vendor/jquery/jquery.min.js",
  "./assets/js/config.js",
  "./assets/js/core/dates.js",
  "./assets/js/core/html.js",
  "./assets/js/core/storage.js",
  "./assets/js/core/api-client.js",
  "./assets/js/core/operation-recovery.js",
  "./assets/js/core/router.js",
  "./assets/js/core/drafts.js",
  "./assets/js/components/toast.js",
  "./assets/js/components/ui.js",
  "./assets/js/components/choices.js",
  "./assets/js/components/app-shell.js",
  "./assets/js/features/auth/auth.service.js",
  "./assets/js/features/auth/auth.view.js",
  "./assets/js/features/auth/recovery.view.js",
  "./assets/js/features/auth/onboard.view.js",
  "./assets/js/features/auth/profile.view.js",
  "./assets/js/features/auth/profile-editor.js",
  "./assets/js/features/auth/change-password.js",
  "./assets/js/features/company/company-details.js",
  "./assets/js/features/company/company-editor.js",
  "./assets/js/features/dashboard/dashboard.view.js",
  "./assets/js/features/dashboard/outcomes.js",
  "./assets/js/features/leads/automations.js",
  "./assets/js/features/company/setup.js",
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
  "./assets/js/features/leads/applicants.js",
  "./assets/js/features/leads/data-transfer.js",
  "./assets/js/features/leads/workspace.js",
  "./assets/js/features/leads/education.js",
  "./assets/js/features/leads/notifications.js",
  "./assets/js/features/leads/capture.js",
  "./assets/js/features/leads/finance.js",
  "./assets/js/features/leads/whatsapp.js",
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
  event.waitUntil(caches.open(CACHE_NAME).then((cache) => cache.addAll(APP_SHELL.map(path => new Request(path,{cache:"reload"})))));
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
    fetch(event.request, { cache: "no-cache" })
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
