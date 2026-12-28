# FollowUp • admissions UI review

20 December 2026. Frontend only. No database migration, new dependency, deployment or change to provider configuration. Preserve the existing hash URLs. The desktop command menu (Ctrl/Cmd+K) searches destinations and New enquiry, not student records. Use Setup for management, or More → Setup on mobile.

## Phases

| Phase | Implemented | Tested locally | Live verified |
|---|---|---|---|
| 1 | Graphite shell, blue actions, shared type, controls, statuses and drawer styling | Baseline and final browser review, component and contrast checks | No |
| 2 | Shell, Today, Enquiries, preview and detail | Keyboard, navigation, owner/counsellor visibility, list context, real local API | No |
| 3 | Conversations, agenda, ledger, collection and recovery UI | Isolated thread, draft refresh/discard and fee entry; agenda navigation | No |
| 4 | Reports, management, setup and import progress | Report drill reconciliation and rendered screens; not every admin mutation | No |
| 5 | Login, recovery, registration, mobile and PWA | Form checks, offline/retry, responsive views and Capacitor asset parity | No |
| 6 | Corrections and screenshot review | Regression suite, role checks, six-width matrix, build guards | No |

## Screen inventory

All authenticated rows use the active membership. “Members” means within API permissions, not visibility into every enquiry. Owner/admin controls are conditional on the current action and API capabilities. UI visibility never grants access. Paths below follow #.

| Path | Audience | Task and data source | Supported actions / status |
|---|---|---|---|
| /login, /onboard | Public | Auth & company APIs | Sign in, create institute; visual and login checks |
| /forgot-password, /reset-password, /accept-invitation | Public with required token where applicable | Recovery configuration and auth | Request, reset or accept; missing token and unconfigured email checked, no live delivery |
| /enquire?form=… | Public | Public form identity API | Submit enquiry; incomplete-link state checked, no external submission |
| /today | Members | Workspace queues and scheduled follow-ups | Search, launch contact, record outcome. Agenda only when actual appointments exist; no unsupported scope filter |
| /follow-ups, /follow-ups/late-today, /follow-ups/needs-scheduling | Members | Follow-up and lead lists | Select queue, paginate, preview, open record; six-column layout and preview checked |
| /leads, /enquiries, /leads?new=1 | Members | Leads, applicants and permitted lookups | Filters, columns, density, match review, creation, preview and full record |
| /leads/:id | Permitted members | Lead, applicant, activity, demo, finance | Record outcome, assignments and edits per access; tabs, fees and timeline reviewed |
| /whatsapp, /whatsapp?settings=1 | Explicit thread access; manager triage, owner setup | Inbox health, approved templates, threads | Composer, consent, scoped history, handoff, configuration; synthetic pending message only |
| /demos | Members | Demo agenda API | Week/list, recovery, booking outcomes and reschedule actions; rendered populated and empty agenda |
| /payments | Permitted members | Fee balances and account ledger | Filters, account, record/review, receipts and links subject to permission; synthetic manual collection only |
| /dashboard | Owner/admin reports; scoped summary for other roles | Outcome metrics, record drill or dashboard API | Period and dimensions, definitions, drill and authorized export; outstanding reconciled |
| /automations | Owner/admin | Automation configuration and runs | Preview/settings and enable controls where eligible; unconfigured state checked |
| /setup, /team | Manager checklist; team directory per membership | Institute readiness and members | Checklist, invitation, role changes and handover subject to access; layout verified, no staff changes |
| /courses, /sources, /intakes | Members; permitted managers edit | Catalogue and intake APIs | Browse, filter where supported, maintain items; layout verified |
| /capture | Owner | Public forms, rules and health | Manage capture and review failures; empty state verified |
| /data | Permitted managers | Import jobs and export service | Map, review, resume, retry, export; initial wizard reviewed, no production import |
| /notifications, /settings | Members | Current notifications, preferences, profile and company APIs | Review, snooze, setup, profile/security, institute settings and switching; UI and membership tests |

## Implementation and checks

- Sources under www/assets: css/tokens.css, css/app.css, icons/app-icon.svg, js/components/app-shell.js, js/app.js, js/features/{auth,company,dashboard,leads}. The existing locally licensed variable Manrope WOFF2 avoids a second font download. Indian scripts use Nirmala UI or system fallback. The service worker uses followup-shell-v67. API and runtime configuration stay network-only.
- npm test (including the shell role regression in scripts/check-frontend.mjs), npm run test:release and scoped git diff --check passed. Tests cover date/time, cache, contrast pairs, role navigation, memberships, money parsing, operation recovery and drafts. Not a full accessibility certification or full backend retest.
- Headless Chrome, local API, synthetic Harbour owner and counsellor. Tested keyboard and Escape, preview focus, Back retaining search and density, filter with no matches, sidebar rail and nested mobile menu. Outstanding drill: 4 accounts, ₹68,000 matched the returned metric. Browser offline access check and cold start recovered via Retry after reconnect. No offline writes.
- Separate isolated QA API: create, reopen for matching, record an outcome with a future callback, collect ₹1,000 manual cash against ₹20,000 and verify ₹19,000 outstanding. Confirmed draft Stay and unsent conversation text retained across health refresh, then discarded. No charge, live message, or provider reconciliation attempted. Test connection reported unavailable refresh. Pending-operation tests exercise the existing recovery protocol, not a simulated provider outage.
- Chrome viewport checks: 360, 390, 768, 1024, 1366 and 1440 px across Today, list, preview, detail, activity, Inbox, fees, demos, follow-up calendar, team and command menu. Additional management and authentication review. A 720×450 CSS viewport at device scale 2 approximated reflow, not physical browser zoom. A short 360×416 viewport exercised Hindi input, not a physical keyboard.
- npm run build:web with the existing validation-only origin and FOLLOWUP_BUILD_VALIDATION=1, local cap copy, npm run verify:native: 68 web assets, Android/iOS manifest/hash parity. These are deliberately **non-deployable**. Before release set the verified API HTTPS origin, remove validation mode, rebuild and copy, then check devices, signing, provider test recipients and delivery. Do not deploy the current validation bundle.

