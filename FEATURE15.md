# Feature 15 — release readiness evidence

## Follow-up review, 2026-12-13

Current consolidated states: `docs/FEATURE_CHECKLIST.md`. The historical results below remain dated evidence. The review added a real Payments workspace and five finance regression checks (Feature10: 41 passed), and an optional real-auth isolated browser host. Login, Today empty state, payment list and fee details were exercised in native Chrome. Full responsive/offline/device coverage is still pending.

Capacitor CLI is now 8.7.1; runtime Android/Core/iOS remain 8.5.1. The current full npm audit has **2 moderate development findings (glob/minimatch), 0 high, 0 critical**, superseding the older six-finding result below. Frontend tests, 63-asset placeholder web build and Android asset sync passed again. No new migration or production deployment was performed.

Date: 2026-12-12. Status: **partially verified; NOT cleared for production or mobile distribution**.
User confirmed that no domain has been purchased. No deployment, commit, push or production migration was performed.

## Implemented

- [x] Public liveness and generic database/migration readiness endpoints; authenticated tenant Owner/Admin operations view with worker heartbeat and pending/failed/unknown counts.
- [x] Explicit production hosts/CORS/HTTPS, trusted forwarded-header configuration, persistent encrypted Data Protection key configuration, structured generic errors and no-store API responses.
- [x] JSON console logging as a single sink. Fixed a real startup failure caused by the default Windows EventLog sink needing machine-level access.
- [x] Worker cycle instrumentation and explicit WhatsApp/automation worker disable switches for isolated operations.
- [x] Clean web build, restricted production API CSP, forbidden demo/secret markers and SHA256 release manifest; native assets synced from current dist.
- [x] Honest offline banner: cached shell only, no offline write/sync promise. Service worker cache version updated.
- [x] Publish excludes frontend/test mail/tests/artifacts/development settings/example settings/NuGet configuration.
- [x] Capacitor packages pinned to 8.5.1 to address GHSA-rvm3-566m-v7fv; compatible dependency audit fixes applied without force or major framework changes.
- [x] Isolated release journey and dump/restore fixture, plus real-entry-point HTTP smoke checks; operator/build/rollback instructions in `docs/RELEASE_RUNBOOK.md`.

## Tested

- [x] Feature01: 23 rule/config checks.
- [x] Feature03: 48 recovery/session/permission/HTTP checks.
- [x] Feature04: 50 contact/migration/permission checks. Updated the historical-schema test fixture to insert historical columns directly rather than using the current EF model/hooks against old tables.
- [x] Feature05: 38 import/export/idempotency checks.
- [x] Feature06: 40 workspace/queue/timeline checks.
- [x] Feature07: 28 intake/demo/admission checks.
- [x] Feature08: 35 durable reminder/lease/restart checks, local test transport only.
- [x] Feature09: 32 capture/assignment/HTTP checks.
- [x] Feature10: 36 payment/signature/refund/idempotency checks, test adapter only.
- [x] Feature11: 31 WhatsApp tenant/shared-contact/consent/retry checks, test transport only.
- [x] Feature12: 23 automation eligibility/retry/quiet-hours checks, test transport only. Existing unused test-field compiler warning remains.
- [x] Feature13: 41 report/ledger/filter reconciliation checks.
- [x] Feature14: 32 onboarding/handover/switch isolation checks.
- [x] Total above: 457 assertions; not a claim of 457 browser or device tests.
- [x] `npm test`: 53 scripts checked plus cache, configuration, shared UI, reminders, finance and institute suites passed after dependency changes.
- [x] Release publish succeeded. Final package verified to exclude development settings, test mail and node_modules.
- [x] Production-shaped placeholder web build and Capacitor Android sync succeeded; all 63 copied asset SHA256 hashes match.
- [x] Runtime npm audit (`--omit=dev`) reports zero vulnerabilities. Full development dependency audit still reports 6 findings (5 moderate, 1 high); not cleared.
- [x] Exact-match scan found no configured long user-secret values in browser text assets; marker scan also passed. These are limited scans, not a full security audit.
- [x] Isolated journey: capture/replay → manually recorded connected outcome → demo/reschedule/attendance → pending commitment → idempotent manual token receipt → confirmed admission → reconciled owner report.
- [x] Real `pg_dump`/`pg_restore` to a fresh isolated database: every public table row reconciled by SHA256; migration history and pending durable signals preserved. Test fixture advances demo time explicitly; no production time/data manipulation.
- [x] Feature15: 26 checks passed, including actual entry-point startup, database readiness, real login, allowed/unknown CORS, malformed JSON, authenticated operations, foreign-tenant rejection and old JWT rejection after revocation. Combined backend total: 483 assertions. Readiness is retried after cold start; this is not a latency/load test.
- [x] Login inspected at 360/390/768/1024/1440 px with saved screenshots; observed no horizontal page overflow. Empty required-field submit focuses identity, and Tab reaches password with visible focus.
- [ ] Full authenticated browser journey, 200% zoom, long-content screens, keyboard-open physical mobile, installed PWA/offline/reconnect checks remain unverified in this checkpoint.

## Live verified / remaining gates

- [ ] Final domains, DNS, HTTPS certificate, IIS deployment and external CORS/login/webhook smoke tests. Placeholder `.invalid` build must NOT be deployed.
- [ ] Android APK/signing/emulator/physical device: build attempted but Android SDK location is missing. Asset sync is not a successful APK build.
- [ ] iOS signing/Xcode/physical device: not available/verified on this Windows host.
- [ ] Real Razorpay test-mode payment, official WhatsApp authorized recipient and supported-client web-push delivery: not executed; local adapters do not prove delivery.
- [ ] NuGet vulnerability query: blocked by TLS/security-package authentication failure reaching nuget.org; no clean audit claimed.
- [ ] Development dependency advisories: remaining tar/glob/minimatch/uuid/xcode/CLI tree needs reviewed remediation and revalidation; no forced upgrade performed.
- [ ] Production backup retention/offsite encryption, keyring/certificate recovery, provider reconciliation after restore, alert routing and RPO/RTO demonstration.
- [ ] Recovery delivery credentials/channel and a live test. Existing in-memory recovery queue is best effort across restart, unlike durable sales/payment jobs.

## Files / database / evidence

Feature15 changes: `Program.cs`, `Common/RuntimeConfiguration.cs`, new `Common/ReleaseOperations.cs`, worker managers/processors for reminders/payments/WhatsApp/automations, `FollowUpApi.csproj`, `tests/Feature15`, configuration fixture in `tests/Feature01`, historical fixture in `tests/Feature04`, frontend build script/package files/lockfile, index/app CSS/app JS/service worker, Capacitor-generated configuration, this note and operator/scope docs. Existing unrelated worktree changes were preserved.

No new migration in Feature15. Latest selected migration remains `20261211163536_InstituteSetupAndHandover`; migrations were exercised only in newly created QA databases. QA databases and dumps are retained for review, not silently deleted.

Screenshots: `C:/Users/hacki/Documents/Codex/2026-07-17/h/release-screenshots/login-{360,390,768,1024,1440}.jpg`.
Final restore/HTTP evidence: `artifacts/release-qa/followup_feature15_qa_20261212172202.dump`, database `followup_feature15_qa_20261212172202` and separate `followup_feature15_qa_20261212172202_restored`. These contain isolated synthetic data only and are ignored by git. The test API process was stopped in its finally block.

Security patch reference: https://github.com/advisories/GHSA-rvm3-566m-v7fv . Official advisory lists 8.5.1 as patched; rebuild/redistribute is still required for installed mobile clients.
