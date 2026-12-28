# Roadmap implementation and verification checklist

## Functionality repair follow-up (2026-12-13)

F01–F11 implementation, migrations, per-batch local evidence and remaining verification gates are tracked in [FUNCTIONALITY_REPAIRS.md](FUNCTIONALITY_REPAIRS.md). The table below is earlier roadmap evidence; do not interpret its counts as a fresh full-suite rerun. Repair implementation and scoped tests do not change the **NOT release-cleared** decision. Live provider, physical-device and full browser matrix verification remain separate.

Updated 2026-12-13. Implemented is not synonymous with production verified. Existing per-feature reports remain the detailed historical evidence. Test counts below describe the latest recorded local runs, not browser or device coverage. No production deployment has been performed.

| Feature | Implemented scope | Tested locally | Live verified |
| --- | --- | --- | --- |
| 01 Reliability | Scheduling/status invariants, concurrency, configuration | 23 assertions | No |
| 02 Shared UI | Shared tokens, shell, login, lists and mobile navigation | Frontend suite; partial visual checks | No; complete responsive matrix pending |
| 03 Accounts | Recovery, invitations, revocation and capabilities | 48 assertions | Recovery delivery pending |
| 04 Applicants | Shared contacts, separate enquiries and additive backfill | 50 assertions | No |
| 05 Data transfer | CSV/XLSX mapping, durable import, protected export | 38 assertions | No |
| 06 Daily workspace | Queues, outcomes, detail and timeline | 40 assertions | No |
| 07 Education | Intakes, demos, stages and admission | 28 assertions | No |
| 08 Reminders | Durable jobs, notifications and push path | 35 assertions; local transport | Supported-client push pending |
| 09 Capture | Public form, assignment and replay handling | 32 assertions | Public HTTPS form pending; Meta explicitly deferred |
| 10 Finance | Ledger, manual receipts, provider adapter, payments workspace | 41 assertions; real QA browser list/detail read | Razorpay sandbox/provider verification pending |
| 11 WhatsApp | Official adapter, consent, inbox and thread permissions | 31 assertions; test transport | Authorized recipient/provider events pending |
| 12 Automations | Four predefined flows, caps and eligibility checks | 23 assertions; test transport | Provider activation and authorized sends pending |
| 13 Reporting | Filtered outcome/ledger reporting and drill-downs | 41 assertions | No |
| 14 Institute setup | Checklist, handover and membership switching | 32 assertions | No |
| 15 Release | Health/configuration, build guardrails and operator runbook | 26 isolated journey/restore/HTTP assertions; partial UI | NOT release-cleared |

## Gap fixes in this review

- Added a standalone Payments navigation/route and API-backed account list. Tenant and assigned-only visibility are enforced server-side. Search, balance filter, pagination and per-user/per-tenant list context are supported.
- Amounts come from ledger entries; Razorpay test evidence is excluded from real collections. Details retain manual/provider evidence and independent admission state. No new migration was required.
- Added five finance workspace checks for reconciliation, tenant/assigned scope, validation and empty results. Feature10 now passes 41 assertions.
- Added an optional isolated Feature15 browser host (`--serve`) using real API authentication and synthetic data, not mock sessions.
- Updated Capacitor CLI to 8.7.1; native runtime packages remain 8.5.1. Current full npm audit reports two moderate development-tree findings (glob/minimatch), no high/critical findings. No forced major override was applied.

## Browser verification on 2026-12-13

Using native Chrome against the isolated API/UI on ports 55455/55456: real login succeeded; Today empty queue loaded; Payments list displayed the synthetic student's INR 20,000 fee, INR 1,000 manual collection/deposit and INR 19,000 outstanding. Opening fee details loaded the matching ledger, manual receipt and disabled unconfigured test payment link. A desktop screenshot was inspected inline. This is not full responsive, keyboard, offline or device certification; no new saved screenshot artifact is claimed.

## Remaining gates (not silently marked complete)

- Domain/DNS/HTTPS and production host/CORS/secret configuration, deployment and external smoke testing. `.invalid` artifacts are build-validation only and must never be deployed.
- Android SDK, signed APK and emulator/physical-device testing; iOS requires a suitable signing/Xcode/device environment. Capacitor asset sync alone does not prove either release.
- Configured recovery delivery, Razorpay sandbox events, official WhatsApp recipient tests and supported web-push delivery. Obtain credentials and recipient authorization before these tests.
- Full authenticated UI journey at 360/390/768/1024/1440 widths, 200% zoom, keyboard/long-content/error/network-interruption checks and installed PWA behavior. Previous saved screenshots cover login only.
- Remaining development dependency advisories; NuGet audit was blocked by TLS/security-package failure and has not been declared clean.
- Production backup retention, offsite encryption, keyring/certificate recovery, alert routing and measured operational RPO/RTO. Isolated database dump/restore verification already passed; it does not prove production operations.

See `../FEATURE15.md` and `RELEASE_RUNBOOK.md` for commands, configuration and historical evidence. No claims of offline writes, live communication delivery, verified paid admission from legacy Won, or complete production readiness are made.
