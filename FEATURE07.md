# Feature 07 — Intakes, demos and admissions

Scope authorized 2026-12-04. Existing .NET/EF/PostgreSQL and HTML/CSS/jQuery architecture retained. No commit, push, deployment or application-database migration performed.

## Feature checklist

| Scope | Implemented | Tested | Live verified |
| --- | --- | --- | --- |
| Intakes, active/closed state, dates and capacity | Yes | Database checks passed | No |
| Demo booking, reschedule, attended/no-show/cancellation | Yes | Database rules, retries, version/history checks | No |
| Concurrent capacity and counsellor overlap protection | Yes | Simultaneous competing bookings passed | No |
| Separate stages, pending fee commitment and admission | Yes | Mapping, legacy Won, fee precision and permissions passed | No |
| List/week/mobile agenda and enquiry Demos section | Yes | Frontend suites passed; full visual journey pending | No |
| Versioned durable booking events for Feature 08 | Yes | Stored atomically with booking changes | No delivery worker in this feature |

## How to use

1. Owner/Admin: **Intakes → Create intake**. Select a course, intake dates, Active/Closed and group-demo capacity.
2. Open an enquiry via its existing `#/leads/{id}` route. In **Demos & admission**, choose its intake and education stage. A different course/intake enquiry can reuse an existing applicant through Feature 04; never merge people by phone.
3. **Book demo**: choose counsellor, start/end and location or meeting link. Scheduling inputs explicitly use device local time; stored timestamps are UTC and displayed in institute timezone.
4. **Demos** provides List, seven-day Week and No-show recovery views. Mobile uses stacked agenda cards. Each page contains up to 20 records; week columns explicitly indicate when no records occur on the current page. Filters/page context survive navigation via existing shared context storage.
5. Reschedule, cancel, mark attended or no-show. Attendance cannot be entered before start. Cancelled is never Attended. No-show remains actionable until rescheduled/cancelled. Final Attended/Cancelled bookings are immutable here; a subsequent demo uses a new booking.
6. Owner/Admin: **Admission / fee commitment** saves a Pending commitment first or explicitly confirms applicant/course/intake/admission date. Fee is stored as integer INR paise. It is not a receipt, payment verification or collection. Confirmed admissions are immutable in this feature; finance corrections belong to Feature 10.

## Domain and compatibility contract

- `Lead.Id`, legacy routes, history and the six legacy `Lead.Status` strings are retained. Additive nullable `Lead.IntakeId`/`EducationStage` do not rewrite legacy rows. Old Won with no confirmed Admission is displayed **Legacy won / unverified**; migration never invents admission records.
- `EducationTransition` is the only education-to-legacy projection service. Explicit stage changes map Enquiry→New, Counselling/Demo planned→Contacted, Demo attended/Admission pending→Qualified, Admitted→Won, Not proceeding→Lost. Every actual projected status change writes legacy status history. Won/Lost clears sales scheduling; other projections retain it.
- Booking and attendance do **not** automatically change education stage, admission or payment. Demo attended can be explicitly selected only after recorded attendance for that enquiry/intake. Admitted/Admission pending can only be set through the restricted admission operation.
- Existing legacy status APIs remain sales-stage actions, not admission verification. Changing legacy Won does not create or delete a confirmed admission. UI displays separate facts, rather than implying attendance or payment from legacy stage.
- Historical bookings/admissions retain their intake and course snapshots. Closing an intake prevents new bookings/new admission creation; historical attendance/cancellation and existing pending admission review remain available. A lead with intake/demo history cannot be silently moved to another course through the old edit API.
- Group session identity is **same intake + same counsellor + exact UTC start/end + same trimmed location**. It may contain up to `DemoCapacity` non-cancelled bookings. Different overlapping sessions for the same counsellor are blocked. An enquiry cannot have overlapping demos. Different counsellors can host separate sessions for the same intake.
- Tenant advisory locks serialize these mutations (a conservative first-release throughput tradeoff). Row version tokens and tenant/request-key uniqueness protect stale/retried changes. Replaying the same actor/key/payload returns the original result; altered payload reuse returns 409. Active membership and assigned-only visibility are checked before replay.
- UI disables duplicate submission, preserves recoverable-error fields and persists unknown-request payload/key in tab-session storage, scoped by user/company/operation/enquiry. Unknown results retry the original request. 409 requires close/refresh/review, never silent overwrite. Storage-denied fallback is in-memory; broad offline entry/sync is not provided.
- All mutation events include actor/time, before/after JSON, entity/version, request fingerprint and replay result. Booking events are a durable handoff for Feature 08; that feature must compare current version/outcome and active recipient before sending. **Old-reminder cancellation or delivery suppression is not claimed as verified now.**

## API entry points

All routes require authentication under `/api/companies/{companyId}/education`:

