# FollowUp cross-platform frontend

This client is intentionally separate from the ASP.NET Core API. It uses:

- HTML and CSS for the UI
- jQuery 4 for DOM events and API requests
- a small feature-based SPA router
- a PWA manifest and service worker for installable web delivery
- Capacitor 8 native shells for Android and iOS

## Structure

```text
followup_app/
├── android/                    # Generated Capacitor Android project
├── ios/                        # Generated Capacitor iOS project
├── scripts/
│   └── copy-vendor.mjs
├── www/
│   ├── assets/
│   │   ├── css/                # Design tokens and application styles
│   │   ├── icons/
│   │   └── js/
│   │       ├── components/     # Shared application shell and toast
│   │       ├── core/           # API, router, storage and HTML helpers
│   │       └── features/       # Feature-owned UI and data
│   ├── index.html
│   ├── manifest.webmanifest
│   └── service-worker.js
├── capacitor.config.json
└── package.json
```

The feature-first layout follows the useful part of VektorPlatform's convention:
shared infrastructure stays in `core`/`components`, while each business feature
owns its screen and data adapter.

## Run on the laptop and a phone (development)

1. Connect both to a trusted private Wi-Fi network. On the laptop use `ipconfig` to find the Wi-Fi IPv4 address.
2. Edit only **dev-lan.json** in this folder: set `ip` to the laptop address, without http:// or a port.
3. Run `dotnet run` from the FollowUpApi project. In this folder install dependencies once with `npm ci`, then run `npm start`.
4. Open the printed http://IP:5173/#/login in the phone browser. Sign in again with demo credentials. The browser URL changes when your IP changes, so saved sessions/drafts from the old address do not follow.
5. Stop with Ctrl+C in the frontend terminal. After changing the IP restart just `npm start`. For laptop-only use `npm run start:local`.

The development server binds only the private IPv4 address selected. It serves www and forwards the API paths used by the app to the local .NET development server (127.0.0.1:5211).
No router forwarding, database or additional API port is required. If prompted, allow Node on private networks only.
HTTP traffic is unencrypted; use test data only. Push and service workers require a secure context. For production build with FOLLOWUP_API_URL set to a verified HTTPS API origin; dev-lan.json is not a release setting.

## Android

Install Android Studio and its SDK, then:

```powershell
npm run sync
npm run open:android
```

Build and sign the application from Android Studio.

## iOS

The iOS project can live in this repository, but compiling/signing it requires
macOS, Xcode, CocoaPods and an Apple developer configuration:

```bash
npm run sync
npm run open:ios
```

## Important boundaries

Capacitor wraps this web UI in native applications. It is suitable for a
form/dashboard-oriented CRM such as FollowUp. Device-heavy experiences, complex
animations, or extensive offline processing may be better implemented in Flutter
or native code.

Never keep database credentials, API keys or production tokens in this frontend.
Only public runtime configuration belongs here.
