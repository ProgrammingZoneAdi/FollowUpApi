# Feature 05 — Excel import and safe export

## Status (3 December 2026)

- Implemented: backend, additive migration, durable import/results, filtered CSV export, jQuery wizard and role-gated navigation.
- Tested: isolated PostgreSQL, automated parser/domain/API tests, existing frontend checks and Feature01/04 regressions; actual browser upload/map/review/execute/report workflow and responsive checks described below.
- Live verified: **No**. No migration, import, deployment, commit or push was performed against the application/production database.

## Using it

Owner/Admin: Administration → **Import & export** (`#/data`). Download the CSV template, replace its example row, then upload CSV or XLSX. Map name/phone and any optional email/course/source/assignee/priority columns. Names must resolve to exactly one active tenant record; IDs are also accepted. Missing/ambiguous mappings require a deliberate selection in row review.

Every row starts pending review. Check its phone matches, choose the contact relationship, then choose:

- New: new applicant and enquiry; rejected at execution if a matching visible enquiry now needs a decision.
- Different applicant: explicitly separate person sharing a phone; never merges applicants.
- Same applicant: a new enquiry on the selected applicant, guarded by applicant version. Counts as **linked**, and creates a new enquiry.
- Link: reference the existing enquiry only; no existing value is changed. Counts as **linked**, and does not create an enquiry.
- Skip: intentionally ignore the row.

Import processes up to 20 ready rows per click. Repeat until no ready rows remain. Results reconcile as `total = imported + linked + skipped + failed + ready + pending`. Counts are mutually exclusive; accepted records are not retried. Correct failed rows and explicitly save a new decision to retry. Reload after unknown timeout outcomes. The report includes all statuses, original cells, enquiry IDs and errors; it is not an automatic re-import template.

Jobs are visible only to their uploading user while that user retains an active Owner/Admin membership. The latest 30 jobs are listed. Re-uploading identical file bytes by that user in that tenant resumes the original job (even if renamed). Different bytes or another uploader are a new job and require duplicate review again. This is deliberate file-scoped idempotency, not identity matching by phone.

## Limits and supported inputs

- UTF-8 comma-delimited CSV with quoted/multiline cells, or one-sheet data-only XLSX.
- 5 MB file, 1,000 non-empty data rows, 30 columns, 2,000 characters per cell, 20 uploads/institute/day.
- XLSX: 20 MB total expanded ZIP data, 200 ZIP entries; formulas, macros, external links, boolean/error cells and multiple worksheets are rejected with actionable messages. No formula execution. DTD/external XML entity resolution is disabled.
- Blank rows are ignored; result row numbers are logical non-empty record ordinals including the header, not physical CSV line numbers or sparse Excel row coordinates.
- Store phones as text in Excel. Raw cell values are preserved; display formats, rounded numeric phones or scientific notation are not guessed. Correct invalid phones in review. Feature04 explicit default phone region/canonical contact rules apply.
- Import creates enquiries at New, optionally assigning active mapped course/source/team member; it does not import historical status/activity, intake or old scheduling dates. Existing records are never overwritten, so blank cells cannot erase values.
- Export filters: search (name/mobile/email), status, course, source and assignee. Up to 5,000 enquiries plus 20,000 follow-up and 20,000 status-history references; no silent truncation. Course/source/assignee references are IDs. No contact/account merge or finance feature added.
- CSV output quotes every cell and prefixes risky formula/control-character cells with an apostrophe. This is intentional literal-text protection, including report cells. Native Excel formula execution was not tested; escaping is automated-tested.

## Durability, permissions and audit

New `enquiries.import` capability is Owner/Admin only, matching `enquiries.export`. All endpoints validate active account/membership and tenant server-side. Existing JWT revocation middleware still applies. Enquiry creation reuses `ILeadManager` and `ApplicantCompatibility`; no parallel identity implementation.

PostgreSQL transaction-scoped tenant advisory locks serialize identity writes and import decisions. Job/row versions reject stale mapping/decision writes. Each row's enquiry, applicant/contact, status history and terminal row result commit atomically. LeadManager joins an existing transaction only for this workflow; ordinary callers still own/commit their transaction. A failed row rolls back to a savepoint before its durable error is saved. Disconnection before commit leaves a ready row; disconnection after commit leaves a terminal row. Concurrent execute requests cannot duplicate it.

No background worker or delivery credentials are required. Users explicitly resume batches. Import request/source/decision/result and actor/timestamps persist. Enquiry exports and import report downloads record actor, tenant, filters/job and row count in `DataExportAudits`. API/download responses are `no-store`; existing service worker bypasses APIs. Raw imported cells contain personal data: include these tables in backup/access/retention policies; no automatic retention deletion is enabled.

