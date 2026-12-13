# Feature 02 — design system and application shell

Date: 2026-12-02. Scope: Feature 02 only. No framework, new dependency, backend contract, database schema, production deployment, commit or push was introduced by this feature. Feature 01 and other pre-existing working-tree changes were preserved.

## Status

| Area | Implemented | Tested | Live verified |
| --- | --- | --- | --- |
| Consolidated navy/indigo design tokens, readable typography and shared components | Yes | Automated asset/escaping checks, contrast calculations and browser inspection | No |
| Desktop shell and mobile navigation | Yes | 360, 390, 768, 1024 and 1440 px; keyboard focus trap, Escape and return focus | No |
| Login/onboarding presentation | Yes | Real login; desktop/mobile inspection; onboarding submission not repeated | No |
| API-backed enquiry table/mobile cards and create form | Yes | Real isolated enquiry creation, long name, required-field validation | No |
| List context and stable detail route | Yes | Search persisted across reload; scroll/focus return; detail refresh and Back-to-list navigation | No |
| Overview/activity sections and shared history timeline | Yes | Real QA follow-up saved, rendered and inspected with long text | No |
| Loading/empty/API-error/retry states | Yes | Real request loading, no-match results, stopped local API then successful retry with filters retained | No |
| Existing workspace screens | Preserved | Courses/Sources/Team/Settings/Today read paths and upcoming dialog inspected | No |
| 200% browser zoom and physical mobile keyboard | Responsive styles provided | **Not verified**; see limits below | No |

## What changed

- `tokens.css` is the only theme-value source. Exact brief palette: primary #3157D5, sidebar #17275D, canvas #F4F6FB, surface white, primary text #172033, secondary #3F4B61 and border #E4E8F0. Semantic text colours were darkened for contrast.
- `app.css` owns shared forms, buttons, panels, badges, responsive cards, dialogs, timeline, pagination, feedback and layout. Old `polish.css` overrides were consolidated; the file is now a compatibility comment, not loaded or precached. No new override stylesheet was stacked.
- Bundled `components/ui.js` supplies a consistent SVG outline family, escaped badges/empty states/timeline items, skeletons and resilient list-context storage. Existing toast component respects reduced motion. Components retain semantic labels and text alongside status colour.
- Desktop uses the 252px navy sidebar. Mobile has Today, Enquiries, Dashboard and More. Dashboard deliberately occupies the unavailable Inbox slot: there is no working Inbox yet, and no fake Demos, Payments or WhatsApp destination was added. Administration remains accessible through More. Menu background interaction is disabled, keyboard focus is contained and Escape returns focus.
- Login and onboarding use the same form/panel styles, without development/demo wording. API/session behaviour and password visibility remain intact. Business-facing success messages no longer expose internal GUIDs.
- Enquiries use a compact five-column desktop table and mobile/tablet cards. Search/filter disclosure, reset, count, fixed API sort description, pagination and New enquiry are available. Create form can be opened/closed without clearing draft values.
- List filters, page size, page and scroll position are stored per company/user in sessionStorage with memory fallback. Returning from a detail restores the originating record focus when still present. Server sorting remains next-action-first; no unsupported client-only sort is presented.
- Existing `/leads` and `/follow-ups` routes remain. `/enquiries` and `/today` are aliases. `/leads/<guid>` is a refreshable detail page with Overview and Activity/follow-ups sections. Existing agenda dialogs reuse the same module and native dialog keyboard behaviour. No Demos/Payments section is fabricated before those features exist.
- Agenda reuses the card/table renderers with matching headers. Historical notes use the shared timeline. Actor name is shown for the current user; other actors honestly show name unavailable because the existing history contract supplies only an ID. Audit data is retained in the API/database.
- Service-worker cache version is v40 and includes the new component; API/runtime-configuration caching protections are unchanged.

## Files changed for this feature

Under `frontend/followup_app`:

- `www/assets/css/{tokens,app,polish}.css`
- `www/assets/js/components/{ui,app-shell,toast}.js`
- `www/assets/js/core/router.js`, `www/assets/js/app.js`
- `www/assets/js/features/auth/{auth.view,onboard.view,profile.view}.js`
- `www/assets/js/features/company/company-details.js`
- `www/assets/js/features/leads/{lead-list,lead-create,lead-details,followup-agenda,followup-history}.js`
- `www/assets/js/features/{courses/courses.view,sources/sources.view,team/team.view}.js` (business-facing copy only)
- `www/index.html`, `www/service-worker.js`
- `scripts/check-feature02.mjs`, `scripts/check-frontend.mjs`, `package.json`

Repository documentation: this file and `docs/IMPLEMENTATION_SCOPE.md`. No database migration or backend code change was required for Feature 02.

