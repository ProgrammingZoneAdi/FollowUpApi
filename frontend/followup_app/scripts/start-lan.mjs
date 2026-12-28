import { readFileSync } from "node:fs";
import { networkInterfaces } from "node:os";
import { spawn } from "node:child_process";
import { createDevServer, isLanIp } from "./dev-server.mjs";

const port = 5173;
let ip;
try {
  ({ ip } = JSON.parse(readFileSync(new URL("../dev-lan.json", import.meta.url), "utf8").replace(/^\uFEFF/, "")));
} catch {
  console.error('Check dev-lan.json. Expected JSON like { "ip": "192.168.0.110" }.');
  process.exit(1);
}

const available = Object.values(networkInterfaces()).flat()
  .filter(adapter => !adapter.internal && isLanIp(adapter.address))
  .map(adapter => adapter.address);
if (!available.includes(ip)) {
  console.error("Update ip in dev-lan.json with this laptop's Wi-Fi IPv4 address, then restart npm start.");
  console.error("Private addresses detected: " + (available.join(", ") || "none — connect to Wi-Fi first."));
  process.exit(1);
}

const url = "http://" + ip + ":" + port + "/";
const server = createDevServer();
server.on("error", error => {
  console.error(error.code === "EADDRINUSE"
    ? "Port 5173 is already in use at " + ip + ". Stop the previous frontend with Ctrl+C."
    : "Cannot start AdmitOrbit on " + url + " (" + error.code + "). Check dev-lan.json and your Wi-Fi.");
  process.exitCode = 1;
});
server.listen(port, ip, () => {
  console.log("AdmitOrbit · laptop and phone on the same trusted Wi-Fi: " + url + "#/login");
  console.log("Development HTTP only. Use demo data. Ctrl+C stops access. IP changed? Edit dev-lan.json.");
  if (!process.argv.includes("--no-open")) {
    const launcher = { win32: "explorer.exe", darwin: "open", linux: "xdg-open" }[process.platform];
    if (launcher) spawn(launcher, [url], { stdio: "ignore", windowsHide: true })
      .on("error", () => console.warn("Open the URL above in your browser."));
  }
});
