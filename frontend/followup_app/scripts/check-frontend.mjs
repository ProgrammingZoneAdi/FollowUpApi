import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';

const root = path.resolve('www');
const dateWindow = { FollowUp: {} };
vm.runInNewContext(fs.readFileSync(path.join(root, 'assets/js/core/dates.js'), 'utf8'), {window: dateWindow});
const dates = dateWindow.FollowUp.dates;
assert.equal(dates.day('2026-09-05', 'America/New_York'), '05-Sep-2026');
assert.equal(dates.day('2026-02-30'), '—');
assert.equal(dates.timestamp(null, undefined, 'Not recorded'), 'Not recorded');
assert.equal(dates.day('2026-12-15T18:29:59Z'), '15-Dec-2026');
assert.equal(dates.day('2026-12-15T18:30:00Z'), '16-Dec-2026');
assert.match(dates.timestamp('2026-12-16T16:02:15Z'), /^16-Dec-2026, 9:32:15 PM (IST|GMT\+5:30)$/);
dateWindow.FollowUp.instituteTimeZone = 'America/New_York';
assert.equal(dates.day('2026-01-01T01:00:00Z'), '31-Dec-2025');
console.log('PASS calendar dates, DD-MMM-YYYY, time and institute timezone boundaries');
const html = fs.readFileSync(path.join(root, 'index.html'), 'utf8');
const scripts = [...html.matchAll(/<script src="([^"]+)"/g)].map(match => match[1]);
for (const file of [...scripts, 'service-worker.js']) {
  assert(fs.existsSync(path.join(root, file)), `Missing script: ${file}`);
  execFileSync(process.execPath, ['--check', path.join(root, file)]);
}
for (const match of html.matchAll(/href="([^"#]+\.(?:css|svg|webmanifest))"/g)) {
  assert(fs.existsSync(path.join(root, match[1])), `Missing asset: ${match[1]}`);
}
const sw = fs.readFileSync(path.join(root, 'service-worker.js'), 'utf8');
for (const file of scripts.filter(file => file !== "assets/js/runtime-config.js")) {
  assert(sw.includes('"./' + file + '"'), 'Missing indexed shell script: ' + file);
}
for (const match of sw.matchAll(/"\.\/([^"\n]+)"/g)) assert(fs.existsSync(path.join(root, match[1])), `Missing cache asset: ${match[1]}`);
const routes = new Map();
let rendered = '';
const selection = { html(value) { rendered = value; return this; }, on() { return this; }, off() { return this; },
  toggleClass() { return this; }, attr() { return this; } };
const context = { window: { FollowUp: {}, addEventListener() {} }, document: { addEventListener() {} }, URLSearchParams, navigator: {}, $: () => selection };
vm.createContext(context);
for (const file of scripts.filter(file => !file.startsWith('vendor/'))) vm.runInContext(fs.readFileSync(path.join(root, file), 'utf8'), context, {filename:file});
const F = context.window.FollowUp;
F.storage.getUser = () => ({ name: 'Test <User>', company: 'Test Company' });
F.escapeHtml = value => String(value).replaceAll('<', '&lt;').replaceAll('>', '&gt;');
F.router.currentPath = () => '/dashboard';
F.shell.render({title:'Dashboard', content:'<p>Test</p>'});
assert(rendered.includes('aria-current="page"'));
assert(rendered.includes('id="logout-button"'));
assert.equal(rendered.match(/href="#\/notifications"/g)?.length,1);
assert(rendered.includes('class="bell icon-button"') && rendered.includes('aria-label="Notifications"'));
assert(rendered.includes('class="account"') && !rendered.includes('mobile-logout'));
assert(!rendered.includes('Test <User>'));
const originalCompany = F.storage.getCompany;
for (const role of ['Owner', 'Admin', 'Counsellor', 'Staff']) {
  F.storage.getCompany = () => ({company_id:'qa', role});
  F.shell.render({title:'Reports', content:''});
  assert.equal(rendered.includes('href="#/automations"'), ['Owner','Admin'].includes(role), role);
  for (const route of ['today', 'leads', 'whatsapp', 'payments', 'demos', 'settings']) {
    assert(rendered.includes('href="#/' + route + '"'), role + ' lost ' + route);
  }
}
F.storage.getCompany = originalCompany;
assert.equal(F.profileEditor.payload({name:'  Test  '}).name, 'Test');
assert.throws(() => F.profileEditor.payload({name:' '}));
assert.throws(() => F.changePassword.payload({current_password:'old',new_password:'weak',confirm_password:'weak'}));
assert.equal(F.companyEditor.canEdit({role:'Staff'}), false);
assert.equal(F.companyEditor.canEdit({role:'Owner'}), true);
assert.equal(F.companyEditor.payload({company_name:' A ',owner_name:' B ',mobile:'98765 43210',email:'X@Y.COM'}).email, 'x@y.com');
console.log(`PASS: ${scripts.length} scripts, asset/cache references, module loading, shell accessibility/escaping and input validation.`);
