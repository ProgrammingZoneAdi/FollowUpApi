(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const flows = {
    Acknowledgement: ["New enquiry", "Acknowledge a new enquiry or share an approved course brochure link."],
    Demo: ["Demo confirmation & reminder", "Confirm a booking, then remind before the current appointment."],
    NoShow: ["Missed-demo recovery", "Invite a student to reschedule after a recorded no-show."],
    FeeDue: ["Token & fee due", "Remind about an unpaid token or outstanding fee—not an unverified payment."]
  };
  const field = (name, title, value, type = "text", attrs = "") => '<label class="form-group"><span class="form-label">' + e(title) + '</span><input class="field" name="' + name + '" value="' + e(value) + '" type="' + type + '" ' + attrs + '></label>';
  const select = (name, title, values, selected) => '<label class="form-group"><span class="form-label">' + e(title) + '</span><select class="field" name="' + name + '">' + values.map(x => '<option value="' + e(x[0]) + '"' + (String(selected) === String(x[0]) ? ' selected' : '') + '>' + e(x[1]) + '</option>').join('') + '</select></label>';
  function render() {
    const company = F.storage.getCompany(); if (!company) return;
    const base = '/api/companies/' + company.company_id + '/automations'; let data, historyPage = 1;
    const active = () => F.router.currentPath() === '/automations' && F.storage.getCompany()?.company_id === company.company_id;
    F.shell.render({ title: 'Follow-up automations', subtitle: 'Four focused workflows · always under your control', content: '<section class="panel panel-body workflow-intro"><div class="transfer-actions"><h2>Automation settings</h2><button class="button button-secondary" id="auto-refresh">Refresh</button></div><p id="auto-connection" role="status">Checking institute setup…</p><p>Replies, opt-outs and staff intervention stop pending sequences. A rescheduled demo or a paid token cancels obsolete work. Nothing before activation is reactivated.</p><a href="#/whatsapp">Manage WhatsApp connection & consent</a><p id="auto-error" role="alert"></p></section><div id="auto-cards" class="automation-grid" aria-busy="true"></div><section class="panel panel-body"><h2>Run history</h2><p>Queued and accepted do not mean delivered. Unknown outcomes are retained for verification, never blindly resent.</p><div id="auto-history" role="status">Loading…</div><div class="transfer-actions"><button id="auto-prev" class="button button-secondary">Previous runs</button><span id="auto-page"></span><button id="auto-next" class="button button-secondary">Next runs</button></div></section>' });
    function bind(form, action) {
      $(form).on('submit', async function (ev) {
        ev.preventDefault(); if (this.dataset.busy || !this.reportValidity()) return;
        this.dataset.busy = 'yes'; const buttons = $(this).find('button'); buttons.prop('disabled', true); $(this).find('[role="alert"]').text('');
        try { await action(new FormData(this), this); }
        catch (err) { $(this).find('[role="alert"]').text(err.message + ' Your fields are preserved. Refresh if this configuration changed.'); }
        finally { delete this.dataset.busy; buttons.prop('disabled', false); }
      });
    }
    function card(r) {
      const title = flows[r.flow], id = r.flow;
      const symbol = { Acknowledgement:"mail", Demo:"today", NoShow:"refresh", FeeDue:"payments" }[id];
      const templates = [['', 'Choose an approved text template'], ...data.templates.filter(t => t.status === 'APPROVED').map(t => [t.name + '|' + t.language + '|' + t.category, t.name + ' · ' + t.language + ' · ' + t.category])];
      return '<section class="panel panel-body automation-card"><div class="transfer-actions"><span class="workflow-symbol">' + F.ui.icon(symbol) + '</span><h2>' + e(title[0]) + '</h2><span class="badge">' + (r.enabled ? 'On' : r.template ? 'Paused' : 'Needs setup') + '</span></div><p>' + e(title[1]) + '</p><p>Template: ' + e(r.template || 'Not selected') + '</p><p class="muted">' + e(r.startHour + ':00–' + r.endHour + ':00 ' + r.timeZone + ' · Max ' + r.dailyCap + '/day · ' + r.recipientCap + '/recipient/24h') + '</p><details><summary>Configure timing & safeguards</summary><form id="auto-form-' + id + '">' +
        select('template', 'Approved template', templates, r.template + '|' + r.language + '|' + r.purpose.toUpperCase()) +
        '<p class="auto-template" aria-live="polite"></p>' +
        select('courseId', 'Course scope', [['', 'All courses (use a generic approved message)'], ...data.courses.map(c => [c.id, c.courseName])], r.courseId || '') +
        '<p>Course-specific brochure links must be present in the approved template. Configure positional body fields in order. Supported fields: Student, Course, DemoTime, DemoLocation, Amount, PaymentUrl, BrochureUrl. One approved URL button and an optional course brochure document are supported.</p><div class="automation-fields">' +
        field('bodyBindings', 'Body fields in {{1}}, {{2}} order (comma separated)', JSON.parse(r.bodyBindingsJson || '[]').join(', ')) + select('urlBinding', 'Dynamic URL button', [['','None'],['PaymentUrl','Current admission payment link'],['BrochureUrl','Approved course brochure']],r.urlBinding||'') + field('brochureUrl', 'Approved course brochure HTTPS URL (document header)', r.brochureUrl||'', 'url') + field('delayMinutes', 'Delay after trigger (minutes)', r.delayMinutes, 'number', 'required min="0" max="43200"') +
        (id === 'Demo' ? field('reminderMinutes', 'Reminder before demo (minutes)', r.reminderMinutes, 'number', 'required min="1" max="10080"') : '') +
        field('startHour', 'Allowed from hour (0–23)', r.startHour, 'number', 'required min="0" max="23"') + field('endHour', 'Allowed until hour (1–24)', r.endHour, 'number', 'required min="1" max="24"') +
        field('timeZone', 'Institute timezone', r.timeZone, 'text', 'required maxlength="100"') + field('dailyCap', 'Flow daily usage cap', r.dailyCap, 'number', 'required min="1" max="1000"') +
        field('recipientCap', 'Shared recipient cap / 24 hours', r.recipientCap, 'number', 'required min="1" max="10"') + '</div>' +
        (id === 'FeeDue' ? select('feeTarget', 'Stop when paid', [['Deposit', 'Required token/deposit'], ['Balance', 'Full outstanding balance']], r.feeTarget) : '') +
        select('enabled', 'Flow control', [['false', 'Paused — save and preview'], ['true', 'Enable for new events only']], String(r.enabled)) +
        '<p>Saving a revision invalidates older pending runs. Resume does not restart suppressed sequences. Daily usage limits are message counts, not a guaranteed rupee budget.</p><button type="submit" class="button button-primary">Save configuration</button><p role="alert"></p><p class="auto-saved" role="status"></p></form></details><div class="transfer-actions"><button class="button button-secondary auto-preview" data-flow="' + id + '">Preview recipients</button></div><div class="auto-preview-result" id="preview-' + id + '" aria-live="polite"></div></section>';
    }
    function attach(r) {
      const form = $('#auto-form-' + r.flow);
      function templateText() { const value = form.find('[name=template]').val().split('|'); const t = data.templates.find(t => t.name === value[0] && t.language === value[1]); form.find('.auto-template').text(t ? t.components.map(c => c.text || '').filter(Boolean).join('\n') : 'No template selected.'); }
      form.find('[name=template]').on('change', templateText); templateText();
      bind(form, async d => {
        const t = String(d.get('template')).split('|');
        const result = await F.api.post(base + '/' + r.flow, { version: r.id === '00000000-0000-0000-0000-000000000000' ? 0 : r.version, enabled: d.get('enabled') === 'true', template: t[0] || '', language: t[1] || 'en', purpose: t[2] === 'MARKETING' ? 'Marketing' : 'Utility', courseId: d.get('courseId') || null,
          delayMinutes: +d.get('delayMinutes'), reminderMinutes: +(d.get('reminderMinutes') || 60), startHour: +d.get('startHour'), endHour: +d.get('endHour'), timeZone: d.get('timeZone'), dailyCap: +d.get('dailyCap'), recipientCap: +d.get('recipientCap'), feeTarget: d.get('feeTarget') || 'Deposit', bodyBindings: String(d.get('bodyBindings')||'').split(',').map(x=>x.trim()).filter(Boolean), urlBinding:d.get('urlBinding')||'', brochureUrl:d.get('brochureUrl')||'' });
        Object.assign(r, result); form.find('.auto-saved').text('Saved. Only new events after this revision are eligible.'); form.closest('section').find('.badge').text(r.enabled ? 'Enabled' : 'Paused');
      });
    }
    async function preview(flow, page = 1) {
      const host = $('#preview-' + flow); host.text('Checking real recipients and exclusions…');
      try {
        const result = await F.api.get(base + '/' + flow + '/preview?page=' + page); if (!active()) return;
        host.html('<p>' + e(result.note) + '</p>' + (result.rows.length ? result.rows.map((r, i) => '<article class="wa-message"><strong>' + e(r.student) + '</strong><p>' + e(r.recipient || 'No eligible recipient') + ' · ' + e(r.candidate.phase) + '</p><p>' + e(window.FollowUp.dates.timestamp(r.dueAt)) + '</p><p>' + e(r.reason) + '</p>' + (r.filled?'<pre class="auto-template">'+e(r.filled.body)+'</pre><p>'+ (r.testMode?'TEST':'LIVE')+' · exact current preview</p>':'') + (r.eligible && data.testMode ? '<button class="button button-secondary auto-test" data-index="' + i + '">Queue selected test recipient</button>' : '') + '</article>').join('') : '<p>No trigger records since this configuration was saved. Create a new enquiry, demo or fee plan to preview it.</p>') + '<div class="transfer-actions"><button class="button button-secondary preview-prev"' + (page === 1 ? ' disabled' : '') + '>Previous recipients</button><span>Page ' + page + '</span><button class="button button-secondary preview-next"' + (!result.more ? ' disabled' : '') + '>Next recipients</button></div><p role="alert"></p>');
        host.find('.preview-prev').on('click', () => preview(flow, page - 1)); host.find('.preview-next').on('click', () => preview(flow, page + 1));
        host.find('.auto-test').on('click', async function () {
          const b = $(this), row = result.rows[+b.data('index')]; b.prop('disabled', true);
          const key = this.dataset.requestKey || (this.dataset.requestKey = crypto.randomUUID());
          try { await F.api.post(base + '/' + flow + '/test', { ...row.candidate, requestKey: key }); b.text('Test queued — not delivered'); await history(); }
          catch (err) { host.find('[role=alert]').text(err.message); b.prop('disabled', false); }
        });
      } catch (err) { host.text(err.message + ' Save a configuration first, or refresh and retry.'); }
    }
    async function history() {
      try {
        const rows = await F.api.get(base + '/history?page=' + historyPage); if (!active()) return;
        $('#auto-history').html(rows.length ? rows.map(r => '<article class="wa-message"><strong>' + e(flows[r.flow]?.[0] || r.flow) + ' · ' + e(r.student) + '</strong><p>' + e((r.isTest ? 'TEST · ' : '') + r.state + ' · ' + window.FollowUp.dates.timestamp(r.dueAt)) + '</p><p>' + e(r.result) + '</p>' + (['Queued', 'Scheduled', 'Waiting'].includes(r.state) ? '<button class="button button-secondary auto-stop" data-id="' + e(r.id) + '">Pause this run</button>' : '') + '</article>').join('') : '<p>No automation runs yet. Configure a flow, preview it and enable only when setup is ready.</p>');
        $('#auto-prev').prop('disabled', historyPage === 1); $('#auto-next').prop('disabled', rows.length < 50); $('#auto-page').text('Page ' + historyPage);
        $('.auto-stop').on('click', async function () { const b = $(this); b.prop('disabled', true); try { await F.api.post(base + '/runs/' + b.data('id') + '/pause', {}); await history(); } catch (err) { $('#auto-error').text(err.message); b.prop('disabled', false); } });
      } catch (err) { if (active()) $('#auto-history').text(err.message + ' Use Refresh to retry.'); }
    }
    async function load() {
      $('#auto-error').text('');
      try {
        data = await F.api.get(base + '/'); if (!active()) return;
        $('#auto-connection').text((data.testMode ? 'TEST MODE · ' : 'LIVE MODE · ') + (data.connected ? 'Connection synced. Template approval and consent are checked per send.' : 'Setup required. Connect and sync WhatsApp before enabling live work.'));
        $('#auto-cards').html(data.rules.map(card).join('')).attr('aria-busy', 'false'); data.rules.forEach(attach);
        $('.auto-preview').on('click', function () { preview($(this).data('flow')); }); await history();
      } catch (err) { if (active()) { $('#auto-error').text(err.message + ' Check your access/connection and retry.'); $('#auto-cards').attr('aria-busy', 'false'); $('#auto-history').text('History unavailable.'); } }
    }
    $('#auto-refresh').on('click', load); $('#auto-prev').on('click', () => { historyPage--; history(); }); $('#auto-next').on('click', () => { historyPage++; history(); }); load();
  }
  F.automations = { render };
})(window);
