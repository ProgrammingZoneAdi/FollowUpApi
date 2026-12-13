(function (window) {
  "use strict";
  const F = window.FollowUp;
  const types = ["Call", "WhatsApp", "Email", "Meeting", "SMS", "Other"];
  const statuses = ["New", "Contacted", "Follow-up", "Qualified", "Won", "Lost"];
  function payload(values, now = Date.now()) {
    const status = values.status_after_follow_up;
    const remark = values.remark.trim();
    if (!types.includes(values.follow_up_type) || !statuses.includes(status)) throw new Error("Choose a valid type and outcome.");
    if (!remark || remark.length > 2000) throw new Error("Remark is required (maximum 2000 characters).");
    const reason = status === "Lost" ? values.lost_reason.trim() : null;
    if (status === "Lost" && (!reason || reason.length > 1000)) throw new Error("Lost reason is required (maximum 1000 characters).");
    const closed = ["Won", "Lost"].includes(status);
    const date = !closed && values.next_follow_up_date ? new Date(values.next_follow_up_date) : null;
    if (status === "Follow-up" && !date) throw new Error("Next follow-up date is required for Follow-up outcome.");
    if (date && (!Number.isFinite(date.getTime()) || date.getTime() <= now)) throw new Error("Next follow-up must be in the future.");
    return { follow_up_type: values.follow_up_type, remark, status_after_follow_up: status, lost_reason: reason, next_follow_up_date: date ? date.toISOString() : null };
  }
  function add(companyId, leadId, data) {
    return F.api.post(`/api/companies/${encodeURIComponent(companyId)}/leads/${encodeURIComponent(leadId)}/follow-ups`, data);
  }
  function mount(root, company, lead, onSaved, canStart) {
    let saving = false;
    const empty = { isBusy: () => false, canLeave: () => true };
    if (!F.leadEditor.canEdit(company, lead, F.storage.getUser().user_id)) return empty;
    if (["Won", "Lost"].includes(lead.status)) {
      root.html('<p>Reopen this Won/Lost lead using Change lead status before adding a follow-up.</p>'); return empty;
    }
    root.html(`<form class="login-form"><h3>Add follow-up</h3>
      <label class="form-group"><span class="form-label">Interaction type</span><select class="field" name="follow_up_type">${types.map(v => `<option>${v}</option>`).join("")}</select></label>
      <label class="form-group"><span class="form-label">Remark</span><textarea class="field" name="remark" maxlength="2000" required></textarea></label>
      <label class="form-group"><span class="form-label">Outcome</span><select class="field" name="status_after_follow_up">${statuses.map(v => `<option>${v}</option>`).join("")}</select></label>
      <label class="form-group fu-lost"><span class="form-label">Lost reason</span><textarea class="field" name="lost_reason" maxlength="1000"></textarea></label>
      <label class="form-group fu-date"><span class="form-label">Next follow-up (device local time)</span><input class="field" name="next_follow_up_date" type="datetime-local" /></label>
      <p>Saving records this interaction now and updates the lead outcome. Blank next date clears the current appointment. Won/Lost also clears it.</p>
      <p class="fu-error" role="alert" hidden></p><button class="button button-primary" type="submit">Save follow-up</button>
      <button class="button button-secondary fu-reset" type="button">Reset changes</button></form>`);
    const form = root.find("form"), error = root.find(".fu-error"), button = form.find('[type="submit"]');
    const outcome = form.find('[name="status_after_follow_up"]'), reason = form.find('[name="lost_reason"]'), date = form.find('[name="next_follow_up_date"]');
    function toggle() {
      const status = outcome.val(), closed = ["Won", "Lost"].includes(status);
      root.find(".fu-lost").prop("hidden", status !== "Lost"); reason.prop("required", status === "Lost").prop("disabled", status !== "Lost");
      root.find(".fu-date").prop("hidden", closed); date.prop("required", status === "Follow-up").prop("disabled", closed);
    }
    function reset() { form[0].reset(); outcome.val(lead.status); error.text("").prop("hidden", true); toggle(); }
    function dirty() { return form.find('[name="remark"]').val().trim() !== "" || outcome.val() !== lead.status || form.find('[name="follow_up_type"]').val() !== "Call" || !!reason.val() || !!date.val(); }
    outcome.on("change", toggle); root.find(".fu-reset").on("click", () => { if (!saving) reset(); }); reset();
    form.on("submit", async function (event) {
      event.preventDefault(); if (saving || !this.reportValidity()) return;
      if (!F.storage.getToken()) { F.router.navigate("/login"); return; }
      const active = F.storage.getCompany();
      if (active?.company_id !== company.company_id || !F.leadEditor.canEdit(active, lead, F.storage.getUser().user_id)) {
        error.text("Your company or permissions changed. Reload details.").prop("hidden", false); return;
      }
      if (!canStart()) { error.text("Save/cancel/reset the other pending lead changes first.").prop("hidden", false); return; }
      let data;
      try { data = payload({ ...Object.fromEntries(new window.FormData(this).entries()), lost_reason: reason.val(), next_follow_up_date: date.val() }); }
      catch (failure) { error.text(failure.message).prop("hidden", false); return; }
      data.expected_updated_on = lead.updated_on || lead.created_on;
      if (!window.confirm(`Record this follow-up with outcome ${data.status_after_follow_up}? ${data.next_follow_up_date ? "The next appointment will be replaced with your selected date." : "The next appointment will be cleared."}`)) return;
      saving = true; error.text("").prop("hidden", true);
      form.attr("aria-busy", "true").find("input, textarea, select, button").prop("disabled", true); button.text("Saving…");
      try {
        await add(company.company_id, lead.lead_id, data);
        if (!root[0].isConnected) return;
        saving = false; onSaved();
      } catch (failure) {
        if (root[0].isConnected) error.text((failure.message || "Unable to save follow-up.") + " If the connection was interrupted, check whether it saved before retrying to avoid duplicates.").prop("hidden", false);
      } finally {
        saving = false; form.removeAttr("aria-busy").find("input, textarea, select, button").prop("disabled", false); button.text("Save follow-up"); toggle();
      }
    });
    return { isBusy: () => saving || dirty(), canLeave: () => !saving && (!dirty() || window.confirm("Discard unsaved follow-up?")) };
  }
  F.leadFollowUp = { payload, add, mount };
})(window);
