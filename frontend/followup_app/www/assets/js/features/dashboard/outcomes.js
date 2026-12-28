(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const money = value => new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' }).format(value / 100);
  const presentation = {
    cohort: ['enquiries', 'wine'],
    'cohort-admitted': ['courses', 'purple'],
    net: ['payments', 'green'],
    outstanding: ['agenda', 'amber'],
    booked: ['today', 'purple'],
    attended: ['team', 'green'],
    admitted: ['courses', 'green'],
    collections: ['payments', 'green'],
    refunds: ['payments', 'amber'],
    attempted: ['phone', 'purple'],
    connected: ['phone', 'green'],
    overdue: ['agenda', 'amber']
  };

  function metricCard(metric, selected) {
    const [icon, tone] = presentation[metric.key] || ['enquiries', 'wine'];
    const label = e(metric.label);
    const value = e(metric.money ? money(metric.value) : metric.value.toLocaleString('en-IN'));
    return `<article class="stat-card report-metric report-tone-${tone}">
      <div class="stat-label"><span class="stat-icon">${F.ui.icon(icon)}</span>${label}</div>
      <button type="button" class="report-value" data-metric="${e(metric.key)}"
        aria-label="View ${label} records: ${value}" aria-controls="report-records"${metric.key === selected ? ' aria-current="true"' : ''}>
        <span>${value}</span><svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 10h12m-5-5 5 5-5 5"/></svg>
      </button>
      <details><summary>Definition</summary><p>${e(metric.definition)}</p></details>
    </article>`;
  }

  function conversionPanel({ cohort, firstHuman, attribution, costDefinition }) {
    // Both visuals use evidenced cohort counts; neither infers a historical trend.
    const rate = cohort.rate == null ? '—' : cohort.rate + '%';
    const ring = cohort.denominator ? `<svg viewBox="0 0 100 100" aria-hidden="true">
      <circle cx="50" cy="50" r="43" />
      <circle cx="50" cy="50" r="43" pathLength="100" stroke-dasharray="${Number(cohort.rate)} 100" />
    </svg>` : '';
    const response = firstHuman.minutes == null ? 'Unavailable' : firstHuman.minutes + ' min';
    return `<section class="panel report-conversion" aria-label="Cohort conversion and response">
      <div class="report-funnel">
        <div class="report-ring">${ring}<strong>${e(rate)}</strong></div>
        <div>
          <h2>${cohort.denominator ? 'Enquiry conversion' : 'Conversion unavailable'}</h2>
          <div class="report-stages">
            <button type="button" class="report-drill" data-metric="cohort">${e(cohort.denominator)} enquiries</button>
            <span aria-hidden="true">→</span>
            <button type="button" class="report-drill" data-metric="cohort-admitted">${e(cohort.admitted)} confirmed</button>
          </div>
          <p>Admissions from this cohort can be confirmed after the period ends.</p>
        </div>
      </div>
      <div class="report-speed">
        <h2>First manual follow-up</h2>
        <div><strong>${e(response)}</strong> ${firstHuman.minutes == null ? '' : 'on average'}</div>
        ${firstHuman.denominator ? `<progress aria-label="Enquiries with recorded timings" value="${Number(firstHuman.sample)}" max="${Number(firstHuman.denominator)}"></progress>` : ''}
        <p>Timings available for ${e(firstHuman.sample)} of ${e(firstHuman.denominator)} enquiries. Includes attempts, not automatic replies.</p>
      </div>
      <details><summary>Timing, attribution &amp; cost definitions</summary>
        <p>${e(firstHuman.definition)}</p><p>${e(attribution)}</p>
        <p>Net collections use payment dates and may include older enquiries. Cost per admission: ${e(costDefinition)}</p>
      </details>
    </section>`;
  }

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
    F.shell.render({
      title: 'Reports', subtitle: 'Admissions & collections',
      content: `<section class="report-toolbar">
        <details id="report-range">
          <summary>${F.ui.icon('today')}<span>Period &amp; filters</span></summary>
          <form id="report-filters" data-filter-only class="report-filter-grid">
            ${field('from', 'From (institute date)')}${field('to', 'To (inclusive)')}
            ${select('courseId', 'Course')}${select('intakeId', 'Intake')}
            ${select('sourceId', 'Source at event')}${select('counsellorId', 'Counsellor at event')}
            <div class="transfer-actions">
              <button class="button button-primary" type="submit">Apply filters</button>
              <button class="button button-secondary" type="button" id="report-reset">Reset</button>
            </div>
          </form>
        </details>
        <button type="button" id="report-refresh" class="button button-secondary">
          <svg class="ui-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="1.8" aria-hidden="true"><path d="M20 4v6h-6M4 20v-6h6M20 10a8.2 8.2 0 0 0-15.5-1M4 14a8.2 8.2 0 0 0 15.5 1"/></svg>Refresh
        </button>
        <p id="report-state" role="status">Loading outcomes…</p>
        <p id="report-error" role="alert"></p>
        <button class="button button-secondary" id="report-retry" hidden>Retry report</button>
      </section><div id="report-content" aria-busy="true"></div>`
    });
    const form = $('#report-filters');
    function query() { return new URLSearchParams({ ...filters, metric, page: String(page) }).toString(); }
    function saveContext() { try { sessionStorage.setItem(key, JSON.stringify({ filters, metric, page })); } catch (_) {} }
    function drill(nextMetric, group, value) { metric = nextMetric; page = 1; if (group) filters[group] = value; saveContext(); load(true); }
    function groupTable(title, rows, dimension, icon) {
      const max = Math.max(1, ...rows.map(r => r.enquiries));
      const row = group => {
        const value = !group.known ? 'unknown' : group.id || 'none';
        const cell = (metricKey, count, label) => `<td><button type="button" class="button button-ghost report-group"
          data-metric="${metricKey}" data-group="${dimension}" data-value="${e(value)}">
          ${e(count)}<span class="report-sr"> ${label} · ${e(group.name)}</span></button></td>`;
        return `<tr><th scope="row">${e(group.name)}
          <progress aria-label="Enquiries relative to largest group" max="${max}" value="${Number(group.enquiries)}"></progress>
        </th>${cell('cohort', group.enquiries, 'enquiries')}${cell('cohort-admitted', group.admissions, 'admissions')}</tr>`;
      };
      return `<section class="panel report-breakdown">
        <header class="panel-header"><h2>${F.ui.icon(icon)}${e(title)}</h2></header>
        <div class="table-wrap"><table class="data-table">
          <caption class="report-sr">Enquiry cohort and confirmed admissions by ${e(title.toLowerCase())}</caption>
          <thead><tr><th scope="col">${e(title)}</th><th scope="col">Enquiries</th><th scope="col">Admitted</th></tr></thead>
          <tbody>${rows.length ? rows.map(row).join('') : '<tr><td colspan="3">No enquiries match these filters.</td></tr>'}</tbody>
        </table></div>
      </section>`;
    }

    function records(chosen) {
      const row = r => `<article class="workspace-card">
        <div class="report-record-name">
          <a href="#/leads/${encodeURIComponent(r.leadId)}"><strong>${e(r.student)}</strong></a>
          ${chosen.money ? `<strong>${e(money(r.amountPaise))}</strong>` : ''}
        </div>
        <p>${e(F.dates.timestamp(r.at, data.timeZone))} · ${r.attributionKnown ? 'Captured attribution' : 'Historical attribution unknown'}</p>
        <p>${e(r.evidence)}</p>
      </article>`;
      return `<section class="panel panel-body" id="report-records" tabindex="-1">
        <div class="report-record-name">
          <h2>${e(chosen.label)} records</h2>
          <button type="button" class="button button-secondary" id="report-export">Export filtered CSV</button>
        </div>
        <p>${e(chosen.definition)}</p>
        <p><strong>${e(data.total)} records · ${e(chosen.money ? money(chosen.value) : chosen.value)} total</strong>. Export uses a fresh snapshot and logs the action.</p>
        <div class="report-record-list">
          ${data.rows.length ? data.rows.map(row).join('') : '<p>No matching records. Unknown historical attribution is not inferred from current assignments.</p>'}
        </div>
        <div class="transfer-actions">
          <button type="button" class="button button-secondary" id="report-prev"${page <= 1 ? ' disabled' : ''}>Previous</button>
          <span>Page ${Number(page)} of ${Math.max(1, Math.ceil(data.total / 50))}</span>
          <button type="button" class="button button-secondary" id="report-next"${page * 50 >= data.total ? ' disabled' : ''}>Next</button>
        </div>
        <p id="report-export-state" role="status"></p>
      </section>`;
    }

    function content() {
      const primary = ['cohort', 'cohort-admitted', 'net', 'outstanding'];
      const chosen = data.metrics.find(m => m.key === data.metric);
      const cards = isPrimary => data.metrics.filter(m => primary.includes(m.key) === isPrimary)
        .map(m => metricCard(m, data.metric)).join('');
      $('#report-content').html(`
        <section class="stats-grid" aria-label="Decision metrics">${cards(true)}</section>
        ${conversionPanel(data)}
        <div class="dashboard-grid">
          ${groupTable('Sources', data.sources, 'sourceId', 'sources')}
          ${groupTable('Counsellors', data.counsellors, 'counsellorId', 'team')}
        </div>
        <details class="panel report-additional"${primary.includes(data.metric) ? '' : ' open'}>
          <summary>More metrics · Follow-ups, demos, fees &amp; history</summary>
          <section class="stats-grid">${cards(false)}</section>
        </details>
        ${records(chosen)}`);
      $('.report-value,.report-drill').on('click', function () { drill($(this).data('metric')); });
      $('.report-group').on('click', function () { drill($(this).data('metric'), $(this).data('group'), $(this).data('value')); });
      $('#report-prev').on('click', () => { page--; saveContext(); load(true); }); $('#report-next').on('click', () => { page++; saveContext(); load(true); });
      $('#report-export').on('click', async function () {
        const b = $(this); b.prop('disabled', true); $('#report-export-state').text('Preparing authorized export…');
        try {
          const response = await fetch(F.config.apiBaseUrl.replace(/\/+$/, '') + base + '/export?' + query(), { headers: { Authorization: 'Bearer ' + F.storage.getToken() } });
          if (!response.ok) { const error = await response.json(); throw new Error(error.message || 'Export failed.'); }
          if (!active()) return;
          const url = URL.createObjectURL(await response.blob()), link = document.createElement('a'); link.href = url; link.download = 'admitorbit-outcomes.csv'; link.click(); URL.revokeObjectURL(url); $('#report-export-state').text('Export downloaded. Spreadsheet formula protection applied.');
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
        for (const [field, kind] of Object.entries({courseId:"course", sourceId:"source", intakeId:"intake", counsellorId:"assignee"})) {
          F.choices.enhance(form[0].elements.namedItem(field), kind);
        }
        const dimensions = ['courseId', 'intakeId', 'sourceId', 'counsellorId'].filter(k => filters[k]).length;
        $('#report-range>summary span').text(F.dates.day(filters.from) + ' – ' + F.dates.day(filters.to)
          + (dimensions ? ' · ' + dimensions + ' active ' + (dimensions === 1 ? 'filter' : 'filters') : ' · Filters'));
        saveContext();
        content();
        $('#report-state').text('Updated ' + F.dates.timestamp(data.generatedAt, data.timeZone)
          + ' · ' + data.timeZone + '. Current work and outstanding fees cover all dates.');
        if (focusRecords) document.getElementById('report-records')?.focus();
      } catch (err) { if (active() && seq === generation) { $('#report-content').empty(); $('#report-state').text('Report unavailable—no partial totals displayed.'); $('#report-error').text(err.message); $('#report-retry').prop('hidden', false); } }
      finally { if (active() && seq === generation) $('#report-content').attr('aria-busy', 'false'); }
    }
    form.on('submit', function (event) { event.preventDefault(); if (!this.reportValidity()) return; F.drafts?.clean(this); $("#report-range").prop("open",false); filters = Object.fromEntries(new FormData(this)); page = 1; saveContext(); load(); });
    $('#report-refresh').on('click', () => load());
    $('#report-reset').on('click', () => { filters = {}; metric = 'cohort'; page = 1; saveContext(); load(); }); $('#report-retry').on('click', () => load()); load();
  }
  F.outcomeReports = { render, money };
})(window);
