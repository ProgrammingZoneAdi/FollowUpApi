# Feature 06 — Counsellor daily workspace

Implemented 2026-12-04. Scope: Feature 06 only; no Feature 07, deployment, commit or push.

## Checklist

| Area | Implemented | Tested | Live verified |
| --- | --- | --- | --- |
| API-backed daily queues and shared counts | Yes | PostgreSQL rules/counts + browser | No |
| Assigned-only and manager-only visibility | Yes | Tenant, hidden enquiry, contact, reassignment checks | No |
| Atomic outcome + schedule + history | Yes | Database and browser save | No |
| Idempotent retry and optimistic stale-edit rejection | Yes | Sequential and concurrent DB checks | No |
| Stable detail route and paginated unified timeline | Yes | Database pagination + browser detail/Back | No |
| Mobile cards, drawer, keyboard and persistent filters | Yes | 390px visual; 360/768/1024 overflow checks; 1440px visual | No |
| Pending request/draft persistence across refresh | Yes, tab-session storage, scoped to user/institute/enquiry | Frontend checks; interrupted browser network case not exercised | No |

## Behaviour and API

- Successful login and default signed-in route open `#/today`. Existing `#/dashboard`, `#/follow-ups` and `#/leads/:id` routes remain usable.
- New/uncontacted = open `New` enquiries. Due now = from now through the next 15 minutes, capped at institute midnight. Late today = earlier today; older overdue = before institute day start. Needs scheduling = open with no next action. Unassigned is Owner/Admin only. New/unscheduled/unassigned intentionally overlap; do not sum these counts as distinct enquiries.
- All counts and the selected list use the same search, permission predicate, UTC instant, institute timezone and repeatable-read transaction. Pages contain up to 20 rows.
- `GET /api/companies/{companyId}/workspace/today?queue=late-today&page=1&search=`
- `GET .../workspace/enquiries/{leadId}/contact`: permitted canonical phone only. Unresolved legacy phones require review/backfill rather than guessing a dialling prefix.
- `GET .../workspace/enquiries/{leadId}/timeline?page=1&before=`: 20 events/page, returned snapshot timestamp reused across pages. Includes legacy follow-ups/statuses and newly audited assignments, actor, recorded timestamp and origin. Earlier unaudited assignment history is not invented.
- `POST .../workspace/enquiries/{leadId}/outcome`: `requestKey` UUID, `expectedUpdatedOn` UTC timestamp, `outcome`, `channel`, `note`, `nextAction` UTC timestamp/null.
- Outcomes: No answer, Busy, Wrong number retain current stage; Connected changes to Contacted; Interested changes to Follow-up; Won/Lost close and clear scheduling. Open outcomes require a future next action. Closed enquiries must first be reopened through the existing status flow.
- Save uses the existing follow-up manager inside one outer transaction. Tenant advisory serialization, existing Lead version concurrency, and unique tenant/request key protect writes. Same actor/key/payload replays the original success; different payload/key reuse or stale version returns 409. The UI preserves drafts and asks for explicit version review.
- Outcome notes and pending retry payloads use tab-session storage (memory fallback if unavailable), scoped by user/company/lead. Unknown results retry the identical payload/key. Confirmed success removes the draft. Closing the browser tab clears session storage; this is not a server-side draft system.
- Call/WhatsApp are launch shortcuts only. No launch creates a connected call, delivered message or provider-confirmed event. No provider credentials needed. Demos/Payments are intentionally not fabricated before their modules exist.

## Database and rollout

Migration: `20261204150508_CounsellorWorkspace`.

- Nullable `Outcome`, `RequestKey`, `RequestHash` on `LeadFollowUps`.
- Unique filtered `(CompanyId, RequestKey)` index for non-null retry keys.
- New `LeadAssignmentEvents` table and tenant/lead/time index; initial and reassignment events are saved with the legacy lead writes.
- Existing Lead IDs, follow-up rows and API contracts retained. No history backfill or destructive data rewrite.
- Tested migration only against isolated local QA databases. **Not applied to the application/production database.** Complete prior Features 01–05 migrations and Feature 04 applicant/contact backfill; unresolved contacts do not get call shortcuts.
- Before rollout: verified backup, confirm target connection/environment, review migration SQL, then apply the migration through the normal approved deployment process. Restart API and rebuild/redeploy frontend together (service-worker cache v44). Existing institute timezone configuration is reused; schedules stored UTC, inputs labelled device local time.
- Recovery: prefer rolling back application code while retaining additive schema. Migration Down deletes assignment audit and outcome/idempotency metadata; never run it after real use without a reviewed backup/export and recovery plan. Do not remove deduplication metadata while requests may retry.

