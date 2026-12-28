(function (window) {
  "use strict";
  const FollowUp = window.FollowUp;

  function canAssign(company) {
    return ["owner", "admin"].includes(String(company?.role).toLowerCase());
  }

  async function allOptions(fetchPage) {
    const rows = [];
    for (let page = 1; page <= 1000; page++) {
      const data = await fetchPage({ page, page_size: 100, status: "Active" });
      if (!data || !Array.isArray(data.rows) || !Number.isInteger(data.total_pages) || data.total_pages < 0) {
        throw new Error("Invalid dropdown response. Please retry.");
      }
      rows.push(...data.rows);
      if (page >= data.total_pages) return rows;
    }
    throw new Error("Too many dropdown records to load. Contact your administrator.");
  }

  function payload(values, company) {
    const date = values.next_follow_up_date ? new Date(values.next_follow_up_date) : null;
    if (date && Number.isNaN(date.getTime())) throw new Error("Enter a valid follow-up date.");
    if (date && date.getTime() <= Date.now()) throw new Error("Choose a future next follow-up date and time.");
    const details = {
      lead_name: values.lead_name.trim(),
      mobile: values.mobile.trim(),
      email: values.email.trim().toLowerCase() || null,
      course_id: values.course_id || null,
      source_id: values.source_id || null,
      assigned_to_user_id: canAssign(company) ? values.assigned_to_user_id || null : null,
      priority: values.priority,
      next_follow_up_date: date ? date.toISOString() : null
    };
    if (!details.lead_name || details.lead_name.length > 150) throw new Error("Lead name is required (maximum 150 characters).");
    if (!details.mobile || details.mobile.length > 80) throw new Error("Enter a phone number (maximum 80 characters).");
    if (details.email && details.email.length > 254) throw new Error("Email cannot exceed 254 characters.");
    if (!["Low", "Normal", "High", "Urgent"].includes(details.priority)) throw new Error("Choose a valid priority.");
    return details;
  }

  function render() {
    const company = FollowUp.storage.getCompany();
    if (!company) {
      FollowUp.shell.render({ title: "Leads", content: '<section class="panel panel-body">No active company is available. Contact your administrator.</section>' });
      return;
    }
    FollowUp.shell.render({
      title: "Enquiries",
      subtitle: company.company_name,
      content: `<div class="enquiry-intro">
        <div><h1>Enquiries</h1><p>${FollowUp.leadCreate.canAssign(company) ? "All institute enquiries" : "Assigned to you"}</p></div>
        <button class="button button-primary" id="new-enquiry" type="button" aria-expanded="false" aria-controls="create-enquiry">${FollowUp.ui.icon("plus")} New enquiry</button>
      </div>
      <div id="real-lead-list"></div>
      <section class="panel create-enquiry-panel" id="create-enquiry" hidden><div class="panel-header"><div><h1>New enquiry</h1>
        <p>Add the prospective student's contact and course interest.</p></div></div>
        <div class="panel-body"><p class="lead-lookups" role="status">Loading dropdowns…</p>
          <button class="button button-secondary lead-retry" type="button" hidden>Retry dropdowns</button>
          <form class="login-form" id="real-lead-form">
            <div class="form-grid"><h4>${FollowUp.ui.icon("team")} Student & contact</h4>
              <label class="form-group"><span class="form-label">Student / enquiry name</span><input class="field" name="lead_name" autocomplete="off" maxlength="150" required /></label>
              <label class="form-group"><span class="form-label">Student or parent mobile</span><input class="field" name="mobile" type="tel" maxlength="80" required /><small>For overseas numbers, include the country code.</small></label>
              <label class="form-group is-wide"><span class="form-label">Email (optional)</span><input class="field" name="email" type="email" maxlength="254" /></label>
              <div class="applicant-match-host"></div>
              <h4>${FollowUp.ui.icon("courses")} Course interest</h4><label class="form-group"><span class="form-label">Course (optional)</span><select class="field" name="course_id" disabled></select></label>
              <label class="form-group"><span class="form-label">Source (optional)</span><select class="field" name="source_id" disabled></select></label>
              <h4>${FollowUp.ui.icon("today")} Assignment & next step</h4><label class="form-group" ${canAssign(company) ? "" : "hidden"}><span class="form-label">Assign to</span><select class="field" name="assigned_to_user_id" disabled></select></label>
              <label class="form-group"><span class="form-label">Priority</span><select class="field" name="priority"><option>Low</option><option selected>Normal</option><option>High</option><option>Urgent</option></select></label>
              <label class="form-group is-wide"><span class="form-label">Next follow-up (optional, device local time)</span><input class="field" name="next_follow_up_date" type="datetime-local" /></label>
            </div>
            <p class="assignment-hint">${canAssign(company) ? "Select a counsellor or leave this enquiry unassigned." : "This lead will be assigned to you automatically."} Initial status is New.</p>
            <p class="lead-create-error" role="alert" hidden></p><p class="lead-create-success" role="status" hidden></p>
            <div class="enquiry-actions">
              <button class="button button-secondary" id="close-create-enquiry" type="button">Cancel</button>
              <button class="button button-primary" type="submit" disabled>Create enquiry</button>
            </div>
          </form></div></section>`
    });
    const form = $("#real-lead-form");
    const applicantChoice = FollowUp.applicants.create(form.find(".applicant-match-host"), company);
    $("#real-lead-list").after('<div id="applicant-review-queue"></div>');
    FollowUp.applicants.review($("#applicant-review-queue"), company);
    $("#new-enquiry").on("click", () => {
      $(".enquiry-intro,#real-lead-list,#applicant-review-queue").prop("hidden",true);
      window.scrollTo(0,0);
      $("#create-enquiry").prop("hidden",false); $("#new-enquiry").attr("aria-expanded","true");
      form.find('[name="lead_name"]')[0].focus({ preventScroll: true });
    });
    $("#close-create-enquiry").on("click", async () => {
      if (saving) return;
      if(FollowUp.drafts && !await FollowUp.drafts.confirmLeave())return;
      form[0].reset();applicantChoice.reset();
      $(".enquiry-intro,#real-lead-list,#applicant-review-queue").prop("hidden",false);
      $("#create-enquiry").prop("hidden",true); $("#new-enquiry").attr("aria-expanded","false")[0].focus();
    });
    const refreshList = FollowUp.leadList.mount($("#real-lead-list"), company);
    const error = form.find(".lead-create-error");
    const success = form.find(".lead-create-success");
    const button = form.find('[type="submit"]');
    const lookupMessage = $(".lead-lookups");
    const retry = $(".lead-retry");
    let ready = false;
    let saving = false;
    let loading = false;

    function fill(name, rows, id, label, empty) {
      const select = form.find(`[name="${name}"]`).empty();
      select.append($("<option>").val("").text(empty));
      rows.forEach((row) => select.append($("<option>").val(row[id]).text(row[label])));
    }
    async function load() {
      if (loading || saving) return;
      loading = true;
      ready = false;
      button.prop("disabled", true);
      retry.prop("hidden", true);
      lookupMessage.text("Loading dropdowns…");
      try {
        const [courses, sources, users] = await Promise.all([
          allOptions((filter) => FollowUp.courses.list(company.company_id, filter)),
          allOptions((filter) => FollowUp.sources.list(company.company_id, filter)),
          canAssign(company) ? allOptions((filter) => FollowUp.team.list(company.company_id, filter)) : Promise.resolve([])
        ]);
        if (!form[0].isConnected) return;
        fill("course_id", courses, "course_id", "course_name", "No course");
        fill("source_id", sources, "source_id", "source_name", "No source");
        fill("assigned_to_user_id", users, "user_id", "name", "Unassigned");
        form.find("select").prop("disabled", false);
        ready = true;
        button.prop("disabled", false);
        lookupMessage.text("");
      } catch (failure) {
        if (!form[0].isConnected) return;
        lookupMessage.text(failure.message || "Unable to load dropdowns.");
        retry.prop("hidden", false);
      } finally { loading = false; }
    }
    retry.on("click", load);
    form.on("submit", async function (event) {
      event.preventDefault();
      if (saving || !ready || !this.reportValidity()) return;
      success.text("").prop("hidden", true);
      error.text("").prop("hidden", true);
      if (!FollowUp.storage.getToken()) { FollowUp.router.navigate("/login"); return; }
      const active = FollowUp.storage.getCompany();
      if (active?.company_id !== company.company_id || active.role !== company.role) {
        error.text("Your company session changed. Reload this page.").prop("hidden", false);
        return;
      }
      let details;
      try { details = { ...payload(Object.fromEntries(new window.FormData(this).entries()), company), ...applicantChoice.values() }; }
      catch (failure) { error.text(failure.message).prop("hidden", false); return; }
      saving = true;
      form.attr("aria-busy", "true").find("input, select, button").prop("disabled", true);
      button.text("Saving…");
      try {
        const lead = await FollowUp.api.post(`/api/companies/${encodeURIComponent(company.company_id)}/leads`, details);
        if (!form[0].isConnected) return;
        form[0].reset();
        applicantChoice.reset();
        success.text(`${lead.lead_name} created successfully. Status: ${lead.status}. Current list filters still apply.`).prop("hidden", false);
        FollowUp.drafts?.forget(form[0]);
        if(lead.lead_id){FollowUp.toast("Enquiry created");FollowUp.router.navigate("/leads/"+lead.lead_id);}else refreshList();
      } catch (failure) {
        if (form[0].isConnected) error.text(failure.message || "Unable to create lead.").prop("hidden", false);
      } finally {
        saving = false;
        form.removeAttr("aria-busy").find("input, select, button").prop("disabled", false);
        button.text("Create enquiry");
      }
    });
    load();
    if(window.location.hash.endsWith("?new=1"))$("#new-enquiry").trigger("click");
  }
  FollowUp.leadCreate = { render, payload, allOptions, canAssign };
})(window);
