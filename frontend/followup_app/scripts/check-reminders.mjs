import fs from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
const handlers={},shown=[],requests=[];
let response=new Response(null,{status:204}),offline=false;
const self={location:{origin:'https://frontend.example'},registration:{scope:'https://frontend.example/',showNotification:async(title,options)=>shown.push({title,options})},addEventListener:(name,fn)=>handlers[name]=fn};
vm.runInNewContext(fs.readFileSync('www/service-worker.js','utf8'),{self,URL,fetch:async(url,options)=>{requests.push(JSON.parse(options.body));if(offline)throw Error('offline');return response.clone();}});
async function push(payload={receipt:'opaque-test-receipt',resolveUrl:'https://api.example/api/reminders/push/resolve'}){
 const jobs=[];handlers.push({data:{json:()=>payload},waitUntil:p=>jobs.push(p)});await Promise.all(jobs);
}
await push();assert.equal(shown.length,0);assert.equal(requests.length,1);
console.log('PASS obsolete/revoked receipt suppresses notification display');
requests.length=0;response=Response.json({title:'FollowUp reminder',body:'Current work reminder',tag:'job:1'});
await push();assert.equal(shown.length,1);assert.equal(requests.length,2);assert.equal(requests[0].displayed,false);assert.equal(requests[1].displayed,true);assert.equal(shown[0].options.renotify,false);
console.log('PASS current receipt displays then acknowledges; stable tag avoids renotify');
requests.length=0;offline=true;await push();assert.equal(shown.length,1);assert.equal(requests.length,1);
console.log('PASS offline resolution never creates false display/acknowledgement');
requests.length=0;await push({receipt:'x',resolveUrl:'http://api.example/api/reminders/push/resolve'});assert.equal(requests.length,0);
console.log('PASS non-HTTPS receipt resolution rejected');
