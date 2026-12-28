(function (window) {
  "use strict";
  const F = window.FollowUp, esc = F.escapeHtml;
  const accepted = row => ["Imported", "Linked", "Skipped"].includes(row.status);
  const labels = { name: "Student name", phone: "Student / guardian phone", email: "Email", course: "Course name or ID", source: "Source name or ID", assignee: "Team member name or ID", priority: "Priority" };

  async function binary(path, file) {
    if (F.config.configurationError) throw new Error(F.config.configurationError);
    const token = F.storage.getToken();
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), F.config.requestTimeoutMs);
    try {
      const response = await fetch(F.config.apiBaseUrl.replace(/\/+$/, "") + path, {
        method: file ? "POST" : "GET",
        headers: { Authorization: `Bearer ${token}`, ...(file ? { "Content-Type": "application/octet-stream" } : {}) },
        body: file,
        signal: controller.signal
      });
      if (!response.ok) {
        if (response.status === 401 && F.storage.getToken() === token) {
          F.storage.clearSession();
          F.sessionNotice = "Your session expired. Sign in and resume the saved import.";
          F.router.navigate("/login");
        }
        const error = await response.json().catch(() => ({}));
        throw new Error(error.message || `Request failed (${response.status}). Reload the job before retrying.`);
      }
      if (file) return (await response.json()).data;
      const url = URL.createObjectURL(await response.blob());
      const link = document.createElement("a");
      link.href = url;
      link.download = path.includes("template") ? "enquiry-import-template.csv" : path.includes("report") ? "import-results.csv" : "enquiries.csv";
      document.body.append(link);
      link.click();
      link.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (error) {
      if (error.name === "AbortError") throw new Error("Request timed out. It may have completed; reload saved imports/results before retrying.");
      throw error;
    } finally { clearTimeout(timer); }
  }
  async function all(fetchPage) {
    const rows = [];
    for (let page = 1; page <= 1000; page++) {
      const data = await fetchPage({ page, page_size: 100, status: "Active" });
      if (!Array.isArray(data?.rows) || !Number.isInteger(data.total_pages)) throw new Error("Could not load mappings. Retry setup.");
      rows.push(...data.rows); if (page >= data.total_pages) return rows;
    }
    throw new Error("Mapping list too large. Ask your administrator.");
  }
  function render() {
    const company = F.storage.getCompany();
    if (!company || !["owner", "admin"].includes(String(company.role).toLowerCase())) {
      F.shell.render({ title: "Import & export", content: '<section class="panel panel-body"><h2>Permission required</h2><p>Only an active institute owner or admin can import or export enquiries.</p></section>' }); return;
    }
    const base = `/api/companies/${encodeURIComponent(company.company_id)}`, path = base + "/data";
    let job = null, busy = false, courses = [], sources = [], team = [], page = 0, matches = [];
    F.shell.render({ title: "Import & export", subtitle: "Bring your records together, with review before every import.", content: `
      <section class="panel panel-body transfer-workspace">
        <ol class="transfer-steps" aria-label="Import stages"><li aria-current="step">1 Upload</li><li>2 Map columns</li><li>3 Review</li><li>4 Import</li><li>5 Results</li></ol>
        <p>CSV or one-sheet XLSX · Up to 5 MB / 1,000 rows / 30 columns. Use text cells for phone numbers; paste formulas as values. Existing records are never overwritten by imports.</p>
        <p id="transfer-status" role="status" aria-live="polite">Loading course, source and team mappings…</p><p id="transfer-error" role="alert" hidden></p>
        <div class="transfer-actions"><button class="button button-secondary" id="transfer-retry">Retry setup</button><button class="button button-secondary" id="transfer-template">Download CSV template</button></div>
        <form id="transfer-upload" class="login-form"><label class="form-group"><span class="form-label">Choose your records</span><input class="field" type="file" accept=".csv,.xlsx" required /></label><button class="button button-primary" type="submit" disabled>Upload & preview</button></form>
        <label class="form-group"><span class="form-label">Resume a saved import (latest 30)</span><select class="field" id="transfer-jobs"><option value="">No job selected</option></select></label>
        <div id="transfer-job"></div>
      </section>
      <section class="panel panel-body"><h2>Export enquiries</h2><p>Exports include enquiry and activity references. Formula-like cells are escaped for spreadsheet safety. Maximum 5,000 enquiries; narrow your filters for larger datasets.</p>
        <form id="transfer-export" data-filter-only class="login-form"><div class="form-grid"><label class="form-group"><span class="form-label">Search name, phone or email</span><input class="field" name="search" maxlength="150" /></label><label class="form-group"><span class="form-label">Status</span><select class="field" name="status"><option value="">All statuses</option>${["New", "Contacted", "Follow-up", "Qualified", "Won", "Lost"].map(s => `<option>${s}</option>`).join("")}</select></label><label class="form-group"><span class="form-label">Course</span><select class="field" name="course"><option value="">All courses</option></select></label><label class="form-group"><span class="form-label">Source</span><select class="field" name="source"><option value="">All sources</option></select></label><label class="form-group"><span class="form-label">Assignee</span><select class="field" name="assignee"><option value="">All assignees</option></select></label></div><button class="button button-secondary" type="submit">Download filtered CSV</button></form>
      </section>` });
    const root = $(".transfer-workspace"), status = $("#transfer-status"), error = $("#transfer-error"), host = $("#transfer-job");
    async function work(action) {
      if (busy) return; busy = true; error.prop("hidden", true);
      $("#page-content button").prop("disabled", true);
      try { await action(); }
      catch (e) { if (root[0].isConnected) { error.text(e.message || "Connection lost. Reload the saved job before retrying.").prop("hidden", false).attr("tabindex", "-1"); error[0].focus(); } }
      finally { busy = false; if (root[0].isConnected) $("#page-content button").prop("disabled", false); }
    }
    function opts(rows, key, name, selected, empty) {
      return `<option value="">${empty}</option>` + rows.map(r => `<option value="${esc(r[key])}" ${r[key] === selected ? "selected" : ""}>${esc(r[name])}</option>`).join("");
    }
    async function setup() {
      [courses, sources, team] = await Promise.all([all(f => F.courses.list(company.company_id, f)), all(f => F.sources.list(company.company_id, f)), all(f => F.team.list(company.company_id, f))]);
      if (!root[0].isConnected) return;
      $("#transfer-export [name=course]").html(opts(courses, "course_id", "course_name", null, "All courses"));
      $("#transfer-export [name=source]").html(opts(sources, "source_id", "source_name", null, "All sources"));
      $("#transfer-export [name=assignee]").html(opts(team, "user_id", "name", null, "All assignees"));
      for (const kind of ["course","source","assignee"]) {
        F.choices.enhance($("#transfer-export")[0].elements.namedItem(kind), kind);
      }
      await jobs(); $("#transfer-retry").prop("hidden",true); status.text("Ready. Upload a file or resume a saved import.");
    }
    async function jobs() {
      const items = await F.api.get(path + "/imports");
      if (!root[0].isConnected) return;
      $("#transfer-jobs").html('<option value="">Choose an import</option>' + items.map(x => `<option value="${esc(x.id)}">${esc(x.fileName)} · ${esc(window.FollowUp.dates.timestamp(x.createdOn))}</option>`).join("")).val(job?.id || "");
    }
    function show(data) {
      if (!root[0].isConnected) return;
      job = data; const c = data.counts;
      const step = data.rows.every(r=>r.status==="Pending") ? 1 : c.pending || c.ready ? 2 : 4;
      root.find(".transfer-steps li").removeAttr("aria-current").eq(step).attr("aria-current","step");
      status.text(`${data.fileName}: ${c.total} rows — ${c.imported} imported, ${c.linked} linked, ${c.skipped} skipped, ${c.failed} failed, ${c.ready} ready, ${c.pending} awaiting review.`);
      const pageRows = data.rows.slice(page * 20, page * 20 + 20);
      host.html(`<h2>${esc(data.fileName)}</h2><details ${data.rows.every(r => r.status === "Pending") ? "open" : ""}><summary>2 · Map columns</summary><form id="transfer-map" class="login-form"><p>Name and phone are required. Unmapped optional columns are intentionally ignored. Mapping by name must identify exactly one active course/source/team member.</p><div class="form-grid">${data.fields.map(field => `<label class="form-group"><span class="form-label">${esc(labels[field])}</span><select class="field" name="${field}" ${["name", "phone"].includes(field) ? "required" : ""}><option value="">Not mapped</option>${data.headers.map((h, i) => `<option value="${i}" ${h.toLowerCase() === field ? "selected" : ""}>${esc(h)}</option>`).join("")}</select></label>`).join("")}</div><button class="button button-primary" type="submit">Map & validate preview</button></form></details>
        <h3>3 · Review each row</h3><p>Check matches before choosing a student. “Link existing enquiry” records the link only and changes no existing values. “Same student / new enquiry” creates another enquiry for that applicant.</p>
        <div class="transfer-actions"><button class="button button-secondary" id="transfer-refresh">Reload saved results</button><button class="button button-primary" id="transfer-execute">4 · Import next ready batch (up to 20)</button><button class="button button-secondary" id="transfer-report">5 · Download results & errors</button></div>
        <div class="transfer-rows">${pageRows.map(r => `<article class="transfer-row"><div><strong>Row ${r.number} · ${esc(r.request?.lead_name || r.cells[0] || "Unnamed")}</strong><p>${esc(r.status)}${r.decision !== "Review" ? " · " + esc(r.decision) : ""}</p><p>${esc(r.error)}</p></div><details><summary>Original values</summary><dl>${data.headers.map((h, i) => `<dt>${esc(h)}</dt><dd>${esc(r.cells[i]) || "—"}</dd>`).join("")}</dl></details>${r.leadId ? `<a href="#/leads/${encodeURIComponent(r.leadId)}">Open enquiry</a>` : ""}${!accepted(r) ? `<button class="button button-secondary transfer-edit" data-id="${esc(r.id)}">Review row ${r.number}</button>` : ""}</article>`).join("")}</div>
        <div class="transfer-actions"><button class="button button-secondary" id="transfer-prev">Previous rows</button><span>Page ${page + 1} of ${Math.max(1, Math.ceil(data.rows.length / 20))}</span><button class="button button-secondary" id="transfer-next">Next rows</button></div><div id="transfer-editor"></div>`);
      host.find("#transfer-map").on("submit", function (e) { e.preventDefault(); const columns = {}; new FormData(this).forEach((v, k) => { if (v !== "") columns[k] = Number(v); }); work(async () => show(await F.api.post(path + `/imports/${job.id}/map`, { version: job.version, columns }))); });
      host.find("#transfer-refresh").on("click", () => work(async () => show(await F.api.get(path + `/imports/${job.id}`))));
      host.find("#transfer-execute").on("click", () => work(async () => { root.find(".transfer-steps li").removeAttr("aria-current").eq(3).attr("aria-current","step"); status.text("Importing ready rows. Each committed result is saved; reload after a connection loss."); show(await F.api.post(path + `/imports/${job.id}/execute`, {})); }));
      host.find("#transfer-report").on("click", () => work(() => binary(path + `/imports/${job.id}/report`)));
      host.find("#transfer-prev").on("click", () => { if (page > 0) { page--; show(job); } });
      host.find("#transfer-next").on("click", () => { if ((page + 1) * 20 < job.rows.length) { page++; show(job); } });
      host.find(".transfer-edit").on("click", function () { edit(job.rows.find(r => r.id === this.dataset.id)); });
    }
    function edit(row) {
      const r = row.request || {}, editor = $("#transfer-editor"); matches = [];
      editor.html(`<section class="applicant-match-box"><h3 tabindex="-1">Review row ${row.number}</h3><form id="transfer-row-form" class="login-form"><div class="form-grid">${[["lead_name", "Student name", r.lead_name, "text"], ["mobile", "Student / guardian phone", r.mobile, "tel"], ["email", "Email", r.email, "email"]].map(([name, label, value, type]) => `<label class="form-group"><span class="form-label">${label}</span><input class="field" name="${name}" value="${esc(value || "")}" type="${type}" maxlength="${name === "lead_name" ? 150 : name === "mobile" ? 80 : 254}" /></label>`).join("")}
        <label class="form-group"><span class="form-label">Course</span><select class="field" name="course_id">${opts(courses, "course_id", "course_name", r.course_id, "No course")}</select></label><label class="form-group"><span class="form-label">Source</span><select class="field" name="source_id">${opts(sources, "source_id", "source_name", r.source_id, "No source")}</select></label><label class="form-group"><span class="form-label">Assignee</span><select class="field" name="assigned_to_user_id">${opts(team, "user_id", "name", r.assigned_to_user_id, "Unassigned")}</select></label>
        <label class="form-group"><span class="form-label">Priority</span><select class="field" name="priority">${["Low", "Normal", "High", "Urgent"].map(p => `<option ${p === (r.priority || "Normal") ? "selected" : ""}>${p}</option>`).join("")}</select></label><label class="form-group"><span class="form-label">Phone belongs to</span><select class="field" name="contact_relationship"><option>Self</option><option>Parent</option><option>Guardian</option></select></label></div>
        <button class="button button-secondary" type="button" id="transfer-match">Check phone matches</button><p id="transfer-match-status" role="status">Matches have not been checked.</p><div id="transfer-match-list"></div>
        <label class="form-group"><span class="form-label">Decision</span><select class="field" name="decision" required><option value="">Choose intentionally</option><option value="New">New student / new enquiry</option><option value="DifferentApplicant">Different student sharing this number</option><option value="SameApplicant">Same student / new enquiry</option><option value="Link">Link existing enquiry (no changes)</option><option value="Skip">Skip this row</option></select></label>
        <label class="form-group"><span class="form-label">Existing student / enquiry (for same-student or link)</span><select class="field" name="match"><option value="">Check phone first</option></select></label><button class="button button-primary" type="submit">Save row decision</button></form></section>`);
      editor.find("h3")[0].focus();
      const form = editor.find("form"); let checkedPhone = null;
      form.find('[name="contact_relationship"]').val(r.contact_relationship || "Self");
      form.find('[name="mobile"]').on("input", () => { checkedPhone = null; matches = []; form.find('[name="match"]').empty(); $("#transfer-match-list").empty(); $("#transfer-match-status").text("Phone changed; check matches again."); });
      $("#transfer-match").on("click", () => work(async () => {
        const phone = form.find('[name="mobile"]').val(); const data = await F.api.post(base + "/applicants/matches", { phone });
        if (!editor[0].isConnected || phone !== form.find('[name="mobile"]').val()) return;
        if (!data.valid) throw new Error(data.message || "Enter a valid phone.");
        matches = data.matches; checkedPhone = phone;
        form.find('[name="match"]').html('<option value="">Choose a matching record</option>' + matches.map((m, i) => `<option value="${i}">${esc(m.applicant_name)} · ${esc(m.course_name || "No course")} · ${esc(m.status)}</option>`).join(""));
        $("#transfer-match-status").text(`${matches.length} permitted matches. Default phone region: ${data.default_region}. ${data.more_permitted_results ? "More matches exist; review enquiries separately." : "No match does not prove a new person."}`);
        $("#transfer-match-list").html(matches.map(m => `<p><a href="#/leads/${encodeURIComponent(m.lead_id)}">${esc(m.applicant_name)} · ${esc(m.course_name || "No course")}</a></p>`).join(""));
      }));
      form.on("submit", function (event) {
        event.preventDefault(); const v = Object.fromEntries(new FormData(this));
        work(async () => {
          if (v.decision !== "Skip" && checkedPhone !== v.mobile) throw new Error("Check phone matches before saving the decision.");
          const selected = v.match !== "" ? matches[Number(v.match)] : null;
          if (["SameApplicant", "Link"].includes(v.decision) && !selected) throw new Error("Select a matching student/enquiry.");
          if (v.decision === "New" && matches.length) throw new Error("Choose same student, different student sharing this number, link, or skip.");
          const request = { lead_name: v.lead_name.trim(), mobile: v.mobile.trim(), email: v.email.trim(), course_id: v.course_id || null, source_id: v.source_id || null, assigned_to_user_id: v.assigned_to_user_id || null, priority: v.priority, contact_relationship: v.contact_relationship, applicant_id: selected?.applicant_id || null, applicant_version: selected?.applicant_version || null };
          show(await F.api.put(path + `/imports/${job.id}/rows/${row.id}`, { version: row.version, decision: v.decision, request, existingLeadId: selected?.lead_id || null }));
          $("#transfer-status")[0].scrollIntoView({ block: "nearest" });
        });
      });
    }
    $("#transfer-retry").on("click", () => work(setup));
    $("#transfer-template").on("click", () => work(() => binary(path + "/template")));
    $("#transfer-upload").on("submit", function (e) { e.preventDefault(); const file = $(this).find("input")[0].files[0]; work(async () => {
      if (!file || file.size > 5 * 1024 * 1024 || !/\.(csv|xlsx)$/i.test(file.name)) throw new Error("Select a CSV or XLSX file no larger than 5 MB.");
      status.text("Uploading and validating file structure…"); page = 0; show(await binary(path + "/imports?filename=" + encodeURIComponent(file.name), file)); await jobs();
    }); });
    $("#transfer-jobs").on("change", function () { const id = this.value; if (id) work(async () => { page = 0; show(await F.api.get(path + "/imports/" + encodeURIComponent(id))); }); });
    $("#transfer-export").on("submit", function (e) { e.preventDefault(); const query = new URLSearchParams(new FormData(this)); work(() => binary(path + "/export?" + query)); });
    work(setup);
  }
  F.dataTransfer = { render };
})(window);
