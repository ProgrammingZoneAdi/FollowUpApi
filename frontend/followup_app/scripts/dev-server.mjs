// Development only: expose the web app and its client API on one private IPv4.
// Kestrel, its diagnostic endpoints and the database stay on the laptop.
import http from "node:http";
import { isIPv4 } from "node:net";
import { fileURLToPath } from "node:url";
import httpServer from "http-server";

export const apiOrigin = "http://127.0.0.1:5211";

export function isLanIp(ip) {
  return typeof ip === "string" && isIPv4(ip) &&
    /^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)/.test(ip);
}

const apiRoutes = /^\/api\/(auth|account|company|companies|public)\/[a-zA-Z0-9_./-]+$/;
const pick = (headers, keys) => Object.fromEntries(keys.filter(k => k in headers).map(k => [k, headers[k]]));

function proxy(req, res, api) {
  const headers = pick(req.headers, ["accept", "authorization", "content-type", "content-length"]);
  headers["x-forwarded-for"] = req.socket.remoteAddress;
  headers["x-forwarded-proto"] = "http";
  const upstream = http.request(api, { method: req.method, path: req.url, headers }, response => {
    const outgoing = pick(response.headers, ["content-type", "content-length", "content-disposition", "retry-after", "www-authenticate"]);
    res.writeHead(response.statusCode, { ...outgoing, "cache-control": "no-store" });
    response.on("error", () => res.destroy());
    response.pipe(res);
  });
  upstream.setTimeout(60000, () => upstream.destroy(new Error("Development API timeout")));
  upstream.on("error", () => {
    if (res.headersSent || res.destroyed) return res.destroy();
    res.writeHead(502, { "content-type": "application/json", "cache-control": "no-store" });
    res.end(JSON.stringify({ success: false, message: "API unavailable. Check dotnet run on the laptop before retrying." }));
  });
  res.on("close", () => { if (!res.writableFinished) upstream.destroy(); });
  req.pipe(upstream);
}

export function createDevServer(api = apiOrigin) {
  const files = httpServer.createServer({
    root: fileURLToPath(new URL("../www/", import.meta.url)),
    cache: -1, showDir: "false", showDotfiles: false
  });
  return http.createServer((req, res) => {
    const host = req.socket.localAddress + ":" + req.socket.localPort;
    res.setHeader("X-Content-Type-Options", "nosniff");
    if (req.headers.host !== host || (req.headers.origin && req.headers.origin !== "http://" + host)) {
      res.writeHead(403).end();
      return;
    }
    const path = req.url.split("?")[0];
    if (apiRoutes.test(path) && !path.includes("..") && !path.includes("//")) {
      proxy(req, res, api);
      return;
    }
    if (path.startsWith("/api") || !["GET", "HEAD"].includes(req.method)) {
      res.writeHead(404).end();
      return;
    }
    files.server.emit("request", req, res);
  });
}
