# Feature 08 — Durable reminders, notifications and escalations

Implemented on 2026-12-06. Only Feature 08 is authorized; Features 09+ and live deployment remain outside this change.

## Feature checklist

| Checkpoint | Implemented | Tested locally | Live verified |
| --- | --- | --- | --- |
| Atomic source outbox, durable jobs, version checks and leases | Yes | PostgreSQL rollback, fresh-context restart recovery, competing claims and stale leases | No |
| Sales/demo due reminders, snooze, owner escalation, institute quiet hours | Yes | IST boundary, overdue escalation, snooze, cancelled demo, sales closure | No |
| Tenant/assignment/membership/session checks | Yes | Cross-tenant, role, removed membership, security-version revocation | No |
| Notification centre, read state, unread badge, preferences | Yes | HTTP query, real isolated browser read/validation/navigation, responsive screenshots | No |
| Encrypted web-push adapter, subscription setup and opt-out | Yes | Explicit test transport; opt-out and failure paths; service-worker unit tests | **No real provider/client delivery** |
| Unknown-send reconciliation and bounded rejection retries | Yes | Simulated acceptance/crash, late acknowledgement, three-attempt limit | No |
| Migration/backfill | Yes | Fresh DB, pre-Feature08 scheduled lead, preserved ID, repeat migration | **Not applied to application DB** |

## Implementation and behaviour

- Every EF SaveChanges path captures relevant Lead schedule/status/assignment/deletion and DemoBooking writes in ReminderSignals, atomically with the business transaction. Lead.ReminderVersion is a concurrency token. Existing Lead IDs, APIs, status strings and histories are retained.
- The worker expands the committed outbox into unique due/escalation jobs. PostgreSQL FOR UPDATE SKIP LOCKED claims and two-minute leases prevent competing workers from owning the same claim. Internal delivery retries stop after five claims. Worker cycles run every ten seconds, bounded to twenty items per cycle.
- The job itself is the durable in-app history. Delivery and push-attempt creation commit together. Source version, current state, live tenant membership, permissions and assignment are checked again. Read/snooze/preferences writes are versioned and audited.
- Institute timezone uses the existing Institutes configuration, not the device timezone. Defaults: Monday–Saturday, 09:00–18:00; demos thirty minutes before start; owner escalation twenty-four hours after the source due time. Quiet hours can delay both reminders and escalations. The enquiry deadline is never moved by snooze. Snooze accepts a future time within seven days; the form explicitly uses device-local time.
- Escalations go to active Owners, once per source version; they are not a repeating daily spam loop. Disabling escalation leaves queued work dormant for later re-evaluation. A source with no assignee has no counsellor due recipient, but can escalate to Owners.
- This worker consumes only Sales/Demo purposes. It neither sends nor cancels Payment jobs. They are not exposed in the Feature08 centre; payment scheduling remains Feature10.
- Notification centre is #/notifications, with paginated cards, actual unread count/badge, read/snooze controls, current delivery results, refresh/error states and manager-only preferences. Mobile navigation exposes it through More. No new CSS override layer or framework was introduced.

## Push delivery contract — no exactly-once claim

WebPush 1.0.13 provides encrypted VAPID web-push sending. Private VAPID keys stay server-side; subscription material and receipt tokens are encrypted using ASP.NET Data Protection.

State meanings:

- Pending/Retry: not yet accepted; a definitive HTTP 429 rejection can retry with exponential delay, at most three sends.
- Dispatching: durable intent/lease recorded before external I/O. Sending happens **outside** a database transaction.
- Accepted: provider accepted the request, not proof of display or reading.
- Unknown: worker died during dispatch or acceptance could not be determined. **No automatic resend.** A late browser acknowledgement can reconcile to Displayed.
- Displayed: browser reported showNotification completion, not proof a person read it.
- Failed/Gone/SetupRequired/Cancelled: visible result; in-app task remains available where still current. Gone disables the expired subscription.

