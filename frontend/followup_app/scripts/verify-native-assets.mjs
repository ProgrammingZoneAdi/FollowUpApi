import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import assert from 'node:assert/strict';
const manifest=JSON.parse(fs.readFileSync('dist/release-manifest.json','utf8'));
for(const root of ['android/app/src/main/assets/public','ios/App/App/public']){
  assert(fs.existsSync(root),'Missing native web assets: '+root);
  for(const file of manifest.files){const full=path.join(root,file.path);assert(fs.existsSync(full),'Missing '+full);assert.equal(crypto.createHash('sha256').update(fs.readFileSync(full)).digest('hex'),file.sha256,'Stale '+full);}
  const native=JSON.parse(fs.readFileSync(path.join(root,'release-manifest.json'),'utf8'));assert.deepEqual(native,manifest);
  function scan(dir){for(const item of fs.readdirSync(dir,{withFileTypes:true})){const full=path.join(dir,item.name);if(item.isDirectory())scan(full);else {assert(!/^mock|demo-data/i.test(item.name),'Obsolete mock asset '+full);if(/\.(html|js|json)$/.test(item.name))assert(!/followup-demo-token|useMockData\s*:\s*true/.test(fs.readFileSync(full,'utf8')),'Demo runtime in '+full);}}}scan(root);
  console.log('PASS current manifest/hash parity and no demo runtime: '+root);
}
console.log(manifest.deployable?'Release URL configured; device verification remains separate.':'NON-DEPLOYABLE validation assets only. No production domain configured.');
