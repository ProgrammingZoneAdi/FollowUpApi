(function (window) {
  "use strict";
  const F = window.FollowUp;
  const statuses = ["New", "Contacted", "Follow-up", "Qualified", "Won", "Lost"];
  function payload(status, reason, remarks, selectedDate = "", oldStatus = status) {
    if (!statuses.includes(status)) throw new Error("Choose a valid status.");
    const lost_reason = status === "Lost" ? reason.trim() : null;
    if (status === "Lost" && !lost_reason) throw new Error("Lost reason is required.");
    if (lost_reason?.length > 1000) throw new Error("Lost reason cannot exceed 1000 characters.");
    if (remarks.trim().length > 2000) throw new Error("Remarks cannot exceed 2000 characters.");
    const date = selectedDate && !["Won", "Lost"].includes(status) ? new Date(selectedDate) : null;
    if (date && (Number.isNaN(date.getTime()) || date.getTime() <= Date.now())) throw new Error("Choose a future next follow-up date and time.");
    if (status === "Follow-up" && oldStatus !== status && !date) throw new Error("Entering Follow-up requires a future next follow-up date.");
    return { status, lost_reason, remarks: remarks.trim() || null, next_follow_up_date: date ? date.toISOString() : null };
  }
  function update(companyId, leadId, data) {
    return F.api.patch(`/api/companies/${encodeURIComponent(companyId)}/leads/${encodeURIComponent(leadId)}/status`, data);
  }
  function mount(root, company, lead, onSaved, canStart) {
    let saving = false;
    if (!F.leadEditor.canEdit(company, lead, F.storage.getUser().user_id)) return { isBusy: () => false, canLeave: () => true };
    root.html(`<form class="login-form"><h3>Change lead status</h3>
      <label class="form-group"><span class="form-label">Status</span><select class="field" name="status">${statuses.map(s => `<option>${s}</option>`).join("")}</select></label>
      <label class="form-group lost-reason"><span class="form-label">Lost reason</span><textarea class="field" name="lost_reason" maxlength="1000"></textarea></label>
      <label class="form-group status-schedule"><span class="form-label">New next follow-up (device local time)</span><input class="field" name="next_follow_up_date" type="datetime-local" /></label>
      <label class="form-group"><span class="form-label">Remarks (optional)</span><textarea class="field" name="remarks" maxlength="2000"></textarea></label>
      <p>Entering or reopening Follow-up requires a future appointment. Leave the date blank to keep an existing appointment when staying in the same stage. Won/Lost clears sales scheduling.</p>
      <p class="status-error" role="alert" hidden></p><p class="status-message" role="status"></p>
      <button class="button button-primary" type="submit">Save status</button><button class="button button-secondary status-reset" type="button">Reset changes</button></form>`);
    const form = root.find("form"), select = form.find("select"), reason = form.find('[name="lost_reason"]'), remarks = form.find('[name="remarks"]');
    const error = root.find(".status-error"), message = root.find(".status-message"), button = form.find('[type="submit"]');
    const date = form.find('[name="next_follow_up_date"]');
    function toggle() {
      const lost = select.val() === "Lost", closed = ["Won", "Lost"].includes(select.val());
      root.find(".lost-reason").prop("hidden", !lost); reason.prop("required", lost).prop("disabled", !lost);
      root.find(".status-schedule").prop("hidden", closed);
      date.prop("disabled", closed).prop("required", select.val() === "Follow-up" && lead.status !== "Follow-up");
    }
    function reset() { select.val(lead.status); reason.val(lead.lost_reason || ""); remarks.val(""); date.val(""); error.prop("hidden", true); message.text(""); toggle(); }
    function dirty() { return select.val() !== lead.status || (select.val() === "Lost" && reason.val().trim() !== (lead.lost_reason || "")) || !!remarks.val().trim() || !!date.val(); }
    select.on("change", toggle); root.find(".status-reset").on("click", () => { if (!saving) reset(); }); reset();
    form.on("submit", async function (event) {
      event.preventDefault();
      if (saving || !this.reportValidity()) return;
      if (!F.storage.getToken()) { F.router.navigate("/login"); return; }
      const active = F.storage.getCompany();
      if (active?.company_id !== company.company_id || !F.leadEditor.canEdit(active, lead, F.storage.getUser().user_id)) {
        error.text("Your company or access changed. Reload lead details.").prop("hidden", false); return;
      }
      if (!canStart()) { error.text("Save/cancel the lead edit or finish/reset assignment changes first.").prop("hidden", false); return; }
      let data;
      try { data = payload(select.val(), reason.val(), remarks.val(), date.val(), lead.status); data.expected_updated_on = lead.updated_on || lead.created_on; }
      catch (failure) { error.text(failure.message).prop("hidden", false); return; }
      if (data.status === lead.status && (data.lost_reason || "") === (lead.lost_reason || "") && !data.next_follow_up_date) {
        message.text("Status and lost reason are unchanged. Remarks alone are not saved by this API."); return;
      }
      const warning = ["Won", "Lost"].includes(data.status) ? " The next follow-up will be cleared." : ["Won", "Lost"].includes(lead.status) ? " A previous follow-up will not be restored." : "";
      if (!window.confirm(`Change ${lead.lead_name} from ${lead.status} to ${data.status}?${warning}`)) return;
      saving = true; error.text("").prop("hidden", true); message.text("");
      form.attr("aria-busy", "true").find("input, select, textarea, button").prop("disabled", true); button.text("Saving…");
      try {
        await update(company.company_id, lead.lead_id, data);
        if (!root[0].isConnected) return;
        saving = false; onSaved();
      } catch (failure) {
        if (root[0].isConnected) error.text(failure.message || "Unable to change status.").prop("hidden", false);
      } finally {
        saving = false; form.removeAttr("aria-busy").find("input, select, textarea, button").prop("disabled", false); button.text("Save status"); toggle();
      }
    });
    return { isBusy: () => saving || dirty(), canLeave: () => !saving && (!dirty() || window.confirm("Discard unsaved status changes?")) };
  }
  F.leadStatus = { payload, update, mount };
})(window);
