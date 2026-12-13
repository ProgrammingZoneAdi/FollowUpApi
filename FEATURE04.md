# Feature 04 — applicants, contacts and multiple enquiries

Updated 2026-12-03. Feature 04 only; no Feature 05/07, deployment, commit or push.

## Checklist

| Scope | Implemented | Tested | Live verified |
| --- | --- | --- | --- |
| Tenant applicants/contact relationships and composite foreign keys | Yes | Isolated PostgreSQL incl. cross-tenant FK rejection | No |
| Multiple course enquiries / shared parent numbers | Yes | Legacy API and domain tests | No |
| Canonical phone, raw values, nullable unresolved legacy values | Yes | IN variants, GB region, invalid values | No |
| Resumable legacy backfill and reconciliation | Yes | Populated old schema, partial batch resume, rerun | Actual database not run |
| Permitted matches/related enquiries and privileged shared edits | Yes | Counsellor/tenant tests plus JWT HTTP tests | No |
| Explicit duplicate review and audited merge mapping | Yes | Owner merge, denied counsellor, repeat merge | No |
| Matching/detail/review UI | Yes | Syntax/module/cache and existing frontend checks | Browser/screenshots pending |

## Actual verification

- `dotnet build --no-restore -c Release`: success, 0 warnings/errors. Debug output was locked by the user's running API; Release was used without stopping that process.
- `dotnet run --project tests/Feature04/Feature04.csproj -c Release --no-restore -- --database`: **50 checks passed**. Tests use a new local-only QA database and a random-port HTTP host with real JWT validation. No application database mutations.
- Test upgrade starts at Feature03 schema with four legacy leads, one follow-up and one status-history row. One record is backfilled/committed, then the normal batch command resumes: processed 3, pending 0, mappings 4, unresolved contacts 2. Counts reconcile: leads 4→4, follow-ups 1→1, status history 1→1. Rerun processes 0.
- Tests cover siblings, explicit returning enquiry, canonical variants, unknown legacy contacts, restricted matches/related records, forbidden object-ID changes, shared-edit versions/scope/audit, owner-only merge mapping, preserved GUID/history, simultaneous sibling creates and one canonical contact, composite tenant FK denial, legacy GET/POST routes, JWT/401/403/404 handling and review route registration.
- Frontend `npm test`: four scripts passed; 43 JS scripts parsed/module loaded, cache references and existing Feature01/02 regression checks passed.
- `dotnet run --project tests/Feature01/Feature01.csproj -c Release --no-restore`: 23 existing scheduling/timezone/configuration checks passed.
- `git diff --check`: no whitespace errors; Windows line-ending warnings only.
- Existing application DB Feature03 `SecurityVersion` column was confirmed present with a read-only query.
- Browser discovery returned `Local browser access is unavailable for this chat`. No screenshots, actual responsive widths, 200% zoom, keyboard/real-device or browser end-to-end verification claimed. These remain release checks.

## Files

- `Common/PhoneIdentity.cs`, `FollowUpApi.csproj`: pinned libphonenumber-csharp 9.0.44.
- `DataContext/Entities/Applicant.cs`, `ContactPoint.cs`, `Lead.cs`, `AppDbContext.cs`: applicant, contact, relationship and audit entities; nullable Lead compatibility links; tenant-composite FKs and filtered uniqueness.
- `Domain/Managers/ApplicantCompatibility.cs`: canonical contact reuse, legacy/new-write boundary, serialized tenant writes, backfill and count report.
- `Domain/Managers/ApplicantManager.cs`, `Features/Leads/ApplicantEndpoints.cs`: permitted matching/detail/review, explicit shared edit and owner merge.
- `Domain/Managers/LeadManager.cs`, `Features/Leads/CreateLeadRequest.cs`, `UpdateLeadRequest.cs`: compatible existing routes with additive decision/version fields; remove phone-as-person duplicate restriction; prevent silent shared identity edits.
- `Migrations/20261203164045_ApplicantsAndSharedContacts.cs`, designer, model snapshot; `Program.cs`: registration and opt-in backfill command.
- Frontend `features/leads/applicants.js`, `lead-create.js`, `lead-details.js`, `lead-editor.js`, `app.css`, `index.html`, `service-worker.js` (v42): shared components, matching/relationship choice, related enquiries, review/merge forms and scoped contact editing.
- `tests/Feature04`, `docs/IMPLEMENTATION_SCOPE.md`, this report.

## Rules and API compatibility

Lead GUIDs, existing routes, assignment, follow-ups and status histories remain. An applicant is a person; a Lead is an enquiry. Phone/name alone never merges people. Staff login accounts are unrelated and untouched.

Default region is explicitly `IN`, overridable with `Phones__DefaultRegion` (supported ISO region). Each contact persists the region used. New enquiries require a valid parsed phone; legacy unresolved values keep raw input and null canonical, entering review. Valid canonical numbers are unique within a tenant, not globally. Null canonical values are not unique. Formatting validity does not prove number ownership or reachability. National/international punctuation is retained in raw contact/link data.

POST the existing `/api/companies/{companyId}/leads` with optional additive fields:

