# Feature 03 — account recovery, sessions and permissions

Updated 2026-12-03. Only Feature 03 is authorized; no commit, push or deployment performed.

## Checklist

| Scope | Implemented | Tested | Live verified |
| --- | --- | --- | --- |
| Short-lived hashed reset/invitation tokens, single-use serializable redemption | Yes | Isolated PostgreSQL expiry/reuse/concurrent reset tests | No |
| Password reset/change security-version revocation | Yes | Server session validator rejects prior version | No |
| Active account/membership and assigned enquiry protection | Yes | Two tenants, restricted counsellor, removed staff | No |
| Explicit capability contract | Yes | Role matrix and live tenant capability checks | No |
| Generic recovery response and request rate limits | Yes | HTTP generic response, recovery 429/Retry-After, invitation 401 | No |
| SMTP and explicitly labelled local test delivery | Yes | Local pickup for reset/invitation | SMTP not configured/tested |
| Recovery, reset, invitation, session-expired and team UI | Yes | Syntax/module/cache regression checks | Browser interaction/screenshots pending |
| Additive database migration | Yes | Fresh isolated database migration | Existing application DB not migrated |

## Changed source

- `Common/AccountSecurity.cs`, `AccountSecurityRegistration.cs`, `Capabilities.cs`, `CapabilityAccess.cs`: token/password rules, server session checks, rate controls and tenant-scoped capabilities.
- `DataContext/Entities/AppUser.cs`, `AccountToken.cs`, `AppDbContext.cs`: security version and hashed one-time tokens.
- `Domain/Managers/AuthManager.cs`, `JwtTokenService.cs`, `CompanyAccessService.cs`: version claim/revocation, ambiguous-login rejection and active-user membership verification.
- `Domain/Managers/AccountRecoveryManager.cs`, `RecoveryDelivery.cs`, `RecoveryQueue.cs`: reset, invitations and delivery.
- `Features/Authentication/AccountRecoveryEndpoints.cs`, `AccountRecoveryRequests.cs`, login/change-password endpoints, `Program.cs`: routes, dependency registration and rate limits.
- `Features/CompanyUsers/CompanyUserEndpoints.cs`: legacy direct-add route returns an actionable conflict; use invitations instead of collecting permanent passwords.
- Frontend `features/auth/recovery.view.js`, `auth.view.js`, `change-password.js`, `features/team/team.view.js`, `core/router.js`, `core/storage.js`, `core/api-client.js`, `app.js`, `index.html`, `service-worker.js`: shared-form UI, query-aware hash routes and session expiry. Existing tokens stay in the established session storage architecture; recovery tokens are not persisted there.
- `Migrations/20261202173157_AccountRecoverySessions*`, model snapshot; `tests/Feature03`; `.gitignore`; scope note.

## Contracts and compatibility

- Reset links expire after 15 minutes; invitations after 24 hours. Only SHA-256 hashes of 32-byte random tokens are stored in the database. Consuming a reset increments SecurityVersion; all older sessions and reset tokens for that version are rejected.
- All protected requests require an active user, a matching security version and an active membership in an active company. Tenant operations additionally recheck that company's membership/role; assigned-only enquiry restrictions remain in the existing managers.
- Old JWTs without a security_version claim must sign in again after deployment. Password change also signs out the current browser.
- Existing staff roles and enquiry IDs are retained. Existing users accepting invitations must provide their current password and exact matching email/mobile. Invitations do not reset or merge a global user account.
- Intentional security contract change: POST `/api/companies/{companyId}/users` remains present but returns 409 to authorized owners/admins with the invitation route. Old clients/scripts that directly add staff must migrate to POST `/api/companies/{companyId}/invitations` followed by user acceptance. Other team list/role/deactivation routes remain.
- New public routes: GET `/api/auth/recovery-configuration`, POST `/api/auth/forgot-password`, `/reset-password`, `/accept-invitation`. POST bodies use email or token/password as appropriate. GET `/api/companies/{companyId}/capabilities` returns only the authenticated member's permitted capabilities.
- Error states: 400 invalid/expired/reused link or invalid password; 401 invalid session; 403 role/tenant denied; 409 concurrent change/identity collision; 429 rate limit with Retry-After; 503 recovery delivery disabled. Disabled delivery is account-independent.

## Capability contract

