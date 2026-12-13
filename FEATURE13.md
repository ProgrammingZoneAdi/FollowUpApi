# Feature 13 — Owner dashboard and outcome reporting

Implemented on 11 December 2026. Existing HTML/CSS/jQuery/hash-router and .NET/EF/PostgreSQL architecture retained. No production deployment, main-database migration, provider call, commit or push was performed.

## Checklist

| Checkpoint | Implemented | Tested | Live verified |
| --- | --- | --- | --- |
| A — Definitions, reporting queries and event attribution | Yes | 41 isolated database checks, including all 15 card/drill-down metrics | No |
| B — Owner dashboard, filters, drill-down, responsive styles | Yes | Script/module checks and actual HTTP payloads; browser visual/keyboard verification blocked | No |
| C — Reconciliation, permissions and filtered CSV export | Yes | Isolated fixtures and HTTP report/export/401/400/empty responses | No |

## Scope and definitions

- Owner/Admin dashboard at the existing `#/dashboard` route. Counsellor/Staff retain the previous assigned-only dashboard. Existing dashboard summary API remains compatible.
- Inclusive institute-local dates (default Asia/Kolkata), course, intake, source and counsellor filters. Source/counsellor selectors also expose historical unknown and known-unassigned buckets.
- Eight primary cards: enquiry cohort, cohort confirmed admissions, current uncontacted, current older-overdue, collections, refunds, net collections and outstanding fees. Secondary cards expose demos booked/attended, period confirmations, attempted/connected calls and legacy unknowns.
- Cohort conversion counts distinct enquiries created in the period with an explicit confirmed admission as of now. Payment-period collections use ledger `OccurredAt`; they may belong to older enquiries. No inference from `Won` or catalogue prices.
- Current-work queues and outstanding balances deliberately ignore date range; their definitions are visible. Overdue is before institute-local today, not merely earlier than now.
- Receipt/refund amounts are integer paise, excluding `Razorpay test` evidence. Refunds can make period net negative. All-time outstanding is calculated per fee account using commitments, charges, credits and net receipts. Deleted enquiries do not erase financial history.
- Call attempts are manually recorded Call follow-ups, not dialler launches. Connected counts require explicit Connected/Interested outcomes. Automated WhatsApp acknowledgement is not a manual follow-up or first human activity.
- First-human timing is an average to the first recorded manual follow-up (including unsuccessful attempts), with an explicit sample denominator. Only prospectively evidenced enquiry/interaction pairs are included. It is not claimed to be first successful contact.
- Cost per admission is unavailable because no audited campaign spend dataset is configured. Provider delivery analytics are not fabricated from shortcuts or queued work.
- Each KPI and source/counsellor count opens matching paginated records. A repeatable-read database snapshot generates the card totals and selected drill-down together. Refresh/export is a new snapshot, not a promise that concurrent business changes cannot occur.

## Attribution and compatibility

`ReportingAttributions` records source, counsellor, course/intake and event identity with new enquiry, interaction, booking, attendance, admission-confirmation, fee-account and ledger writes. The capture is inside the existing EF SaveChanges flow and commits/rolls back with the business write, alongside the existing reminder capture.

Attribution is captured when an event is recorded. Backdated manual timestamps do not reconstruct historical assignments. Demo attribution uses its counsellor; financial course/intake comes from the bound admission. Later reassignment/source edits do not rewrite existing snapshots. Names are current display labels; stored identity IDs remain stable.

No speculative backfill: old rows without snapshots remain unknown. Specific attribution filters exclude these unknown rows; the unknown bucket makes that exclusion inspectable. Historical attendance without an evidenced event timestamp is shown separately, not assigned an invented attendance date. Historical Won is not an admission.

## Changed files

