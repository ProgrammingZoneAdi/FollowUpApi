# FollowUp UI review — 13 December 2026

Frontend-only work on the repaired checkout. No schema migration, credential, production write, deployment or new framework. Local Manrope Latin with system fallbacks; see assets/fonts/LICENSE. Deep green primary actions, neutral surfaces, grouped navigation, keyboard focus and mobile action layouts.

## Implementation map

Relative to frontend/followup_app/www:

- assets/css/{tokens,app}.css, assets/fonts/, assets/icons/app-icon.svg, index.html, manifest.webmanifest, service-worker.js: typography, controls, responsive layout, branding and shell caching.
- assets/js/components/{app-shell,ui}.js: navigation, account and shared controls.
- assets/js/features/leads/{workspace,lead-list,lead-create,lead-details,education,finance,whatsapp}.js: Today queues and outcome, filtered enquiries, focused creation and detail, agenda, fee/receipt actions and inbox.
- assets/js/features/dashboard/outcomes.js: four dominant metrics, more filters, subordinate measures and authorized drill-down.
- assets/js/features/leads/{automations,capture,data-transfer}.js, company/setup.js, auth/{auth,onboard,profile}.view.js under features, and courses, sources and team list/view modules: setup, guided administration and authentication. Other views inherit shared styling; not every subview was independently exercised.

## Verified locally

- From frontend/followup_app run npm test. Passed 55-script loading and references, cache bypass/fallback, configuration, escaping, membership/session isolation, exact INR, reminders, operation identity and draft guards. Nine palette text pairs passed (5.64–16.18:1); not a full WCAG audit.
- From API root set FOLLOWUP_PG_BIN to PostgreSQL's bin directory, then dotnet run --project tests/Repairs --no-restore (21 passed) and dotnet run --project tests/Feature15 --no-restore -- --serve (isolated journey, restore and browser host). Use only isolated QA databases. Synthetic repair database retained. Host stopped after review.
- In the browser, create a fresh enquiry, log Interested with future callback, select intake, book demo, save pending admission, check Payments, record a manual cash token, then inspect ledger and Dashboard > Net collections. Observed ₹1,23,456.78 commitment, ₹1,000 token and ₹1,22,456.78 balance. Drill-down total ₹2,000 includes a separate seeded ₹1,000. Pending admission initially needed manual refresh; automatic tab refresh added but not re-exercised on a second new admission.
- Main layouts measured at 360/390/768/1024/1440 with no document-wide overflow in checked states. Verified mobile menu Enter/Escape focus return, empty queue, paused inbox, long course and compact Team at 390. Gallery uses a progressing synthetic dataset, not identical snapshots; two mobile baselines unavailable.
- FOLLOWUP_BUILD_VALIDATION=1 and FOLLOWUP_API_URL=https://api.release-validation.invalid: npm run build:web, npx cap copy, npm run verify:native passed (67 assets). NOT deployable. Rebuild with approved HTTPS config before release.

## Still to verify

Repeat the journey at actual 200% zoom and keyboard-only, with device keyboard, screen reader and large lists. Exercise denied roles, offline and API errors, populated WhatsApp and interrupted responses in browser; lost receipt and message responses were covered by isolated regression tests, not live providers or browser network injection. Verify native builds on hardware separately. No offline writes promised.
