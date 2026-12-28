(function (window) {
  "use strict";

  window.FollowUp = window.FollowUp || {};
  const runtime = window.FollowUpRuntime || {};
  const hostname = window.location?.hostname || "";
  const local = /^(localhost|127\.0\.0\.1|\[::1\]|192\.168\.\d+\.\d+|10\.\d+\.\d+\.\d+|172\.(1[6-9]|2\d|3[01])\.\d+\.\d+)$/.test(hostname);
  let configurationError = "";
  try {
    const url = new URL(runtime.apiBaseUrl);
    if (!["development", "production"].includes(runtime.environment)) throw new Error();
    if (url.username || url.password || url.search || url.hash || url.pathname !== "/") throw new Error();
    if (runtime.environment === "development" && (!local || !["http:", "https:"].includes(url.protocol))) throw new Error();
    if (runtime.environment === "production" && (url.protocol !== "https:" || /^(localhost|127\.|\[::1\])/.test(url.hostname))) throw new Error();
  } catch {
    configurationError = "Application configuration is missing or invalid. Ask your administrator to build with an explicit HTTPS API URL; production cannot use a local development API.";
  }
  if(runtime.validationOnly)configurationError="Non-deployable validation artifact. Configure verified production domains and rebuild without FOLLOWUP_BUILD_VALIDATION before release.";
  window.FollowUp.config = {
    appName: "AdmitOrbit",
    apiBaseUrl: runtime.apiBaseUrl || "",
    configurationError,
    environment: runtime.environment,
    useMockData: false,
    requestTimeoutMs: 20000,
    endpoints: {
      onboard: "/api/company/onboard",
      login: "/api/auth/login",
      dashboard: "/api/dashboard",
      leads: "/api/leads",
      createLead: "/api/leads"
    }
  };
})(window);
