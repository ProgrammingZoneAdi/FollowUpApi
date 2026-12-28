# Functionality repairs F01–F11

Updated 2026-12-13. This is local implementation evidence, **not production clearance**. No production database migration, deployment, commit, push, paid transaction or real-recipient provider send was performed.

## Batch status

| Batch | Implemented | Verification recorded | Live verified |
| --- | --- | --- | --- |
| F01 | Shared login normalization, generated unique identity columns, membership uniqueness, deterministic collision preflight, controlled race responses | PostgreSQL onboarding/invitation races and normalized identity checks in Repairs | No production collision audit/migration |
| F02 | Server-owned exact pending payload/key/version, authoritative reconciliation, finance/message recovery UI | Dropped-response receipt/message replay, subsequent genuine receipt, tenant denial; browser-independent client reload fixture | No production use |
| F03 | Canonical admission identity follows audited merge; original identity retained; versioned repair endpoint | Pending admission plus token merge/confirmation and unchanged totals; integrated journey | No historical production repair |
| F04 | Shared booking/reschedule/handover group conflict and capacity policy | Policy checks and Feature14 compatible transfer/conflict/concurrent handover checks | No live staff handover |
| F05 | Create-link contract accepts missing initial order association; later authenticated reconciliation | Feature10 lifecycle fixtures including partials, refunds, duplicate events and unknown create | Razorpay sandbox pending |
| F06 | Leased managed freshness, bounded retry, recoverable waiting, permanent exclusions retained | Feature11 stale refresh/transient/revoked credentials and unknown acceptance; Feature12 stop rules | Official WhatsApp refresh/delivery pending |
| F07 | Explicit Utility WhatsApp permission, evidence and capture/conversation/acknowledgement bridge | Feature09 40 checks; corrected phone cannot inherit consent, replay/shared withdrawal/tenant cases | Public HTTPS and authorized recipient pending |
| F08 | Validated body/URL/document components, domain rendering, immutable rendered message snapshot and dispatch revalidation | Template mapping/invalid component checks; Feature12 23 workflow checks; fee-mode domain fixture added | Approved provider template/send pending |
| F09 | Immutable merchant/mode, retained test credentials, gated live configuration, separate balances | Feature10 47 checks, Feature13 41 checks; signed mode routing and immutable database mode | Live activation deliberately gated |
| F10 | Shared draft lifecycle, current membership refresh, guarded navigation and inbox health sequencing | npm draft/recovery/role fixtures; real browser login, Stay, Save draft, Back, recovery and Discard | Full interaction matrix still pending |
| F11 | Strict release origins, explicit nondeployable validation mode, matching web/Android/iOS assets, portable PostgreSQL tools, actual hosted workers | Release/build/cache checks; isolated dump/restore and HTTP journey; partial responsive browser review | NOT release-cleared |

## Main changed paths

- Identity: `Common/LoginIdentity.cs`, `DataContext/AppDbContext.cs`, `Domain/Managers/{Company,Auth,User,AccountRecovery}Manager.cs`.
- Recovery: `Common/OperationRecovery.cs`, `DataContext/Entities/PendingOperation.cs`, finance endpoints, frontend `core/operation-recovery.js`, `features/leads/{finance,whatsapp}.js`.
- Merge/scheduling: `Domain/Managers/ApplicantManager.cs`, `Features/Leads/ApplicantEndpoints.cs`, `Features/Education/{EducationManager,DemoSchedulePolicy}.cs`, `Features/Institute/InstituteManager.cs`.
- Finance: `Features/Finance/{RazorpayAdapter,PaymentProcessor,FinanceManager,FinanceModel}.cs`; reporting and reminder consumers now use immutable mode rather than display labels.
- Messaging: `Features/WhatsApp/{WhatsAppFreshness,TemplateComponents,WhatsAppProcessor,WhatsAppManager,CloudAdapter}.cs`, `Features/Automations/{AutomationContent,AutomationManager}.cs`, `Features/Capture/{CaptureManager,CaptureConsentBridge,CaptureContracts}.cs`.
- Frontend: `core/{drafts,router,storage}.js`, shared shell, setup, enquiry editor/detail/list, capture/automation/finance/inbox modules; indexed scripts and service worker updated.
- Packaging: `scripts/{release-origin,check-release,verify-native-assets,build-web}.mjs`, runtime config and package scripts.
- Regression fixtures: `tests/Repairs`, `tests/Feature09` through `tests/Feature15`, frontend check scripts.

