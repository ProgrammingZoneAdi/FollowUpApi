import vm from 'node:vm';
import fs from 'node:fs';
import assert from 'node:assert/strict';
function storage() {
  const s = {};
  Object.defineProperties(s, {
    getItem: { value: k => s[k] ?? null },
    setItem: { value: (k, v) => { s[k] = v; } },
    removeItem: { value: k => { delete s[k]; } }
  }); return s;
}
const localStorage = storage(), sessionStorage = storage();
let reloads = 0, route = '', memberships = [{ company_id: 'a', role: 'Owner' }, { company_id: 'b', role: 'Counsellor' }];
const window = { localStorage, sessionStorage, location: { pathname: '/', search: '', replace: x => { route = x; }, reload: () => reloads++ }, FollowUp: { api: { get: async () => memberships } } };
vm.runInNewContext(fs.readFileSync(new URL('../www/assets/js/core/storage.js', import.meta.url), 'utf8'), { window });
const s = window.FollowUp.storage;
s.setSession({ access_token: 'test-session', user: { user_id: 'owner' }, expires_on: new Date(Date.now() + 60000).toISOString(), companies: memberships });
localStorage.setItem('followup.leads.context', 'old tenant'); sessionStorage.setItem('followup.open.enquiry', 'private'); localStorage.setItem('unrelated.preference', 'keep');
await s.switchCompany('b');
assert.equal(s.getCompany().company_id, 'b'); assert.equal(s.getCompany().role, 'Counsellor');
assert.equal(s.getToken(), 'test-session'); assert.equal(localStorage.getItem('followup.leads.context'), null);
assert.equal(sessionStorage.getItem('followup.open.enquiry'), null); assert.equal(localStorage.getItem('unrelated.preference'), 'keep');
assert.equal(route, '/#/today'); assert.equal(reloads, 1);
memberships = [{ company_id: 'b', role: 'Staff' }];
await s.refreshMemberships();assert.equal(s.getCompany().role,'Staff');
await assert.rejects(() => s.switchCompany('a'), /no longer active/);
assert.equal(s.getCompany().company_id, 'b'); assert.equal(reloads, 1);
window.FollowUp.api.get = async () => { s.clearSession(); return memberships; };
await assert.rejects(() => s.switchCompany('b'), /Session changed/);
console.log('PASS Feature14 active membership validation, role refresh, tenant context clearing, reload, revoked membership and changed-session rejection');
