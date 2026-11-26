// Opt-in integration test: creates a separate QA company, never edits existing tenants.
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
const base = process.env.FOLLOWUP_TEST_URL || 'http://localhost:5211';
if (process.env.ALLOW_QA_COMPANY !== 'yes') throw Error('Set ALLOW_QA_COMPANY=yes to create isolated QA records.');
const tag = Date.now().toString();
const email = `qa-${tag}@example.invalid`, password = `Qa!${randomUUID()}Z9`;
let token = '', calls = 0;
async function call(method, route, body, expected = [200,201]) {
  if (method === 'GET' && /\/(courses|lead-sources|users|leads|follow-ups|today|overdue|upcoming)$/.test(route)) route += '?page=1&page_size=20';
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
