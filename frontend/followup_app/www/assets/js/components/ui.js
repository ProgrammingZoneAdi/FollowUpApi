(function (window) {
  "use strict";
  const F = window.FollowUp;
  // A single bundled outline icon family; names and paths are application-owned.
  const paths = {
    payments: '<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3 10h18M7 15h4"/>',
    bell: '<path d="M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9M10 21h4"/>',
    phone: '<path d="M22 16.9v3a2 2 0 0 1-2.2 2 19.8 19.8 0 0 1-8.6-3.1 19.5 19.5 0 0 1-6-6A19.8 19.8 0 0 1 2.1 4.2 2 2 0 0 1 4.1 2h3a2 2 0 0 1 2 1.7c.1 1 .4 2 .7 2.9a2 2 0 0 1-.5 2.1L8 10a16 16 0 0 0 6 6l1.3-1.3a2 2 0 0 1 2.1-.5c.9.3 1.9.6 2.9.7A2 2 0 0 1 22 16.9Z"/>',
    today: '<rect x="3" y="5" width="18" height="16" rx="2"/><path d="M7 3v4m10-4v4M3 11h18m-14 5h4"/>',
    enquiries: '<rect x="4" y="3" width="16" height="18" rx="2"/><path d="M8 8h8m-8 4h8m-8 4h5"/>',
    dashboard: '<rect x="3" y="3" width="7" height="7" rx="1"/><rect x="14" y="3" width="7" height="11" rx="1"/><rect x="3" y="14" width="7" height="7" rx="1"/><rect x="14" y="18" width="7" height="3" rx="1"/>',
    courses: '<path d="m3 6 9-3 9 3-9 3-9-3Zm3 2v8c4 3 8 3 12 0V8m3-2v11"/>',
    sources: '<circle cx="6" cy="6" r="3"/><circle cx="18" cy="6" r="3"/><circle cx="12" cy="18" r="3"/><path d="m7 9 4 6m6-6-4 6"/>',
    team: '<circle cx="9" cy="8" r="3"/><path d="M3 21v-3a6 6 0 0 1 12 0v3m2-16a3 3 0 0 1 0 6m1 4a5 5 0 0 1 3 5"/>',
    settings: '<path d="M4 7h16M4 17h16"/><circle cx="9" cy="7" r="3"/><circle cx="16" cy="17" r="3"/>',
    menu: '<path d="M4 6h16M4 12h16M4 18h16"/>',
    close: '<path d="m6 6 12 12M6 18 18 6"/>',
    plus: '<path d="M12 4v16M4 12h16"/>',
    search: '<circle cx="10" cy="10" r="6"/><path d="m15 15 6 6"/>',
    filter: '<path d="M4 5h16l-6 7v7l-4 2V12L4 5Z"/>'
  };
  function icon(name) {
    return '<svg class="ui-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' + (paths[name] || paths.enquiries) + '</svg>';
  }
  function badge(status) {
    const key = String(status || '').toLowerCase();
    const allowed = ['new', 'contacted', 'follow-up', 'qualified', 'won', 'lost'];
    return '<span class="badge badge-' + (allowed.includes(key) ? key : 'new') + '">' + F.escapeHtml(status || 'Unknown') + '</span>';
  }
  function empty(title, description) {
    return '<div class="state-panel">' + icon('search') + '<h3>' + F.escapeHtml(title) + '</h3><p>' + F.escapeHtml(description) + '</p></div>';
  }
  function skeleton() { return '<div class="ui-skeleton" aria-hidden="true"><span></span><span></span><span></span></div>'; }
  function timelineItem(item) {
    const e = F.escapeHtml;
    return '<article class="timeline-item"><h4>' + e(item.title) + '</h4><p class="enquiry-meta">' + e(item.time) + '</p><p class="lead-detail-value">' + e(item.note) + '</p>' + badge(item.status) + '<p>' + e(item.detail) + '</p><p class="enquiry-meta">' + e(item.actor) + '</p></article>';
  }
  const memory = new Map();
  function readContext(key) {
    try { return JSON.parse(window.sessionStorage.getItem('followup.list.' + key)) || memory.get(key) || {}; }
    catch { return memory.get(key) || {}; }
  }
  function saveContext(key, value) {
    memory.set(key, value);
    try { window.sessionStorage.setItem('followup.list.' + key, JSON.stringify(value)); } catch { /* Still usable when browser storage is unavailable. */ }
  }
  F.ui = { icon, badge, empty, skeleton, timelineItem, readContext, saveContext };
})(window);
