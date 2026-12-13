# Feature 10 — Admission finance

## Status checklist (2026-12-06)

| Scope | Implemented | Tested | Live verified |
| --- | --- | --- | --- |
| Frozen admission fee commitment, deposit, charges, credit, receipts and manual refunds | Yes | Isolated PostgreSQL and component UI | No |
| Tenant/role/assigned-only access, versions, append-only corrections | Yes | Negative access and stale-write tests | No |
| Durable Payment Link creation, unknown-outcome reconciliation | Test-mode adapter | Explicit test provider, not Razorpay sandbox | No |
| Signed raw-body webhook, individual payment/refund deduplication | Yes | Bad signatures, binding failures, partial and out-of-order events | No |
| Payment panel, receipt view, setup/error/retry controls | Yes | Responsive component and form validation; limits below | No |
| Internal payment reminders independent of sales closure | Yes | Eligibility, duplicate scheduling, payment/refund checks | No push delivery |
| Live merchant mode | Deliberately gated | Rejected by configuration validation | No |

## Behaviour and limits

Open an enquiry's existing detail page and its Payments section. A pending admission from Feature 07 is required; payment never confirms admission and legacy Won does not create paid admission. Create the fee plan, then record cash/bank or create a TEST payment link. These are separate from the internal fee reminder action.

Money is integer INR paise throughout the ledger/provider API. Existing commitment is snapshotted, not rewritten by course catalogue changes. Corrections append credit/charge/refund entries; original receipts remain. Allocation is to one admission, deposit first then remaining fees; cross-admission transfers and multi-instalment billing schedules are not implemented. One due date is supported. Receipt view is an audit receipt, not a statutory tax invoice.

Owner/Admin can collect; owner-only adjustments/integration controls follow existing capabilities. Restricted users only read assigned enquiries. All mutations enforce tenant access server-side. Receipt actor, date, reference, evidence and reason are retained. Sandbox receipts are visibly excluded from actual collections and outstanding balances.

Provider refunds are reconciled from processed refund events, including refund-before-payment. Initiating a Razorpay refund from this UI is not implemented: use the provider's test dashboard and reconcile the signed event. Manual refunds can reverse only manual receipts, within their remaining refundable amount.

Business writes and durable jobs are transactional. External requests occur outside transactions. A lease crash/unknown link outcome triggers reference lookup, never blind creation retry. Attempts are bounded; owners can request reconciliation/retry in the payment panel. Webhook event IDs and merchant/payment/refund identities are independently deduplicated. Only captured/refunded provider payments count, not authorized/pending payments, redirects or screenshots. This does not claim exactly-once external delivery.

## Files

- `DataContext/Entities/Finance.cs`, `Features/Finance/FinanceModel.cs`, `AppDbContext.cs`: additive ledger/inbox/link schema.
- `Features/Finance/FinanceManager.cs`, `FinanceEndpoints.cs`: fee, manual collection, permissions and reconciliation controls.
- `Features/Finance/RazorpayAdapter.cs`, `PaymentProcessor.cs`: server-only merchant configuration, HTTP adapter, durable worker and webhook reconciliation.
- `Program.cs`: service/worker/endpoint registration.
- `Features/Education/EducationManager.cs`: protect existing commitments from later admission edits.
- `Features/Reminders/ReminderEngine.cs`, `ReminderManager.cs`: Payment eligibility independent of sales closure.
- `Features/Workspace/WorkspaceManager.cs`: finance timeline origin.
- `frontend/followup_app/www/assets/js/features/leads/finance.js`, `lead-details.js`, `assets/css/app.css`, `index.html`, `service-worker.js`: Payments UI and cache integration.
- `tests/Feature10`, `frontend/followup_app/scripts/check-finance.mjs`, `package.json`: database/HTTP/provider-contract and frontend checks.

## Database and recovery boundary

New migrations: `20261206090024_AdmissionFinance` and `20261206090422_FinanceOrderBinding`, plus generated designers/snapshot. Four additive tables hold fee accounts, entries, links and inbox events. Existing leads/history are not renumbered or converted into receipts. Legacy admissions get a frozen account only when explicitly creating their fee plan.

