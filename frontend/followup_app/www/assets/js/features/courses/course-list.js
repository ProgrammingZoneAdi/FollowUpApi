(function (window) {
  "use strict";
  const FollowUp = window.FollowUp;
  const escape = FollowUp.escapeHtml;

  function rowsMarkup(rows, company) {
    return rows.map((course, index) => `<tr><td data-label="Course name"><span class="directory-entry">${FollowUp.ui.icon("courses")}${escape(course.course_name)}</span></td>
      <td data-label="Duration">${escape(course.duration)}</td><td data-label="Fees">${course.fees == null ? "Not specified" : escape(course.fees)}</td>
      <td data-label="Status">${FollowUp.ui.badge(course.status)}</td><td data-label="Actions">${FollowUp.courses.canManage(company) ? `<button class="button button-secondary course-edit" data-index="${index}" type="button">Edit</button>` : "—"}
      ${FollowUp.courses.canDeactivate(company, course) ? `<button class="button button-secondary course-deactivate" data-index="${index}" type="button">Deactivate</button>` : ""}</td></tr>`).join("");
  }

  function mount(root, company) {
    root.html(`<section class="panel">
      <div class="panel-header"><h3>Course catalogue</h3></div>
      <div class="panel-body">
        <form class="admin-search toolbar course-filters">
          <label class="form-group"><span class="form-label">Search name or duration</span>
            <input class="field" name="search" maxlength="100" type="search" /></label>
          <label class="form-group"><span class="form-label">Status</span>
            <select class="field" name="status"><option>Active</option><option>Inactive</option><option>All</option></select></label>
          <label class="form-group"><span class="form-label">Per page</span>
            <select class="field" name="page_size"><option>10</option><option selected>20</option><option>50</option><option>100</option></select></label>
          <button class="button button-primary" type="submit">Apply filters</button>
        </form>
        <p class="course-list-message" role="status" aria-live="polite"></p>
        <p class="course-list-error" role="alert" hidden></p>
        <p class="course-deactivate-result" role="status" hidden></p>
        <button class="button button-secondary course-retry" type="button" hidden>Retry</button>
        <div class="table-wrap" hidden><table class="data-table admin-table"><caption class="sr-only">Course catalogue</caption>
          <thead><tr><th scope="col">Course name</th><th scope="col">Duration</th><th scope="col">Fees</th><th scope="col">Status</th><th scope="col">Actions</th></tr></thead><tbody></tbody></table></div>
        <div class="toolbar"><button class="button button-secondary course-prev" type="button" disabled>Previous</button>
          <span class="course-page" aria-live="polite"></span>
          <button class="button button-secondary course-next" type="button" disabled>Next</button></div>
        <div class="course-editor"></div>
      </div></section>`);
    const filters = root.find(".course-filters");
    const message = root.find(".course-list-message");
    const error = root.find(".course-list-error");
    const retry = root.find(".course-retry");
    const previous = root.find(".course-prev");
    const next = root.find(".course-next");
    const table = root.find(".table-wrap");
    let state = { page: 1, page_size: 20, search: "", status: "Active" };
    let sequence = 0;
    let totalPages = 0;
    let loading = false;
    let deactivating = false;
    let visibleRows = [];
    const editor = FollowUp.courseEditor.mount(root.find(".course-editor"), company, load);

    function load() {
      if (!root[0].isConnected || deactivating) return;
      const requestId = ++sequence;
      if (!FollowUp.storage.getToken()) {
        FollowUp.router.navigate("/login");
        return;
      }
      if (FollowUp.storage.getCompany()?.company_id !== company.company_id) {
        FollowUp.router.navigate("/courses");
        return;
      }
      loading = true;
      root.attr("aria-busy", "true");
      message.text("Loading courses…");
      error.text("").prop("hidden", true);
      retry.prop("hidden", true);
      table.prop("hidden", true);
      root.find("tbody").empty();
      root.find(".course-page").text("");
      previous.add(next).prop("disabled", true);
      const current = () => requestId === sequence && root[0].isConnected;
      FollowUp.courses.list(company.company_id, { ...state })
        .done((data) => {
          if (!current()) return;
          if (!data || !Array.isArray(data.rows) || !Number.isInteger(data.total_count) || data.total_count < 0) {
            message.text("");
            error.text("Unexpected course-list response. Please retry.").prop("hidden", false);
            retry.prop("hidden", false);
            return;
          }
          totalPages = Math.ceil(data.total_count / state.page_size);
          if (state.page > Math.max(1, totalPages)) {
            state.page = Math.max(1, totalPages);
            load();
            return;
          }
          visibleRows = data.rows;
          root.find("tbody").html(rowsMarkup(data.rows, FollowUp.storage.getCompany()));
          table.prop("hidden", data.rows.length === 0);
          message.text(data.rows.length ? `${data.total_count} course(s) found.` : "No courses match these filters.");
          root.find(".course-page").text(totalPages ? `Page ${state.page} of ${totalPages}` : "0 results");
          previous.prop("disabled", state.page <= 1);
          next.prop("disabled", state.page >= totalPages);
        })
        .fail((failure) => {
          if (!current()) return;
          message.text("");
          error.text(failure.message || "Unable to load courses.").prop("hidden", false);
          retry.prop("hidden", false);
        })
        .always(() => {
          if (!current()) return;
          loading = false;
          root.removeAttr("aria-busy");
        });
    }

    root.on("click", ".course-edit", function () {
      if (loading || deactivating) return;
      const course = visibleRows[Number($(this).attr("data-index"))];
      if (course) editor.open(course);
    });
    root.on("click", ".course-deactivate", function () {
      if (loading || deactivating) return;
      const button = $(this);
      const course = visibleRows[Number(button.attr("data-index"))];
      const activeCompany = FollowUp.storage.getCompany();
      const notice = root.find(".course-deactivate-result");
      if (!FollowUp.storage.getToken()) {
        FollowUp.router.navigate("/login");
        return;
      }
      if (activeCompany?.company_id !== company.company_id || !FollowUp.courses.canDeactivate(activeCompany, course)) {
        error.text("This course cannot be deactivated with your current session. Reload the page.").prop("hidden", false);
        return;
      }
      if (editor.isEditing()) {
        error.text("Save or cancel the open course edit before deactivating a course.").prop("hidden", false);
        return;
      }
      if (!window.confirm(`Deactivate ${course.course_name} in ${company.company_name}? The course will become inactive, not permanently deleted. Existing lead records will remain unchanged.`)) return;
      deactivating = true;
      let saved = false;
      const controls = root.find("input, select, button");
      const disabledStates = [];
      controls.each(function () { disabledStates.push(this.disabled); this.disabled = true; });
      button.text("Deactivating…");
      error.text("").prop("hidden", true);
      notice.text("").prop("hidden", true);
      root.attr("aria-busy", "true");
      FollowUp.courses.deactivate(company.company_id, course.course_id)
        .done((updated) => {
          saved = true;
          if (!root[0].isConnected) return;
          notice.text(`${updated.course_name} is now ${updated.status}. Use the Inactive or All filter to view it.`).prop("hidden", false);
        })
        .fail((failure) => {
          if (!root[0].isConnected) return;
          error.text(failure.message || "Unable to deactivate course.").prop("hidden", false);
        })
        .always(() => {
          deactivating = false;
          if (!root[0].isConnected) return;
          controls.each(function (index) { this.disabled = disabledStates[index]; });
          button.text("Deactivate");
          root.removeAttr("aria-busy");
          if (saved) load();
        });
    });
    filters.on("submit", function (event) {
      event.preventDefault();
      if (deactivating) return;
      if (!this.reportValidity()) return;
      state = {
        page: 1,
        page_size: Number(filters.find('[name="page_size"]').val()),
        search: filters.find('[name="search"]').val().trim(),
        status: filters.find('[name="status"]').val()
      };
      load();
    });
    previous.on("click", () => { if (!loading && !deactivating && state.page > 1) { state.page--; load(); } });
    next.on("click", () => { if (!loading && !deactivating && state.page < totalPages) { state.page++; load(); } });
    retry.on("click", load);
    load();
    return () => { state.page = 1; load(); };
  }

  FollowUp.courseList = { mount, rowsMarkup };
})(window);
