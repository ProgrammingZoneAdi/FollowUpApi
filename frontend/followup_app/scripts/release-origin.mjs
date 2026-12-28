export function releaseOrigin(value, validationOnly = false) {
  let url;try{url=new URL(value);}catch{throw new Error('Set FOLLOWUP_API_URL to the production HTTPS API origin.');}
  if(url.protocol!=='https:' || url.username || url.password || url.pathname!=='/' || url.search || url.hash || !url.hostname.includes('.') || /^(localhost|127\.|\[|10\.|192\.168\.|169\.254\.|172\.(1[6-9]|2\d|3[01])\.)/.test(url.hostname))throw new Error('API must be a public HTTPS origin without credentials, path, query or fragment.');
  const placeholder=/(^|\.)(invalid|test|localhost|local|example\.com|example\.org|example\.net)$/.test(url.hostname)||/placeholder|your-domain|yourdomain/.test(url.hostname);
  if(placeholder && !validationOnly)throw new Error('Placeholder API domains are not deployable. Use FOLLOWUP_BUILD_VALIDATION=1 only for explicitly non-deployable build verification.');
  return url;
}