The encrypted payload contains only an opaque two-hour receipt and resolve URL, not student/contact data. Before displaying a generic reminder, the service worker resolves the receipt against current schedule, source state, recipient, subscription and security version. Obsolete/expired receipts return no content. A snooze creates a new generation, invalidating old attempts. Tags suppress renotify for the same generation.

Web push offers no general provider-side acceptance lookup. Unknown outcomes remain unresolved without a browser receipt; do not reset their state to Pending. A user can explicitly snooze a still-current in-app reminder to create a *new* generation. Network failure while resolving suppresses app-authored display; tasks remain in the centre. Browsers may impose their own user-visible push behaviour. There is an unavoidable race between the final eligibility check and an external/browser action; already-displayed OS notifications cannot be recalled reliably. No exactly-once external delivery or guaranteed delivery time is claimed.

Enabling push affects subsequent reminder deliveries/generations; it does not blindly replay historical reminders. Denied/unsupported permission states keep in-app tasks visible. Permission is requested only from the explained Enable action. Native Capacitor push is not implemented by this web-push feature.

## Configuration required

Server configuration (environment variables shown; never place private values in frontend runtime-config.js):

    Reminders__WorkerEnabled=true
    Reminders__PublicApiBaseUrl=https://api.your-domain.example
    Reminders__KeyRingPath=<persistent protected directory outside the web root>
    Reminders__Push__Enabled=true
    Reminders__Push__Subject=mailto:your-support-address
    Reminders__Push__PublicKey=<VAPID public key>
    Reminders__Push__PrivateKey=<VAPID private key>

Generate a matching VAPID pair offline with the package's VapidHelper.GenerateVapidKeys(), then store it in the server secret store. No production keys were generated during this task. The public key is intentionally returned to authorized clients for subscription; the private key is never returned.

Push is disabled/unconfigured by default. In-app scheduling still works. Production push requires a persistent key-ring path and a public HTTPS API origin (no localhost/path/query). Preserve the same Data Protection application name and key ring across restarts/replicas. Restrict filesystem ACLs to the service identity, protect backups and configure an appropriate at-rest key protector for deployment. Loss of the key ring prevents decrypting existing subscriptions/receipts; do not delete it as routine cleanup.

Allow the actual frontend HTTPS origin in existing CORS configuration; receipt resolution is a POST from its service worker. Allow outbound HTTPS to explicitly trusted push services. Default exact hosts: fcm.googleapis.com, updates.push.services.mozilla.com, web.push.apple.com. Additional actual browser-provider hosts require explicit Reminders:Push:AllowedHosts configuration after review; do not use wildcards. Redirects, HTTP, IP-literal endpoints and arbitrary hosts are rejected.

Use an always-running process/service. Under IIS, review application initialization, preload/AlwaysRunning and idle/recycle behaviour with the hosting setup; persistence prevents loss while stopped, but cannot send while no worker is running. Confirm the configured key directory survives deployment/recycle. Worker status/errors are exposed in notification setup without secret details.

## Database migration and recovery boundary

20261206035445_DurableReminders adds Lead.ReminderVersion and six tenant-owned tables: ReminderSignals, ReminderJobs, ReminderSettings, BrowserPushSubscriptions, ReminderPushAttempts, ReminderAudits. Unique indexes enforce source-version job identities and subscription/generation attempt identities. Existing scheduled open leads and booked demos are seeded as outbox signals using their original IDs; no fabricated sent history is created.

**Only new isolated local PostgreSQL QA databases were migrated. Application/production DB was not changed.** Before rollout: review generated migration SQL and prerequisites, back up the intended database and key ring, verify restore, confirm target environment, then apply the migration and deploy API/frontend together. New binaries require the migration. Keep worker disabled during a controlled rollout if needed, then enable after validating schema/configuration.