## Actual checks run

- Release build succeeded, zero warnings/errors.
- `dotnet run --project tests/Feature06 -c Release --no-restore -- --database`: **40 passed**. Covers IST midnight, queue/count agreement, assigned-only and cross-tenant restrictions, canonical contact access, required schedule, unsuccessful outcome semantics, identical/different retry payloads, concurrent duplicate saves, stale version, reassignment access loss/audit, combined timeline pagination, Won clearing tasks and queue updates.
- `dotnet run --project tests/Feature05 -c Release --no-restore -- --database --serve`: **38 Feature 05 regression checks passed**, isolated QA host used for UI checks and stopped afterwards.
- `npm test`: all four existing frontend suites passed; 45 scripts, module loading, cache references/rules, Feature 01 configuration/scheduling and Feature 02 accessibility/contrast/context checks.
- Real browser on isolated localhost QA host: empty queue; filtered 3-record queue; inspected canonical `tel:`/prefilled `wa.me` links without launching; past-date validation preserved note; successful No answer + next-day schedule kept New and changed Needs scheduling 3 to 2; timeline showed actor/manual origin; stable detail navigation, Back and refresh restored search/queue.
- Keyboard: Tab entered Outcome from dialog close; Escape closed drawer and restored focus to the triggering Record outcome button.
- Visual desktop 1440x1000 and mobile 390x844 screenshots inspected. Measured document width at 360, 768 and 1024 without horizontal overflow. No physical Android/iOS testing, provider delivery, 200% browser zoom, exhaustive long-content testing or browser fault-injected timeout/reload test performed. Those are explicit remaining acceptance checks, not claimed passes.
- NuGet restore required using the existing local package cache (`C:\Users\hacki\.nuget\packages`) because old assets referenced a missing sandbox cache. No new application dependency added.

QA databases retained (not production): `followup_feature06_qa_20261204150743`, `followup_feature06_qa_20261204151550`, `followup_feature05_qa_20261204150920`. Test runs create timestamped local databases and do not update the application database.

## Screenshots

Captured during the isolated browser run (before the final phone-icon and tab-session retry persistence polish):

- `C:\Users\hacki\Documents\Codex\2026-07-17\h\outputs\feature06\desktop-queue.jpg`
- `C:\Users\hacki\Documents\Codex\2026-07-17\h\outputs\feature06\mobile-queue.jpg`
- `C:\Users\hacki\Documents\Codex\2026-07-17\h\outputs\feature06\mobile-outcome.jpg` (validation example)

## Files changed for this feature

- `Features/Workspace/WorkspaceManager.cs`, `WorkspaceEndpoints.cs`; `Program.cs` registration.
- `DataContext/Entities/LeadFollowUp.cs`, new `LeadAssignmentEvent.cs`, `DataContext/AppDbContext.cs`.
- `Domain/Managers/LeadManager.cs`, `FollowUpManager.cs` for assignment audit and transaction composition.
- New migration and designer above; `Migrations/AppDbContextModelSnapshot.cs`.
- `frontend/followup_app/www/assets/js/features/leads/workspace.js`, `lead-details.js`, auth `auth.view.js`, `app.js`, `core/router.js`, `components/app-shell.js`, `components/ui.js`.
- `frontend/followup_app/www/assets/css/app.css`, `www/index.html`, `www/service-worker.js`.
- `tests/Feature06/Feature06.csproj`, `Program.cs`; `tests/Feature05/Program.cs` isolated UI host maps workspace/detail APIs.
- `docs/IMPLEMENTATION_SCOPE.md`, this report.

Other pre-existing Features 01–05 working-tree edits remain uncommitted and preserved.
