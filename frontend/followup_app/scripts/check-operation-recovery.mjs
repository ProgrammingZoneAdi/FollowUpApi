import fs from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
const source = fs.readFileSync(new URL('../www/assets/js/core/operation-recovery.js', import.meta.url), 'utf8');
let operation, committed = 0, lost = true;
const api = {
  async get() { return {operation}; },
  async post(path, body) {
    if (path.endsWith('/resolve')) {
      if (operation.state !== 'Confirmed') { committed++; operation.state = 'Confirmed'; operation.result = '{"id":"receipt"}'; }
      if (lost) { lost = false; throw new Error('Simulated response loss'); }
      return operation;
    }
    const payload = JSON.stringify(body);
    if (operation && operation.payload !== payload) throw new Error('Previous operation must be resolved');
    operation ||= {id:'original-operation',state:'Pending',payload}; return operation;
  }
};
function reload() {
  const F = {api, storage:{getCompany:()=>({company_id:'institute-a'})}};
  vm.runInNewContext(source, {window:{FollowUp:F}}); return F.operations;
}
const payload = {requestKey:'original-key',version:3,amountPaise:100000};
await assert.rejects(reload().send('institute-a','manual','enquiry-a',payload), /response loss/);
assert.equal((await reload().current('institute-a','manual','enquiry-a')).state,'Confirmed');
await reload().send('institute-a','manual','enquiry-a',payload);
assert.equal(committed,1);
await assert.rejects(reload().send('institute-a','manual','enquiry-a',{...payload,version:4}), /must be resolved/);
assert.equal(JSON.parse(operation.payload).version,3);
assert.doesNotMatch(source,/localStorage|sessionStorage/);
console.log('PASS F02 client reload discovers original request, exact Version/payload retry commits once, changed payload blocked, no local sensitive cache.');
