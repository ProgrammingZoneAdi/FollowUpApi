// Opt-in integration test: creates a separate QA company, never edits existing tenants.
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import path from 'node:path';
const base = process.env.FOLLOWUP_TEST_URL || 'http://localhost:5211';
if (process.env.ALLOW_QA_COMPANY !== 'yes') throw Error('Set ALLOW_QA_COMPANY=yes to create isolated QA records.');
const tag = Date.now().toString();
const email = `qa-${tag}@example.invalid`, password = `Qa!${randomUUID()}Z9`;
let token = '', calls = 0;
async function call(method, route, body, expected = [200,201]) {
  // Omitted pagination must bind to page=1, page_size=20.
  const r = await fetch(base+route, {method, headers:{'Content-Type':'application/json', ...(token ? {Authorization:`Bearer ${token}`} : {})},body:body===undefined?undefined:JSON.stringify(body)});
  const data = await r.json().catch(()=>null);
  assert(expected.includes(r.status), `${method} ${route}: HTTP ${r.status} ${data?.message || ''}`);
  calls++; console.log(`PASS ${method} ${route}: ${r.status}`);
  return data?.data;
}
await call('POST','/api/company/onboard',{company_name:`QA audit ${tag}`,owner_name:'QA Owner',mobile:`7${tag.slice(-9)}`,email,password});
const login=await call('POST','/api/auth/login',{identification:email,password});
token=login.access_token; const c=login.companies[0].company_id, p=`/api/companies/${c}`;
await call('POST','/api/auth/login',{identification:email.replace('qa-', 'qa%'),password},[401]);
console.log(`QA_COMPANY=${c}`);
await call('GET','/api/auth/me'); await call('GET',p);
await call('PATCH','/api/auth/me',{name:'QA Updated Owner'});
await call('PUT',p,{company_name:`QA audit ${tag} updated`,owner_name:'QA Owner',mobile:`7${tag.slice(-9)}`,email});
const course=await call('POST',p+'/courses',{course_name:'QA Course',fees:1200,duration:'3 months'});
await call('GET',p+'/courses'); await call('PUT',p+`/courses/${course.course_id}`,{course_name:'QA Course updated',fees:1500,duration:'4 months'});
const source=await call('POST',p+'/lead-sources',{source_name:'QA Website'});
await call('GET',p+'/lead-sources');await call('PUT',p+`/lead-sources/${source.source_id}`,{source_name:'QA Website updated'});
const staffEmail=`qa-staff-${tag}@example.invalid`;
const staff=await call('POST',p+'/users',{name:'QA Staff',mobile:`8${tag.slice(-9)}`,email:staffEmail,password,role:'Staff'});
await call('GET',p+'/users');await call('PATCH',p+`/users/${staff.user_id}/role`,{role:'Counsellor'});
const leadValues={lead_name:'QA Lead',mobile:`9${tag.slice(-9)}`,email:null,course_id:course.course_id,source_id:source.source_id,assigned_to_user_id:login.user.user_id,priority:'Normal',next_follow_up_date:new Date(Date.now()+172800000).toISOString()};
const lead=await call('POST',p+'/leads',leadValues), l=p+`/leads/${lead.lead_id}`;
await call('GET',p+'/leads');await call('GET',l);
await call('PUT',l,{...leadValues,lead_name:'QA Lead updated'});
await call('PATCH',l+'/assignment',{assigned_to_user_id:staff.user_id});
await call('PATCH',l+'/status',{status:'Contacted',lost_reason:null,remarks:'QA status test'});
await call('POST',l+'/follow-ups',{follow_up_type:'Call',remark:'QA integration check',status_after_follow_up:'Follow-up',next_follow_up_date:new Date(Date.now()+172800000).toISOString(),lost_reason:null});
const history=await call('GET',l+'/follow-ups');assert.equal(history.total_count,1);
for(const queue of ['today','overdue','upcoming']) await call('GET',p+'/follow-ups/'+queue);
const summary=await call('GET',p+'/dashboard/summary');assert.equal(summary.total_leads,1);assert.equal(summary.upcoming_follow_ups,1);
// Feature01: additive schedule/version contract and real queue membership.
assert.equal(summary.late_today_follow_ups, 0);
const defaults = await call('GET', p + '/leads');
assert.equal(defaults.page_number, 1); assert.equal(defaults.page_size, 20);
await call('GET', p + '/leads?page=0', undefined, [400]);
await call('GET', p + '/leads?page_size=101', undefined, [400]);
await call('GET', p + '/leads?queue=unknown', undefined, [400]);
await call('POST', p + '/leads', {...leadValues, mobile:'6'+tag.slice(-9),next_follow_up_date:'2000-01-01T00:00:00Z'}, [400]);
await call('PATCH', l + '/status', {status:'Won'});
assert.equal((await call('GET', l)).next_follow_up_date, null);
await call('PATCH', l + '/status', {status:'Follow-up'}, [400]);
await call('PATCH', l + '/status', {status:'Follow-up',next_follow_up_date:'2000-01-01T00:00:00Z'}, [400]);
await call('PATCH', l + '/status', {status:'Follow-up',next_follow_up_date:new Date(Date.now()+172800000).toISOString()});
assert.equal((await call('GET', p + '/follow-ups/upcoming')).total_count, 1);
await call('PATCH', l + '/status', {status:'Lost',lost_reason:'QA test'});
await call('PATCH', l + '/status', {status:'New'});
const unscheduled = await call('GET', p + '/leads?queue=needs-scheduling');
assert.equal(unscheduled.rows[0].lead_id, lead.lead_id);
assert.equal((await call('GET',p+'/dashboard/summary')).unscheduled_leads, 1);
const version = await call('GET', l);
const expected_updated_on = version.updated_on || version.created_on;
function fixture(mode) {
  return execFileSync('dotnet', [path.resolve('../../tests/Feature01/bin/Debug/net10.0/Feature01.dll'), mode, c, lead.lead_id],
    {encoding:'utf8', env:process.env}).trim();
}
const beforeHistory = JSON.parse(fixture('history')).history_count;
const race = await Promise.all([
  fetch(base+l+'/status',{method:'PATCH',headers:{'Content-Type':'application/json',Authorization:'Bearer '+token},body:JSON.stringify({status:'Qualified',expected_updated_on})}),
  fetch(base+l+'/follow-ups',{method:'POST',headers:{'Content-Type':'application/json',Authorization:'Bearer '+token},body:JSON.stringify({follow_up_type:'Call',remark:'Race QA',status_after_follow_up:'Follow-up',next_follow_up_date:new Date(Date.now()+172800000).toISOString(),expected_updated_on})})
]);
assert.deepEqual(race.map(r=>r.status === 201 ? 200 : r.status).sort(), [200,409]); calls += 2;
const raced = await call('GET',l);
assert(['Qualified','Follow-up'].includes(raced.status));
assert.equal(!!raced.next_follow_up_date,raced.status==='Follow-up');
assert.equal((await call('GET',l+'/follow-ups')).total_count, race[1].ok?2:1);
assert.equal(JSON.parse(fixture('history')).history_count, beforeHistory + 1);
await call('PATCH',l+'/status',{status:'Contacted',expected_updated_on},[409]);
console.log('PASS conflicting status/schedule updates: one success, one conflict; follow-up history matches committed outcome');
// Let a newly scheduled appointment become late naturally, then edit and complete it.
await call('PATCH',l+'/status',{status:'Follow-up',next_follow_up_date:new Date(Date.now()+2000).toISOString()});
await new Promise(resolve=>setTimeout(resolve,2200));
await call('PUT',l,{...leadValues,lead_name:'QA Late appointment editable'});
assert.equal((await call('GET',p+'/leads?queue=late-today')).total_count,1);
const late=await call('GET',p+'/dashboard/summary');
assert.equal(late.late_today_follow_ups,1);assert.equal(late.today_follow_ups,1);assert.equal(late.overdue_follow_ups,0);
await call('POST',l+'/follow-ups',{follow_up_type:'Call',remark:'Completed late action',status_after_follow_up:'Contacted',next_follow_up_date:null});
assert.equal((await call('GET',p+'/leads?queue=needs-scheduling')).total_count,1);
fixture('seed-overdue');
assert.equal((await call('GET',p+'/follow-ups/overdue')).total_count,1);
assert.equal((await call('GET',p+'/dashboard/summary')).overdue_follow_ups,1);
await call('PUT',l,{...leadValues,lead_name:'QA Overdue enquiry edited'});
assert.equal((await call('GET',p+'/follow-ups/overdue')).rows[0].lead_name,'QA Overdue enquiry edited');
await call('POST',l+'/follow-ups',{follow_up_type:'Call',remark:'Rescheduled overdue',status_after_follow_up:'Follow-up',next_follow_up_date:new Date(Date.now()+172800000).toISOString()});
assert.equal((await call('GET',p+'/follow-ups/overdue')).total_count,0);
assert.equal((await call('GET',p+'/follow-ups/upcoming')).total_count,1);
fixture('history');
await call('GET','/api/companies/00000000-0000-0000-0000-000000000001/leads',undefined,[403,404]);
await call('POST',l+'/follow-ups',{follow_up_type:'Call',remark:'invalid date',status_after_follow_up:'Follow-up',next_follow_up_date:null},[400]);
const ownerToken=token;
const staffLogin=await call('POST','/api/auth/login',{identification:staffEmail,password}); token=staffLogin.access_token;
await call('GET',l);await call('PUT',p,{company_name:'Forbidden',owner_name:'QA',mobile:'9999999999',email:staffEmail},[403]);
token=ownerToken;
await call('PATCH',l+'/assignment',{assigned_to_user_id:null});
token=staffLogin.access_token;await call('GET',l,undefined,[403,404]);token=ownerToken;
await call('POST','/api/auth/change-password',{current_password:password,new_password:password+'New!'});
// Restore only this generated QA account password for browser testing.
await call('POST','/api/auth/change-password',{current_password:password+'New!',new_password:password});
await call('DELETE',l);await call('GET',l,undefined,[404]);
await call('DELETE',p+`/courses/${course.course_id}`);await call('DELETE',p+`/lead-sources/${source.source_id}`);await call('DELETE',p+`/users/${staff.user_id}`);
console.log(`PASS ${calls} integration requests. Isolated QA company retained for manual inspection.`);
// Credentials are test-only and printed solely to the local operator, never persisted to source.
console.log(JSON.stringify({qaEmail:email,qaPassword:password}));
