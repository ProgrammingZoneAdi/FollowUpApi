// Development only. build-web.mjs replaces this file in production.
// On Wi-Fi the web server proxies API requests, so a phone never calls its own localhost.
const devHost = window.location?.hostname;
const loopback = !devHost || ["localhost", "127.0.0.1", "[::1]"].includes(devHost);
window.FollowUpRuntime = {
  environment: "development",
  apiBaseUrl: loopback ? "http://localhost:5211" : window.location.origin
};

// Non-HTTPS Wi-Fi pages may lack the UUID shortcut. Preserve unique operation
// keys for the existing retry and draft flows using browser-generated random bytes.
if (!loopback && window.crypto?.getRandomValues && !window.crypto.randomUUID) {
  window.crypto.randomUUID = function () {
    const bytes = window.crypto.getRandomValues(new Uint8Array(16));
    bytes[6] = (bytes[6] & 0x0f) | 0x40;
    bytes[8] = (bytes[8] & 0x3f) | 0x80;
    const hex = Array.from(bytes, b => b.toString(16).padStart(2, "0")).join("");
    return [hex.slice(0,8), hex.slice(8,12), hex.slice(12,16), hex.slice(16,20), hex.slice(20)].join("-");
  };
}