- `DataContext/Entities/ReportingAttribution.cs`
- `DataContext/AppDbContext.cs` — model registration and shared SaveChanges capture
- `Features/Reporting/ReportingCapture.cs`
- `Features/Reporting/OutcomeReports.cs` — metric definitions, snapshot query, grouping, drill-down and export
- `Features/Reporting/ReportingEndpoints.cs`
- `Program.cs` — service and endpoint registration
- `Migrations/20261211160456_OwnerOutcomeAttribution.cs`, its designer and `AppDbContextModelSnapshot.cs`
- `frontend/followup_app/www/assets/js/features/dashboard/outcomes.js`
- `frontend/followup_app/www/assets/js/features/dashboard/dashboard.view.js` — owner view dispatch, assigned-only legacy fallback
- `frontend/followup_app/www/assets/css/app.css`, `www/index.html`, `www/service-worker.js` (shell cache v51)
- `tests/Feature13/Feature13.csproj`, `tests/Feature13/Program.cs`
- `docs/IMPLEMENTATION_SCOPE.md`, this report

## API, configuration and limits

Owner/Admin-only `GET /api/companies/{tenant}/reports/outcomes/` supports `from`, `to`, `courseId`, `intakeId`, `sourceId`, `counsellorId`, `metric`, `page`. The source/counsellor filters accept `unknown` and `none` as explicit buckets. Export uses `/export` with the same filters, enforces `enquiries.export`, logs a `DataExportAudit`, and reuses spreadsheet formula protection.

No new credentials or libraries. Existing institute timezone configuration applies. Date range limit: 367 inclusive calendar days; 50 rows per page. Pilot query bounds: 50,000 enquiries, 100,000 ledger entries, 100,000 follow-ups, 100,000 demos and 300,000 attribution rows per institute. Exceeding a bound returns an actionable error, never partial totals. This is an in-process pilot aggregation implementation, not a large-warehouse reporting engine.

## Database rollout and recovery

The additive migration creates only the attribution table, unique tenant/kind/entity index and tenant-safe enquiry relationship. Existing IDs, statuses, ledger and history are not rewritten. Applied twice in an isolated QA database to verify repeatability; main database untouched. `dotnet ef migrations has-pending-model-changes --configuration Release --no-build` reported no pending model changes.

Before using this checkout against the main database: back up and verify the target connection, review all pending migrations (including earlier features), then apply the approved migration set before starting the updated application. New writes require this table. Do not run a blanket update against an unreviewed production connection.

Rollback boundary: prefer rolling application code back while retaining this additive table and its evidence. The generated Down migration drops attribution history and is destructive; it requires explicit review/backup approval and was not executed. No automatic old-history reconstruction is offered. Test databases are retained for inspection.

## Actual verification

- Release build: passed, 0 warnings / 0 errors.
- Feature 13: 41 checks passed on isolated PostgreSQL, including 15 metric/list reconciliations, partial receipts/refunds, negative refund-period net, legacy Won, attribution after reassignment, tenant/role access, formula-safe audited export, atomic rollback, IST boundary and pagination without duplicates.
- Actual HTTP QA host: report returned 15 metrics and paginated rows; anonymous request 401; malformed date 400; unmatched filter zero totals; CSV export 200 `text/csv`.
- Feature 06: 40 database/rule checks passed.
- Feature 07: 28 database/rule checks passed.
- Feature 08: 35 database/rule checks passed, test transport only.
- Feature 10: 36 finance checks passed, simulated provider responses only.
- Feature 12: 23 automation checks passed, explicit local test transport only. An initial copy retry encountered the earlier QA server's locked DLL; stopping that owned QA server allowed the regression run to pass.
- Frontend `npm test`: passed; 52 script syntax/module/asset checks plus existing cache, validation, context, contrast, reminder and finance checks. These are not visual browser tests.
- `git diff --check`: no whitespace errors; existing LF/CRLF informational warnings remain.

## Remaining verification

Browser inventory returned **“Local browser access is unavailable for this chat”** on 11 December 2026. No screenshots were captured for this feature. Actual 360/390/768/1024/1440 layouts, 200% zoom, keyboard focus, Back/refresh interactions, long content and visible empty/error states remain unverified. Do not mark visual/device acceptance complete based on script checks.

When browser access is available, run `dotnet run --project tests/Feature13/Feature13.csproj --configuration Release -- --serve` from the repository and inspect the isolated QA page at `http://127.0.0.1:55451/qa#/dashboard`. This test-only host uses fake authentication in the test assembly, not in the application. No production data or real providers are used.
