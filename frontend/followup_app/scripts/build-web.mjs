import fs from "node:fs";
import path from "node:path";
import crypto from "node:crypto";

// Never build a deployable artifact with an implicit development endpoint.
const apiBaseUrl = process.env.FOLLOWUP_API_URL;
let url;
try { url = new URL(apiBaseUrl); } catch { throw new Error("Set FOLLOWUP_API_URL to the production HTTPS API origin."); }
if (url.protocol !== "https:" || /^(localhost|127\.|\[::1\]|10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)/.test(url.hostname)
    || url.username || url.password || url.pathname !== "/" || url.search || url.hash)
  throw new Error("FOLLOWUP_API_URL must be a public HTTPS origin, without credentials, path, query or fragment.");
const destination = path.resolve("dist");
if (!fs.existsSync('capacitor.config.json') || path.dirname(destination) !== process.cwd() || path.basename(destination) !== 'dist')
  throw new Error('Run this build only from the Capacitor project root.');
if (fs.existsSync(destination) && fs.lstatSync(destination).isSymbolicLink()) throw new Error('Refusing linked dist directory.');
// dist is a generated, fixed workspace child. A clean rebuild cannot retain obsolete demo assets.
fs.rmSync(destination, { recursive: true, force: true });
fs.mkdirSync(destination, { recursive: true });
fs.cpSync("www", destination, { recursive: true });
const indexPath = path.join(destination, 'index.html');
fs.writeFileSync(indexPath, fs.readFileSync(indexPath, 'utf8').replace("connect-src 'self' http: https:;", `connect-src 'self' ${url.origin};`));
fs.writeFileSync(path.join(destination, "assets/js/runtime-config.js"),
  "window.FollowUpRuntime = " + JSON.stringify({ environment: "production", apiBaseUrl: url.origin }) + ";\n");
const manifest = [];
function scan(dir) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const file = path.join(dir, entry.name);
    if (entry.isSymbolicLink()) throw new Error('Linked release asset not allowed');
    if (entry.isDirectory()) { scan(file); continue; }
    const relative = path.relative(destination, file).replaceAll('\\', '/');
    if (/(^|\/)(mock[^/]*|demo-data[^/]*|secrets\.json|appsettings[^/]*|\.env)$/i.test(relative)) throw new Error('Forbidden release asset: ' + relative);
    const bytes = fs.readFileSync(file);
    if (/\.(js|json|html|css)$/i.test(file)) {
      const text = bytes.toString('utf8');
      if (/-----BEGIN (?:RSA |EC )?PRIVATE KEY-----|useMockData\s*:\s*true|followup-demo-token|rzp_live_[A-Za-z0-9]{8,}/.test(text)) throw new Error('Potential secret/mock release marker in ' + relative);
    }
    manifest.push({ path: relative, sha256: crypto.createHash('sha256').update(bytes).digest('hex') });
  }
}
scan(destination);
fs.writeFileSync(path.join(destination, 'release-manifest.json'), JSON.stringify({ generatedAt: new Date().toISOString(), apiOrigin: url.origin, offlineWrites: false, files: manifest }, null, 2));
console.log(`Production-shaped web artifact built: ${manifest.length} assets. API origin must be operator-verified; no deployment performed.`);
