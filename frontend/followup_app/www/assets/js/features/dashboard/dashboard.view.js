(function (window) {
  "use strict";
  const F = window.FollowUp;
  const metrics = [
    ["total_leads", "Total leads", "Excludes deleted leads"],
    ["active_leads", "Active leads", "Excludes Won and Lost"],
    ["converted_leads", "Converted leads", "Won leads"],
    ["conversion_rate", "Conversion rate", "Won / total leads"],
    ["today_follow_ups", "Due today", "Full institute calendar day"],
    ["late_today_follow_ups", "Late today", "Earlier today; also counted in Due today"],
    ["overdue_follow_ups", "Overdue", "Before today's institute midnight"],
    ["upcoming_follow_ups", "Upcoming", "From tomorrow"],
    ["unscheduled_leads", "Needs scheduling", "Open leads without an appointment"]
  ];

  function summary(companyId) {
    return F.api.get(`/api/companies/${encodeURIComponent(companyId)}/dashboard/summary`);
  }

  function valid(data, companyId) {
    return !!data && data.company_id === companyId && ["Company", "Assigned"].includes(data.scope)
      && typeof data.summary_date === "string" && typeof data.time_zone === "string"
      && typeof data.generated_at === "string" && !Number.isNaN(new Date(data.generated_at).getTime())
      && metrics.every(([key]) => key === "conversion_rate"
        ? Number.isFinite(data[key]) && data[key] >= 0 && data[key] <= 100
        : Number.isInteger(data[key]) && data[key] >= 0)
      && Array.isArray(data.pipeline) && data.pipeline.every(item => item && typeof item.status === "string" && Number.isInteger(item.count) && item.count >= 0)
      && Array.isArray(data.next_follow_ups_today) && data.next_follow_ups_today.every(lead => lead && lead.company_id === companyId && lead.lead_id);
  }

  function markup(data) {
    const e = F.escapeHtml;
    const symbols = {
      total_leads: ['enquiries', 'wine'], active_leads: ['team', 'purple'],
      converted_leads: ['courses', 'green'], conversion_rate: ['dashboard', 'green'],
      today_follow_ups: ['today', 'wine'], late_today_follow_ups: ['agenda', 'amber'],
      overdue_follow_ups: ['bell', 'amber'], upcoming_follow_ups: ['today', 'purple'],
      unscheduled_leads: ['agenda', 'wine']
    };
    const stats = metrics.map(([key, label, foot]) => `<article class="stat-card report-metric report-tone-${symbols[key][1]}">
      <div class="stat-label"><span class="stat-icon">${F.ui.icon(symbols[key][0])}</span>${label}</div>
      <div class="stat-value">${e(key === "conversion_rate" ? `${data[key].toFixed(2)}%` : data[key].toLocaleString("en-IN"))}</div><div class="stat-foot">${foot}</div>${key === "unscheduled_leads" ? '<a href="#/follow-ups/needs-scheduling">Open needs scheduling</a>' : key === "late_today_follow_ups" ? '<a href="#/follow-ups/late-today">Open late today</a>' : ""}</article>`).join("");
    const largestStage = Math.max(1, ...data.pipeline.map(item => item.count));
    const pipeline = data.pipeline.map(item => `<tr><th scope="row">${e(item.status)}
      <progress aria-label="Leads relative to largest stage" value="${item.count}" max="${largestStage}"></progress></th><td>${e(item.count)}</td></tr>`).join("");
    const appointments = data.next_follow_ups_today.map((lead, index) => `<div class="followup-item"><div>
      <div class="followup-name">${e(lead.lead_name)}</div><div class="followup-detail">${e(F.leadDetails.dateText(lead.next_follow_up_date))}</div>
      <div class="followup-detail">${e(lead.course_name || "No course")} · ${e(lead.status)} · ${e(lead.assigned_to_name || "Unassigned")}</div></div>
      <button class="button button-secondary dashboard-lead-details" data-index="${index}" type="button">View details</button></div>`).join("");
    return `<div class="summary-context"><span class="summary-scope">${data.scope === "Company" ? "Company overview" : "Assigned to you"}</span>
      <span>${e(F.dates.day(data.summary_date))} · ${e(data.time_zone)}</span>
      <details><summary>Updated ${e(F.leadDetails.dateText(data.generated_at))}</summary><p>Daily totals and appointment display use ${e(data.time_zone)}. Late today is included in Due today, not Overdue.</p></details></div>
      <section class="stats-grid" aria-label="Lead summary">${stats}</section>
      <section class="dashboard-grid"><article class="panel"><header class="panel-header"><div><h3>Lead pipeline</h3><p>Current distribution across stages</p></div><a class="button button-ghost" href="#/leads">View all</a></header>
        <div class="table-wrap"><table class="data-table"><caption>Lead counts by status</caption><thead><tr><th scope="col">Status</th><th scope="col">Leads</th></tr></thead><tbody>${pipeline}</tbody></table></div></article>
        <article class="panel"><header class="panel-header"><div><h3>Next follow-ups today</h3><p>Up to 5 appointments remaining today in the institute timezone, earliest first. Earlier appointments remain in the Today queue.</p></div></header>
          <div class="panel-body followup-list">${appointments || "<p>No more scheduled appointments today.</p>"}<a class="button button-ghost" href="#/follow-ups">View follow-up queues</a></div></article></section>`;
  }

  function render() {
    const company = F.storage.getCompany();
    if (!company) {
      F.shell.render({ title: "Dashboard", content: '<section class="panel panel-body">No active company is available. Contact your administrator.</section>' });
      return;
    }
    F.shell.render({ title: "Dashboard", subtitle: `Lead summary for ${company.company_name}`, content: `<section id="live-dashboard">
      <div class="page-heading"><div><h2>Enquiry overview</h2><p>Pipeline and appointments in your workspace.</p></div><div class="toolbar"><button class="button button-secondary dashboard-refresh" type="button">Refresh summary</button><a class="button button-primary" href="#/leads?new=1">${F.ui.icon("plus")} New enquiry</a></div></div>
      <p class="dashboard-state" role="status" aria-live="polite"></p><p class="dashboard-error" role="alert" hidden></p><button class="button button-secondary dashboard-retry" type="button" hidden>Retry summary</button>
      <div class="dashboard-summary"></div><div class="lead-details-host"></div></section>` });
    mount($("#live-dashboard"), company);
  }

  function mount(root, company) {
    const content = root.find(".dashboard-summary"), message = root.find(".dashboard-state"), error = root.find(".dashboard-error"), retry = root.find(".dashboard-retry");
    let sequence = 0, visibleLeads = [];
    const details = F.leadDetails.mount(root.find(".lead-details-host"), company, load);
    function load() {
      if (!root[0].isConnected) return;
      if (!F.storage.getToken()) { F.router.navigate("/login"); return; }
      if (F.storage.getCompany()?.company_id !== company.company_id) { F.router.navigate("/dashboard"); return; }
      const id = ++sequence;
      const current = () => id === sequence && root[0].isConnected;
      visibleLeads = []; content.empty(); root.attr("aria-busy", "true"); message.text("Loading dashboard summary…");
      error.text("").prop("hidden", true); retry.prop("hidden", true);
      summary(company.company_id).done(data => {
        if (!current()) return;
        if (!valid(data, company.company_id)) {
          message.text(""); error.text("Unexpected dashboard response. Please retry.").prop("hidden", false); retry.prop("hidden", false); return;
        }
        visibleLeads = data.next_follow_ups_today; content.html(markup(data));
        message.text(data.total_leads ? "Summary loaded." : "No leads yet. Add your first lead to get started.");
      }).fail(failure => {
        if (!current()) return;
        message.text(""); error.text(failure.message || "Unable to load dashboard summary.").prop("hidden", false); retry.prop("hidden", false);
      }).always(() => { if (current()) root.removeAttr("aria-busy"); });
    }
    root.on("click", ".dashboard-lead-details", function () {
      const lead = visibleLeads[Number($(this).attr("data-index"))];
      if (lead) details.open(lead.lead_id);
    });
    root.find(".dashboard-refresh").on("click", load); retry.on("click", load);
    load();
  }

  F.dashboardView = { render: () => F.outcomeReports ? F.outcomeReports.render() : render(), renderLegacy: render, summary, valid, markup, mount };
})(window);