```json
{
  "lead_name": "Student name",
  "mobile": "+91 98765 43210",
  "applicant_decision": "DifferentApplicant",
  "contact_relationship": "Parent"
}
```

Decisions: `New` (default), `SameApplicant`, `DifferentApplicant`, `Review`. `SameApplicant` requires `applicant_id` and `applicant_version` from permitted matches and an already permitted contact. It uses the existing applicant name, not the typed new name. `Review` creates a separate applicant and flags review. Visible matches require an explicit decision; hidden records never produce identity/existence hints. A restricted user may create another separate student without learning that the same number is already used elsewhere.

Phone match POST `/applicants/matches` body `{ "phone": "..." }` returns at most 50 permitted enquiry rows, not all contact relationships. Related enquiries are limited to 100 permitted rows. Both expose truncation flags. Review queue `/applicants/review` is Owner/Admin-only and returns first 100 oldest pending records; resolve and refresh. No hidden totals for counsellors.

GET `/leads/{leadId}/applicant` separates applicant/current contact from enquiry and includes permitted related enquiries. Until backfilled it returns an honest setup-required state. Legacy enquiry editing still works for unshared identities; shared changes are rejected with an actionable message. `expected_updated_on` is additive for stale-edit rejection. Existing unresolved unchanged phone values remain editable.

PATCH `/contacts/{contactId}` requires `contacts.edit` (Owner/Admin), phone, expected_version, reason and confirm_shared_scope. It changes every linked enquiry's current mobile projection and audits each applicant; original raw inputs remain. Changing to another existing canonical contact returns conflict instead of silently joining contacts/people.

POST `/applicants/{id}/review` records a keep-separate decision with version/reason; unresolved current contacts must be resolved first. POST `/applicants/{id}/merge` requires Owner `contacts.merge`, target_applicant_id, both versions, reason, confirm_same_person. It reassigns enquiry applicant mappings only; source applicant/LegacyLeadId mapping and original links stay for audit. Enquiry names remain historical labels, while applicant display uses the target identity. Follow-ups, assignments and Lead IDs are retained. Different-number candidates may be merged through the authorized API after independent review; UI candidate search is deliberately restricted to the current validated shared contact.

Tenant advisory transaction locks serialize identity/contact/backfill writes. Database unique indexes/composite FKs and version tokens provide additional protections. Stale versions return conflicts; there is no automatic merge or retry of a business decision. Existing status/follow-up paths retain their concurrency rules.

## Local rollout — not yet executed on the application database

Stop the running API first and take a verified PostgreSQL backup of the intended database. Confirm environment/connection and the phone default region. Do not run the new code against the old schema (this would cause missing-column errors).

From the API project directory:

```powershell
dotnet build -c Release
dotnet ef database update --configuration Release --no-build
dotnet run --configuration Release --no-build --launch-profile http -- --backfill-applicants
```

Review the printed JSON: `pending` must be 0 and `counts_reconcile` true. Then start the API normally and hard refresh the frontend. If other writers were running, reconciliation may legitimately differ: stop writers and investigate rather than declare success. Applicant setup blocks new lead creation in tenants with pending legacy mappings, preventing inconsistent duplicate handling. Existing enquiry/history reads remain available after schema migration.

Backfill processes batches of up to 100 per tenant transaction, including soft-deleted leads, and never infers historical Self/Parent/Guardian (legacy relationship is Unknown). Each committed batch is retained; rerun resumes pending Lead links and unique CompanyId/LegacyLeadId mappings prevent duplicates. Cancellation rolls back the current uncommitted transaction. No automatic migration/backfill runs at API startup.

## Recovery boundaries

- Schema migration is additive except replacement of the old CompanyId-only lead index by composite indexes with CompanyId as the leading column. Existing data columns and IDs are not removed in Up.
- Backfill does not alter original lead identity text, dates, assignments or history. Keep the report with the database backup.
- Merge is not a delete and retains exact moved lead IDs/source-target mapping in ApplicantAudits. There is no one-click unmerge: an operator must review subsequent edits and restore mapping in a controlled transaction or restore an isolated backup first. Do not blindly reverse after later enquiries/merges.
- Do not run migration Down casually: it removes new applicant/contact/audit tables and links. After Feature04 writes, old code's unique-phone assumption no longer describes the data. Prefer a forward fix; full rollback needs a reviewed backup/restore plan.
- QA databases named `followup_feature04_qa_*` were retained; no database drops. Latest verified QA DB: `followup_feature04_qa_20261203164825`.
- Intake linkage remains deferred to Feature07. No automatic applicant/account merge, import, messaging, payment or intake feature added.

## Dependency and UI notes

The phone library was added for maintained country metadata, not handwritten phone heuristics. Primary documentation reviewed: https://github.com/twcclegg/libphonenumber-csharp and https://www.nuget.org/packages/libphonenumber-csharp/9.0.44 . Metadata must be maintained over time; this implementation pins the tested version.

Sites skill was used in local-only mode; existing HTML/CSS/jQuery/shared token design was retained. No site registration/publication or architecture replacement. Browser/mobile visual checks remain pending because local browser access was unavailable.