## Verification actually performed

### Automated

`npm test` passed after final source edits:

- 41 loaded scripts checked for syntax, module/asset/cache references and existing frontend assertions.
- Service-worker cache ownership, API/cross-origin bypass and failed-response protection.
- Existing Feature 01 production-config and scheduling checks.
- Feature 02 escaped HTML, independent tenant/user context, storage quota fallback, card/table rendering, route support, reduced-motion/safe-area CSS and single theme layer.
- Nine ordinary-text contrast pairs all exceed 4.5:1. Ratios: main text/white 16.27, secondary/white 8.79, muted/canvas 5.88, white/primary 6.08, white/sidebar 14.14, success 6.16, warning 6.94, danger 6.56, info 6.21. These are token-pair calculations, not a whole-application accessibility certification.

`npm run build:web` passed with `FOLLOWUP_API_URL=https://api.example.invalid` solely to verify packaging. **The generated dist is not deployable as configured**; rebuild with the real API origin before deployment. No new configuration is needed for normal `npm start`. `git diff --check` passed (line-ending notices only).

### Browser and local API

- Signed in using the isolated Feature 01 QA account; no demo session or fabricated results.
- Created one QA enquiry with a deliberately long name and saved one long follow-up through existing API forms. QA company: `a81dfc7b-8a55-4934-9ce0-beaa565bd3c0`; new enquiry: `ea1a9db6-4b28-41d4-8460-682f584d1ea7`. These local QA records remain; no customer records were intentionally edited or deleted.
- Examined populated enquiry layouts at all five requested widths. Document scroll width equalled client width in each check (1024 viewport had 1009 CSS content pixels due to its vertical scrollbar). Long names and long unbroken note text wrapped without page-level horizontal scrolling.
- Checked mobile menu Shift+Tab wrap, Escape close and return to More; native enquiry dialog Escape returned focus to its originating View enquiry button. New enquiry focuses the first field; missing name is rejected by native validation and focuses that field.
- Search persisted over reload; returning to the list restored record focus. Detail URL loaded actual data after refresh. Overview and Activity switches preserve mounted forms and use pressed-state semantics.
- Observed initial loading states and disabled save controls. No artificial slow-network throttling was performed.
- Empty search was real API zero results. Stopped only the test-owned API process, observed error/retry rather than empty/fake data, restarted it and verified successful retry with the search still intact.
- Existing Courses and Sources returned their expected empty Active lists in the QA institute; Team returned its member; Settings returned profile/company data; Upcoming showed the existing scheduled enquiry and opened its dialog. These are read-path regression checks, not a claim that every CRUD action was repeated.

## Screenshot evidence

Saved under `C:/Users/hacki/Documents/Codex/feature02-screenshots/`:

- `enquiries-desktop-final.jpg`, `enquiries-mobile-final.jpg`: populated real API views.
- `enquiries-360.jpg`, `enquiries-390.jpg`, `enquiries-768.jpg`, `enquiries-1024.jpg`, `enquiries-1440.jpg`: width/long-name checks. Full-page captures can contain the fixed bottom navigation mid-image; final viewport captures are preferred for presentation.
- `empty-1440.jpg`, `empty-390.jpg`: real no-match results.
- `api-error-390.jpg`: actual local API outage.
- `login-1440.jpg`, `login-390.jpg`, `onboard-1440.jpg`, `onboard-390.jpg`.
- `create-validation-390.jpg`, `activity-long-note-390.jpg`: keyboard validation and long history content.

## Remaining checks / limits

- **200% browser zoom is not verified.** The in-app browser ignored Ctrl+plus; measured width and devicePixelRatio stayed unchanged. Responsive width testing is not mislabelled as actual zoom testing. Repeat in Chrome/Edge at an explicitly confirmed 200% zoom before marking this acceptance item passed.
- No physical Android/iOS soft keyboard, native build, screen-reader audit or production verification was performed. Safe-area spacing and 16px mobile inputs are implemented; device keyboard-open behaviour still needs a real device check.
- No fresh tenant/role negative API suite was run for this CSS/frontend-only checkpoint; existing API authorization code and frontend role checks were preserved. No provider/channel setup was added.
- Pagination context implementation is covered structurally, but browser tests used only two QA records (one page); multi-page return behaviour needs a larger isolated dataset.
- Local API emitted sandbox data-protection persistence warnings; this is not production readiness evidence. Production configuration remains governed by Feature 01.
- Test-owned frontend/API processes are stopped after QA. Run the backend and `npm start` again for your own flow test. Do not use the placeholder dist build.

Only Feature 02 was implemented. Feature 03 and later still require explicit user authorization.
