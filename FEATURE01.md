# Feature 01 — existing flow reliability and runtime setup

## Scope and verification checklist

Completed locally on 2026-12-01. No commit, push, deployment or production database migration was performed.

| Checkpoint | Implemented | Tested | Live verified |
| --- | --- | --- | --- |
| Future schedule when entering/reopening Follow-up | Yes | Rule, API and browser validation | No |
| Existing overdue actions remain editable/completable/reschedulable | Yes | Rule and isolated local database/API | No |
| Won/Lost clears sales scheduling; Needs scheduling opens actual records | Yes | API and browser | No |
| Serialized status/schedule writes and stale-version conflicts | Yes | Real concurrent local API requests, history consistency and stale-version rejection | No |
| Institute calendar days, separate Late today, UTC storage | Yes | IST midnight and DST rules; API queue/dashboard agreement | No |
| Predictable pagination and actionable validation | Yes | Omitted defaults and invalid values through API | No |
| Explicit production API/CORS configuration; no demo fallback | Yes | Configuration tests and production artifact guard | No |
| Login and service-worker regression | Yes | Local browser login and cache checks | No |
| Responsive/keyboard UI | Yes, existing screens preserved | Desktop/mobile inspection, keyboard navigation, required field validation | No; native devices not tested |

## Business rules and compatibility

- Entering Follow-up, including reopening Won/Lost, requires a future next action at server write time. A newly selected schedule must be strictly in the future.
- Retaining an existing overdue schedule does not invalidate an ordinary edit. Completing/rescheduling it is supported. Won/Lost clears the lead's next sales action without deleting history.
- Open leads without a next action appear in Needs scheduling. Today includes the institute's entire local calendar day; Overdue means before that day. Late today is the already elapsed portion of Today, not a replacement for Overdue.
- Dates are persisted in UTC. `Institutes:DefaultTimeZone` defaults explicitly to `Asia/Kolkata`; `Institutes:TimeZones:<company-guid>` overrides it per institute. Displayed action times use that institute zone. Date/time input is labelled device-local and converted to UTC on submission.
- Status and follow-up writes use serializable transactions. Wrapped PostgreSQL serialization/deadlock failures return 409 instead of 500. `Lead.UpdatedOn` is an EF concurrency token. Optional `expected_updated_on` provides stale-form protection; old clients remain compatible but should adopt it. Refresh/reopen a stale record and deliberately reapply changes; do not auto-retry a stale write.
- Existing routes and IDs are preserved. Additions: status request `next_follow_up_date` and `expected_updated_on`; follow-up request `expected_updated_on`; response `time_zone`; dashboard `late_today_follow_ups`; lead-list `queue=needs-scheduling` or `queue=late-today`.
- Pagination defaults: page 1, page_size 20; maximum 100. Invalid pagination, queue, date or required schedule returns 400. Authorization remains server-side (403/404 as appropriate). Conflicts return 409.

## Changed code map

- `Common/LeadSchedule.cs`, `InstituteTime.cs`, `DatabaseConflict.cs`: shared scheduling, day-window and conflict rules.
- `Domain/Managers/{LeadManager,FollowUpManager,DashboardManager}.cs`: tenant-scoped queues, validation, history and concurrency.
- `DataContext/AppDbContext.cs`, `Migrations/AppDbContextModelSnapshot.cs`: concurrency-token metadata on the existing UpdatedOn column. No new column, destructive data conversion or DDL migration was introduced or executed.
- `Features/`: additive DTO fields and optional GET constructor defaults; `Common/Pagination*.cs`: shared defaults/timezone response.
- `Program.cs`, `Common/RuntimeConfiguration.cs`, `NuGet.Config`: runtime validation, explicit CORS, development-only API reference, safe request-format errors and official package source.
- `frontend/followup_app/www/`: runtime configuration, fail-closed startup/API client, status form and version payloads, linked dashboard/agenda queues, consistent timezone labels and service-worker v39. Obsolete mock lead scripts are no longer loaded or precached.
- Frontend build/check scripts, `package.json`, `capacitor.config.json`, `.gitignore`: production artifact in dist, explicit API URL, regression checks.
- `tests/Feature01/`, frontend `scripts/api-smoke.mjs`: rule/configuration and isolated integration checks.

Pre-existing typography/cache/dashboard edits were retained; this checkpoint does not redesign the application.

## Run locally (two PowerShell terminals)

Backend, from the API project directory:

```powershell
dotnet restore
dotnet run --launch-profile http
```

