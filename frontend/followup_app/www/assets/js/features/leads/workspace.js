(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const labels = { "new": "New", "due-now": "Due now", "late-today": "Late today", "overdue": "Overdue", "needs-scheduling": "Needs scheduling", "unassigned": "Unassigned" };
  const queues = [
    { id: "due-now", icon: "agenda" },
    { id: "late-today", icon: "bell" },
    { id: "overdue", icon: "alert" },
    { id: "new", icon: "enquiries" },
    { id: "needs-scheduling", icon: "today" },
    { id: "unassigned", icon: "team" }
  ];
  const symbols = {
    alert: '<circle cx="12" cy="12" r="9"/><path d="M12 7v6m0 3v.3"/>',
    guide: '<circle cx="12" cy="12" r="9"/><path d="M12 17v-5h-1m1-4v.2"/>',
    refresh: '<path d="M20 10a8 8 0 1 0-.7 6M20 4v6h-6"/>',
    next: '<path d="M5 12h14m-6-6 6 6-6 6"/>',
    complete: '<circle cx="12" cy="12" r="9"/><path d="m8 12 3 3 5-6"/>'
  };
  function icon(name) {
    return symbols[name]
      ? `<svg class="ui-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${symbols[name]}</svg>`
      : F.ui.icon(name);
  }
  function queueButton({ id, icon: symbol }, count, active) {
    return `<button type="button" class="queue-tile" data-queue="${id}" aria-pressed="${active}">
      <span class="queue-symbol">${icon(symbol)}</span>
      <span class="queue-label">${labels[id]}</span>
      <strong>${e(count)}</strong>
      <span class="queue-go">${icon("next")}</span>
    </button>`;
  }
  function emptyQueue(visible, counts, current, searching) {
    const next = visible.find(q => q.id !== current && counts[q.id] > 0);
    const action = next
      ? `<button type="button" class="button button-secondary" data-open-queue="${next.id}">${labels[next.id]} (${e(counts[next.id])}) ${icon("next")}</button>`
      : "";
    return `<div class="work-empty">
      <span class="work-empty-icon">${icon(searching ? "search" : "complete")}</span>
      <h3>${searching ? "No matching enquiries" : "You’re up to date in this queue"}</h3>
      <p>${searching ? "Try another student name or phone number." : next ? "Continue with your next queue." : "There’s nothing waiting here right now."}</p>
      <div>${searching ? '<button type="button" class="button button-secondary work-clear">Clear search</button>' : ""}${action}</div>
    </div>`;
  }
  const drafts = new Map();
  function readDraft(key) {
    try { return drafts.get(key) || JSON.parse(window.sessionStorage.getItem(key + ".draft")); }
    catch { return drafts.get(key); }
  }
  function persistDraft(key, draft) {
    drafts.set(key, draft);
    try { window.sessionStorage.setItem(key + ".draft", JSON.stringify(draft)); } catch { /* In-memory retry remains available. */ }
  }
  const base = c => `/api/companies/${encodeURIComponent(c.company_id)}`;
  const date = value => value ? window.FollowUp.dates.timestamp(value) : "Not scheduled";
  const scope = c => `followup.workspace.${F.storage.getUser()?.user_id}.${c.company_id}`;
  function links(phone, name, compact = false) {
    if (!/^\+[1-9]\d{7,14}$/.test(phone || "")) return '<span>Contact number needs review before shortcuts are available.</span>';
    return `<a class="button button-secondary" aria-label="Call" title="Call" href="tel:${e(phone)}">${F.ui.icon("phone")}${compact ? "" : " Call"}</a><a class="button button-secondary" target="_blank" rel="noopener noreferrer" title="Open WhatsApp" aria-label="Open WhatsApp" href="https://wa.me/${phone.substring(1)}?text=${encodeURIComponent(`Hello ${name}, following up on your course enquiry.`)}">${compact ? F.ui.icon("inbox") : "WhatsApp"}</a>`;
  }
  function outcome(company, leadId, refresh, opener) {
    const draftKey = scope(company) + "." + leadId;
    let draft = readDraft(draftKey) || { key: crypto.randomUUID(), values: {} }, busy = false, lead;
    drafts.set(draftKey, draft);
    const dialog = $(`<dialog class="dialog outcome-drawer" aria-labelledby="outcome-title"><div class="dialog-header"><h2 id="outcome-title">Record outcome</h2><button type="button" class="icon-button outcome-close" aria-label="Close outcome">${F.ui.icon("close")}</button></div><div class="dialog-body"><p role="status" class="outcome-state">Loading current enquiry…</p><p>Manual entry only. Opening Call or WhatsApp does not verify connection or delivery.</p><form class="login-form"><label class="form-group"><span class="form-label">Outcome</span><select class="field" name="outcome">${["No answer", "Busy", "Wrong number", "Connected", "Interested", "Won", "Lost"].map(x => `<option>${x}</option>`).join("")}</select></label><label class="form-group"><span class="form-label">Channel</span><select class="field" name="channel">${["Call", "WhatsApp", "Email", "Meeting", "Other"].map(x => `<option>${x}</option>`).join("")}</select></label><label class="form-group"><span class="form-label">Note / lost reason</span><textarea class="field" name="note" maxlength="2000" rows="3" required></textarea></label><label class="form-group"><span class="form-label">Next action (device local time)</span><input class="field" type="datetime-local" name="next" required /></label><p class="outcome-error" role="alert" tabindex="-1" hidden></p><div class="transfer-actions"><button class="button button-primary outcome-save" type="submit" disabled>Save outcome & next action</button><button class="button button-secondary outcome-reload" type="button">Reload enquiry</button></div></form></div></dialog>`).appendTo("body");
    const form = dialog.find("form"), state = dialog.find(".outcome-state"), error = dialog.find(".outcome-error");
    Object.entries(draft.values).forEach(([key, value]) => form.find(`[name="${key}"]`).val(value));
    function lock() { form.find("input,select,textarea").prop("disabled", busy || !!draft.submitted); dialog.find(".outcome-save").prop("disabled", busy || !lead); }
    function schedule() { const closed = ["Won", "Lost"].includes(form.find("[name=outcome]").val()); form.find("[name=next]").prop("required", !closed).closest("label").prop("hidden", closed); }
    form.on("input change", () => { draft.values = Object.fromEntries(new FormData(form[0])); persistDraft(draftKey, draft); error.prop("hidden", true); schedule(); });
    async function load(reset) {
      if (busy) return; busy = true; lock(); error.prop("hidden", true);
      try {
        lead = await F.api.get(base(company) + `/leads/${encodeURIComponent(leadId)}`);
        if (!dialog[0].isConnected) return;
        if (reset) { draft.submitted = null; draft.key = crypto.randomUUID(); }
        draft.version = lead.updated_on || lead.created_on;
        state.text(`${lead.lead_name} · ${lead.course_name || 'No course'} · ${lead.status} · Current next action: ${date(lead.next_follow_up_date)}. ${draft.submitted ? "Previous request outcome is unknown; retry unchanged to reconcile." : "Review your draft before saving."}`);
      } catch (failure) { error.text(failure.message).prop("hidden", false); }
      finally { busy = false; lock(); schedule(); }
    }
    dialog.find(".outcome-reload").on("click", () => {
      if (draft.submitted) { error.text("Retry the unchanged save first to reconcile its outcome. Do not start a second interaction while the result is unknown.").prop("hidden", false); return; }
      load(true);
    });
    form.on("submit", async function (event) {
      event.preventDefault(); if (busy || !lead || !this.reportValidity()) return;
      if (!draft.submitted) {
        draft.values = Object.fromEntries(new FormData(this)); const v = draft.values;
        const closed = ["Won", "Lost"].includes(v.outcome), next = closed ? null : new Date(v.next);
        if (!closed && (!next || !Number.isFinite(next.getTime()) || next <= new Date())) { error.text("Choose a future next action.").prop("hidden", false)[0].focus(); return; }
        draft.submitted = { requestKey: draft.key, expectedUpdatedOn: draft.version, outcome: v.outcome, channel: v.channel, note: v.note, nextAction: next?.toISOString() || null };
        persistDraft(draftKey, draft);
      }
      busy = true; lock(); error.prop("hidden", true);
      try {
        await F.api.post(base(company) + `/workspace/enquiries/${leadId}/outcome`, draft.submitted);
        drafts.delete(draftKey);
        try { window.sessionStorage.removeItem(draftKey + ".draft"); } catch { /* Save already confirmed by server. */ }
        dialog[0].close(); F.toast("Outcome and next action saved."); refresh();
      } catch (failure) {
        if ([400, 403, 404, 409].includes(failure.status)) { draft.submitted = null; draft.key = crypto.randomUUID(); }
        persistDraft(draftKey, draft);
        error.text(failure.message + (failure.status === 409 ? " Your draft remains here. Reload current version and review it." : draft.submitted ? " Retry this unchanged save to check whether it completed." : "")).prop("hidden", false)[0].focus();
      } finally { busy = false; lock(); }
    });
    dialog.find(".outcome-close").on("click", () => { if (!busy) dialog[0].close(); });
    dialog.on("cancel", event => { if (busy) event.preventDefault(); });
    dialog.on("close", () => { dialog.remove(); if (opener?.isConnected) opener.focus(); });
    dialog[0].showModal(); load(false);
  }
  function render() {
    const company = F.storage.getCompany(); if (!company) return;
    const key = scope(company), saved = F.storage.get(key, {});
    let queue = saved.queue || "late-today", page = saved.page || 1, search = saved.search || "", sequence = 0;
    const linkedQueue = new URLSearchParams(window.location.hash.split("?")[1] || "").get("queue");
    if (["new","due-now","late-today","overdue","needs-scheduling","unassigned"].includes(linkedQueue)) { queue = linkedQueue; page = 1; search = ""; }
    if (queue === "unassigned" && !F.leadCreate.canAssign(company)) { queue = "due-now"; page = 1; }
    F.shell.render({
      title: "Today",
      subtitle: "Contact, record the outcome, and set the next action.",
      content: `<div class="today-space">
        <div class="daily-heading">
          <h1>Today</h1>
          <div class="daily-date">${icon("today")} <span id="queue-date">Daily follow-ups</span></div>
          <a class="button button-primary" href="#/leads?new=1">${icon("plus")} New enquiry</a>
        </div>
        <div class="workspace-counts" role="group" aria-label="Work queues"></div>
        <div class="daily">
          <section class="panel daily-work" aria-labelledby="work-title">
            <div class="work-toolbar">
              <div class="work-summary">
                <h2 id="work-title">Daily work</h2>
                <span class="workspace-state" role="status"></span>
              </div>
              <form class="workspace-search" role="search">
                <div class="work-query">
                  <button aria-label="Search" type="submit">${icon("search")}</button>
                  <input class="field" placeholder="Student or phone" aria-label="Search student or phone" type="search" name="search" maxlength="150" value="${e(search)}" />
                </div>
                <button class="button button-secondary workspace-refresh" aria-label="Refresh" title="Refresh" type="button">${icon("refresh")}<span>Refresh</span></button>
                <button class="button button-secondary work-guide-toggle" aria-label="Queue guide" title="Queue guide" type="button" aria-expanded="false" aria-controls="work-guide">${icon("guide")}</button>
              </form>
            </div>
            <p id="work-guide" hidden>Due now: next 15 minutes. Late today: earlier today. Overdue: previous days. Queues overlap. Search filters all counts. Call and WhatsApp only open an app; log the actual result separately.</p>
            <p class="workspace-error" role="alert" hidden></p>
            <div class="workspace-cards">${F.ui.skeleton()}</div>
            <div class="work-footer" hidden>
              <span class="workspace-page"></span>
              <button class="button button-secondary workspace-prev">Previous</button>
              <button class="button button-secondary workspace-next">Next</button>
            </div>
          </section>
          <aside class="panel daily-agenda" hidden></aside>
        </div>
      </div>`
    });
    $(".work-guide-toggle").on("click", function () {
      const open = this.getAttribute("aria-expanded") === "true";
      this.setAttribute("aria-expanded", String(!open));
      $("#work-guide").prop("hidden", open);
    });
    const cards = $(".workspace-cards"), state = $(".workspace-state"), error = $(".workspace-error");
    function save() { try { F.storage.set(key, { queue, page, search }); } catch { /* Current view still works when browser storage is unavailable. */ } }
    const agenda = $(".daily-agenda");
    async function schedule(seq) {
      try {
        const data = await F.api.get(base(company)+"/follow-ups/today?page=1&page_size=6");
        if (!agenda[0].isConnected || seq !== sequence) return;
        const rows = data.rows.filter(x=>x.company_id===company.company_id && x.next_follow_up_date);
        agenda.prop("hidden",!rows.length).html(`<h2>${F.ui.icon("today")} Today’s agenda</h2><p>Scheduled follow-ups · ${e(F.instituteTimeZone)}</p>
          ${rows.map(x=>`<a href="#/leads/${e(x.lead_id)}"><time>${e(date(x.next_follow_up_date).split(", ")[1])}</time><strong>${e(x.lead_name)}</strong><small>${e(x.course_name||"No course")}</small></a>`).join("")}
          <a href="#/follow-ups">See all scheduled (${data.total_count}) →</a>`);
      } catch { if(seq===sequence) agenda.prop("hidden",true); }
    }
    function workRow(row, now) {
      const [day, time] = date(row.next).split(", ");
      const late = row.next && new Date(row.next) < now;
      return `<article class="work-row">
        <div class="work-student">
          <a href="#/leads/${e(row.id)}">${e(row.name)}</a>
          <small>${e(row.course || "No course")}</small>
          ${row.latestNote ? `<details><summary>Latest note</summary><p class="workspace-note">${e(row.latestNote)}</p></details>` : ""}
        </div>
        <div class="work-next ${late ? "work-late" : ""}">
          ${icon("today")}
          <div>${late ? '<span class="sr-only">Past due: </span>' : ""}${e(day)}${time ? `<small>${e(time)}</small>` : ""}</div>
        </div>
        <div class="work-owner">${row.owner ? F.ui.avatar(row.owner) : ""}<span>${e(row.owner || "Unassigned")}</span></div>
        <div class="work-status">${F.ui.badge(row.status)}</div>
        <div class="work-actions">
          ${links(row.phone, row.name, true)}
          <button class="button button-secondary" data-outcome="${e(row.id)}">Record outcome</button>
        </div>
      </article>`;
    }
    async function load() {
      const seq = ++sequence; state.text("Loading daily work…"); error.prop("hidden", true); cards.attr("aria-busy", "true");
      try {
        const data = await F.api.get(base(company) + "/workspace/today?" + new URLSearchParams({ queue, page, search }));
        if (seq !== sequence || !cards[0].isConnected) return;
        F.instituteTimeZone = data.time_zone;
        const visible = queues.filter(q => Object.hasOwn(data.counts, q.id));
        $("#queue-date").text(F.dates.day(data.generatedAt, data.time_zone)+" · "+data.time_zone);
        const restoreQueueFocus = document.activeElement?.matches("[data-queue]");
        $(".workspace-counts").html(visible.map(q => queueButton(q, data.counts[q.id], q.id === queue)).join(""));
        if (restoreQueueFocus) $(".workspace-counts [aria-pressed=true]")[0]?.focus({preventScroll:true});
        const totalPages = Math.max(1, Math.ceil(data.counts[queue] / 20));
        if (page > totalPages) { page = totalPages; save(); return load(); }
        const count = data.counts[queue];
        $("#work-title").text(labels[queue] + " · " + count);
        state.text("Updated " + date(data.generatedAt).split(", ")[1]);
        const now = new Date(data.generatedAt);
        const headings = `<div class="work-head" aria-hidden="true">
          <span>Student / Course</span><span>Next follow-up</span><span>Owner</span><span>Status</span><span>Actions</span>
        </div>`;
        cards.html(data.rows.length
          ? headings + data.rows.map(row => workRow(row, now)).join("")
          : emptyQueue(visible, data.counts, queue, search));
        $(".work-footer").prop("hidden", !data.rows.length);
        schedule(seq);
        $(".workspace-page").text(`Page ${page} of ${totalPages}`); $(".workspace-prev").prop("disabled", page <= 1); $(".workspace-next").prop("disabled", page >= totalPages);
      } catch (failure) { if (seq === sequence) { cards.find(".ui-skeleton").remove();state.text("Could not refresh this queue. Previously shown cards may be stale."); error.text(failure.message + " Use Refresh to retry.").prop("hidden", false); } }
      finally { if (seq === sequence) cards.attr("aria-busy", "false"); }
    }
    $(".workspace-counts").on("keydown","[data-queue]",function(event) {
      const choices = $(".workspace-counts [data-queue]").toArray(), i = choices.indexOf(this);
      const next = {ArrowLeft:i-1,ArrowRight:i+1,Home:0,End:choices.length-1}[event.key];
      if (!Number.isInteger(next)) return;
      event.preventDefault(); choices[(next + choices.length) % choices.length].focus();
    });
    $(".workspace-counts").on("click", "[data-queue]", function () { queue = this.dataset.queue; page = 1; save(); load(); });
    cards.on("click", "[data-open-queue]", function () {
      $(".workspace-counts [data-queue='" + this.dataset.openQueue + "']").trigger("focus").trigger("click");
    });
    cards.on("click", ".work-clear", () => {
      $(".workspace-search input").val("").trigger("focus");
      $(".workspace-search").trigger("submit");
    });
    $(".workspace-search").on("submit", function (event) { event.preventDefault(); F.drafts?.clean(this); search = $(this).find("input").val().trim(); page = 1; save(); load(); });
    $(".workspace-refresh").on("click", load); $(".workspace-prev").on("click", () => { page--; save(); load(); }); $(".workspace-next").on("click", () => { page++; save(); load(); });
    cards.on("click", "[data-outcome]", function () { outcome(company, this.dataset.outcome, async () => { const id=this.dataset.outcome; await load(); (cards.find('[data-outcome="'+id+'"]')[0] || $(".workspace-counts [aria-pressed=true]")[0])?.focus({preventScroll:true}); }, this); });
    load();
  }
  function timeline(root, company, id) {
    let page = 1, before = null, sequence = 0;
    async function load() {
      const seq = ++sequence; root.html('<p role="status">Loading activity…</p>');
      try {
        const data = await F.api.get(base(company) + `/workspace/enquiries/${id}/timeline?` + new URLSearchParams({ page, ...(before ? { before } : {}) }));
        if (!root[0].isConnected || seq !== sequence) return;
        before = data.before; F.instituteTimeZone = data.time_zone;
        root.html(`<h3>Activity timeline</h3><p>Earlier assignments may not have been recorded.</p>${data.rows.length ? data.rows.map((item,i) => {
          const day = F.dates.day(item.at);
          const group = !i || day!==F.dates.day(data.rows[i-1].at);
          const note = e(item.text || "");
          return (group ? "<h4>"+e(day)+"</h4>" : "") + `<article class="event-line">${F.ui.icon(/fee|finance/i.test(item.kind)?"payments":/assign/i.test(item.kind)?"team":/demo/i.test(item.kind)?"today":"agenda")}<div><strong>${e(item.kind)}</strong> · <time>${e(date(item.at))}</time><small>${e(item.actor)} · ${e(item.origin)}</small><div class="workspace-note">${note.length>220?"<details><summary>Read full entry</summary>"+note+"</details>":note}</div></div></article>`;
        }).join("") : '<p>No activity recorded yet.</p>'}<div class="transfer-actions"><button class="button button-secondary timeline-prev" ${page <= 1 ? "disabled" : ""}>Previous activity</button><span>Page ${page} · ${data.total} events</span><button class="button button-secondary timeline-next" ${page * 20 >= data.total ? "disabled" : ""}>Next activity</button><button class="button button-secondary timeline-refresh">Refresh activity</button></div>`);
        root.find(".timeline-prev").on("click", () => { page--; load(); }); root.find(".timeline-next").on("click", () => { page++; load(); }); root.find(".timeline-refresh").on("click", () => { page = 1; before = null; load(); });
      } catch (failure) { root.html(`<p role="alert">${e(failure.message)}</p><button class="button button-secondary timeline-retry">Retry activity</button>`); root.find(".timeline-retry").on("click", load); }
    }
    load();
  }
  async function contact(root, company, id) {
    root.text("Loading contact shortcuts…");
    try { const data = await F.api.get(base(company) + `/workspace/enquiries/${id}/contact`); if (root[0].isConnected) root.html(links(data.phone, data.name) + '<small>Launch only; connection/delivery is not verified.</small>'); }
    catch (failure) { if (root[0].isConnected) { root.html(`<span role="alert">${e(failure.message)}</span><button class="button button-secondary">Retry contact</button>`); root.find("button").on("click", () => contact(root, company, id)); } }
  }
  F.workspace = { render, outcome, timeline, links, contact };
})(window);
