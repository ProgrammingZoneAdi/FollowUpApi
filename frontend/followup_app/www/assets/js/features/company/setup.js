(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  function render() {
    const c = F.storage.getCompany(); if (!c) return;
    const base = '/api/companies/' + c.company_id + '/setup/'; let current;
    const active = () => F.router.currentPath() === '/setup' && F.storage.getCompany()?.company_id === c.company_id;
    F.shell.render({ title: 'Institute setup', subtitle: 'Resume where you left off · optional integrations never block core work', content: '<section class="panel panel-body"><h2>Get your institute ready</h2><p id="setup-state" role="status">Checking saved setup…</p><button class="button button-secondary" id="setup-retry">Refresh checklist</button><p id="setup-error" role="alert"></p></section><div id="setup-body"></div>' });
    async function load() {
      try {
        current = await F.api.get(base); if (!active()) return;
        $('#setup-error').empty();
        $('#setup-state').text('Progress is based on real saved institute records. You can leave and return any time.');
        $('#setup-body').html('<details class="panel panel-body"><summary>Timezone, import & verification choices</summary><form id="setup-form"><label class="form-group"><span class="form-label">Institute timezone</span><input class="field" name="zone" required value="' + e(current.timeZone) + '"></label><p>Example: Asia/Kolkata. Changing timezone changes calendar-day reports and reminder working hours, not existing UTC appointment instants. Automation workflows keep their own configured timezone.</p><label class="checkbox-label"><input type="checkbox" name="skip"' + (current.importNotNeeded ? ' checked' : '') + '> No existing spreadsheet to import</label><label class="form-group"><span class="form-label">First real enquiry to verify</span><select class="field" name="lead"><option value="">Select after creating an enquiry</option>' + current.enquiries.map(x => '<option value="' + e(x.id) + '"' + (x.id === current.testEnquiryId ? ' selected' : '') + '>' + e(x.name) + '</option>').join('') + '</select></label><p>Latest 100 enquiries shown. This step completes only after a real follow-up is recorded.</p><button class="button button-primary" type="submit">Save setup choices</button></form></details><div class="setup-checklist">' + current.steps.map(s => '<section class="panel panel-body"><span class="badge">' + e(s.state) + '</span><h2>' + e(s.title) + '</h2><p>' + e(s.help) + '</p><a class="button button-secondary" href="#' + e(s.route) + '">Open ' + e(s.title) + '</a></section>').join('') + '</div><section class="panel panel-body"><h2>Integration & job health</h2><p>' + e(current.health.whatsapp) + '</p><p>Pending event jobs: ' + e(current.health.pendingSignals) + ' · Failed reminders: ' + e(current.health.failedJobs) + ' · Unknown message outcomes: ' + e(current.health.unknownMessages) + ' · Payment review/failures: ' + e(current.health.failedPayments) + '</p><p>' + e(current.health.workerStatus) + '</p><p>Unknown sends need provider reconciliation, not repeated clicks. Check Notifications, Inbox or the enquiry Payments panel for details. Browser permission denied? Continue using in-app tasks.</p><h2>Institute billing is separate</h2><p>During a manual pilot, agree your software subscription price and billing period separately and issue your own invoice. Do not enter SaaS subscription collections in a student admission ledger. This app does not collect SaaS subscriptions.</p></section>');
        $('#setup-form').on('submit', async function (ev) { ev.preventDefault(); if (!this.reportValidity() || this.dataset.busy) return; this.dataset.busy = 'yes'; const b = $(this).find('button'); b.prop('disabled', true); const d = new FormData(this); try { await F.api.post(base, { version: current.version, timeZone: d.get('zone'), importNotNeeded: d.get('skip') === 'on', testEnquiryId: d.get('lead') || null }); await load(); } catch (err) { $('#setup-error').text(err.message + ' Your choices are retained; refresh if another administrator changed setup.'); } finally { delete this.dataset.busy; b.prop('disabled', false); } });
      } catch (err) { if (active()) $('#setup-error').text(err.message + ' Use Refresh to retry.'); }
    }
    $('#setup-retry').on('click', load); load();
  }
  function handover(user) {
    const c = F.storage.getCompany(), base = '/api/companies/' + c.company_id + '/setup/handover/' + user.user_id;
    F.shell.render({ title: 'Staff handover', subtitle: user.name, content: '<section class="panel panel-body"><a href="#/team">Back to team</a><h2>Preview before deactivating</h2><p id="handover-state" role="status">Loading current work…</p><div id="handover-body"></div><p id="handover-error" role="alert"></p><button class="button button-secondary" id="handover-refresh">Refresh preview</button></section>' });
    async function load() {
      try {
        const r = await F.api.get(base); if (F.storage.getCompany()?.company_id !== c.company_id || !$('#handover-body').length) return;
        $('#handover-error').empty();
        $('#handover-state').text(r.open + ' open enquiries · ' + r.allAssigned + ' total assigned · ' + r.bookedDemos + ' booked demos · ' + r.unreadTasks + ' unread tasks · ' + r.inboxThreads + ' inbox threads');
        $('#handover-body').html('<p>' + e(r.explanation) + '</p><form id="handover-form"><label class="form-group"><span class="form-label">Replacement counsellor</span><select class="field" name="replacement"><option value="">Unassigned enquiry queue; demos/tasks to me</option>' + r.replacements.map(x => '<option value="' + e(x.id) + '">' + e(x.name) + '</option>').join('') + '</select></label><label class="checkbox-label"><input type="checkbox" required> I reviewed the impact and want to deactivate this institute membership.</label><button type="submit" class="button button-primary">Transfer work & deactivate</button></form><details><summary>Assigned enquiries (' + r.leads.length + ')</summary>' + r.leads.map(x => '<p><a href="#/leads/' + e(x.id) + '">' + e(x.leadName) + '</a> · ' + e(x.status) + '</p>').join('') + '</details>');
        let requestKey = crypto.randomUUID();
        $('#handover-form').on('submit', async function (ev) { ev.preventDefault(); if (!this.reportValidity() || this.dataset.busy) return; this.dataset.busy = 'yes'; const b = $(this).find('button'); b.prop('disabled', true); try { await F.api.post(base, { requestKey, previewHash: r.previewHash, replacementUserId: new FormData(this).get('replacement') || null }); $('#handover-body').text('Handover completed. Historical records and other company memberships remain intact.'); $('#handover-state').text('Member deactivated. Return to Team to review.'); } catch (err) { $('#handover-error').text(err.message + ' On a conflict, refresh the preview. On a timeout, retry the same request to reconcile.'); } finally { delete this.dataset.busy; b.prop('disabled', false); } });
      } catch (err) { $('#handover-error').text(err.message); }
    }
    $('#handover-refresh').on('click', load);
    $('a[href="#/team"]').on('click', function (ev) { ev.preventDefault(); F.router.navigate('/team'); });
    load();
  }
  async function switcher() {
    const token = F.storage.getToken(), company = F.storage.getCompany(); if (!token || !company) return;
    try {
      const rows = await F.api.get('/api/account/memberships'); if (F.storage.getToken() !== token || F.storage.getCompany()?.company_id !== company.company_id || rows.length < 2) return;
      if ($('#institute-switcher').length) return;
      $('.workspace-chip').append('<label class="form-group" id="institute-switcher"><span>Switch institute</span><select class="field" aria-label="Active institute">' + rows.map(x => '<option value="' + e(x.company_id) + '"' + (x.company_id === company.company_id ? ' selected' : '') + '>' + e(x.company_name) + ' · ' + e(x.role) + '</option>').join('') + '</select><span role="alert"></span></label>');
      $('#institute-switcher select').on('change', async function () { const s = $(this); s.prop('disabled', true); try { await F.storage.switchCompany(s.val()); } catch (err) { $('#institute-switcher [role=alert]').text(err.message); } finally {s.val(F.storage.getCompany()?.company_id||company.company_id).prop('disabled',false);} });
    } catch (_) { /* No unverified membership choices are displayed. */ }
  }
  F.instituteSetup = { render, handover, switcher };
})(window);
