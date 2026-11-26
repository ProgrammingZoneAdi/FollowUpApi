(function (window) {
  "use strict";
  const FollowUp = window.FollowUp;

  function mount(root, company, refresh) {
    root.html(`<p class="course-update-success" role="status" hidden></p>
      <form class="login-form course-edit-form" hidden>
        <h3>Edit course</h3>
        <p>Update name, duration and fees. Course status will not change.</p>
        <div class="form-grid">
          <label class="form-group"><span class="form-label">Course name</span>
            <input class="field" name="course_name" maxlength="200" required /></label>
          <label class="form-group"><span class="form-label">Duration</span>
            <input class="field" name="duration" maxlength="100" required /></label>
          <label class="form-group"><span class="form-label">Fees (optional)</span>
            <input class="field" name="fees" type="number" min="0" max="100000000" step="any" inputmode="decimal" /></label>
        </div>
        <p>Blank fees clears the amount; 0 means free.</p>
        <p class="course-update-error" role="alert" hidden></p>
        <div class="toolbar"><button class="button button-primary" type="submit">Save changes</button>
          <button class="button button-secondary course-edit-cancel" type="button">Cancel</button></div>
      </form>`);
    const form = root.find("form");
    const error = root.find(".course-update-error");
    const success = root.find(".course-update-success");
    const save = form.find('[type="submit"]');
    let selected = null;
    let saving = false;

    function hasAccess() {
      if (!FollowUp.storage.getToken()) {
        FollowUp.router.navigate("/login");
        return false;
      }
      const active = FollowUp.storage.getCompany();
      return active?.company_id === company.company_id && FollowUp.courses.canManage(active);
    }

    form.find(".course-edit-cancel").on("click", () => {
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
      const value = (name) => form.find(`[name="${name}"]`).val().trim();
      const fee = value("fees");
      const details = { course_name: value("course_name"), duration: value("duration"), fees: fee === "" ? null : Number(fee) };
      const validation = FollowUp.courses.validate(details);
      error.text(validation).prop("hidden", !validation);
      if (validation) return;
      saving = true;
      form.attr("aria-busy", "true").find("input, button").prop("disabled", true);
      save.text("Saving…");
      FollowUp.courses.update(company.company_id, selected.course_id, details)
        .done((updated) => {
          if (!root[0].isConnected) return;
          selected = null;
          form[0].reset();
          form.prop("hidden", true);
          success.text(`${updated.course_name} updated successfully.`).prop("hidden", false);
          refresh();
        })
        .fail((failure) => {
          if (!root[0].isConnected) return;
          error.text(failure.message || "Unable to update course.").prop("hidden", false);
        })
        .always(() => {
          saving = false;
          form.removeAttr("aria-busy").find("input, button").prop("disabled", false);
          save.text("Save changes");
        });
    });
    return {
      isEditing() {
        return selected !== null || saving;
      },
      open(course) {
        if (saving || !hasAccess()) return;
        if (selected && !window.confirm("Discard the current edit and open this course?")) return;
        selected = { ...course };
        success.text("").prop("hidden", true);
        error.text("").prop("hidden", true);
        form.find('[name="course_name"]').val(course.course_name);
        form.find('[name="duration"]').val(course.duration);
        form.find('[name="fees"]').val(course.fees == null ? "" : course.fees);
        form.prop("hidden", false);
        form.find('[name="course_name"]').trigger("focus");
      }
    };
  }
  FollowUp.courseEditor = { mount };
})(window);
