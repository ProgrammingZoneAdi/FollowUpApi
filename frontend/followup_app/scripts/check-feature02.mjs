import fs from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
const read = file => fs.readFileSync('www/' + file,'utf8');
const tokens = Object.fromEntries([...read('assets/css/tokens.css').matchAll(/--([\w-]+):\s*(#[0-9a-f]{6})/g)].map(m => [m[1],m[2]]));
function lum(hex) {
  const values = hex.slice(1).match(/../g).map(x => parseInt(x,16)/255).map(v => v <= .04045 ? v/12.92 : ((v+.055)/1.055)**2.4);
  return values[0]*.2126 + values[1]*.7152 + values[2]*.0722;
}
for (const [fg,bg] of [['ink-950','surface'],['ink-700','surface'],['ink-500','canvas'],['surface','brand-700'],['surface','brand-950'],['success','success-soft'],['warning','warning-soft'],['danger','danger-soft'],['info','info-soft']]) {
  const a=lum(tokens[fg]),b=lum(tokens[bg]),ratio=(Math.max(a,b)+.05)/(Math.min(a,b)+.05);
  assert(ratio>=4.5, `${fg}/${bg}: ${ratio}`); console.log(`PASS contrast ${fg}/${bg}: ${ratio.toFixed(2)}:1`);
}
const context = {window:{FollowUp:{escapeHtml:x=>String(x).replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('"','&quot;')}}};
vm.createContext(context);
vm.runInContext(read('assets/js/components/ui.js'),context);
const ui=context.window.FollowUp.ui;
assert(!ui.badge('<img onerror=x>').includes('<img'));
assert(!ui.empty('<script>','<img>').includes('<script>'));
assert(!ui.timelineItem({title:'<script>',time:'Today',note:'<img>',status:'New',detail:'<script>',actor:'<img>'}).includes('<script>'));
assert(ui.icon('today').includes('aria-hidden="true"'));
ui.saveContext('tenant-a:user-a',{filters:{search:'alpha',page:3},scroll:200});
assert.equal(ui.readContext('tenant-a:user-a').filters.page,3);
assert.equal(Object.keys(ui.readContext('tenant-b:user-a')).length,0);
context.window.sessionStorage = { getItem: () => null, setItem: () => { throw Error('quota'); } };
ui.saveContext('quota',{filters:{page:2}});
assert.equal(ui.readContext('quota').filters.page,2);
context.window.FollowUp.leadDetails={dateText:()=> 'Test date'};
vm.runInContext(read('assets/js/features/leads/lead-list.js'),context);
const lead={lead_name:'<script>unsafe</script>',mobile:'7000000000',status:'Follow-up',priority:'Normal'};
for (const render of ['rowsMarkup','cardsMarkup']) {
 const html=context.window.FollowUp.leadList[render]([lead]);
 assert(!html.includes('<script>')); assert(html.includes('Follow-up')); assert(html.includes('View enquiry')); assert(html.includes('Needs scheduling'));
}
const html=read('index.html'),css=read('assets/css/app.css');
assert(!html.includes('href="assets/css/polish.css"'));
assert(!read('assets/css/polish.css').includes(':root'));
assert(css.includes('prefers-reduced-motion')); assert(css.includes('safe-area-inset-bottom'));
assert(read('assets/js/core/router.js').includes('routes["/leads/:id"]'));
assert(read('assets/js/components/app-shell.js').includes('keydown.shell'));
console.log('PASS Feature02 escaping, context isolation/storage fallback, mobile cards, route compatibility and consolidated styles.');