## Additive migrations and recovery boundaries

New migrations, in order:

1. `20261213092329_AccountIdentityConstraints`: normalized login identifiers and membership-pair constraints. Migration aborts with deterministic conflicting row IDs instead of merging accounts. Deleted account identities remain reserved. Student shared contacts are unaffected.
2. `20261213095016_DurableOperationRecovery`: pending operation identity, exact request payload and result.
3. `20261213095510_AdmissionOriginalIdentity`: original applicant snapshot alongside current canonical identity.
4. `20261213100959_WhatsAppManagedRefresh`: refresh lease/retry state.
5. `20261213101533_CaptureWhatsAppConsent`: explicit channel consent evidence and outcome.
6. `20261213102025_BoundAutomationContent`: template bindings and rendered component snapshot.
7. `20261213102820_ImmutableFinanceModes`: merchant/mode fields, backfill and immutable ownership triggers.

All were applied only to disposable synthetic databases. Before a production migration, take a verified backup, review generated SQL and resolve identity collisions explicitly with the institute owner. Never delete a conflicting membership or merge passwords automatically. Existing evidence labelled Razorpay test is backfilled as test; existing manual history remains manual. Audit unusual legacy evidence before deployment.

For an already inconsistent admission use the authorized, reason-required versioned `POST /api/companies/{companyId}/admissions/{admissionId}/repair-identity` endpoint after review. It preserves the original identity and only follows a valid same-tenant merge chain. Do not directly rewrite receipt rows.

Prefer restored backup plus matching application version for rollback. Blind migration Down is unsafe once new operations/modes exist; the older unique keys may no longer represent all retained data. Retained QA databases and backup artifacts are evidence only, not release contents.

## Configuration without secrets

- Production API origin must be a real HTTPS origin without credentials, path/query, loopback/private address, `.invalid`, `.test` or placeholder names. `FOLLOWUP_BUILD_VALIDATION=1` permits explicit nondeployable validation artifacts only. Browser runtime rejects these artifacts for deployment. No domain has been supplied yet.
- Keep `Payments:Merchants:{tenant}:Modes:test` and `:live` server-side. Each mode uses its own KeyId, KeySecret, WebhookSecret and AccountId. Root Mode selects new operations. Live activation additionally requires `LiveEnabled`, `SandboxVerified`, `LiveWebhookVerified`, and `VerificationReference`. Verification flags are operator gates, not evidence produced by this implementation. Never remove old test credentials while old events need reconciliation.
- WhatsApp credentials stay server-side and encrypted through existing data protection. Templates must actually be approved with matching name/language/purpose. Dynamic positional body fields, selected URL button and optional document header are supported; unsupported template shapes are rejected, not guessed. Public-form permission is Utility only, never marketing permission.
- Managed refresh transient failures enter timed waiting; revoked credentials require operator intervention. Unknown provider acceptance still requires reconciliation, never blind resend.
- `FOLLOWUP_PG_BIN` may point to the directory containing compatible `pg_dump`, `pg_restore` and `psql`; otherwise checked PATH discovery is used. This host used PostgreSQL 18. Use client utilities compatible with the server and repeat restore verification on the actual deployment platform.
- Existing HTTPS/CORS, data-protection certificate/keyring, JWT, recovery delivery, public URLs and worker setup requirements still apply; see the release/operator runbooks. No secret values belong in browser bundles.

## Checks actually executed in this repair work

Commands run from repository root unless noted:

