// Only loopback listeners and synthetic requests. No live credentials/database.
import assert from "node:assert/strict";
import http from "node:http";
import { once } from "node:events";
import { createDevServer, isLanIp } from "./dev-server.mjs";

for (const ip of ["192.168.0.110", "10.0.0.1", "172.31.1.1"]) assert.ok(isLanIp(ip));
for (const ip of ["0.0.0.0", "127.0.0.1", "172.32.0.1", "192.168.0.999", "example.com"]) assert.ok(!isLanIp(ip));

async function start(server) {
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  return "http://127.0.0.1:" + server.address().port;
}

const requests = [];
const api = http.createServer(async (req, res) => {
  let body = "";
  for await (const chunk of req) body += chunk;
  requests.push([req.method, req.url, req.headers.authorization, body]);
  res.writeHead(200, { "content-type": "application/json" }).end("{}");
});
let web;
try {
  web = createDevServer(await start(api));
  const url = await start(web);
  const get = (path, options) => fetch(url + path, options);
  assert.equal((await get("/")).status, 200);
  const headers = { origin: url, "content-type": "application/json" };
  const login = { method: "POST", headers, body: '{"sample":true}' };
  assert.equal((await get("/api/auth/login", login)).status, 200);
  const list = "/api/companies/test/leads?page=1";
  assert.equal((await get(list, { headers: { authorization: "Bearer test" } })).status, 200);
  assert.equal((await get("/api/auth/login", { ...login, headers: { origin: "https://example.org" } })).status, 403);
  for (const path of ["/api/whatsapp/webhook/test", "/scalar", "/dev-lan.json", "/health/ready"]) {
    assert.equal((await get(path)).status, 404, path);
  }
  assert.deepEqual(requests, [
    ["POST", "/api/auth/login", undefined, login.body],
    ["GET", list, "Bearer test", ""]
  ]);
  console.log("PASS LAN address validation, UI, API forwarding, origin and route restrictions.");
} finally {
  web?.close();
  api.close();
}