- GET `/catalog`; POST `/intakes`, `/intakes/{id}` (Owner/Admin).
- GET `/enquiries/{id}`; POST `/enquiries/{id}/plan` (permitted enquiry access).
- GET `/week?start=YYYY-MM-DD&recovery=false&page=1` (institute calendar-day boundary).
- GET `/demos?from=...&to=...&recovery=false&page=1` (explicit UTC instants, max 32 days).
- POST `/demos`, `/demos/{id}` with requestKey, LeadId/IntakeId/CounsellorId, StartsAt/EndsAt, Location, Outcome, Version.
- POST `/enquiries/{id}/admission` with requestKey, ApplicantId, IntakeId, AgreedFeePaise, Confirm, AdmissionDate and Version (Owner/Admin).

All responses use the existing API envelope; errors use 400 validation, 403 permissions, 404 hidden/not found and 409 stale/conflict states. No provider credentials are required for this feature.

## Migration and recovery boundary

`20261204152931_EducationWorkflow` adds CourseIntakes, DemoBookings, Admissions and EducationEvents; nullable Lead intake/stage fields; tenant-scoped foreign keys; version tokens; unique admission-per-enquiry and request-key indexes. Existing Lead GUID/history rows are not replaced or backfilled as admissions.

Migration applied successfully only on isolated test databases. **Application/production database remains unchanged.** Before running the updated application against real data: review SQL, back up/verify restore, confirm target environment, apply prerequisite migrations and this migration through the approved rollout process. Feature 04 applicant backfill is required before admitting legacy enquiries.

Rollback: prefer older application code with additive schema retained. Migration Down removes real intake/booking/admission/audit data, so do not execute it after use without a reviewed export/restore plan. Do not remove idempotency receipts while clients may retry. Frontend cache is v45; deploy API/schema/frontend together.

## Verification evidence and limitations

- Initial Release build: succeeded with zero warnings/errors; migration generation succeeded.
- Feature 07 initial isolated PostgreSQL run: **26 checks passed**, covering migration, legacy vocabulary/Won, idempotency, tenant/assigned-only access, manager-only intake/admission, separate returning enquiries, capacity, overlap, future-attendance rejection, stale reschedule, versioned events, cancellation, concurrent one-seat bookings, no-show recovery, exact paise, pending/confirmed admission and preserved IDs/closed-intake history.
- Feature 05 regression: **38 checks passed** on this implementation's schema.
- Feature 06 regression: **40 checks passed** on this implementation's schema.
- Existing `npm test`: four suites passed, including 46 module/asset checks, service-worker cache rules, Feature 01 validation/config and Feature 02 contrast/escaping/context tests.
- Browser: real isolated QA host loaded Intakes empty state and Create intake form at 1440×1000. Screenshot captured and inspected. Browser automation then timed out during form entry/save and remained unresponsive after recovery attempts. Save outcome was **not verified**, and the request was not blindly repeated.
- Populated desktop/mobile screenshots, responsive widths, keyboard/focus, 200% zoom and complete browser intake→booking→admission journey remain **pending**, not passed. The temporary viewport could not be reset after the browser stopped responding. QA host was stopped; no real account/data was used.
- A later database rerun hit a local Npgsql connection/stream timeout before migration completed. A subsequent clean rerun on the final source **passed all 28 Feature 07 checks**, including the added positive-attendance separation and institute-week IST-midnight tests. The final `npm test` rerun also passed all four suites. `git diff --check` passed (existing LF/CRLF notices only).
- No actual reminder delivery, payment collection, physical-device test, production migration, live deployment or provider test performed.

Retained isolated databases: `followup_feature07_qa_20261204155911` (26-pass run), `followup_feature05_qa_20261204160009`, `followup_feature06_qa_20261204160022`, `followup_feature07_qa_20261204162909` (timeout during migration), `followup_feature07_qa_20261204163609` (final 28-pass run). Do not treat their synthetic data as customer records.

Screenshot: `C:\Users\hacki\Documents\Codex\2026-07-17\h\outputs\feature07\desktop-empty.jpg`.

## Changed files

- New `DataContext/Entities/Education.cs`; additive `Lead.cs`, `AppDbContext.cs`.
- New `Features/Education/EducationManager.cs`, `EducationTransition.cs`, `EducationEndpoints.cs`; registrations in `Program.cs`.
- `Domain/Managers/LeadManager.cs` course/history guard; `Features/Workspace/WorkspaceManager.cs` timeline events.
- Migration above, designer and model snapshot.
- New frontend `www/assets/js/features/leads/education.js`; detail, router registration, shell navigation, shared app CSS, index and service-worker cache.
- New `tests/Feature07`; `tests/Feature05/Program.cs` isolated test-host route registration.
- `docs/IMPLEMENTATION_SCOPE.md`, this report. Existing unrelated working-tree edits retained.

## Next acceptance gate

Finish the browser populated/mobile journey when browser automation responds normally. Database and frontend reruns are complete. Review migration/backup before applying to the application database. Feature 08 remains explicitly out of scope until requested.
