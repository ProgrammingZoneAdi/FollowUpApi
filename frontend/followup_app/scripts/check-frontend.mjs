import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';

const root = path.resolve('www');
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
for (const match of sw.matchAll(/"\.\/([^"\n]+)"/g)) assert(fs.existsSync(path.join(root, match[1])), `Missing cache asset: ${match[1]}`);
const routes = new Map();
let rendered = '';
const selection = { html(value) { rendered = value; return this; }, on() { return this; }, off() { return this; } };
const context = { window: { FollowUp: {} }, URLSearchParams, navigator: {}, $: () => selection };
vm.createContext(context);
for (const file of scripts.filter(file => !file.startsWith('vendor/'))) vm.runInContext(fs.readFileSync(path.join(root, file), 'utf8'), context, {filename:file});
const F = context.window.FollowUp;
F.storage.getUser = () => ({ name: 'Test <User>', company: 'Test Company' });
F.escapeHtml = value => String(value).replaceAll('<', '&lt;').replaceAll('>', '&gt;');
F.router.currentPath = () => '/dashboard';
F.shell.render({title:'Dashboard', content:'<p>Test</p>'});
assert(rendered.includes('aria-current="page"'));
assert(rendered.includes('id="logout-button"'));
assert(!rendered.includes('aria-label="Notifications"'));
assert(!rendered.includes('Test <User>'));
assert.equal(F.profileEditor.payload({name:'  Test  '}).name, 'Test');
assert.throws(() => F.profileEditor.payload({name:' '}));
assert.throws(() => F.changePassword.payload({current_password:'old',new_password:'weak',confirm_password:'weak'}));
assert.equal(F.companyEditor.canEdit({role:'Staff'}), false);
assert.equal(F.companyEditor.canEdit({role:'Owner'}), true);
assert.equal(F.companyEditor.payload({company_name:' A ',owner_name:' B ',mobile:'98765 43210',email:'X@Y.COM'}).email, 'x@y.com');
console.log(`PASS: ${scripts.length} scripts, asset/cache references, module loading, shell accessibility/escaping and input validation.`);
