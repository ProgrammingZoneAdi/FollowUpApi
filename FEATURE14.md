# Feature 14 — Institute onboarding and staff handover

## Implemented

- Owner/admin `#/setup`: resumable, real-record-based required/completed/optional checklist; profile/timezone, staff, courses/intakes, import (including linked rows or explicit not-needed), source, reminders, optional WhatsApp/student payments, first real enquiry plus recorded follow-up.
- Persisted institute timezone is used by dashboard, agenda, workspace, education, reporting and reminder day/hour calculations. Existing UTC appointments are not shifted. Automation flows retain their own explicit timezone.
- Current active memberships endpoint and sidebar switcher. Switching revalidates membership, refreshes role, clears `followup.*` local/session context and reloads the document to discard old callbacks/module state.
- Team deactivation opens impact preview. One serializable transaction transfers all assigned enquiries (including closed financial context), booked demos, unread tasks; deactivates only the chosen membership; revokes its browser push subscriptions; records handover/assignment/demo/inbox audit events.
- No replacement: enquiries become unassigned for managers; booked demos/tasks go to the acting manager. Payment reminders are retained with a finance-permitted recipient. Obsolete sales/demo jobs are cancelled and current business changes produce new outbox signals. Shared WhatsApp threads return to manager triage, not automatic replacement access.
- Preview hash rejects changed work. Idempotency key prevents duplicate handover; mismatched retry is rejected. Owner/self deactivation is prohibited. Overlapping replacement demos block the whole transaction. Legacy direct deactivation responds with an actionable handover requirement; normal lead assignment shares the tenant lock and revalidates permissions.
- Plain-language health shows actual pending/failed/review counts and missing provider setup, explicitly without claiming heartbeat or live delivery. Manual pilot SaaS invoices are documented separately from student receipts.

## Database and configuration

Migration: `20261211163536_InstituteSetupAndHandover` adds Companies.TimeZone, SetupVersion, ImportNotNeeded, SetupEnquiryId, and StaffHandovers with a unique tenant/request key. Existing company setup version starts at 0, newly constructed companies at 1; clients use the returned version. No existing Lead IDs/history are replaced.

Main application database has **not** been migrated. Back up the intended database and review the pending migration chain before applying it. From the API project, after stopping/restarting the relevant development build as appropriate:

```powershell
dotnet ef migrations list
dotnet ef database update
```

Do not apply those commands blindly to production. The checkout includes earlier feature migrations too. Deploy the matching backend/frontend together; service-worker cache is v53. No new provider credentials are introduced. Existing WhatsApp/payment/push configuration remains optional for core onboarding.

Recovery: take a database backup before migration/handover rollout. Migration Down drops setup choices and handover audit data; do not run it against populated production without review/backup. A committed handover is not automatically reversible: audit records preserve evidence, but reactivation/reassignment needs an explicit authorized operation, not replaying the old request. Already delivered external notifications cannot be recalled.

## Tested (local, 2026-12-12)

- Release build: succeeded, zero warnings/errors on verified build. EF pending-model check: no differences.
- Feature14 console suite: **32 checks passed** in a newly created isolated PostgreSQL database. Covers real company onboarding and enquiry/outcome services, resumable setup, invalid/missing timezone, stale writes, tenant/role denial, foreign replacement, self protection, overlap rejection, stale preview, simultaneous handovers, audit/idempotency, enquiry/demo transfer, retained payment tasks, revoked push, inbox triage, other-company membership and unassigned fallback.
- Feature06: **40 checks passed** (daily queues, assigned access, outcomes, assignments/history).
- Feature08: **35 checks passed** (durability/restarts/leases, stale scheduling, payment preservation, revoked recipients, test transport). Historical migration fixture now uses old-schema SQL rather than today's expanded Company entity.
- Feature13: **41 checks passed** (ledger/report reconciliation, attribution, tenant permissions, IST boundaries).
- `npm test`: script/module/cache/accessibility/contrast checks plus Feature14 storage switching test. Switching test checks role refresh, context clearing, reload, revoked membership and changed-session rejection.
- Browser QA used a loopback-only test host with isolated fixtures, not production authentication/data. Inspected setup at 360, 390, 768, 1024 and 1440px; observed no horizontal document overflow. Verified invalid timezone error and retained input, Tab focus on checkbox, mobile menu and Escape dismissal. Screenshots were displayed in the work session.

Test commands:

```powershell
dotnet run --project tests/Feature14/Feature14.csproj -c Release
dotnet run --project tests/Feature06/Feature06.csproj -c Release -- --database
dotnet run --project tests/Feature08/Feature08.csproj -c Release -- --database
dotnet run --project tests/Feature13/Feature13.csproj -c Release
```

Tests guard against non-local database hosts, create uniquely named QA databases and retain them for inspection. `--serve` on Feature14 starts a loopback-only UI fixture on port 55454 with explicitly test-only authentication; it is not part of the production app. User-secrets provide local PostgreSQL credentials; no secrets are printed. During this session NuGet restore needed explicit cached-package path and workspace APPDATA because user NuGet config access failed; no user config was modified.

## Remaining verification / Live verified

- [x] Implemented backend and frontend scope above.
- [x] Automated local checks and representative setup browser inspection.
- [ ] Full interactive Team handover and two-company browser switching walkthrough, 200% zoom, all long-content/empty/error combinations, and final spacing/error-clear polish reinspection. Service/storage tests are not substitutes for these UI checks.
- [ ] Main/deployed database migration and production smoke test.
- [ ] Real provider delivery and actual mobile-device tests. No live WhatsApp/payment/push activation is claimed.

Checklist enquiry selector shows the latest 100 records; this is an onboarding workflow, not a full enquiry search. Handover preview lists all assigned records and is not paginated; large-institute performance is unverified. Health counts are not worker uptime monitoring. No branch hierarchy or subscription engine was added. No commit, push or deployment performed.

## Changed-file map

- `Features/Institute/InstituteManager.cs`, `InstituteEndpoints.cs`: checklist, memberships, versioned handover and HTTP conflicts.
- `DataContext/Entities/Company.cs`, `StaffHandover.cs`, `AppDbContext.cs`, migration/designer/model snapshot: additive persistence.
- `Common/InstituteTime.cs`; DashboardManager, FollowUpManager, LeadManager, EducationManager, WorkspaceManager, ReminderEngine, OutcomeReports, ReportingEndpoints: persisted timezone consumption; LeadManager assignment lock.
- `Domain/Managers/UserManager.cs`, `Program.cs`: safe legacy deactivation and module registration.
- Frontend `features/company/setup.js`, `features/team/team-list.js`, `core/storage.js`, `components/app-shell.js`, `app.js`, `index.html`, `app.css`, `service-worker.js`: setup/handover/switcher and shared styling/cache wiring.
- `tests/Feature14`, `tests/Feature08/Program.cs`, frontend `scripts/check-institute.mjs`, `package.json`: tests.
- `docs/IMPLEMENTATION_SCOPE.md`, this file: scope and evidence.
