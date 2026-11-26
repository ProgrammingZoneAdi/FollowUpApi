(function (window) {
  "use strict";
  const FollowUp = window.FollowUp;

  function render() {
    const company = FollowUp.storage.getCompany();
    if (!company) {
      FollowUp.shell.render({
        title: "Courses",
        content: `<section class="panel panel-body"><h2>Create course</h2><p>${company
          ? "Only Owner or Admin can create courses. Course listing will be connected next."
          : "No active company is available. Contact your company administrator."}</p></section>`
      });
      return;
    }

    FollowUp.shell.render({
      title: "Courses",
      subtitle: `Courses for ${company.company_name}`,
      content: `<div id="course-list"></div><section class="panel" ${FollowUp.courses.canManage(company) ? "" : "hidden"}>
        <div class="panel-header"><div><h3>Create course</h3><p>This form saves a real course for your company.</p></div></div>
        <div class="panel-body">
          <form class="login-form" id="create-course-form">
            <div class="form-grid">
              <label class="form-group"><span class="form-label">Course name</span>
                <input class="field" name="course_name" maxlength="200" required placeholder="e.g. Web Development" /></label>
              <label class="form-group"><span class="form-label">Duration</span>
                <input class="field" name="duration" maxlength="100" required placeholder="e.g. 6 months" /></label>
              <label class="form-group"><span class="form-label">Fees (optional)</span>
                <input class="field" name="fees" type="number" min="0" max="100000000" step="any" inputmode="decimal" aria-describedby="course-fees-help" /></label>
            </div>
            <p id="course-fees-help">Leave fees blank if not specified; enter 0 for a free course.</p>
            <p class="course-error" role="alert" hidden></p>
            <p class="course-success" role="status" hidden></p>
            <button class="button button-primary" type="submit">Create course</button>
          </form>
        </div>
      </section>`
    });

    const refreshList = FollowUp.courseList.mount($("#course-list"), company);
    if (!FollowUp.courses.canManage(company)) return;

    const form = $("#create-course-form");
    const error = form.find(".course-error");
    const success = form.find(".course-success");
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
      const activeCompany = FollowUp.storage.getCompany();
      if (!FollowUp.courses.canManage(activeCompany) || activeCompany.company_id !== company.company_id) {
        error.text("Your company session changed. Reload this page before creating a course.").prop("hidden", false);
        return;
      }
      const value = (name) => form.find(`[name="${name}"]`).val().trim();
      const fees = value("fees");
      const details = {
        course_name: value("course_name"),
        duration: value("duration"),
        fees: fees === "" ? null : Number(fees)
      };
      const validation = FollowUp.courses.validate(details);
      error.text(validation).prop("hidden", !validation);
      if (validation) return;

      submitting = true;
      form.attr("aria-busy", "true");
      form.find("input, button").prop("disabled", true);
      button.text("Creating course…");
      FollowUp.courses.create(company.company_id, details)
        .done((course) => {
          if (!form[0].isConnected) return;
          form[0].reset();
          refreshList();
          success.text(`${course.course_name} created successfully. Status: ${course.status}. Course ID: ${course.course_id}`).prop("hidden", false);
        })
        .fail((failure) => {
          if (!form[0].isConnected) return;
          error.text(failure.message || "Unable to create course.").prop("hidden", false);
        })
        .always(() => {
          submitting = false;
          form.removeAttr("aria-busy");
          form.find("input, button").prop("disabled", false);
          button.text("Create course");
        });
    });
  }

  FollowUp.coursesView = { render };
})(window);
