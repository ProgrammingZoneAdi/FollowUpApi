import assert from 'node:assert/strict';
import { releaseOrigin } from './release-origin.mjs';
for(const url of ['https://api.example.invalid','https://api.example.com','https://placeholder.host','https://yourdomain.com','http://api.acme.in','https://192.168.1.1','https://api.acme.in/path','https://user:pass@api.acme.in'])assert.throws(()=>releaseOrigin(url));
assert.equal(releaseOrigin('https://api.example.invalid',true).origin,'https://api.example.invalid');
assert.equal(releaseOrigin('https://api.acme.in').origin,'https://api.acme.in');
console.log('PASS F11 release rejects placeholder/private/unsafe URLs; explicit validation-only mode is separate');
