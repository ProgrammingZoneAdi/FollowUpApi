(function (window) {
  "use strict";
  const FollowUp = window.FollowUp;

  function render() {
    const company = FollowUp.storage.getCompany();
    if (!company) {
      FollowUp.shell.render({
        title: "Lead sources",
        content: `<section class="panel panel-body"><h2>Lead sources</h2><p>No active company is available. Contact your company administrator.</p></section>`
      });
      return;
    }
    FollowUp.shell.render({
      title: "Lead sources",
      subtitle: `Lead sources for ${company.company_name}`,
      content: `<div id="source-list"></div><section class="panel" ${FollowUp.sources.canManage(company) ? "" : "hidden"}>
        <div class="panel-header"><div><h3>Create lead source</h3><p>Record where your leads come from. This form saves a real source.</p></div></div>
        <div class="panel-body">
          <form class="login-form" id="create-source-form">
            <label class="form-group"><span class="form-label">Source name</span>
              <input class="field" name="source_name" maxlength="150" required placeholder="e.g. Website, Referral or Walk-in" /></label>
            <p class="source-error" role="alert" hidden></p>
            <p class="source-success" role="status" hidden></p>
            <button class="button button-primary" type="submit">Create source</button>
          </form>
        </div></section>`
    });
    const refreshList = FollowUp.sourceList.mount($("#source-list"), company);
    if (!FollowUp.sources.canManage(company)) return;

    const form = $("#create-source-form");
    const error = form.find(".source-error");
    const success = form.find(".source-success");
    const button = form.find("button[type=submit]");
    let submitting = false;
    form.on("submit", function (event) {
      event.preventDefault();
      if (submitting || !this.reportValidity()) return;
      success.text("").prop("hidden", true);
      if (!FollowUp.storage.getToken()) {
        FollowUp.router.navigate("/login");
        return;
      }
      const active = FollowUp.storage.getCompany();
      if (!FollowUp.sources.canManage(active) || active.company_id !== company.company_id) {
        error.text("Your company session changed. Reload this page before creating a source.").prop("hidden", false);
        return;
      }
      const details = { source_name: form.find('[name="source_name"]').val().trim() };
      const validation = FollowUp.sources.validate(details);
      error.text(validation).prop("hidden", !validation);
      if (validation) return;
      submitting = true;
      form.attr("aria-busy", "true").find("input, button").prop("disabled", true);
      button.text("Creating source…");
      FollowUp.sources.create(company.company_id, details)
        .done((source) => {
          if (!form[0].isConnected) return;
          form[0].reset();
          refreshList();
          success.text(`${source.source_name} created successfully. Status: ${source.status}. Source ID: ${source.source_id}`).prop("hidden", false);
        })
        .fail((failure) => {
          if (!form[0].isConnected) return;
          error.text(failure.message || "Unable to create lead source.").prop("hidden", false);
        })
        .always(() => {
          submitting = false;
          form.removeAttr("aria-busy").find("input, button").prop("disabled", false);
          button.text("Create source");
        });
    });
  }
  FollowUp.sourcesView = { render };
})(window);
