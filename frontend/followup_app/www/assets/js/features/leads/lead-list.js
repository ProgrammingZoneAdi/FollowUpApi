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
  function student(lead, index, card = false) {
    const e = F.escapeHtml;
    const title = `<a href="#/leads/${e(lead.lead_id)}" class="lead-name lead-view-details" data-index="${index}">${e(lead.lead_name)}</a>`;
    return `<div class="student-link">
      ${F.ui.avatar(lead.lead_name)}
      <div>${card ? `<h3>${title}</h3>` : title}
      <span class="enquiry-meta">${e(lead.mobile)}</span></div>
    </div>`;
  }

  function owner(name) {
    return name
      ? `<span class="student-owner">${F.ui.avatar(name)}<span>${F.escapeHtml(name)}</span></span>`
      : '<span class="enquiry-meta">Unassigned</span>';
  }

  function nextAction(lead) {
    if (!lead.next_follow_up_date) {
      return ["Won", "Lost"].includes(lead.status)
        ? '<span class="enquiry-meta">Closed</span>'
        : '<span class="needs-date">Needs scheduling</span>';
    }
    const [day, ...time] = F.escapeHtml(F.leadDetails.dateText(lead.next_follow_up_date)).split(", ");
    return `<span class="student-due">${F.ui.icon("today")}<span>${day}<span class="enquiry-meta">${time.join(", ")}</span></span></span>`;
  }

  function rowsMarkup(rows) {
    const e = F.escapeHtml;
    return rows.map((lead, index) => `<tr>
      <td>${student(lead, index)}</td>
      <td>${e(lead.course_name || "No course")}<span class="enquiry-meta">${e(lead.source_name || "No source")}</span></td>
      <td>${F.ui.badge(lead.status)}<span class="enquiry-meta">${e(lead.priority)}</span></td>
      <td>${nextAction(lead)}</td>
      <td>${owner(lead.assigned_to_name)}</td>
      <td><button class="button button-secondary preview-lead" data-index="${index}" type="button" aria-label="View enquiry preview for ${e(lead.lead_name)}">Preview</button></td>
    </tr>`).join("");
  }

  function cardsMarkup(rows) {
    const e = F.escapeHtml;
    return rows.map((lead, index) => `<article class="enquiry-card">
      <header>${student(lead, index, true)}${F.ui.badge(lead.status)}</header>
      <dl>
        <div><dt>Course</dt><dd>${e(lead.course_name || "Not selected")}</dd></div>
        <div><dt>Owner</dt><dd>${e(lead.assigned_to_name || "Unassigned")}</dd></div>
        <div><dt>Next action</dt><dd>${nextAction(lead)}</dd></div>
        <div><dt>Priority</dt><dd>${e(lead.priority)}</dd></div>
      </dl>
      <button class="button button-secondary preview-lead" data-index="${index}" type="button" aria-label="View enquiry preview for ${e(lead.lead_name)}">View enquiry preview</button>
    </article>`).join("");
  }
  async function preview(lead, company, origin) {
    const token = F.storage.getToken();
    if (!token || company.company_id !== F.storage.getCompany()?.company_id || lead.company_id !== company.company_id) return;
    const e=F.escapeHtml;
    const d=$(`<dialog class="dialog outcome-drawer enquiry-preview" aria-labelledby="preview-heading">
      <header class="dialog-header"><h2 id="preview-heading">Enquiry preview</h2><button class="icon-button" aria-label="Close preview">${F.ui.icon("close")}</button></header>
      <div class="dialog-body">
        <div class="student-banner">${F.ui.avatar(lead.lead_name)}
          <div><h2>${e(lead.lead_name)}</h2><span class="enquiry-meta">${e(lead.mobile)}</span></div>
          ${F.ui.badge(lead.status)}
        </div>
        <dl class="preview-facts">
          <div><dt>Course</dt><dd>${e(lead.course_name || "Course not selected")}</dd></div>
          <div><dt>Owner</dt><dd>${owner(lead.assigned_to_name)}</dd></div>
          <div><dt>Next action</dt><dd>${nextAction(lead)}</dd></div>
        </dl>
        <a class="button button-primary" href="#/leads/${e(lead.lead_id)}">Open full record</a>
        <h3>Recent activity</h3><div role="status">Loading activity…</div>
      </div></dialog>`).appendTo("body");
    d.find("button").on("click",()=>d[0].close());
    d.on("close",()=>{d.remove();if(origin.isConnected)origin.focus({preventScroll:true});});
    d[0].showModal();
    try {
      const data=await F.api.get("/api/companies/"+company.company_id+"/workspace/enquiries/"+lead.lead_id+"/timeline?page=1");
      if (!d[0].isConnected || F.storage.getCompany()?.company_id !== company.company_id || F.storage.getToken() !== token) return;
      d.find("[role=status]").html(data.rows.slice(0,3).map(x=>`<article class="timeline-item"><strong>${e(x.kind)}</strong><small>${e(F.dates.timestamp(x.at,data.time_zone))}</small><p>${e(x.text)}</p></article>`).join("")||"No activity yet.");
    } catch(err){d.find("[role=status]").text(err.message);}
  }
  function mount(root, company) {
    const select = (name, label, values) => `<label class="form-group"><span class="${name === 'status' ? 'sr-only' : 'form-label'}">${label}</span>
      <select class="field" name="${name}">${values.map(v => name === "status" && v === "All" ? '<option value="All">All statuses</option>' : `<option value="${v}">${v}</option>`).join("")}</select></label>`;
    root.html(`<section class="panel enquiry-browser"><div class="panel-body">
      <details class="filter-disclosure" open>
        <summary>${F.ui.icon("filter")} Search &amp; filters</summary>
        <form class="toolbar lead-filters" data-filter-only>
          <label class="form-group student-search"><span class="sr-only">Search enquiries</span>
            ${F.ui.icon("search")}<input class="field" type="search" name="search" placeholder="Student name or phone" maxlength="100" />
          </label>
          ${select("status", "Status", ["All", "New", "Contacted", "Follow-up", "Qualified", "Won", "Lost"])}
          ${select("priority", "Priority", ["All", "Low", "Normal", "High", "Urgent"])}
          ${select("course_id", "Course", [])}${select("source_id", "Source", [])}
          ${F.leadCreate.canAssign(company) ? select("assigned_to_user_id", "Assigned to", []) : ""}
          ${select("page_size", "Per page", [20, 10, 50, 100])}
          <button class="button button-primary" type="submit">${F.ui.icon("check")} Apply</button>
          <button class="button button-secondary reset-filters" type="button">Reset</button>
        </form>
      </details>
      <p class="lookup-state" role="status"></p><button class="button button-secondary lookup-retry" type="button" hidden>Retry filter options</button>
      <div class="results-summary">
        <p class="list-state" role="status" aria-live="polite"></p><div class="filter-tags"></div>
      </div>
      ${F.ui.skeleton()}<div class="list-empty" hidden></div><p class="list-error" role="alert" hidden></p>
      <button class="button button-secondary list-retry" type="button" hidden>Retry list</button>
      <div class="table-wrap" hidden><table class="data-table enquiry-table"><caption class="sr-only">Enquiries</caption><thead><tr>${["Student", "Course / source", "Sales stage", "Next action", "Owner", "Actions"].map(v => `<th scope="col">${v}</th>`).join("")}</tr></thead><tbody></tbody></table><div class="enquiry-cards"></div></div>
      <div class="pagination"><button class="button button-secondary prev" type="button" disabled>Previous</button><span class="page-info"></span><button class="button button-secondary next" type="button" disabled>Next</button></div>
      <div class="lead-details-host"></div></div></section>`);
    const form = root.find(".lead-filters");
    const message = root.find(".list-state"), error = root.find(".list-error"), retry = root.find(".list-retry");
    const prev = root.find(".prev"), next = root.find(".next"), table = root.find(".table-wrap");
    const contextKey = company.company_id + ":" + F.storage.getUser().user_id;
    const saved = F.ui.readContext(contextKey);
    const preferences = "followup.enquiries.columns."+contextKey;
    const settings = F.storage.get(preferences, {});
    const options = $(`<button type="button" class="button button-secondary columns-toggle" title="Columns and density" aria-label="Columns and density">${F.ui.icon("settings")} View</button>`);
    form.append(options);
    const fields = {course:2,stage:3,next:4,owner:5};
    function applyColumns() {
      table.toggleClass("compact", !!settings.compact);
      for (const [name,i] of Object.entries(fields))
        table.find("tr > :nth-child("+i+")").prop("hidden",settings[name]===false);
    }
    options.on("click",function(){
      const d = $('<dialog class="dialog directory" aria-label="Table display"><header class="dialog-header"><h2>Table display</h2><button class="icon-button" aria-label="Close">'+F.ui.icon("close")+'</button></header><div class="dialog-body"><p>Desktop columns · saved on this device</p></div></dialog>').appendTo("body");
      for (const [key,label] of Object.entries({course:"Course & source",stage:"Stage & priority",next:"Next action",owner:"Owner",compact:"Compact rows"})) {
        const box=$('<label class="checkbox-row"><input type="checkbox"> '+label+'</label>').appendTo(d.find(".dialog-body"));
        box.find("input").prop("checked", key==="compact"?!!settings.compact:settings[key]!==false).on("change",function(){
          settings[key]=this.checked;applyColumns();
          try { F.storage.set(preferences,settings); }
          catch { d.find("p").text("Storage is unavailable. Changes apply to this view only."); }
        });
      }
      d.find("button").on("click",()=>d[0].close());
      d.on("close",()=>{d.remove();this.focus();});
      d[0].showModal();
    });
    root.on("click",".preview-lead",async function(){
      const lead=visibleRows[Number(this.dataset.index)];
      if (!lead || loading || !validSession()) return;
      saved.focus=lead.lead_id; persist();
      preview(lead, company, this);
    });
    if (window.innerWidth<=820) root.find(".filter-disclosure").prop("open",false);
    let state = { page: 1, page_size: 20, ...saved.filters }, sequence = 0, pages = 0, loading = false, optionsLoading = false;
    const more = $(`<button class="button button-secondary expand-filters" type="button" aria-controls="enquiry-facets" aria-expanded="false">
      ${F.ui.icon("filter")} Filters <span hidden></span>${F.ui.icon("down")}</button>`);
    const facets = $('<div class="form-grid" id="enquiry-facets" hidden></div>');
    facets.append(form.children("label").slice(2));
    form.append(facets);
    more.on("click", () => {
      const expand = facets.prop("hidden");
      more.attr("aria-expanded", String(expand));
      facets.prop("hidden", !expand);
    });
    form.find("[type=submit]").before(more);
    let visibleRows = [];
    for (const [key,value] of Object.entries(state)) form.find('[name="' + key + '"]').val(value);
    const choices = {course_id:"course", source_id:"source", assigned_to_user_id:"assignee"};
    const labels = {search:"Search", status:"Status", priority:"Priority", course_id:"Course", source_id:"Source", assigned_to_user_id:"Owner"};
    function filterTags() {
      const tags = root.find(".filter-tags").empty();
      let advanced = 0;
      form.find("input[name],select").each(function () {
        const value = state[this.name];
        if (!value || value === "All" || this.name === "page_size") return;
        const option = Array.from(this.options || []).find(item => item.value === value);
        if (facets[0].contains(this)) advanced++;
        const label = labels[this.name] + ": " + (option?.text || (choices[this.name] ? "Unavailable" : value));
        const chip = $('<button type="button" class="remove-filter"></button>')
          .attr("aria-label", "Remove " + label).text(label).append(F.ui.icon("close"));
        chip.on("click", () => {
          const empty = ["priority", "status"].includes(this.name) ? "All" : "";
          this.value = empty;
          if (choices[this.name]) F.choices.enhance(this, choices[this.name]);
          state = { ...state, [this.name]: empty, page:1 };
          persist();
          load();
          const disclosure = root.find(".filter-disclosure")[0];
          (disclosure.open ? more[0] : disclosure.querySelector("summary")).focus({preventScroll:true});
        });
        tags.append(chip);
      });
      more.find("span").text(advanced).prop("hidden", advanced === 0);
      return tags;
    }
    function persist() { F.ui.saveContext(contextKey, { filters: state, scroll: window.scrollY, focus: saved.focus }); }
    $(window).off("scroll.enquiries").on("scroll.enquiries", () => { if (root[0].isConnected) persist(); });
    let restoring = true;
    root.on("click", ".lead-view-details", function () {
      if (loading) return;
      const lead = visibleRows[Number($(this).attr("data-index"))];
      if (lead) { saved.focus = lead.lead_id; persist(); }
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
      message.text("Loading enquiries…"); root.find(".ui-skeleton").prop("hidden",false); root.find(".list-empty").prop("hidden",true); error.text("").prop("hidden", true); retry.prop("hidden", true);
      table.prop("hidden", true); root.find("tbody").empty(); root.find(".page-info").text(""); prev.add(next).prop("disabled", true);
      list(company.company_id, { ...state }).done(data => {
        if (!current()) return;
        if (!data || !Array.isArray(data.rows) || data.rows.some(row=>!row?.lead_id || row.company_id!==company.company_id) || !Number.isInteger(data.total_count) || data.total_count < 0) {
          message.text(""); error.text("Unexpected leads response. Please retry.").prop("hidden", false); retry.prop("hidden", false); return;
        }
        pages = Math.ceil(data.total_count / state.page_size);
        if (state.page > Math.max(1, pages)) { state.page = Math.max(1, pages); load(); return; }
        visibleRows = data.rows;
        root.find("tbody").html(rowsMarkup(data.rows)); root.find(".enquiry-cards").html(cardsMarkup(data.rows)); applyColumns(); table.prop("hidden", data.rows.length === 0);
        message.text(data.rows.length ? `${data.total_count} ${data.total_count===1?"enquiry":"enquiries"} · next action first` : "");
        const tags=filterTags();
        root.find(".list-empty").html(tags.children().length ? F.ui.empty("No matching enquiries","Clear filters or try another search.") : F.ui.empty("No enquiries yet","Select New enquiry to get started.")).prop("hidden",data.rows.length > 0);
        if (restoring) {
          restoring = false;
          window.requestAnimationFrame(() => {
            const index = visibleRows.findIndex(row => row.lead_id === saved.focus);
            if (index >= 0) root.find(`.lead-view-details[data-index="${index}"]`).filter(":visible")[0]?.focus({ preventScroll: true });
            window.scrollTo(0, saved.scroll || 0);
          });
        }
        root.find(".page-info").text(pages ? `Page ${state.page} of ${pages}` : "0 results");
        prev.prop("disabled", state.page <= 1); next.prop("disabled", state.page >= pages);
      }).fail(failure => {
        if (!current()) return;
        message.text(""); error.text(failure.status === 403 ? "You do not have permission to view these enquiries. Contact your administrator." : !window.navigator.onLine ? "You are offline. Reconnect, then retry. Your filters are saved." : failure.message || "Unable to load enquiries.").prop("hidden", false); retry.prop("hidden", false);
      }).always(() => { if (current()) { loading = false; root.removeAttr("aria-busy"); root.find(".ui-skeleton").prop("hidden",true); } });
    }
    function fill(name, rows, id, label) {
      const input = form.find(`[name="${name}"]`).empty();
      const all = {course_id:"All courses",source_id:"All sources",assigned_to_user_id:"Anyone"};
      input.append($("<option>").val("").text(all[name]));
      rows.forEach(row => input.append($("<option>").val(row[id]).text(`${row[label]}${row.status === "Inactive" ? " (Inactive)" : ""}`)));
      input.prop("disabled", false); if (state[name]) input.val(state[name]);
      F.choices.enhance(input[0], choices[name]);
    }
    for (const name of ["course_id", "source_id", "assigned_to_user_id"]) { const field = form[0].elements.namedItem(name); if (field) field.disabled = true; }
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
        filterTags(); root.find(".lookup-state").text("");
      } catch (failure) {
        if (root[0].isConnected) { root.find(".lookup-state").text(failure.message || "Filter options unavailable; basic filters still work."); root.find(".lookup-retry").prop("hidden", false); }
      } finally { optionsLoading = false; }
    }
    form.on("submit", function (event) {
      event.preventDefault(); if (!this.reportValidity()) return;
      F.drafts?.clean(this);
      if(window.innerWidth<=820) root.find(".filter-disclosure").prop("open",false);
      state = { ...Object.fromEntries(new window.FormData(this).entries()), page: 1 };
      state.page_size = Number(state.page_size); persist(); load();
    });
    prev.on("click", () => { if (!loading && state.page > 1) { state.page--; persist(); load(); } });
    next.on("click", () => { if (!loading && state.page < pages) { state.page++; persist(); load(); } });
    root.find(".reset-filters").on("click", () => { state = { page:1, page_size:20 }; form[0].reset(); for (const key of ["course_id","source_id","assigned_to_user_id"]) form.find('[name="' + key + '"]').val(""); persist(); load(); });
    retry.on("click", load); root.find(".lookup-retry").on("click", loadOptions);
    load(); loadOptions();
    return () => { state.page = 1; load(); };
  }
  F.leadList = { mount, list, rowsMarkup, cardsMarkup, preview };
})(window);