Owner: all defined capabilities. Admin: enquiries.export, contacts.edit, finance.collect, team.manage. Counsellor/Staff: none of these privileged capabilities, while retaining existing assigned-enquiry work. Owner-only: contacts.merge, finance.adjust, integrations.manage. Unknown capabilities deny by default.

`HasCapabilityAsync` queries live tenant membership; invitation authorization uses it. Existing staff administration remains Owner/Admin protected. Export/merge/finance/integration modules do not yet exist and were not implemented under Feature 03; their future write/export handlers must use this server guard, not merely hide UI controls.

## Database rollout

The migration adds AppUsers.SecurityVersion (bigint, default 0) and AccountTokens with a unique token-hash index. It does not rewrite identities or existing enquiry/history IDs. A read-only audit of the existing local database found 0 duplicate normalized email groups, 0 duplicate normalized mobile groups and 0 duplicate membership pairs. No account identity unique constraints were introduced; duplicates on another environment must be audited/reviewed there, never automatically merged.

Back up the target database, stop the old API, review the additive migration, then run `dotnet ef database update` against the intended configured database before starting the new API. This command has NOT been run against the user's existing application database. Test databases named `followup_feature03_qa_*` were created locally and retained; do not confuse them with production. No database was dropped.

Rollback is not automatic: migration Down deletes token records and the version column. Do not execute it without backup/recovery review. Prefer a forward fix; if rolling back application code, rotate the JWT signing key and invalidate sessions to avoid accepting revoked tokens.

## Delivery configuration (server-side only)

Default: Recovery:DeliveryMode = Disabled, with honest setup-required UI/503.

Development test mode:

```text
Recovery__DeliveryMode=TestPickup
Recovery__FrontendOrigin=http://localhost:5173
```

TestPickup is rejected outside Development. It writes labelled JSON messages to `.local-security-mail` under the API content root, outside the frontend web root and ignored by Git. These contain secret temporary links: restrict access and remove expired test mail using normal reviewed housekeeping. No actual email is sent.

Production SMTP requirements:

```text
Recovery__DeliveryMode=Smtp
Recovery__FrontendOrigin=https://YOUR-FRONTEND-DOMAIN
Recovery__Smtp__Host=YOUR-SMTP-HOST
Recovery__Smtp__Port=587
Recovery__Smtp__From=YOUR-VERIFIED-SENDER
Recovery__Smtp__Username=YOUR-SMTP-USERNAME
Recovery__Smtp__Password=YOUR-SMTP-SECRET
```

Set these through server environment/secret storage, never frontend runtime config or committed files. STARTTLS and platform certificate validation are mandatory; implicit TLS port 465 is not supported by this adapter. Sender/domain verification and provider permissions remain external setup. No SMTP credentials were supplied and no live delivery was attempted.

Rate policies are process-local fixed windows per remote IP: login 30, recovery 5, token-redemption 30 and invitations 20 per 15 minutes. Multiple instances need shared edge/distributed limits. Do not trust arbitrary forwarded headers; configure trusted proxy handling before relying on client-IP limits behind IIS/reverse proxies. Dispatch uses a bounded best-effort in-memory queue; a process restart can discard pending recovery requests. Users can request again; this is not a durable notification outbox.

## Actual verification

- `dotnet build --no-restore`: succeeded, 0 warnings/errors.
- `dotnet run --project tests/Feature03/Feature03.csproj --no-restore -- --database`: 46 checks passed. Uses only local PostgreSQL, audits existing identities read-only, creates a separate QA database and applies migrations there. Includes generic-response HTTP equality, recovery 429, invitation authentication, server session-version validation, token expiry/reuse/concurrency, tenant/counsellor isolation and local test pickup.
- `dotnet run --project tests/Feature01/Feature01.csproj --no-restore`: 23 checks passed.
- Frontend `npm test`: all four existing scripts passed (42 scripts parsed/module loaded; cache, config, validation, contrast and route/layout structural regressions).
- `git diff --check`: no whitespace errors; Windows line-ending warnings only.
- Browser tool returned “Local browser access is unavailable for this chat.” No new screenshots, keyboard traversal, 200% zoom or desktop/mobile visual verification claimed. Browser end-to-end login/reset acceptance is still pending; server and HTTP checks are not a substitute.
- Live provider delivery, production migration/deployment, multi-instance rate limiting and real-device testing remain unverified.

The Sites skill was used in local-only mode to preserve the existing HTML/CSS/jQuery architecture/shared form design. No Site was registered or published.
