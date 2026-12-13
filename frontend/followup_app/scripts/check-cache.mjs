import fs from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
const handlers = {}, deleted = [], puts = [];
let response = new Response('ok'), offline = false;
const cached = new Map();
const scope = 'http://localhost:5173/';
const workerSource = fs.readFileSync('www/service-worker.js','utf8');
const currentCache = workerSource.match(/const CACHE_NAME = "([^"]+)"/)[1];
const self = {location:{origin:'http://localhost:5173'},registration:{scope},clients:{claim(){}},skipWaiting(){},addEventListener:(name,fn)=>handlers[name]=fn};
const caches = {keys:async()=>['another-app-cache','followup-shell-v1',currentCache],delete:async key=>deleted.push(key),match:async key=>cached.get(typeof key==='string'?key:key.url),open:async()=>({addAll:async()=>{},put:async(req,res)=>puts.push([req.url,res.status])})};
vm.runInNewContext(workerSource,{self,caches,URL,Response,fetch:async()=>{if(offline)throw Error('offline');return response;}});
const jobs=[];handlers.activate({waitUntil:p=>jobs.push(p)});await Promise.all(jobs);assert.deepEqual(deleted,['followup-shell-v1']);
async function request(url,mode='cors',method='GET'){
 let result;const pending=[];handlers.fetch({request:{url,method,mode},respondWith:p=>result=p,waitUntil:p=>pending.push(p)});
 const value=await result;await Promise.all(pending);return value;
}
assert.equal(await request(scope+'api/auth/me'),undefined);
assert.equal(await request('https://other.test/data'),undefined);
assert.equal(await request(scope+'private/export.csv'),undefined);
assert.equal(await request(scope+'assets/js/runtime-config.js'),undefined);
response=new Response('server failure',{status:500});await request(scope+'assets/js/app.js');assert.equal(puts.length,0);
response=new Response('ok');await request(scope+'assets/js/app.js');assert.equal(puts.length,1);
offline=true;cached.set('./index.html',new Response('shell'));
assert.equal((await request(scope+'assets/js/app.js')).type,'error');
assert.equal(await (await request(scope,'navigate')).text(),'shell');
console.log('PASS: cache ownership, API/cross-origin bypass, failed-response protection and navigation-only offline fallback');
