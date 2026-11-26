(function (window) {
  "use strict";
  const FollowUp = window.FollowUp;

  function mount(root, company, refresh) {
    root.html(`<p class="source-update-success" role="status" hidden></p>
      <form class="login-form source-edit-form" hidden>
        <h3>Edit lead source</h3>
        <p>Update the source name. Its status will remain unchanged.</p>
        <label class="form-group"><span class="form-label">Source name</span>
          <input class="field" name="source_name" maxlength="150" required /></label>
        <p class="source-update-error" role="alert" hidden></p>
        <div class="toolbar"><button class="button button-primary" type="submit">Save changes</button>
          <button class="button button-secondary source-edit-cancel" type="button">Cancel</button></div>
      </form>`);
    const form = root.find("form");
    const error = root.find(".source-update-error");
    const success = root.find(".source-update-success");
    const save = form.find('[type="submit"]');
    let selected = null;
    let saving = false;

    function hasAccess() {
      if (!FollowUp.storage.getToken()) {
        FollowUp.router.navigate("/login");
        return false;
      }
      const active = FollowUp.storage.getCompany();
      return active?.company_id === company.company_id && FollowUp.sources.canManage(active);
    }

    form.find(".source-edit-cancel").on("click", () => {
      if (saving) return;
      selected = null;
      form[0].reset();
      form.prop("hidden", true);
    });
    form.on("submit", function (event) {
      event.preventDefault();
      if (saving || !selected || !this.reportValidity()) return;
      if (!hasAccess()) {
        error.text("Your company session or permissions changed. Reload the page.").prop("hidden", false);
        return;
      }
      const details = { source_name: form.find('[name="source_name"]').val().trim() };
      const validation = FollowUp.sources.validate(details);
      error.text(validation).prop("hidden", !validation);
      if (validation) return;
      saving = true;
      form.attr("aria-busy", "true").find("input, button").prop("disabled", true);
      save.text("Saving…");
      FollowUp.sources.update(company.company_id, selected.source_id, details)
        .done((updated) => {
          if (!root[0].isConnected) return;
          selected = null;
          form[0].reset();
          form.prop("hidden", true);
          success.text(`${updated.source_name} updated successfully.`).prop("hidden", false);
          refresh();
        })
        .fail((failure) => {
          if (!root[0].isConnected) return;
          error.text(failure.message || "Unable to update lead source.").prop("hidden", false);
        })
        .always(() => {
          saving = false;
          form.removeAttr("aria-busy").find("input, button").prop("disabled", false);
          save.text("Save changes");
        });
    });
    return {
      isEditing() { return selected !== null || saving; },
      open(source) {
        if (saving || !hasAccess()) return;
        if (selected && !window.confirm("Discard the current edit and open this source?")) return;
        selected = { ...source };
        success.text("").prop("hidden", true);
        error.text("").prop("hidden", true);
        form.find('[name="source_name"]').val(source.source_name);
        form.prop("hidden", false);
        form.find('[name="source_name"]').trigger("focus");
      }
    };
  }
  FollowUp.sourceEditor = { mount };
})(window);
