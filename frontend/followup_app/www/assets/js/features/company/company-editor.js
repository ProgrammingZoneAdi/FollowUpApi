(function (window) {
  "use strict";
  const F = window.FollowUp;
  function canEdit(company) {
    return ["owner", "admin"].includes(String(company?.role).toLowerCase());
  }
  function payload(values) {
    const body = { company_name: (values.company_name || "").trim(), owner_name: (values.owner_name || "").trim(),
      mobile: (values.mobile || "").replace(/\D/g, ""), email: (values.email || "").trim().toLowerCase() };
    if (!body.company_name || body.company_name.length > 200) throw new Error("Company name is required (maximum 200 characters).");
    if (!body.owner_name || body.owner_name.length > 150) throw new Error("Owner name is required (maximum 150 characters).");
    if (!/^\d{10,15}$/.test(body.mobile)) throw new Error("Mobile must contain 10 to 15 digits.");
    if (body.email.length > 254 || !/^[^\s@]+@[^\s@]+$/.test(body.email)) throw new Error("Enter a valid company email (maximum 254 characters).");
    return body;
  }
  function update(companyId, values) {
    return F.api.put(`/api/companies/${encodeURIComponent(companyId)}`, payload(values));
  }
  function mount(root, company, data, onSaved) {
    if (!canEdit(company)) return { canLeave: () => true };
    const fields = [["company_name", "Company name", "text", 200], ["owner_name", "Owner name", "text", 150], ["mobile", "Company mobile", "tel", 30], ["email", "Company email", "email", 254]];
    root.html(`<button class="button button-secondary company-edit" type="button">Edit company</button>
      <form class="login-form company-edit-form" hidden><h4>Edit company details</h4><p>Changing the owner name does not transfer ownership or update the owner's login profile.</p>
      <div class="form-grid">${fields.map(([name, label, type, max]) => `<label class="form-group"><span class="form-label">${label}</span><input class="field" name="${name}" type="${type}" maxlength="${max}" required /></label>`).join("")}</div>
      <div class="toolbar"><button class="button button-primary" type="submit">Save company</button><button class="button button-secondary company-cancel" type="button">Cancel</button></div>
      <p class="company-edit-error" role="alert" hidden></p><p class="company-edit-state" role="status" aria-live="polite"></p></form>`);
    const form = root.find("form"), error = root.find(".company-edit-error"), message = root.find(".company-edit-state");
    let editing = false, saving = false;
    const values = () => Object.fromEntries(new window.FormData(form[0]).entries());
    const dirty = () => editing && fields.some(([name]) => values()[name] !== data[name]);
    const canLeave = () => !saving && (!dirty() || window.confirm("Discard unsaved company changes?"));
    root.find(".company-edit").on("click", function () {
      fields.forEach(([name]) => form.find(`[name="${name}"]`).val(data[name]));
      editing = true; form.prop("hidden", false); $(this).prop("hidden", true);
    });
    root.find(".company-cancel").on("click", () => {
      if (!canLeave()) return;
      editing = false; form.prop("hidden", true); error.text("").prop("hidden", true); message.text(""); root.find(".company-edit").prop("hidden", false);
    });
    form.on("submit", function (event) {
      event.preventDefault(); if (saving || !this.reportValidity()) return;
      const token = F.storage.getToken(), active = F.storage.getCompany();
      if (!token) { F.router.navigate("/login"); return; }
      if (active?.company_id !== company.company_id || !canEdit(active)) { error.text("Your company access has changed. Refresh your session before editing.").prop("hidden", false); return; }
      const current = () => root[0].isConnected && F.storage.getToken() === token && F.storage.getCompany()?.company_id === company.company_id;
      let body;
      error.text("").prop("hidden", true);
      try { body = payload(values()); } catch (failure) { error.text(failure.message).prop("hidden", false); return; }
      saving = true; form.find("input, button").prop("disabled", true); message.text("Saving company…");
      F.api.put(`/api/companies/${encodeURIComponent(company.company_id)}`, body).done(result => {
        if (!current()) return;
        if (!F.companyDetails.valid(result, company.company_id)) {
          error.text("Unexpected response. Changes may have saved; refresh company details before retrying.").prop("hidden", false); return;
        }
        saving = false; editing = false;
        let notice = "Company details updated successfully.";
        try { F.storage.updateCompanyName(result.company_id, result.company_name, token); }
        catch { notice += " Sign in again to refresh the cached workspace name."; }
        $(".workspace-chip strong").text(result.company_name);
        F.toast(notice); onSaved(result);
      }).fail(failure => {
        if (current()) error.text(`${failure.message || "Unable to update company."} If the connection was interrupted, refresh details before retrying.`).prop("hidden", false);
      }).always(() => {
        saving = false;
        if (current()) { form.find("input, button").prop("disabled", false); message.text(""); }
      });
    });
    return { canLeave };
  }
  F.companyEditor = { canEdit, payload, update, mount };
})(window);
