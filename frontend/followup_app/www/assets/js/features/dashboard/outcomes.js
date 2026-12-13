(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const money = value => new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' }).format(value / 100);
  function render() {
    const company = F.storage.getCompany(); if (!company) return;
    if (!['owner', 'admin'].includes(String(company.role).toLowerCase())) { F.dashboardView.renderLegacy(); return; }
    const base = '/api/companies/' + company.company_id + '/reports/outcomes';
    const key = 'followup.report.filters.' + company.company_id + '.' + (F.storage.getUser()?.user_id || '');
    let filters = {}, metric = 'cohort', page = 1, generation = 0, data;
    try { const saved = JSON.parse(sessionStorage.getItem(key) || '{}'); filters = saved.filters || {}; metric = saved.metric || 'cohort'; page = saved.page || 1; } catch (_) { /* Context is optional, never report data. */ }
    const active = () => F.router.currentPath() === '/dashboard' && F.storage.getCompany()?.company_id === company.company_id;
    const field = (name, label, type = 'date') => '<label class="form-group"><span class="form-label">' + e(label) + '</span><input class="field" name="' + name + '" type="' + type + '" required></label>';
    const select = (name, label) => '<label class="form-group"><span class="form-label">' + e(label) + '</span><select class="field" name="' + name + '"><option value="">All</option></select></label>';
    F.shell.render({ title: 'Owner dashboard', subtitle: 'Enquiries, admissions and money—clearly separated', content: '<section class="panel panel-body"><form id="report-filters" class="report-filter-grid">' + field('from', 'From (institute date)') + field('to', 'To (inclusive)') + select('courseId', 'Course') + select('intakeId', 'Intake') + select('sourceId', 'Source at event') + select('counsellorId', 'Counsellor at event') + '<div class="transfer-actions"><button class="button button-primary" type="submit">Apply filters</button><button class="button button-secondary" type="button" id="report-reset">Reset</button></div></form><p id="report-state" role="status">Loading real outcomes…</p><p id="report-error" role="alert"></p><button class="button button-secondary" id="report-retry" hidden>Retry report</button></section><div id="report-content" aria-busy="true"></div>' });
    const form = $('#report-filters');
    function query() { return new URLSearchParams({ ...filters, metric, page: String(page) }).toString(); }
    function saveContext() { try { sessionStorage.setItem(key, JSON.stringify({ filters, metric, page })); } catch (_) {} }
    function drill(nextMetric, group, value) { metric = nextMetric; page = 1; if (group) filters[group] = value; saveContext(); load(true); }
    function groupTable(title, rows, dimension) {
      return '<section class="panel"><header class="panel-header"><h2>' + e(title) + '</h2></header><div class="table-wrap"><table class="data-table"><caption>Enquiry cohort and its confirmed admissions—same denominator</caption><thead><tr><th scope="col">' + e(title) + '</th><th scope="col">Enquiries</th><th scope="col">Admitted</th></tr></thead><tbody>' + (rows.length ? rows.map(r => '<tr><th scope="row">' + e(r.name) + '</th>' + ['enquiries', 'admissions'].map((k, i) => '<td><button class="button button-ghost report-group" data-metric="' + (i ? 'cohort-admitted' : 'cohort') + '" data-group="' + dimension + '" data-value="' + e(!r.known ? 'unknown' : r.id || 'none') + '">' + e(r[k]) + '</button></td>').join('') + '</tr>').join('') : '<tr><td colspan="3">No enquiries match these filters.</td></tr>') + '</tbody></table></div></section>';
    }
    function content() {
      const primary = ['cohort', 'cohort-admitted', 'uncontacted', 'overdue', 'collections', 'refunds', 'net', 'outstanding'];
      const card = m => '<article class="stat-card"><span class="stat-label">' + e(m.label) + '</span><button class="report-value" data-metric="' + e(m.key) + '" aria-label="View ' + e(m.label) + ' records">' + e(m.money ? money(m.value) : m.value) + '</button><details><summary>Definition</summary><p>' + e(m.definition) + '</p></details></article>';
      const chosen = data.metrics.find(m => m.key === data.metric);
      $('#report-content').html('<p class="summary-context">Updated ' + e(new Date(data.generatedAt).toLocaleString()) + ' · ' + e(data.timeZone) + ' · Snapshot totals; refresh to include later changes.</p><section class="stats-grid" aria-label="Decision metrics">' + data.metrics.filter(m => primary.includes(m.key)).map(card).join('') + '</section><section class="panel panel-body"><h2>Enquiry cohort → confirmed admission</h2><div class="report-funnel"><button class="button button-secondary report-drill" data-metric="cohort">' + e(data.cohort.denominator) + ' enquiries</button><span aria-hidden="true">→</span><button class="button button-secondary report-drill" data-metric="cohort-admitted">' + e(data.cohort.admitted) + ' confirmed</button><strong>' + e(data.cohort.rate == null ? 'Conversion unavailable' : data.cohort.rate + '% conversion') + '</strong></div><p>Admission may occur after the enquiry period. Payment-date collections above may belong to older enquiries.</p><p>First human activity: ' + e(data.firstHuman.minutes == null ? 'unavailable' : data.firstHuman.minutes + ' minutes average') + ' · ' + e(data.firstHuman.sample) + '/' + e(data.firstHuman.denominator) + ' evidenced records.</p><details><summary>Timing, attribution & cost definitions</summary><p>' + e(data.firstHuman.definition) + '</p><p>' + e(data.attribution) + '</p><p>Cost per admission: ' + e(data.costDefinition) + '</p></details></section><details class="panel panel-body report-additional"><summary>Demo, call and legacy measures</summary><section class="stats-grid">' + data.metrics.filter(m => !primary.includes(m.key)).map(card).join('') + '</section></details><div class="dashboard-grid">' + groupTable('Sources', data.sources, 'sourceId') + groupTable('Counsellors', data.counsellors, 'counsellorId') + '</div><section class="panel panel-body" id="report-records" tabindex="-1"><div class="transfer-actions"><h2>' + e(chosen.label) + ' records</h2><button class="button button-secondary" id="report-export">Export filtered CSV</button></div><p>' + e(chosen.definition) + '</p><p>' + e(data.total) + ' records · ' + e(chosen.money ? money(chosen.value) : chosen.value) + ' total. Export uses a fresh snapshot and logs the action.</p><div class="report-record-list">' + (data.rows.length ? data.rows.map(r => '<article class="workspace-card"><div class="transfer-actions"><a href="#/leads/' + e(r.leadId) + '"><strong>' + e(r.student) + '</strong></a><span>' + e(chosen.money ? money(r.amountPaise) : '') + '</span></div><p>' + e(new Date(r.at).toLocaleString()) + ' · ' + e(r.attributionKnown ? 'Captured attribution' : 'Historical attribution unknown') + '</p><p>' + e(r.evidence) + '</p></article>').join('') : '<p>No records match this metric and filter combination. Unknown historical attribution is not guessed from current assignments.</p>') + '</div><div class="transfer-actions"><button class="button button-secondary" id="report-prev"' + (page <= 1 ? ' disabled' : '') + '>Previous</button><span>Page ' + page + ' of ' + Math.max(1, Math.ceil(data.total / 50)) + '</span><button class="button button-secondary" id="report-next"' + (page * 50 >= data.total ? ' disabled' : '') + '>Next</button></div><p id="report-export-state" role="status"></p></section>');
      $('.report-value,.report-drill').on('click', function () { drill($(this).data('metric')); });
      $('.report-group').on('click', function () { drill($(this).data('metric'), $(this).data('group'), $(this).data('value')); });
      $('#report-prev').on('click', () => { page--; saveContext(); load(true); }); $('#report-next').on('click', () => { page++; saveContext(); load(true); });
      $('#report-export').on('click', async function () {
        const b = $(this); b.prop('disabled', true); $('#report-export-state').text('Preparing authorized export…');
        try {
          const response = await fetch(F.config.apiBaseUrl.replace(/\/+$/, '') + base + '/export?' + query(), { headers: { Authorization: 'Bearer ' + F.storage.getToken() } });
          if (!response.ok) { const error = await response.json(); throw new Error(error.message || 'Export failed.'); }
          if (!active()) return;
          const url = URL.createObjectURL(await response.blob()), link = document.createElement('a'); link.href = url; link.download = 'followup-outcomes.csv'; link.click(); URL.revokeObjectURL(url); $('#report-export-state').text('Export downloaded. Spreadsheet formula protection applied.');
        } catch (err) { $('#report-export-state').text(err.message); } finally { b.prop('disabled', false); }
      });
    }
    async function load(focusRecords = false) {
      const seq = ++generation; $('#report-content').attr('aria-busy', 'true'); $('#report-state').text('Loading fresh report…'); $('#report-error').text(''); $('#report-retry').prop('hidden', true);
      try {
        const result = await F.api.get(base + '/?' + query()); if (!active() || seq !== generation) return; data = result;
        if (!filters.from) filters.from = data.filter.from; if (!filters.to) filters.to = data.filter.to;
        ['from', 'to'].forEach(k => form.find('[name=' + k + ']').val(filters[k]));
        for (const [name, values] of Object.entries({ courseId: data.options.courses, intakeId: data.options.intakes, sourceId: data.options.sources, counsellorId: data.options.counsellors })) {
          const unknown = ['sourceId', 'counsellorId'].includes(name) ? '<option value="unknown">Historical attribution unknown</option><option value="none">Unassigned / not specified</option>' : '';
          form.find('[name=' + name + ']').html('<option value="">All</option>' + unknown + values.map(v => '<option value="' + e(v.id) + '">' + e(v.name) + '</option>').join('')).val(filters[name] || '');
        }
        saveContext(); content(); $('#report-state').text('Report loaded. Current-work and outstanding cards ignore the date range; definitions explain each measure.');
        if (focusRecords) document.getElementById('report-records')?.focus();
      } catch (err) { if (active() && seq === generation) { $('#report-content').empty(); $('#report-state').text('Report unavailable—no partial totals displayed.'); $('#report-error').text(err.message); $('#report-retry').prop('hidden', false); } }
      finally { if (active() && seq === generation) $('#report-content').attr('aria-busy', 'false'); }
    }
    form.on('submit', function (event) { event.preventDefault(); if (!this.reportValidity()) return; filters = Object.fromEntries(new FormData(this)); page = 1; saveContext(); load(); });
    $('#report-reset').on('click', () => { filters = {}; metric = 'cohort'; page = 1; saveContext(); load(); }); $('#report-retry').on('click', () => load()); load();
  }
  F.outcomeReports = { render, money };
})(window);
