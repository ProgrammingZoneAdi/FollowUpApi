(function (window) {
  "use strict";
  const F = window.FollowUp;
  function list(companyId, filters = {}) {
    const query = new URLSearchParams({ page: filters.page || 1, page_size: filters.page_size || 20, search: (filters.search || "").trim(), status: filters.status || "All", priority: filters.priority || "All" });
    for (const key of ["course_id", "source_id", "assigned_to_user_id"]) {
      if (filters[key]) query.set(key, filters[key]);
    }
    return F.api.get(`/api/companies/${encodeURIComponent(companyId)}/leads?${query}`);
  }
  function rowsMarkup(rows) {
    const e = F.escapeHtml;
    return rows.map((lead, index) => {
      const date = lead.next_follow_up_date ? new Date(lead.next_follow_up_date) : null;
      const next = date && !Number.isNaN(date.getTime()) ? date.toLocaleString("en-IN") : "Not scheduled";
      return `<tr><td>${e(lead.lead_name)}</td><td>${e(lead.mobile)}<br>${e(lead.email || "")}</td><td>${e(lead.course_name || "—")}</td><td>${e(lead.source_name || "—")}</td><td>${e(lead.assigned_to_name || "Unassigned")}</td><td>${e(lead.status)}</td><td>${e(lead.priority)}</td><td>${e(next)}</td><td><button class="button button-secondary lead-view-details" data-index="${index}" type="button">View details</button></td></tr>`;
    }).join("");
  }
  function mount(root, company) {
    const select = (name, label, values) => `<label class="form-group"><span class="form-label">${label}</span><select class="field" name="${name}">${values.map(v => `<option>${v}</option>`).join("")}</select></label>`;
    root.html(`<section class="panel"><div class="panel-header"><h3>Company leads</h3></div><div class="panel-body">
      <p>${F.leadCreate.canAssign(company) ? "All company leads" : "Only leads assigned to you"}. Follow-up times use your device timezone.</p>
      <form class="toolbar lead-filters"><label class="form-group"><span class="form-label">Search leads</span><input class="field" type="search" name="search" maxlength="100" /></label>
        ${select("status", "Status", ["All", "New", "Contacted", "Follow-up", "Qualified", "Won", "Lost"])}
        ${select("priority", "Priority", ["All", "Low", "Normal", "High", "Urgent"])}
        ${select("course_id", "Course", [])}${select("source_id", "Source", [])}
        ${F.leadCreate.canAssign(company) ? select("assigned_to_user_id", "Assigned to", []) : ""}
        ${select("page_size", "Per page", [20, 10, 50, 100])}
        <button class="button button-primary" type="submit">Apply filters</button></form>
      <p class="lookup-state" role="status"></p><button class="button button-secondary lookup-retry" type="button" hidden>Retry filter options</button>
      <p class="list-state" role="status" aria-live="polite"></p><p class="list-error" role="alert" hidden></p>
      <button class="button button-secondary list-retry" type="button" hidden>Retry list</button>
      <div class="table-wrap" hidden><table class="data-table"><caption>Leads</caption><thead><tr>${["Name", "Contact", "Course", "Source", "Assigned to", "Status", "Priority", "Next follow-up", "Actions"].map(v => `<th scope="col">${v}</th>`).join("")}</tr></thead><tbody></tbody></table></div>
      <div class="toolbar"><button class="button button-secondary prev" type="button" disabled>Previous</button><span class="page-info"></span><button class="button button-secondary next" type="button" disabled>Next</button></div>
      <div class="lead-details-host"></div></div></section>`);
    const form = root.find(".lead-filters");
    const message = root.find(".list-state"), error = root.find(".list-error"), retry = root.find(".list-retry");
    const prev = root.find(".prev"), next = root.find(".next"), table = root.find(".table-wrap");
    let state = { page: 1, page_size: 20 }, sequence = 0, pages = 0, loading = false, optionsLoading = false;
    let visibleRows = [];
    const details = F.leadDetails.mount(root.find(".lead-details-host"), company, load);
    root.on("click", ".lead-view-details", function () {
      if (loading) return;
      const lead = visibleRows[Number($(this).attr("data-index"))];
      if (lead) details.open(lead.lead_id);
    });
    function validSession() {
      if (!F.storage.getToken()) { F.router.navigate("/login"); return false; }
      if (F.storage.getCompany()?.company_id !== company.company_id) { F.router.navigate("/leads"); return false; }
      return true;
    }
    function load() {
      if (!root[0].isConnected || !validSession()) return;
      const id = ++sequence;
      const current = () => id === sequence && root[0].isConnected;
      loading = true;
      root.attr("aria-busy", "true");
      message.text("Loading leads…"); error.text("").prop("hidden", true); retry.prop("hidden", true);
      table.prop("hidden", true); root.find("tbody").empty(); root.find(".page-info").text(""); prev.add(next).prop("disabled", true);
      list(company.company_id, { ...state }).done(data => {
        if (!current()) return;
        if (!data || !Array.isArray(data.rows) || !Number.isInteger(data.total_count) || data.total_count < 0) {
          message.text(""); error.text("Unexpected leads response. Please retry.").prop("hidden", false); retry.prop("hidden", false); return;
        }
        pages = Math.ceil(data.total_count / state.page_size);
        if (state.page > Math.max(1, pages)) { state.page = Math.max(1, pages); load(); return; }
        visibleRows = data.rows;
        root.find("tbody").html(rowsMarkup(data.rows)); table.prop("hidden", data.rows.length === 0);
        message.text(data.rows.length ? `${data.total_count} lead(s) found.` : "No leads match these filters.");
        root.find(".page-info").text(pages ? `Page ${state.page} of ${pages}` : "0 results");
        prev.prop("disabled", state.page <= 1); next.prop("disabled", state.page >= pages);
      }).fail(failure => {
        if (!current()) return;
        message.text(""); error.text(failure.message || "Unable to load leads.").prop("hidden", false); retry.prop("hidden", false);
      }).always(() => { if (current()) { loading = false; root.removeAttr("aria-busy"); } });
    }
    function fill(name, rows, id, label) {
      const input = form.find(`[name="${name}"]`).empty();
      input.append($("<option>").val("").text("All"));
      rows.forEach(row => input.append($("<option>").val(row[id]).text(`${row[label]}${row.status === "Inactive" ? " (Inactive)" : ""}`)));
      input.prop("disabled", false);
    }
    for (const name of ["course_id", "source_id", "assigned_to_user_id"]) { fill(name, [], "", ""); form.find(`[name="${name}"]`).prop("disabled", true); }
    async function loadOptions() {
      if (optionsLoading || !root[0].isConnected || !validSession()) return;
      optionsLoading = true;
      root.find(".lookup-retry").prop("hidden", true); root.find(".lookup-state").text("Loading filter options…");
      try {
        const all = fetch => F.leadCreate.allOptions(filter => fetch({ ...filter, status: "All" }));
        const [courses, sources, users] = await Promise.all([
          all(f => F.courses.list(company.company_id, f)), all(f => F.sources.list(company.company_id, f)),
          F.leadCreate.canAssign(company) ? all(f => F.team.list(company.company_id, f)) : Promise.resolve([])
        ]);
        if (!root[0].isConnected) return;
        fill("course_id", courses, "course_id", "course_name"); fill("source_id", sources, "source_id", "source_name"); fill("assigned_to_user_id", users, "user_id", "name");
        root.find(".lookup-state").text("");
      } catch (failure) {
        if (root[0].isConnected) { root.find(".lookup-state").text(failure.message || "Filter options unavailable; basic filters still work."); root.find(".lookup-retry").prop("hidden", false); }
      } finally { optionsLoading = false; }
    }
    form.on("submit", function (event) {
      event.preventDefault(); if (!this.reportValidity()) return;
      state = { ...Object.fromEntries(new window.FormData(this).entries()), page: 1 };
      state.page_size = Number(state.page_size); load();
    });
    prev.on("click", () => { if (!loading && state.page > 1) { state.page--; load(); } });
    next.on("click", () => { if (!loading && state.page < pages) { state.page++; load(); } });
    retry.on("click", load); root.find(".lookup-retry").on("click", loadOptions);
    load(); loadOptions();
    return () => { state.page = 1; load(); };
  }
  F.leadList = { mount, list, rowsMarkup };
})(window);