```powershell
dotnet build -c Release --no-restore
dotnet run --project tests/Repairs --no-restore
dotnet run --project tests/Feature09 --no-restore
dotnet run --project tests/Feature10 --no-restore
dotnet run --project tests/Feature11 --no-restore
dotnet run --project tests/Feature12 --no-restore
dotnet run --project tests/Feature13 --no-restore
dotnet run --project tests/Feature14 --no-restore
$env:FOLLOWUP_PG_BIN='C:/Program Files/PostgreSQL/18/bin'
dotnet run --project tests/Feature15 --no-restore -- --serve
```

Recorded scoped results: Feature09 40, Feature10 47, Feature11 36, Feature12 23, Feature13 41, Feature14 33 checks passed. These are assertions, not independent end-to-end journeys. Feature12 emits an unused fake-transport field warning; no provider calls occurred. Earlier reports in other documents remain historical rather than evidence of a fresh rerun.

Feature15 executed migrations twice, actual capture/assignment, outcome, booking/rescheduling, manual token lost-response replay, applicant merge, confirmation and reporting; INR 1,000 against INR 20,000 left INR 19,000. Every restored public table fingerprint and migration history reconciled. Actual API cold start/readiness, actual hosted reminder signal processing, CORS allow/deny, malformed JSON, tenant denial and JWT revocation passed. This is service/HTTP integration evidence, not a claim that every step was entered through browser controls.

From `frontend/followup_app`:

```powershell
npm test
npm run test:release
$env:FOLLOWUP_API_URL='https://api.release-validation.invalid'
$env:FOLLOWUP_BUILD_VALIDATION='1'
npm run build:web
npx cap copy
npm run verify:native
```

Frontend checks cover 55 scripts, cache/API bypass, config, contrast, recovery, draft isolation/expiry and active role refresh. Native verification compares SHA256 for 65 indexed assets and the manifest in both platforms; asset copying is not native execution. Restore used the existing NuGet cache with audit disabled; this is not a fresh dependency security-audit result.

## Browser evidence and limitations

Latest dedicated `tests/Repairs` run: **21 checks passed**, including database-backed test/live automation amount and payment-link selection. This supplements the scoped results above.

Final standard Release output encountered a DLL lock held by the isolated API process. Verification was repeated with an explicit project and separate output: `dotnet build FollowUpApi.csproj -c Release --no-restore -o artifacts/repair-build`. `git diff --check` passed (line-ending conversion warnings only). A solution-level output attempt emitted NETSDK1194 before the explicit project invocation; it is not counted as a warning-free build.

On the disposable Feature15 institute, the in-app browser successfully logged in and loaded real Today/enquiry/detail APIs. Editing a lead then using sidebar navigation opened the unsaved dialog. Stay preserved the editor; Save draft and leave followed by browser Back and Edit restored the exact unsaved text after fresh record load; Discard allowed navigation. No test edit was committed to a client database. Screenshots were displayed during the session for login and Today at 360, 390, 768, 1024 and 1440 px. The inspected Today states showed no horizontal overflow; mobile bottom navigation and empty queue state were visible. This is a partial visual sample, not a full screen/device matrix.

Still not verified: complete browser-entered journey including report drill-down, full delayed-health/error/permission matrix, all navigation/unload paths, 200% browser zoom, keyboard-open mobile forms, physical device PWA install/push, Android build/emulator/device and iOS Xcode/signing/device. No Android SDK was found in the usual local SDK location or ANDROID environment configuration; iOS requires an available macOS/Xcode target. Provider recovery mail, Razorpay sandbox, official WhatsApp allowlisted sends and real web push each require separate configured, authorized verification.

Additional local coverage to extend before release: all legacy identity collision fixture combinations, every historical admission repair/merge state, concurrent booking-versus-handover matrix and full dynamic demo/brochure/fee recipient matrix. Existing checks do not justify calling these matrices exhaustive.

## Release decision

The repaired code is **not release-cleared**. Purchase/configure the actual HTTPS domains, review migration/collision evidence, provide authorized test provider setup, finish the outstanding local/browser/device matrices, then run a clean release build without validation mode. Do not send the validation artifact or QA database/keyring/mail artifacts to clients. No broad offline writes or exactly-once external delivery are claimed.
