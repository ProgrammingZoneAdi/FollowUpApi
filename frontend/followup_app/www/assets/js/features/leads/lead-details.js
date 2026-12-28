(function (window) {
  "use strict";
  const F = window.FollowUp;
  function get(companyId, leadId) {
    return F.api.get(`/api/companies/${encodeURIComponent(companyId)}/leads/${encodeURIComponent(leadId)}`);
  }
  function deactivate(companyId, leadId) {
    return F.api.delete(`/api/companies/${encodeURIComponent(companyId)}/leads/${encodeURIComponent(leadId)}`);
  }
  function dateText(value) {
    return F.dates.timestamp(value, undefined, "Not recorded");
  }
  function markup(lead) {
    const fields = [
      ["Student", lead.lead_name], ["Mobile", lead.mobile],
      ["Email", lead.email || "Not provided"], ["Assigned to", lead.assigned_to_name || "Unassigned"],
      ["Course", lead.course_name || "Not selected"], ["Source", lead.source_name || "Not selected"],
      ["Status", lead.status], ["Priority", lead.priority],
      ["Next follow-up", lead.next_follow_up_date ? dateText(lead.next_follow_up_date) : "Not scheduled"],
      ["Last follow-up", dateText(lead.last_follow_up_date)],
      ["Created", dateText(lead.created_on)], ["Updated", dateText(lead.updated_on)]
    ];
    if (lead.lost_reason || lead.status === "Lost") fields.push(["Lost reason", lead.lost_reason || "Not recorded"]);
    return `<dl class="form-grid enquiry-facts">${fields.map(([label, value]) => `
      <div><dt class="form-label">${label}</dt>
        <dd class="lead-detail-value">${label === "Status" ? F.ui.badge(value) : F.escapeHtml(value)}</dd></div>`).join("")}</dl>`;
  }
  function mount(root, company, refreshList = () => {}, onClose = () => {}, embedded = false) {
    const tag = embedded ? "section" : "dialog";
    root.html(`<${tag} class="${embedded ? 'panel enquiry-detail-page' : 'dialog lead-details-dialog'}" aria-labelledby="lead-details-title">
      <header class="dialog-header"><h3 id="lead-details-title" tabindex="-1">Enquiry details</h3><button class="icon-button details-close" type="button" aria-label="Close enquiry details">${F.ui.icon("close")}</button></header>
      <div class="dialog-body">
        <p class="details-state" role="status" aria-live="polite"></p><p class="details-error" role="alert" hidden></p>
        <div class="details-content"></div></div>
      <footer class="dialog-footer"><button class="button button-secondary details-refresh" type="button">Refresh details</button>
        <button class="button button-danger details-deactivate" type="button" hidden>Deactivate enquiry</button>
        <button class="button button-primary details-close" type="button">Close</button></footer></${tag}>`);
    const dialog = root.find(embedded ? ".enquiry-detail-page" : "dialog");
    if (embedded) { dialog.find(".dialog-header").attr("class","sr-only"); dialog.find(".details-close").remove(); dialog.find(".dialog-footer").attr("class","record-tools"); }
    function close() { if (embedded) dialog.triggerHandler("close"); else dialog[0].close(); }
    const content = root.find(".details-content"), error = root.find(".details-error"), state = root.find(".details-state");
    const refresh = root.find(".details-refresh");
    let sequence = 0, selected = null;
    let editor = null;
    let assignment = null;
    let statusEditor = null;
    let followUp = null;
    let deactivating = false, currentLead = null, activeSection = "overview";
    const deactivateButton = root.find(".details-deactivate");
    let applicantEditor = null;
    const canLeave = () => !deactivating && (!applicantEditor || applicantEditor.canLeave()) && (!followUp || followUp.canLeave()) && (!statusEditor || statusEditor.canLeave()) && (!assignment || assignment.canLeave()) && (!editor || editor.canLeave());
    function load() {
      if (deactivating) return;
      currentLead = null;
      deactivateButton.prop("hidden", true);
      editor = null;
      assignment = null;
      statusEditor = null;
      followUp = null;
      const id = ++sequence;
      content.empty(); error.text("").prop("hidden", true);
      if (!F.storage.getToken()) { close(); F.router.navigate("/login"); return; }
      if (F.storage.getCompany()?.company_id !== company.company_id) { close(); F.router.navigate("/leads"); return; }
      const leadId = selected;
      state.text("Loading lead details…"); refresh.prop("disabled", true); content.attr("aria-busy", "true");
      const current = () => id === sequence && root[0].isConnected && (embedded || dialog[0].open);
      get(company.company_id, leadId).done(lead => {
        if (!current()) return;
        state.text("");
        if (!lead || lead.lead_id !== leadId || lead.company_id !== company.company_id) {
          error.text("Unexpected lead response. Please refresh.").prop("hidden", false); return;
        }
        content.html(`<nav class="detail-sections" aria-label="Enquiry sections">
          <button class="button button-secondary" data-section="overview" type="button">${F.ui.icon("panel")} Overview</button>
          <button class="button button-secondary" data-section="activity" type="button">${F.ui.icon("clock")} Activity</button>
          <button class="button button-secondary" data-section="demos" type="button">${F.ui.icon("today")} Demos & admission</button>
          <button class="button button-secondary" data-section="payments" type="button">${F.ui.icon("payments")} Payments</button>
        </nav>
        <section data-detail-section="overview">
          <div class="applicant-detail-host"></div><h3 class="enquiry-summary-title">Current enquiry</h3>
          ${markup(lead)}
          <div class="lead-edit-host"></div><div class="lead-assignment-host"></div><div class="lead-status-host"></div>
        </section>
        <section data-detail-section="activity"><div class="lead-followup-host"></div><div class="followup-history-host"></div></section>
        <section data-detail-section="demos"><div class="education-host"></div></section>
        <section data-detail-section="payments"><div class="finance-host"></div></section>`);
        const mounted = new Set();
        function showSection() {
          if(!mounted.has(activeSection)) {
            if(activeSection==="activity") F.workspace.timeline(content.find(".followup-history-host"), company, lead.lead_id);
            if(activeSection==="demos") F.education.detail(content.find(".education-host"),company,lead.lead_id);
            mounted.add(activeSection);
          }
          content.find("[data-detail-section]").each(function () { this.hidden = $(this).attr("data-detail-section") !== activeSection; });
          content.find("[data-section]").each(function () { $(this).attr("aria-pressed", String($(this).attr("data-section") === activeSection)); });
        }
        const collect = $('<button class="button button-secondary" type="button" hidden>Collect Fees</button>');
        const refreshFees = F.finance.detail(content.find(".finance-host"), company, lead.lead_id, collect, () => {
          activeSection = "payments";
          sessionStorage.setItem("followup.detail.tab."+company.company_id+"."+lead.lead_id, activeSection);
          refreshList(); load();
        });
        content.find("[data-section]").on("click", async function () { if(F.drafts && !await F.drafts.confirmLeave())return;activeSection = $(this).attr("data-section");if(activeSection==="payments")refreshFees?.();sessionStorage.setItem("followup.detail.tab."+company.company_id+"."+lead.lead_id,activeSection);showSection(); });
        activeSection=sessionStorage.getItem("followup.detail.tab."+company.company_id+"."+lead.lead_id)||activeSection;
        showSection();

        applicantEditor = F.applicants.detail(content.find(".applicant-detail-host"), company, lead.lead_id, () => { refreshList(); load(); });

        content.find(".lead-followup-host").prop("hidden", true);
        content.prepend('<div class="transfer-actions"><button class="button button-primary quick-outcome" type="button">Record outcome</button></div>');
        content.find(".quick-outcome").after(collect).on("click", function () { F.workspace.outcome(company, lead.lead_id, () => { refreshList(); load(); }, this); });
        content.prepend('<div class="transfer-actions quick-contact"></div>');
        F.workspace.contact(content.find(".quick-contact"), company, lead.lead_id);
        const heading = embedded ? "h1" : "h2";
        content.prepend(`<div class="identity-line student-banner">
          ${F.ui.avatar(lead.lead_name)}
          <div>
            <div class="student-title"><${heading}>${F.escapeHtml(lead.lead_name)}</${heading}>${F.ui.badge(lead.status)}</div>
            <p class="record-course">${F.escapeHtml(lead.course_name || "Course not selected")} · ${F.escapeHtml(lead.source_name || "No source")}</p>
            <p class="record-next">
              <span>${F.ui.icon("team")}${F.escapeHtml(lead.assigned_to_name || "Unassigned")}</span>
              <span>${F.ui.icon("today")}${F.escapeHtml(lead.next_follow_up_date ? dateText(lead.next_follow_up_date) : "No next action")}</span>
            </p>
          </div>
        </div>`);
        content.find(".detail-sections").on("keydown","button",function(ev){
          if(!["ArrowLeft","ArrowRight"].includes(ev.key))return;
          ev.preventDefault();const tabs=content.find("[data-section]").toArray();
          tabs[(tabs.indexOf(this)+(ev.key==="ArrowRight"?1:-1)+tabs.length)%tabs.length].focus();
        });
        if (embedded) {
          const header = $('<div class="record-bar"></div>').prependTo(content);
          header.append(content.find(".identity-line"),content.find(".quick-contact"),content.find(".quick-outcome").parent());
          const grid = $('<div class="record-grid"><aside class="record-context"></aside><div class="record-work"></div></div>').appendTo(content);
          grid.find(".record-context").append(content.find(".applicant-detail-host"));
          grid.find(".record-work").append(content.find(".detail-sections"), content.find("[data-detail-section]"));
        }
        currentLead = lead;
        deactivateButton.prop("hidden", !F.leadCreate.canAssign(F.storage.getCompany()));
        editor = F.leadEditor.mount(content.find(".lead-edit-host"), company, lead, () => {
          F.toast("Lead updated successfully.");
          refreshList();
          load();
        }, () => !deactivating && !followUp?.isBusy() && !statusEditor?.isBusy() && (!assignment || (!assignment.isSaving() && assignment.canLeave())));
        assignment = F.leadAssignment.mount(content.find(".lead-assignment-host"), company, lead, () => {
          F.toast("Lead assignment updated successfully.");
          refreshList();
          load();
        }, () => !deactivating && !followUp?.isBusy() && !editor?.isEditing?.() && !statusEditor?.isBusy());
        statusEditor = F.leadStatus.mount(content.find(".lead-status-host"), company, lead, () => {
          F.toast("Lead status updated successfully.");
          refreshList();
          load();
        }, () => !deactivating && !followUp?.isBusy() && !editor?.isEditing?.() && !assignment?.isSaving() && !assignment?.isDirty?.());
        followUp = F.leadFollowUp.mount(content.find(".lead-followup-host"), company, lead, () => {
          F.toast("Follow-up saved successfully.");
          refreshList();
          load();
        }, () => !deactivating && !editor?.isEditing?.() && !assignment?.isSaving() && !assignment?.isDirty?.() && !statusEditor?.isBusy());
      }).fail(failure => {
        if (!current()) return;
        state.text(""); error.text(failure.message || "Unable to load lead details. The lead may be unavailable or no longer accessible.").prop("hidden", false);
      }).always(() => {
        if (!current()) return;
        refresh.prop("disabled", false); content.removeAttr("aria-busy");
      });
    }
    deactivateButton.on("click", async function () {
      if (deactivating || !currentLead) return;
      if (!F.storage.getToken()) { close(); F.router.navigate("/login"); return; }
      const active = F.storage.getCompany();
      if (active?.company_id !== company.company_id || !F.leadCreate.canAssign(active)) {
        error.text("Only the current company's Owner or Admin can deactivate this lead.").prop("hidden", false); return;
      }
      if (followUp?.isBusy() || editor?.isEditing?.() || assignment?.isSaving() || assignment?.isDirty?.() || statusEditor?.isBusy()) {
        error.text("Save, cancel or reset pending lead changes before deactivating.").prop("hidden", false); return;
      }
      const lead = currentLead;
      if (!window.confirm(`Deactivate ${lead.lead_name} in ${company.company_name}? It will disappear from lead lists and normal detail access. History is retained, but there is currently no restore action in this app.`)) return;
      deactivating = true;
      error.text("").prop("hidden", true); state.text("Deactivating lead…");
      const controls = root.find("input, select, textarea, button");
      const disabledStates = [];
      controls.each(function () { disabledStates.push(this.disabled); this.disabled = true; });
      deactivateButton.text("Deactivating…");
      try {
        const result = await deactivate(company.company_id, lead.lead_id);
        if (!root[0].isConnected) return;
        if (!result || result.is_deleted !== true) throw new Error("Unexpected response. Refresh the list to check the lead state before retrying.");
        F.toast("Lead deactivated successfully.");
        close();
        refreshList();
      } catch (failure) {
        if (root[0].isConnected) { state.text(""); error.text(failure.message || "Unable to deactivate lead.").prop("hidden", false); }
      } finally {
        deactivating = false;
        controls.each(function (index) { this.disabled = disabledStates[index]; });
        deactivateButton.text("Deactivate lead");
      }
    });
    root.find(".details-close").on("click", async () => { if (F.drafts ? await F.drafts.confirmLeave() : canLeave()) close(); });
    dialog.on("cancel", async event => { event.preventDefault();if(F.drafts ? await F.drafts.confirmLeave() : canLeave())close(); });
    dialog.on("close", () => { sequence++; selected = null; content.empty(); onClose(); });
    refresh.on("click", async () => { if (F.drafts ? await F.drafts.confirmLeave() : canLeave()) load(); });
    return {
      open(leadId) {
        if (deactivating) return;
        selected = leadId;
        if (!embedded && !dialog[0].open) dialog[0].showModal();
        if (embedded) root.find("#lead-details-title")[0].focus({preventScroll:true});
        load();
      }
    };
  }
  F.leadDetails = { get, deactivate, markup, dateText, mount };
})(window);