Migrations were applied and rerun only against isolated QA databases. The normal application/production database was NOT migrated. Review generated SQL and take a verified backup before an authorized deployment. Apply all existing preceding migrations in sequence, not only these two. Down migrations destroy ledger/evidence and must not be used after financial writes without a separately reviewed recovery plan. Prefer forward fixes. Restore database, inbox and links consistently; reconcile provider state before restarting sends. Do not recreate unknown links to bypass review.

QA databases named `followup_feature10_qa_*` are retained for review; no user data was deleted. They contain fabricated identities and simulated payments only.

## Required server configuration

Set these via server environment/secret storage, never frontend config or Git:

```text
Payments__Merchants__<company-guid>__Mode=test
Payments__Merchants__<company-guid>__AccountId=acc_<actual-test-merchant>
Payments__Merchants__<company-guid>__KeyId=rzp_test_<actual-key>
Payments__Merchants__<company-guid>__KeySecret=<secret>
Payments__Merchants__<company-guid>__WebhookSecret=<separate-long-secret>
```

One merchant account must map to exactly one institute. Public HTTPS webhook endpoint: `/api/payments/razorpay/webhook`. Subscribe to captured payments, Payment Link paid/partially-paid and processed refunds. Preserve the raw JSON body and Razorpay signature/event-ID headers through the proxy. The endpoint limits payloads to 256 KiB. Keep earlier runtime/JWT/database/CORS configuration from Features 01/03.

No real merchant credentials were supplied or saved. Test mode is currently mandatory in code; setting Mode=live does not enable money collection. Before a separately authorized live rollout, verify real sandbox link creation, two partial payments, signed webhook delivery/retries and refund reconciliation, then review a deliberate live-mode change. Provider-created test links disable provider email/SMS reminders. The UI reminder is internal, not a message to the student. Refund webhook delivery is necessary; link polling alone is not a complete missed-refund recovery source.

Do not remove/change a merchant account binding while its jobs remain unresolved. Secret rotation with old in-flight webhook signatures needs an explicit rotation/replay procedure; dual-secret rotation is not implemented.

## Verification actually performed

- Feature 10 console integration suite: **36 checks passed**, real isolated PostgreSQL, migrations/re-run, actual finance endpoints and explicitly labelled in-memory provider transport.
- Feature 07 database regression: **28 checks passed**.
- Feature 08 database regression: **35 checks passed**.
- Final `dotnet build -c Release --no-restore`: passed, zero warnings/errors. Final `npm test`: passed (49 scripts plus cache, Feature 01/02, reminder and finance checks).
- EF pending-model check passed after both finance migrations were generated.
- Browser inspection of the actual finance component/shared CSS at **360, 390, 768, 1024 and 1440 px**. This was an isolated authenticated QA host, not a full live CRM-shell end-to-end test.
- Required amount field focus, invalid three-decimal rejection, correction preserving other form fields, successful manual receipt, Escape dismissal and focus return were exercised. Fixed stale invalid payload retry discovered during this test.
- Desktop KPI grid and mobile receipt screenshots saved in the task outputs directory. No real provider link was opened and no money was sent.

Remaining verification: actual Razorpay sandbox and live delivery; full application-shell navigation with the user's login; explicit empty/network-error browser scenarios; browser 200% zoom; physical Android/iOS devices. These are not claimed passed. Client form state is preserved while the drawer remains open, not an offline/reload-persistent payment draft.

Screenshots: `C:/Users/hacki/Documents/Codex/2026-07-17/h/outputs/feature10-desktop.jpg` and `feature10-mobile-receipt.jpg` in that directory.

## Provider references

Implementation consulted official Razorpay documentation:
- https://razorpay.com/docs/api/payments/payment-links/create-standard
- https://razorpay.com/docs/api/payments/payment-links/fetch-all-standard
- https://razorpay.com/docs/webhooks/validate-test
- https://razorpay.com/docs/webhooks/payment-links

No commit, push, production migration or deployment was performed.
