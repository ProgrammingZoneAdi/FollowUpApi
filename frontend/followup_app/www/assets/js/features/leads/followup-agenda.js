(function (window) {
  "use strict";
  const F = window.FollowUp;

  function today(companyId, page = 1, pageSize = 20) {
    const query = new URLSearchParams({ page, page_size: pageSize });
    return F.api.get(`/api/companies/${encodeURIComponent(companyId)}/follow-ups/today?${query}`);
  }

  function overdue(companyId, page = 1, pageSize = 20) {
    const query = new URLSearchParams({ page, page_size: pageSize });
    return F.api.get(`/api/companies/${encodeURIComponent(companyId)}/follow-ups/overdue?${query}`);
  }

  function upcoming(companyId, page = 1, pageSize = 20) {
    const query = new URLSearchParams({ page, page_size: pageSize });
    return F.api.get(`/api/companies/${encodeURIComponent(companyId)}/follow-ups/upcoming?${query}`);
  }

  const queues = {
    today: { title: "Today follow-ups", fetch: today, empty: "No follow-ups scheduled for today (IST).", count: "scheduled today (IST)", description: "Today means midnight to midnight in India (IST). Earliest appointments appear first." },
    overdue: { title: "Overdue follow-ups", fetch: overdue, empty: "No overdue follow-ups (IST).", count: "overdue (IST)", description: "Overdue means scheduled before today's midnight in India (IST). Appointments earlier today remain in Today. Oldest appointments appear first." },
    upcoming: { title: "Upcoming follow-ups", fetch: upcoming, empty: "No upcoming follow-ups from tomorrow (IST).", count: "scheduled from tomorrow (IST)", description: "Upcoming starts at tomorrow's midnight in India (IST). Appointments later today remain in Today. Nearest appointments appear first." }
  };

  function render() {
    const company = F.storage.getCompany();
    if (!company) {
      F.shell.render({ title: "Follow-ups", content: '<section class="panel panel-body">No active company is available. Contact your administrator.</section>' });
      return;
    }
    F.shell.render({
      title: "Follow-ups",
      subtitle: `Scheduled leads for ${company.company_name}`,
      content: `<section class="panel" id="followup-agenda"><div class="panel-header"><h3 class="agenda-title">Today follow-ups</h3></div><div class="panel-body">
        <p class="agenda-description"></p><p>Appointment times below use your device timezone.</p>
        <p>${F.leadCreate.canAssign(company) ? "All company leads" : "Only leads assigned to you"}. Won, lost and deleted leads are excluded.</p>
        <div class="toolbar"><label class="form-group"><span class="form-label">Follow-up queue</span><select class="field agenda-queue"><option value="today">Today</option><option value="overdue">Overdue</option><option value="upcoming">Upcoming</option></select></label>
          <label class="form-group"><span class="form-label">Per page</span><select class="field agenda-size"><option>10</option><option selected>20</option><option>50</option><option>100</option></select></label>
          <button class="button button-secondary agenda-refresh" type="button">Refresh queue</button></div>
        <p class="agenda-state" role="status" aria-live="polite"></p><p class="agenda-error" role="alert" hidden></p>
        <button class="button button-secondary agenda-retry" type="button" hidden>Retry queue</button>
        <div class="table-wrap" hidden><table class="data-table"><caption>Today's scheduled leads</caption><thead><tr>${["Name", "Contact", "Course", "Source", "Assigned to", "Status", "Priority", "Next follow-up", "Actions"].map(label => `<th scope="col">${label}</th>`).join("")}</tr></thead><tbody></tbody></table></div>
        <div class="toolbar"><button class="button button-secondary agenda-prev" type="button" disabled>Previous</button><span class="agenda-page" aria-live="polite"></span><button class="button button-secondary agenda-next" type="button" disabled>Next</button></div>
        <div class="lead-details-host"></div></div></section>`
    });
    mount($("#followup-agenda"), company);
  }

  function mount(root, company) {
    const message = root.find(".agenda-state"), error = root.find(".agenda-error"), retry = root.find(".agenda-retry");
    const prev = root.find(".agenda-prev"), next = root.find(".agenda-next"), table = root.find(".table-wrap");
    let queue = "today", page = 1, pageSize = 20, pages = 0, sequence = 0, loading = false, visibleRows = [];
    const details = F.leadDetails.mount(root.find(".lead-details-host"), company, load);

    function load() {
      if (!root[0].isConnected) return;
      if (!F.storage.getToken()) { F.router.navigate("/login"); return; }
      if (F.storage.getCompany()?.company_id !== company.company_id) { F.router.navigate("/follow-ups"); return; }
      const id = ++sequence;
      const selected = queues[queue];
      const current = () => id === sequence && root[0].isConnected;
      root.find(".agenda-title").text(selected.title); root.find("caption").text(selected.title);
      root.find(".agenda-description").text(selected.description);
      loading = true; visibleRows = []; root.attr("aria-busy", "true");
      message.text(`Loading ${selected.title.toLowerCase()}…`); error.text("").prop("hidden", true); retry.prop("hidden", true);
      table.prop("hidden", true); root.find("tbody").empty(); root.find(".agenda-page").text(""); prev.add(next).prop("disabled", true);
      selected.fetch(company.company_id, page, pageSize).done(data => {
        if (!current()) return;
        if (!data || !Array.isArray(data.rows) || !Number.isInteger(data.total_count) || data.total_count < 0
          || data.rows.some(lead => !lead || lead.company_id !== company.company_id || !lead.lead_id)) {
          message.text(""); error.text("Unexpected follow-ups response. Please retry.").prop("hidden", false); retry.prop("hidden", false); return;
        }
        pages = Math.ceil(data.total_count / pageSize);
        if (page > Math.max(1, pages)) { page = Math.max(1, pages); load(); return; }
        visibleRows = data.rows;
        root.find("tbody").html(F.leadList.rowsMarkup(visibleRows)); table.prop("hidden", !visibleRows.length);
        message.text(visibleRows.length ? `${data.total_count} lead(s) ${selected.count}.` : selected.empty);
        root.find(".agenda-page").text(pages ? `Page ${page} of ${pages}` : "0 results");
        prev.prop("disabled", page <= 1); next.prop("disabled", page >= pages);
      }).fail(failure => {
        if (!current()) return;
        message.text(""); error.text(failure.message || `Unable to load ${selected.title.toLowerCase()}.`).prop("hidden", false); retry.prop("hidden", false);
      }).always(() => { if (current()) { loading = false; root.removeAttr("aria-busy"); } });
    }

    root.on("click", ".lead-view-details", function () {
      if (loading) return;
      const lead = visibleRows[Number($(this).attr("data-index"))];
      if (lead) details.open(lead.lead_id);
    });
    root.find(".agenda-queue").on("change", function () {
      const value = $(this).val();
      if (!Object.prototype.hasOwnProperty.call(queues, value)) return;
      queue = value; page = 1; load();
    });
    root.find(".agenda-size").on("change", function () { pageSize = Number($(this).val()); page = 1; load(); });
    root.find(".agenda-refresh").on("click", () => { page = 1; load(); });
    prev.on("click", () => { if (!loading && page > 1) { page--; load(); } });
    next.on("click", () => { if (!loading && page < pages) { page++; load(); } });
    retry.on("click", load);
    load();
  }

  F.followUpAgenda = { today, overdue, upcoming, render, mount };
})(window);