Prefer rollback to previous binaries while retaining additive schema. Migration Down destroys reminders/audits/subscriptions; it must not be run after use without a reviewed export/restore plan. Do not delete idempotency/source receipts while retries are possible. Provider sends cannot be rolled back. Payment-purpose data must remain untouched.

## Actual checks run

- Release build succeeded. EF reports no pending model changes.
- Feature08 final isolated PostgreSQL run: **35 checks passed**. Covers old-data migration/id preservation/repeat migration, atomic rollback, fresh-context durable recovery, simultaneous job and push claims, lease reclamation/stale lease, duplicate delivery, acceptance versus display, unknown crash recovery without resend, late receipt reconciliation, snooze generation/deadline separation, role/tenant access, reschedule/cancel, removed staff, payment preservation, owner escalation, opt-out, bounded retry and security-version revocation.
- Isolated HTTP notification-list projection check passed during the QA host runs.
- Feature06 regression: **40 checks passed**. Feature07 regression: **28 checks passed**.
- npm test: module/asset checks (47 scripts), cache isolation, Feature01 configuration/validation, Feature02 UI/contrast/context, and four new service-worker push checks passed.
- Browser: notification cards/data, real unread badge, mark-read count change, past-snooze validation with input retained, More navigation and Escape focus return verified against an isolated test host. Desktop/mobile screenshots inspected at 1440, 1024, 768, 390 and 360px; inspected narrow widths had no horizontal document overflow. Long student name wrapped. Setup-disabled/test-transport state remained explicit.
- 200% browser zoom was attempted via shortcut, but the in-app browser did not change viewport/DPR: **not verified**. Real permission-denied browser setting, actual OS notification delivery, physical Android/iOS clients and a full deployed-process restart remain unverified. Restart/recovery tests use fresh database contexts and simulated crashed leases, not a live provider or OS reboot.
- Initial QA runner hit an EF relational assembly-version mismatch; explicit matching test dependency fixed it. Badge timer exposed an absent browser timer in the static harness; logout/no-session handling fixed and suites rerun. These failures were not counted as passing runs.
- Initial restore vulnerability lookup returned NU1900. Subsequent restore used NuGetAudit=false to use available packages; **dependency vulnerability audit has not passed**.
- git diff --check passed after correcting one introduced whitespace line. No commit, push or deployment performed.

Retained synthetic databases include followup_feature08_qa_20261206040204 (failed dependency run), 20261206040510, 20261206041054, 20261206041502 and final 20261206043855 (same prefix); regression databases followup_feature06_qa_20261206041407 and followup_feature07_qa_20261206041235. They are not customer databases. QA hosts were stopped after verification.

Screenshots:

- C:/Users/hacki/Documents/Codex/2026-07-17/h/feature08-desktop.jpg
- C:/Users/hacki/Documents/Codex/2026-07-17/h/feature08-mobile.jpg

## Changed files

- DataContext/Entities/Reminders.cs; Lead.cs; AppDbContext.cs.
- Features/Reminders/ReminderCapture.cs, ReminderRules.cs, ReminderEngine.cs, PushTransport.cs, ReminderManager.cs, ReminderEndpoints.cs.
- Program.cs; Common/RuntimeConfiguration.cs; Common/AccountSecurityRegistration.cs; FollowUpApi.csproj (WebPush only).
- DurableReminders migration/designer and AppDbContextModelSnapshot.
- frontend/followup_app/www/assets/js/features/leads/notifications.js; education.js wording; app.js; components/app-shell.js and ui.js; index.html; service-worker.js.
- frontend/followup_app/scripts/check-reminders.mjs; package.json.
- tests/Feature08; docs/IMPLEMENTATION_SCOPE.md; this report.

Primary references reviewed for the new dependency/protocol: https://github.com/web-push-libs/web-push-csharp , https://www.nuget.org/packages/WebPush/1.0.13 , https://developer.mozilla.org/en-US/docs/Web/API/PushManager/subscribe .
