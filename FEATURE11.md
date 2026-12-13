# Feature 11 — Official WhatsApp connection and scoped inbox

Date: 2026-12-08. No deployment, commit, push, real recipient send or normal application database migration was performed.

## Feature checklist

| Checkpoint | Implemented | Tested | Live verified |
| --- | --- | --- | --- |
| A: Official Meta Cloud API adapter, encrypted credentials, account binding, template sync and consent | Yes, phone-addressed text/static-template scope | Local PostgreSQL + explicit test transport | No |
| B: Shared inbox, message-level context permissions, handoff, manager notes and genuine status events | Yes | Sibling/cross-tenant tests and responsive QA browser | No |
| C: Durable queue, duplicate/reordered callbacks, unknown-send reconciliation | Yes | Concurrent workers, expired dispatch and replay fixtures | No |
| C: Meta test-number / authorized recipient delivery | Configuration path ready | Not performed: credentials/recipient authorization missing | No |

## How to use

Open **Inbox** (`#/whatsapp`). It reuses the current shell, HTML/CSS/jQuery and auth/API client; no new frontend framework or library. Mobile navigation now has Today, Enquiries, Inbox and More; Dashboard remains in the main menu.

1. Owner opens Connection and usage settings, enters WABA/phone IDs, an explicitly selected supported Graph version, system-user access token, Meta app secret and independent webhook verification token. Set test mode, authorized international test numbers and a daily message cap. Leave sending paused until ready.
2. Verify connection & sync templates checks that the phone belongs to the configured WABA and retrieves templates. It does not certify message delivery. Re-sync at least every 24 hours; stale sync blocks sends. Only approved static utility/marketing templates are supported initially.
3. Configure the displayed HTTPS callback path in Meta and subscribe the app/WABA to `messages`. Verification requires the secret token; POST callbacks require the exact raw-body `X-Hub-Signature-256` HMAC. WABA + phone ID are resolved server-side; a URL ID alone cannot route an event into another tenant.
4. Verified inbound messages enter manager triage. A manager may open a recipient manually without sending a message, record consent evidence, and select a team owner.
5. Review enquiry sharing on an individual text message. Explicitly select a related enquiry and give a reason. Handoff alone does NOT grant historical thread access. A counsellor sees only individually shared messages whose enquiry is currently assigned to them; other siblings, attachments and unshared messages are hidden.
6. Record the consent purpose, evidence/source and time before sending. All-scope withdrawal blocks sends for the recipient, across every linked applicant/enquiry. Verified STOP/UNSUBSCRIBE/CANCEL/STOP ALL also withdraw all. New enquiries and applicant mappings never create or reset consent. Explicit renewal evidence must be newer than withdrawal.
7. Queue a service reply within the inbound 24-hour window, or select an approved static template matching the consent purpose. Test mode enforces the authorized recipient allowlist. Queue/acceptance is not delivery: only verified status callbacks mark Sent, Delivered, Read or Failed.

## Security and delivery design

- Data Protection encrypts all stored access/app/verification credentials with a tenant-specific purpose. API responses never return secrets or ciphertext. Keep the existing server key ring stable (`Reminders:KeyRingPath` also serves the shared Data Protection registration). Protect and back up its keys separately from the database, restrict service-account filesystem access and use appropriate host/key-at-rest protection. Losing keys prevents credential decryption; do not silently replace them.
- Account phone/WABA IDs are globally unique within this deployment. Account rebinding is blocked after setup to avoid relabelling history. Credential rotation must account for pending callbacks; dual-old/new app-secret validation is not implemented.
- Consent belongs to a normalized international recipient within a tenant, not a lead/applicant. Different institutes have independent consent. Purpose-specific withdrawal and broad withdrawal are separately recorded; neither merely creating an enquiry nor receiving a non-opt-in message grants permission.
- Every protected operation checks active tenant membership. Queue dispatch rechecks sender membership, enquiry relationship, assignment, ownership, consent, connection, allowlist and current window/template eligibility.
- Outgoing message records are the durable outbox. Tenant transactional locks serialize queue/consent writes and claims. Provider calls occur outside database transactions. Expired dispatches become Unknown, never automatically re-POSTed. Opaque callback identity can recover an accepted send whose HTTP response was lost. Unknown results without a callback require operator/provider investigation; the UI has no blind resend button.
- A withdrawal committed before dispatch suppresses queued sends. An already in-flight provider request cannot be recalled; no exactly-once or post-dispatch cancellation guarantee is made.
- Inbound provider message identities, status event identities and internal request identities are independently deduplicated. Out-of-order status events cannot downgrade Read/Delivered. Unmatched callbacks are retained; after seven days they leave automatic matching for review. Raw status records are not exposed to counsellors.
- No global message search, attachment download, push preview or full-thread export is exposed. This intentionally avoids granting a whole shared guardian thread through enquiry assignment.
- Daily queued-message cap uses UTC calendar days and counts uncertain sends conservatively. This is a volume control, not a rupee billing cap; Meta charges must be monitored separately. No mass campaign or Feature 12 automation was added.

## Current boundaries / remaining work

