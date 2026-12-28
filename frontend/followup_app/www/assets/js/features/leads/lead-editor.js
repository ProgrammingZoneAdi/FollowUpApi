(function (window) {
  "use strict";
  const F = window.FollowUp;
  function canEdit(company, lead, userId) {
    return !!company && !!lead && !!userId && (F.leadCreate.canAssign(company) || lead.assigned_to_user_id === userId);
  }
  function payload(values) {
    const full = F.leadCreate.payload({ ...values, next_follow_up_date: "", assigned_to_user_id: "" }, null);
    const { lead_name, mobile, email, course_id, source_id, priority } = full;
    return { lead_name, mobile, email, course_id, source_id, priority };
  }
  function update(companyId, leadId, details) {
    return F.api.put(`/api/companies/${encodeURIComponent(companyId)}/leads/${encodeURIComponent(leadId)}`, details);
  }
  function mount(root, company, lead, onSaved, canStart = () => true) {
    let editing = false, saving = false, loading = false;
    if (!canEdit(company, lead, F.storage.getUser().user_id)) return { canLeave: () => true };
    root.html(`<button class="button button-secondary edit-lead" type="button">Edit lead details</button>
      <form class="login-form lead-edit-form" hidden><h3>Edit lead details</h3>
      <p>Assignment, status and follow-up dates are unchanged. Blank optional fields clear their current values.</p>
      <div class="form-grid">
        <label class="form-group"><span class="form-label">Lead name</span><input class="field" name="lead_name" maxlength="150" required /></label>
        <label class="form-group"><span class="form-label">Mobile</span><input class="field" name="mobile" type="tel" maxlength="30" required /></label>
        <label class="form-group"><span class="form-label">Email (optional)</span><input class="field" name="email" type="email" maxlength="254" /></label>
        <label class="form-group"><span class="form-label">Course</span><select class="field" name="course_id"></select></label>
        <label class="form-group"><span class="form-label">Source</span><select class="field" name="source_id"></select></label>
        <label class="form-group"><span class="form-label">Priority</span><select class="field" name="priority"><option>Low</option><option>Normal</option><option>High</option><option>Urgent</option></select></label>
      </div><p class="edit-state" role="status"></p><p class="edit-error" role="alert" hidden></p>
      <button class="button button-secondary edit-retry" type="button" hidden>Retry options</button>
      <button class="button button-primary" type="submit">Save changes</button><button class="button button-secondary edit-cancel" type="button">Cancel edit</button></form>`);
    const form = root.find("form"), error = root.find(".edit-error"), state = root.find(".edit-state");
    const save = form.find('[type="submit"]');
    form.attr("data-draft-id", "lead." + lead.lead_id);
    function fill(name, rows, id, label, currentId, currentName) {
      const field = form.find(`[name="${name}"]`).empty().append($("<option>").val("").text("Not selected"));
      rows.forEach(row => field.append($("<option>").val(row[id]).text(row[label])));
      if (currentId && !rows.some(row => row[id] === currentId)) {
        field.append($("<option>").val(currentId).text(`${currentName || "Current selection"} (retained existing value)`));
      }
      field.val(currentId || "");
    }
    async function loadOptions() {
      if (loading) return;
      loading = true; save.prop("disabled", true); state.text("Loading course/source options…");
      root.find(".edit-retry").prop("hidden", true); error.prop("hidden", true);
      try {
        const [courses, sources] = await Promise.all([
          F.leadCreate.allOptions(f => F.courses.list(company.company_id, f)),
          F.leadCreate.allOptions(f => F.sources.list(company.company_id, f))
        ]);
        if (!root[0].isConnected) return;
        fill("course_id", courses, "course_id", "course_name", lead.course_id, lead.course_name);
        fill("source_id", sources, "source_id", "source_name", lead.source_id, lead.source_name);
        state.text(""); save.prop("disabled", false);
      } catch (failure) {
        if (!root[0].isConnected) return;
        state.text(""); error.text(failure.message || "Unable to load options.").prop("hidden", false); root.find(".edit-retry").prop("hidden", false);
      } finally { loading = false; }
    }
    root.find(".edit-lead").on("click", () => {
      if (!canStart()) return;
      editing = true; form.prop("hidden", false); root.find(".edit-lead").prop("hidden", true);
      for (const key of ["lead_name", "mobile", "email", "priority"]) form.find(`[name="${key}"]`).val(lead[key] || "");
      loadOptions().then(()=>{if(F.drafts?.recover(form[0]))state.text("Recovered local draft. Current record was reloaded; review fields before saving.");});
    });
    root.find(".edit-cancel").on("click", () => {
      if (saving || loading) return;
      F.drafts?.forget(form[0]);
      editing = false; form.prop("hidden", true); root.find(".edit-lead").prop("hidden", false);
    });
    root.find(".edit-retry").on("click", loadOptions);
    form.on("submit", async function (event) {
      event.preventDefault();
      if (!canStart() || saving || loading || save.prop("disabled") || !this.reportValidity()) return;
      if (!F.storage.getToken()) { F.router.navigate("/login"); return; }
      const active = F.storage.getCompany();
      if (active?.company_id !== company.company_id || !canEdit(active, lead, F.storage.getUser().user_id)) {
        error.text("Your company or access changed. Reload lead details.").prop("hidden", false); return;
      }
      let data;
      try { data = payload(Object.fromEntries(new window.FormData(this).entries())); }
      catch (failure) { error.text(failure.message).prop("hidden", false); return; }
      saving = true; error.text("").prop("hidden", true);
      form.attr("aria-busy", "true").find("input, select, button").prop("disabled", true); save.text("Saving…");
      try {
        await update(company.company_id, lead.lead_id, { ...data, expected_updated_on: lead.updated_on || lead.created_on });
        if (!root[0].isConnected) return;
        F.drafts?.forget(form[0]);
        editing = false; saving = false; onSaved();
      } catch (failure) {
        if (root[0].isConnected) error.text(failure.message || "Unable to update lead.").prop("hidden", false);
      } finally {
        saving = false; form.removeAttr("aria-busy").find("input, select, button").prop("disabled", false); save.text("Save changes");
      }
    });
    return { isEditing: () => editing || saving, canLeave: () => !saving && (!editing || window.confirm("Discard the current lead edit?")) };
  }
  F.leadEditor = { mount, payload, update, canEdit };
})(window);
