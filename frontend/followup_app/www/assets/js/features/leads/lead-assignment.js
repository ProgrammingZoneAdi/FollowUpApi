(function (window) {
  "use strict";
  const F = window.FollowUp;
  function assign(companyId, leadId, userId) {
    return F.api.patch(`/api/companies/${encodeURIComponent(companyId)}/leads/${encodeURIComponent(leadId)}/assignment`, { assigned_to_user_id: userId || null });
  }
  function mount(root, company, lead, onSaved, canStart) {
    let saving = false, ready = false, loading = false;
    const original = lead.assigned_to_user_id || "";
    if (!F.leadCreate.canAssign(company)) return { isSaving: () => false, canLeave: () => true };
    root.html(`<form class="login-form assignment-form"><h3>Assign / reassign lead</h3>
      <p class="assignment-current"></p>
      <label class="form-group"><span class="form-label">Assign to</span><select class="field" name="assignee" disabled></select></label>
      <p>Choose Unassigned to remove the current assignee. Other lead details stay unchanged.</p>
      <p class="assignment-state" role="status"></p><p class="assignment-error" role="alert" hidden></p>
      <button class="button button-secondary assignment-retry" type="button" hidden>Retry members</button>
      <button class="button button-primary" type="submit" disabled>Save assignment</button></form>`);
    const form = root.find("form"), select = form.find("select"), button = form.find('[type="submit"]');
    const error = root.find(".assignment-error"), state = root.find(".assignment-state"), retry = root.find(".assignment-retry");
    root.find(".assignment-current").text(`Currently assigned to: ${lead.assigned_to_name || "Unassigned"}`);
    async function loadMembers() {
      if (loading || saving) return;
      loading = true; ready = false;
      select.prop("disabled", true); button.prop("disabled", true); retry.prop("hidden", true);
      error.text("").prop("hidden", true); state.text("Loading active team members…");
      try {
        const users = await F.leadCreate.allOptions(f => F.team.list(company.company_id, f));
        if (!root[0].isConnected) return;
        select.empty().append($("<option>").val("").text("Unassigned"));
        users.forEach(user => select.append($("<option>").val(user.user_id).text(`${user.name} (${user.role})`)));
        if (original && !users.some(user => user.user_id === original)) {
          select.append($("<option>").val(original).text(`${lead.assigned_to_name || "Current assignee"} (unavailable)`).prop("disabled", true));
        }
        select.val(original);
        ready = true; select.prop("disabled", false); button.prop("disabled", false); state.text("");
      } catch (failure) {
        if (!root[0].isConnected) return;
        state.text(""); error.text(failure.message || "Unable to load members.").prop("hidden", false); retry.prop("hidden", false);
      } finally { loading = false; }
    }
    retry.on("click", loadMembers);
    form.on("submit", async function (event) {
      event.preventDefault();
      if (saving || !ready) return;
      if (!F.storage.getToken()) { F.router.navigate("/login"); return; }
      const active = F.storage.getCompany();
      if (active?.company_id !== company.company_id || !F.leadCreate.canAssign(active)) {
        error.text("Your company or permissions changed. Reload lead details.").prop("hidden", false); return;
      }
      if (!canStart()) { error.text("Save or cancel your lead edit before changing assignment.").prop("hidden", false); return; }
      const target = select.val();
      if (target === null) { error.text("Choose an active member or Unassigned.").prop("hidden", false); return; }
      if (target === original) { state.text("Assignment is already up to date."); return; }
      const label = select.find("option:selected").text();
      if (!window.confirm(`Change ${lead.lead_name}'s assignment from ${lead.assigned_to_name || "Unassigned"} to ${label}?`)) return;
      saving = true; error.text("").prop("hidden", true); state.text("");
      form.attr("aria-busy", "true").find("select, button").prop("disabled", true); button.text("Saving…");
      try {
        await assign(company.company_id, lead.lead_id, target);
        if (!root[0].isConnected) return;
        saving = false; onSaved();
      } catch (failure) {
        if (root[0].isConnected) error.text(failure.message || "Unable to update assignment.").prop("hidden", false);
      } finally {
        saving = false; form.removeAttr("aria-busy").find("select, button").prop("disabled", false); button.text("Save assignment");
      }
    });
    loadMembers();
    return {
      isSaving: () => saving,
      isDirty: () => ready && (select.val() || "") !== original,
      canLeave: () => !saving && (!ready || (select.val() || "") === original || window.confirm("Discard the unsaved assignment selection?"))
    };
  }
  F.leadAssignment = { assign, mount };
})(window);