- No actual Meta credentials, production number, public HTTPS callback or authorized test recipient was provided. Local provider fixtures are explicitly labelled; neither Meta sandbox nor live delivery is verified.
- Static text templates only: no variable substitution, media headers, buttons, authentication templates or attachment download/send in this release. Non-text inbound messages appear as restricted placeholders, not downloadable media.
- This adapter currently targets phone-addressed conversations. Username/BSUID-only events without an international phone identity are rejected rather than guessed or merged. Meta's current docs describe BSUID support; a BSUID identity/mapping extension is needed before enabling those users.
- Account phone validation checks the first 100 WABA phone numbers; template sync has a 2,000-template bound. Oversized accounts require a later pagination extension for phone validation.
- Manager notes/handoff reasons are private triage notes. Counsellor message-context access does not reveal manager audit notes. A counsellor can reply only after handoff and with an authorized enquiry context.
- No offline/reload-persistent draft guarantee. An uncertain client send retains its request identity and locks editing while the form remains open. Review the thread before creating a different message after reload.
- Main-app login, physical Android/iOS, 200% browser zoom and a full live integration journey are not verified by this task. Browser checks used the real inbox module and shared shell/styles with isolated QA authentication and database.

## Database and migration

`20261208161301_OfficialWhatsAppInbox` adds five tables: WhatsAppAccounts, WhatsAppConversations, WhatsAppConsents, WhatsAppMessages and WhatsAppEvents; tenant-composite relationships, unique provider/request/event identities and optimistic versions protect the new model. Existing Lead IDs, status contracts, history, finance and reminder tables are unchanged.

Migration application and rerun were tested only against retained `followup_feature11_qa_*` databases. Existing data has no automatic WhatsApp history/consent backfill. Do not infer permission from old wa.me launches, phone numbers or enquiry creation.

Before an authorized application deployment: back up and verify restore, review the EF-generated SQL including any preceding pending migrations, persist/protect the Data Protection key ring, then apply migrations. Down migration drops conversation/consent/evidence and is destructive after writes: do not roll it back casually. Prefer a forward fix; a restore requires database + original key ring + provider reconciliation before enabling dispatch.

## Verification actually run

- `dotnet run --project tests/Feature11/Feature11.csproj -c Release --no-restore`: **31 checks passed** against isolated PostgreSQL. Covers migration/rerun, encrypted tenant-purpose credentials, invalid signatures, duplicate inbound, siblings assigned to different counsellors, explicit sharing, cross-tenant denial, missing/withdrawn consent, duplicate sends, verified/reordered callback states, wrong recipient/account binding, new enquiry preserving STOP, expired window/unapproved template, unknown acceptance, two simultaneous requests/workers, restart and removed staff.
- Feature 10 regression: **36 checks passed** (test provider only).
- Feature 08 regression: **35 checks passed** (test push transport only).
- `npm test`: **passed**, 50 scripts, assets/cache, core UI/permission helpers, existing reminder/finance checks.
- Release builds passed with zero compiler warnings/errors. EF reported no pending model change after migration generation.
- Browser: actual two-column desktop and separate mobile list/thread inspected at 360/390/768/1024/1440 px. Checked narrow overflow measurements, required recipient focus, keyboard focus ring, empty thread, manager context controls, mobile Back, blocked test recipient error and preservation of entered text. Corrected QA host port binding before successful inspection. Initial fixture provider ID collision was corrected before the passing run.
- No real provider call or message was performed. QA host stopped after testing; databases retained, not deleted.

Screenshots in `C:/Users/hacki/Documents/Codex/2026-07-17/h/outputs/`: `feature11-desktop.jpg`, `feature11-mobile.jpg`, `feature11-empty-mobile.jpg`. These contain fabricated isolated QA data, not a live connected institute. Screenshots precede the final small actor-label enhancement.

## Changed file groups

- `DataContext/Entities/WhatsApp.cs`, `DataContext/AppDbContext.cs`, `Features/WhatsApp/WhatsAppModel.cs`, migration/designer/model snapshot.
- `Features/WhatsApp/CloudAdapter.cs`, `WhatsAppManager.cs`, `WhatsAppProcessor.cs`, `WhatsAppEndpoints.cs`, `Program.cs` registration.
- `frontend/followup_app/www/assets/js/features/leads/whatsapp.js`, `assets/js/app.js`, `assets/js/components/app-shell.js`, `assets/css/app.css`, `index.html`, `service-worker.js` (shell cache v49).
- `tests/Feature11/Feature11.csproj`, `tests/Feature11/Program.cs`, this report and `docs/IMPLEMENTATION_SCOPE.md`.

## Current official references checked

- [Meta webhook verification and signatures](https://developers.facebook.com/docs/graph-api/webhooks/getting-started)
- [WhatsApp messaging policy: consent and opt-out](https://business.whatsapp.com/policy)
- [Service messages and customer-service window](https://developers.facebook.com/documentation/business-messaging/whatsapp/messages/send-messages)
- [Official Messages API](https://developers.facebook.com/documentation/business-messaging/whatsapp/reference/whatsapp-business-phone-number/message-api)
- [Template fundamentals](https://developers.facebook.com/documentation/business-messaging/whatsapp/templates/overview)
- [Status webhook reference and opaque callback identity](https://developers.facebook.com/documentation/business-messaging/whatsapp/webhooks/reference/messages/status)
