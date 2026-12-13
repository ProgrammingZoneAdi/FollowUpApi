# FollowUp release/operator runbook

Status: pre-release validation, not a live deployment. The user has no domain yet.
Never deploy the `https://api.release-validation.invalid` build. Do not enable real sends for QA data.

## Build and release gate

1. Use .NET 10 SDK, Node/npm matching the lockfile, PostgreSQL and the existing architecture. Restore with repository `NuGet.Config`; `npm ci` in `frontend/followup_app`. Keep registry audit checks enabled in normal release CI. Local sandbox restore used an APPDATA override; do not copy that workaround into a running server.
2. Run `dotnet build -c Release`, the feature console checks under `tests` (03–08 require `--database`), and `npm test`. Database suites create isolated local databases using configured local credentials; never point them at production. Feature15 must run from repository root and needs PostgreSQL 18 client tools at its documented local path.
3. Publish with `dotnet publish -c Release -o artifacts/release-qa/publish`. The project excludes frontend, docs, tests, test mail and artifacts from server content. Review publish contents and scan secrets before distribution. Build success is not proof of runtime configuration.
4. Set `FOLLOWUP_API_URL` to the final HTTPS API origin, then run `npm run build:web`. The generated `dist/release-manifest.json` records asset SHA256 hashes and `offlineWrites:false`. Production CSP is restricted to that API origin. Never place server keys in runtime-config.js.
5. Run `npx cap sync android` after every final web build. Compare native public assets against the manifest. Install/configure the official Android SDK, build and test a signed candidate on an authorized physical device. Do not treat sync success as APK success. iOS needs a Mac/Xcode, signing and device verification separately.
6. Re-run npm/NuGet vulnerability audits. Do not use `audit fix --force` or a framework migration as an unexplained release fix. Remaining build-tool advisories require review; runtime audit alone is not a complete supply-chain clearance.

## Production configuration (server-side only)

- Set ASPNETCORE_ENVIRONMENT=Production and a dedicated least-privilege PostgreSQL connection, JWT key/issuer/audience. Migration credentials should be separate from runtime credentials.
- `AllowedHosts`: exact API hostnames, semicolon-separated. `Cors:AllowedOrigins`: exact frontend HTTPS origins, no paths or wildcard. Enable only the native origins actually shipped via `Cors:AllowedNativeOrigins`.
- `Reminders:KeyRingPath`: persistent protected directory, outside the public site. `DataProtection:CertificateThumbprint`: certificate with private key accessible only to the application identity. Back up both keys and certificate/private key securely. A thumbprint passing config validation does not prove the certificate exists or can decrypt old data.
- Configure exact `Capture:PublicFrontendUrl`, `Recovery:FrontendOrigin`, and push public API origin when enabled. SMTP recovery requires an actual configured channel; TestPickup is development-only. Disabled delivery is not working recovery.
- Configure provider credentials on the server/tenant settings only. Verify test merchant/account bindings, WhatsApp consent/templates and push recipients before activation. Do not log passwords, authorization headers, raw webhook bodies, reset links or query tokens.
- For trusted reverse proxies, list only their IPs under `ReverseProxy:KnownProxies`. Never clear trusted-proxy restrictions to accept arbitrary forwarded headers.

## IIS and HTTPS deployment gate

Install the .NET 10 hosting bundle and IIS configuration appropriate to the published app. Use a dedicated app-pool identity and restrictive folder/certificate ACLs. Bind the final domain and valid HTTPS certificate; expose only intended HTTP(S) ports. PostgreSQL must not be publicly exposed. Configure the frontend host to serve the built static assets, hash routes and service worker without caching runtime configuration indefinitely.

The app returns 426 for non-development HTTP requests except liveness. Forwarded headers must reflect HTTPS only from a trusted proxy. Confirm HTTPS, CORS preflight, real login/session expiry, webhook reachability and caching on the actual deployment before opening access. Keep IIS/edge request logs free of sensitive query strings. Review middleware/hosting logs and retention with the operator.

## Monitoring

- `/health/live`: process liveness only, not database or provider health.
- `/health/ready`: database connectivity and no pending EF migrations, generic failure response.
- Authenticated Owner/Admin `/api/companies/{id}/operations`: tenant queue failure/unknown counts and process-local worker heartbeat. Running means a cycle completed, not that any provider delivered a message. Disabled/Starting/Failed/Stale require operator interpretation.
- Keep required workers alive under the hosting process lifecycle. IIS idle shutdown or recycling can delay work; configure always-on behavior and alert on stalled queues. Leases recover interrupted work, but unknown external outcomes must be reconciled, never blindly resent.
- Recovery email queue is currently in-memory best-effort. An interrupted recovery request may need to be requested again; do not describe it as durable delivery.

## Database changes and recovery boundary

Feature15 adds no schema migration. Existing selected-feature migrations through `20261211163536_InstituteSetupAndHandover` must be reviewed before deployment. Generate and review an idempotent EF SQL migration script for the exact deployment baseline. Record applied migration IDs and a pre-change backup; do not automatically run Down migrations on live data.

Demonstrated local restore: Feature15 uses `pg_dump --format=custom --no-owner --no-acl`, creates a fresh isolated database, and runs `pg_restore --exit-on-error --no-owner --no-acl`. Every public-table row is sorted and SHA256-reconciled, with migration history and pending durable signals checked. This proves that fixture restore, not production disaster recovery, offsite retention, private-key restore or external-provider reconciliation.

Production procedure, requiring explicit operator approval:

1. Record release version, migration baseline, backup timestamp and provider checkpoints. Pause writes and workers before a consistency-sensitive cutover.
2. Back up the database plus persistent Data Protection keyring, encryption certificate/private key and required server configuration. Encrypt backups outside the public site and keep a separate offsite copy. Never include live backups in git or the browser bundle.
3. Restore into a NEW isolated database first, with outbound provider sends disabled. Reconcile counts, financial ledger totals, migration IDs and key decryption. Validate retention/RPO/RTO with the owner.
4. On failure, stop traffic and all workers, preserve failed-state evidence, and assess whether the previous binary is compatible with the current schema. Do not blindly restore over newer receipts or provider events.
5. If database rollback is approved, restore the pre-change backup to a fresh target and reconcile all payments/messages/webhooks occurring after that backup before switching connections. External sends/payments cannot be rolled back by restoring PostgreSQL. Preserve and reconcile Unknown states.
6. Smoke-test restored login, tenant isolation, ledger totals and pending jobs before reopening traffic or enabling workers. Document data lost since the backup, if any.

## Honest pilot scope

Cached shell is not offline data entry. There is no verified broad offline sync or saved-draft guarantee. Manual call/WhatsApp launches are not delivery evidence; manual cash/bank receipts remain labelled manual. Provider test-transport checks are not real Razorpay/Meta/web-push delivery. Record live provider, physical Android/PWA and iOS evidence separately.

References: [ASP.NET Core trusted proxy guidance](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0), [Capacitor environment setup](https://capacitorjs.com/docs/v8/getting-started/environment-setup), [Capacitor security advisory](https://github.com/advisories/GHSA-rvm3-566m-v7fv).