## Database/setup — review before applying

Additive migration: `20261203170452_DurableImportsAndExportAudit` creates `ImportJobs`, `ImportRows`, `DataExportAudits`, scoped job-row foreign key, unique upload hash/user/tenant and row ordinal indexes. No legacy lead IDs/data/routes are rewritten.

Before use: back up the actual database, confirm connection/environment, review/apply pending Feature03/04 migrations and Feature04 backfill prerequisites. Operator commands from the repository root, **not executed against the application database during this task**:

```powershell
dotnet build -c Release
dotnet ef database update --configuration Release
dotnet run -c Release --no-build -- --backfill-applicants
```

Backfill is needed only if Feature04 still has unmapped legacy leads; it is resumable. Review `FEATURE04.md` first. Restart API and frontend; refresh the PWA (shell cache v43). Existing environment-specific API/CORS/secrets configuration remains unchanged. No new package dependency was introduced.

Recovery: retain import tables and their results if rolling application code back. Do not run migration Down after accepting imports: it destroys resume/audit evidence but **does not undo created enquiries**. A mistaken accepted import needs an operator-reviewed record-level correction using report IDs and subsequent-history review; never blindly delete applicants/shared contacts or reset the file hash. Restore a verified backup only with an agreed downtime/data-loss boundary. No destructive recovery was executed.

## Verification actually performed

- `dotnet build -c Release --no-restore`: final build successful, zero warnings/errors.
- `dotnet run --project tests/Feature05 -c Release --no-restore -- --database`: **38 checks passed**, isolated databases only. Covers CSV quoting/BOM/limits, XLSX numeric cells/formula rejection, formula escaping, exact mixed results, missing mappings, invalid rows, shared parents, return enquiries, stale version, accepted retry, corrected retry, batch interruption/fresh-context concurrent resume, permissions, filtered export, audit and removed membership. Final retained QA database: `followup_feature05_qa_20261203172520`.
- `dotnet run --project tests/Feature04 -c Release --no-restore -- --database`: 50 checks passed, including legacy migration/backfill reconciliation, tenant/counsellor privacy and existing lead routes.
- `dotnet run --project tests/Feature01 -c Release --no-restore`: 23 checks passed.
- `npm test` in frontend: four existing scripts passed (44 frontend modules, cache/API bypass, Feature01/02 regression/contrast).
- `git diff --check`: no whitespace errors; existing LF/CRLF normalization warnings only.
- Browser on isolated test host: upload two-row CSV, map/validate, long-name wrapping, shared-parent match check, deliberate DifferentApplicant/Parent decision, successful import, invalid phone feedback, deliberate skip, exact `1 imported + 1 skipped = 2`, and actual CSV results download. No production records used.
- Responsive: 360, 390, 768, 1024, 1440 CSS-pixel viewport widths; no page-level horizontal overflow in inspected states. Mobile bottom navigation, visible keyboard focus, Tab progression and Escape/menu focus-return inspected. Screenshots in the task output directory (desktop upload/results, mobile results/cards/review).
- **Not verified:** actual browser 200% zoom (keyboard zoom commands did not change browser scale), native Android/iOS, native Excel opening, production load/performance, exhaustive network-offline simulation. Initial QA lookup error was reproduced and the test host's missing password-hasher registration fixed; retry then loaded real dropdowns. Final error-focus and upload/download timeout enhancements were syntax/regression-tested, not separately browser-retested.

Test databases are retained for inspection; no database was dropped. The optional test-only `--serve` host uses labelled QA authentication and a loopback listener, excluded from application compilation via existing `tests/**` exclusions. It was stopped after browser checks. Never deploy the test host. Restore required a temporary APPDATA location and existing local NuGet package cache because the machine user NuGet configuration was inaccessible; no package version upgrades were made.

## Changed files

- `Features/DataTransfer/TabularFiles.cs`, `ImportManager.cs`, `DataTransferEndpoints.cs`.
- `DataContext/Entities/ImportJob.cs`, `DataContext/AppDbContext.cs`, `Common/Capabilities.cs`, `Domain/Managers/LeadManager.cs`, `Program.cs`.
- New migration/Designer and `Migrations/AppDbContextModelSnapshot.cs`.
- `frontend/followup_app/www/assets/js/features/leads/data-transfer.js`, router `app.js`, `components/app-shell.js`, `assets/css/app.css`, `index.html`, `service-worker.js`.
- `tests/Feature05/*`, `docs/IMPLEMENTATION_SCOPE.md`, this checklist/report.

Features 06+ remain unimplemented and require separate authorization.