Use the actual listening URL shown by ASP.NET. The checked-in development frontend runtime URL is `http://localhost:5211`; if your launch profile differs, update the development runtime configuration to match. Configure the database and JWT secrets server-side through user-secrets/environment, not frontend files.

Frontend, from `frontend/followup_app` (not the outer frontend directory):

```powershell
npm ci
npm start
```

Open `http://localhost:5173`. Leave both terminals running. Default development CORS permits localhost:5173 and 127.0.0.1:5173. LAN/mobile testing requires an explicit reachable API URL, server binding/firewall and allowed frontend origin; a phone's localhost is not the development PC.

## Production configuration (not deployed)

Supply these through the hosting environment/secret store:

```text
ASPNETCORE_ENVIRONMENT=Production
ConnectionStrings__DefaultConnection=<production PostgreSQL connection string>
Jwt__Key=<strong random secret meeting the application's minimum length>
Jwt__Issuer=<your issuer>
Jwt__Audience=<your audience>
Cors__AllowedOrigins__0=https://<your frontend host>
Institutes__DefaultTimeZone=Asia/Kolkata
```

Additional web origins use sequential indexes. Use exact HTTPS origins without trailing slash, path or wildcard; localhost web origins are rejected in production. Optional native origins must be explicitly enabled with `Cors__AllowedNativeOrigins__0=capacitor://localhost` and/or another indexed `https://localhost` entry. These native origins do not make a localhost API endpoint valid.

Build the frontend using your real API origin:

```powershell
$env:FOLLOWUP_API_URL = 'https://<your actual API host>'
npm run build:web
```

Host **dist**, not the development www folder. `npm run sync` now builds this production artifact before Capacitor sync. No native/device build was verified. Credentials must never enter runtime-config.js. Runtime configuration is network-only, intentionally not service-worker cached; missing/invalid configuration shows Setup required rather than a demo workspace. Plan this limitation when testing offline startup.

Before public release: configure TLS/domain, PostgreSQL backup and restore procedures, least-privilege application identity, production secrets and allowed origins; verify login, tenant isolation, queues and concurrent edits on the actual deployment. Ensure the hosting identity can access required ASP.NET data-protection storage. This feature is not a production readiness/security certification.

## Checks actually run

- `dotnet build --no-restore`: passed, 0 warnings/errors (repeated at final verification).
- `dotnet run --no-restore --project tests/Feature01/Feature01.csproj`: 23 checks passed, including IST midnight, a 23-hour DST day, overdue retention, reopening, timestamp precision and wrapped conflicts.
- Frontend `npm test`: passed script/module, accessibility/validation, cache ownership/API bypass and Feature01 configuration/scheduling checks.
- Opt-in local `npm run test:api` with `ALLOW_QA_COMPANY=yes`: 76 API requests passed. Includes real concurrent writes (one success, one 409), status history consistency, staff access, pagination and overdue edit/reschedule. The fixture refuses non-local database seeding and only targets labelled QA records. It creates QA data; do not run against production.
- Production frontend build rejected a localhost HTTP URL and accepted an HTTPS placeholder for artifact verification only. The placeholder build is NOT usable for deployment; rebuild with your real domain.
- Browser: real local login, lead creation, Needs scheduling link/detail, blank future-date rejection and scheduling into Upcoming. Representative widths 360/390/768/1024/1440 inspected; keyboard navigation/focus inspected. Screenshots are in the task's `Documents/Codex/feature01-screenshots` directory.
- `git diff --check`: passed (Windows line-ending notices may appear).

The installed .NET 10 SDK and cached packages were used. A fresh online NuGet restore was blocked by this environment's TLS/security-package failure; no successful fresh internet restore or package vulnerability audit is claimed. Cached restore succeeded using `tests/Feature01/NuGet.Config` (cleared sources) and the existing NuGet cache. That config is an offline-test convenience, not a production package source.

Local API testing disabled the Windows EventLog provider through command-line options because the sandbox cannot write EventLog; no production logging policy was disabled in source.

## Remaining verification / release gates

- Actual 200% browser zoom, browser-level retry/stale-conflict interaction, native Android/iOS and production deployment remain unverified. API conflict responses and UI conflict handling code were tested at their respective layers, not an end-to-end browser race.
- No database migration was applied. EF migration-diff tooling was not run; review any migration generated later before applying it.
- QA tenants from test runs remain isolated in the local database; no existing customer data was intentionally changed. Review labelled QA audit records before any cleanup; no bulk deletion was performed.
- No public domain, provider credentials, production database configuration or hosting changes were made. Live verified remains No until a real deployment is explicitly authorized and tested.
