(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const labels = { "new": "New / uncontacted", "due-now": "Due now", "late-today": "Late today", "overdue": "Older overdue", "needs-scheduling": "Needs scheduling", "unassigned": "Unassigned" };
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
  const date = value => value ? new Date(value).toLocaleString("en-IN", { timeZone: F.instituteTimeZone || "Asia/Kolkata", timeZoneName: "short" }) : "Not scheduled";
  const scope = c => `followup.workspace.${F.storage.getUser()?.user_id}.${c.company_id}`;
  function links(phone, name) {
    if (!/^\+[1-9]\d{7,14}$/.test(phone || "")) return '<span>Contact number needs review before shortcuts are available.</span>';
    return `<a class="button button-secondary" href="tel:${e(phone)}">${F.ui.icon("phone")} Call</a><a class="button button-secondary" target="_blank" rel="noopener noreferrer" href="https://wa.me/${phone.substring(1)}?text=${encodeURIComponent(`Hello ${name}, following up on your course enquiry.`)}">WhatsApp</a>`;
  }
  function outcome(company, leadId, refresh, opener) {
    const draftKey = scope(company) + "." + leadId;
    let draft = readDraft(draftKey) || { key: crypto.randomUUID(), values: {} }, busy = false, lead;
    drafts.set(draftKey, draft);
    const dialog = $(`<dialog class="dialog outcome-drawer" aria-labelledby="outcome-title"><div class="dialog-header"><h2 id="outcome-title">Record outcome</h2><button type="button" class="icon-button outcome-close" aria-label="Close outcome">${F.ui.icon("close")}</button></div><div class="dialog-body"><p role="status" class="outcome-state">Loading current enquiry…</p><p>Manual entry only. Opening Call or WhatsApp does not verify connection or delivery.</p><form class="login-form"><label class="form-group"><span class="form-label">Outcome</span><select class="field" name="outcome">${["No answer", "Busy", "Wrong number", "Connected", "Interested", "Won", "Lost"].map(x => `<option>${x}</option>`).join("")}</select></label><label class="form-group"><span class="form-label">Channel</span><select class="field" name="channel">${["Call", "WhatsApp", "Email", "Meeting", "Other"].map(x => `<option>${x}</option>`).join("")}</select></label><label class="form-group"><span class="form-label">Note / lost reason</span><textarea class="field" name="note" maxlength="2000" rows="3" required></textarea></label><label class="form-group"><span class="form-label">Next action (device local time)</span><input class="field" type="datetime-local" name="next" required /></label><p class="outcome-error" role="alert" tabindex="-1" hidden></p><div class="transfer-actions"><button class="button button-primary outcome-save" type="submit" disabled>Save outcome & next action</button><button class="button button-secondary outcome-reload" type="button">Reload current version</button></div></form></div></dialog>`).appendTo("body");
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
        state.text(`${lead.lead_name} · ${lead.status} · Current next action: ${date(lead.next_follow_up_date)}. ${draft.submitted ? "Previous request outcome is unknown; retry unchanged to reconcile." : "Review your draft before saving."}`);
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
    F.shell.render({ title: "Today", subtitle: "Contact, record the outcome, and set the next action.", content: `<section class="panel panel-body"><p>Times use the institute timezone. Due now = next 15 minutes; Late today = earlier today; Older overdue = before today. New and unscheduled queues can overlap.</p><div class="workspace-counts" aria-label="Work queues"></div><form class="workspace-search transfer-actions"><label class="form-group"><span class="form-label">Search student or phone</span><input class="field" name="search" maxlength="150" value="${e(search)}" /></label><button class="button button-secondary">Apply search</button><button class="button button-secondary workspace-refresh" type="button">Refresh</button></form><p class="workspace-state" role="status"></p><p class="workspace-error" role="alert" hidden></p><div class="workspace-cards"></div><div class="transfer-actions"><button class="button button-secondary workspace-prev">Previous</button><span class="workspace-page"></span><button class="button button-secondary workspace-next">Next</button></div></section>` });
    const cards = $(".workspace-cards"), state = $(".workspace-state"), error = $(".workspace-error");
    function save() { try { F.storage.set(key, { queue, page, search }); } catch { /* Current view still works when browser storage is unavailable. */ } }
    async function load() {
      const seq = ++sequence; state.text("Loading daily work…"); error.prop("hidden", true); cards.attr("aria-busy", "true");
      try {
        const data = await F.api.get(base(company) + "/workspace/today?" + new URLSearchParams({ queue, page, search }));
        if (seq !== sequence || !cards[0].isConnected) return;
        F.instituteTimeZone = data.time_zone;
        $(".workspace-counts").html(Object.entries(data.counts).map(([q, n]) => `<button class="button ${queue === q ? "button-primary" : "button-secondary"}" data-queue="${q}" aria-pressed="${q === queue}">${labels[q]} <strong>${n}</strong></button>`).join(""));
        const totalPages = Math.max(1, Math.ceil(data.counts[queue] / 20));
        if (page > totalPages) { page = totalPages; save(); return load(); }
        state.text(`${labels[queue]} · ${data.counts[queue]} enquiries · ${data.time_zone} · Updated ${date(data.generatedAt)}`);
        cards.html(data.rows.length ? data.rows.map(row => `<article class="workspace-card"><div><h2><a href="#/leads/${row.id}">${e(row.name)}</a></h2><p>${e(row.course || "No course")} · ${e(row.owner || "Unassigned")} · ${e(row.status)}</p><p><strong>Next:</strong> ${e(date(row.next))}</p><p class="workspace-note">${e(row.latestNote || "No interaction recorded yet.")}</p></div><div class="transfer-actions">${links(row.phone, row.name)}<button class="button button-primary" data-outcome="${row.id}">Record outcome</button></div><small>Contact shortcuts only; connection/delivery is not verified.</small></article>`).join("") : '<div class="empty-state"><h2>No enquiries in this queue</h2><p>Choose another queue or clear the search.</p></div>');
        $(".workspace-page").text(`Page ${page} of ${totalPages}`); $(".workspace-prev").prop("disabled", page <= 1); $(".workspace-next").prop("disabled", page >= totalPages);
      } catch (failure) { if (seq === sequence) { state.text("Could not refresh this queue. Previously shown cards may be stale."); error.text(failure.message + " Use Refresh to retry.").prop("hidden", false); } }
      finally { if (seq === sequence) cards.attr("aria-busy", "false"); }
    }
    $(".workspace-counts").on("click", "[data-queue]", function () { queue = this.dataset.queue; page = 1; save(); load(); });
    $(".workspace-search").on("submit", function (event) { event.preventDefault(); search = $(this).find("input").val().trim(); page = 1; save(); load(); });
    $(".workspace-refresh").on("click", load); $(".workspace-prev").on("click", () => { page--; save(); load(); }); $(".workspace-next").on("click", () => { page++; save(); load(); });
    cards.on("click", "[data-outcome]", function () { outcome(company, this.dataset.outcome, load, this); });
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
        root.html(`<h3>Activity timeline</h3><p>Manual records are not provider confirmation. Assignment history is available from Feature 06 onwards; earlier assignments were not audited.</p>${data.rows.length ? data.rows.map(item => `<article class="workspace-card"><strong>${e(item.kind)} · ${e(date(item.at))}</strong><p>${e(item.actor)} · ${e(item.origin)}</p><p class="workspace-note">${e(item.text)}</p></article>`).join("") : '<p>No activity recorded yet.</p>'}<div class="transfer-actions"><button class="button button-secondary timeline-prev" ${page <= 1 ? "disabled" : ""}>Previous activity</button><span>Page ${page} · ${data.total} events</span><button class="button button-secondary timeline-next" ${page * 20 >= data.total ? "disabled" : ""}>Next activity</button><button class="button button-secondary timeline-refresh">Refresh activity</button></div>`);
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
