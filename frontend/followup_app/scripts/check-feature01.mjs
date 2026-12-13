import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
const read = name => fs.readFileSync("www/assets/js/" + name, "utf8");
function config(runtime, hostname = "localhost") {
  const window = { FollowUpRuntime: runtime, location: { hostname } };
  vm.runInNewContext(read("config.js"), { window, URL });
  return window.FollowUp.config;
}
assert(config(undefined).configurationError);
assert(config({ environment: "production", apiBaseUrl: "http://localhost:5211" }).configurationError);
assert(config({ environment: "development", apiBaseUrl: "http://localhost:5211" }, "crm.example.com").configurationError);
assert.equal(config({ environment: "production", apiBaseUrl: "https://api.example.com" }, "crm.example.com").configurationError, "");
assert.equal(config({ environment: "development", apiBaseUrl: "http://localhost:5211" }).useMockData, false);
const window = { FollowUp: {} };
for (const name of ["lead-status", "lead-followup", "lead-create"]) {
  vm.runInNewContext(read("features/leads/" + name + ".js"), { window, Date });
}
const F = window.FollowUp, future = new Date(Date.now() + 86400000).toISOString();
assert.throws(() => F.leadStatus.payload("Follow-up", "", "", "", "Won"), /future/);
assert.throws(() => F.leadStatus.payload("Follow-up", "", "", "2000-01-01", "Lost"), /future/);
assert.equal(F.leadStatus.payload("Follow-up", "", "", future, "Won").next_follow_up_date, future);
assert.equal(F.leadStatus.payload("Follow-up", "", "", "", "Follow-up").next_follow_up_date, null);
assert.equal(F.leadStatus.payload("Won", "", "", future, "Follow-up").next_follow_up_date, null);
assert.throws(() => F.leadCreate.payload({ next_follow_up_date: "2000-01-01" }, { role: "Owner" }), /future/);
assert.throws(() => F.leadFollowUp.payload({ follow_up_type: "Call", remark: "Called", status_after_follow_up: "Follow-up", next_follow_up_date: "2000-01-01" }), /future/);
const html = fs.readFileSync("www/index.html", "utf8");
assert(!html.includes('src="assets/js/features/leads/leads.data.js"'));
assert(!html.includes('src="assets/js/features/dashboard/dashboard.data.js"'));
assert(html.indexOf('src="assets/js/runtime-config.js"') < html.indexOf('src="assets/js/config.js"'));
console.log("PASS Feature01 production config, no demo modules, reopen/overdue/new schedule validation.");
