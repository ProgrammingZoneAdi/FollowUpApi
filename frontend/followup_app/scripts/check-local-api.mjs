import { setTimeout as delay } from "node:timers/promises";

// The LAN server is same-origin. Only the optional local-only server needs CORS.
import { apiOrigin as apiBaseUrl } from "./dev-server.mjs";
const origin = "http://localhost:5173";
const probe = (path, options = {}) => fetch(new URL(path, apiBaseUrl), {
  ...options, redirect: "error", signal: AbortSignal.timeout(3000)
});

console.log("Checking FollowUp API at " + apiBaseUrl + " ...");
let problem;
for (let attempt = 0; attempt < 15; attempt++) {
  try {
    const ready = await probe("/health/ready");
    if (!ready.ok) {
      problem = "API not ready (HTTP " + ready.status + "). Check PostgreSQL, pending migrations and the dotnet run terminal.";
      break;
    }
    if (!process.argv.includes("--local")) { problem = null; break; }
    const login = await probe("/api/auth/login", {
      method: "OPTIONS",
      headers: {
        Origin: origin,
        "Access-Control-Request-Method": "POST",
        "Access-Control-Request-Headers": "content-type,authorization"
      }
    });
    problem = login.ok && login.headers.get("access-control-allow-origin") === origin
      ? null : "Login preflight failed. Start FollowUpApi with the Development http profile.";
    break;
  } catch {
    problem = "Cannot reach " + apiBaseUrl + ". Start dotnet run in FollowUpApi and leave it running.";
    await delay(1000);
  }
}
if (problem) {
  console.error(problem + " Then retry npm start.");
  process.exitCode = 1;
} else {
  console.log("AdmitOrbit API ready.");
}
