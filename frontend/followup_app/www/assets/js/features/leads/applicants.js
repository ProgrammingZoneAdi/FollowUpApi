(function (window) {
  "use strict";
  const F = window.FollowUp, esc = value => F.escapeHtml(value ?? "");
  const base = company => `/api/companies/${encodeURIComponent(company.company_id)}`;
  function create(root, company) {
    root.html(`<section class="applicant-match-box"><h4>Who is this enquiry for?</h4>
      <p>A shared phone is not proof that two students are the same person. Only enquiries you may access are shown.</p>
      <button class="button button-secondary check-applicants" type="button">Check phone for possible matches</button>
      <p class="match-state" role="status">Enter a phone number and check before saving. Default region is supplied by your institute's server.</p>
      <div class="match-results"></div>
      <div class="form-grid"><label class="form-group"><span class="form-label">Applicant decision</span><select class="field" name="applicant_decision"><option value="New">New applicant</option><option value="SameApplicant">Same applicant, new enquiry</option><option value="DifferentApplicant">Different applicant sharing this number</option><option value="Review">Create separately and flag duplicate review</option></select></label>
      <label class="form-group"><span class="form-label">Phone belongs to</span><select class="field" name="contact_relationship"><option>Self</option><option>Parent</option><option>Guardian</option></select></label>
      <label class="form-group"><span class="form-label">Existing applicant (same-applicant action only)</span><select class="field existing-applicant"><option value="">Check phone first</option></select></label></div></section>`);
    const form = root.closest("form"), phone = form.find('[name="mobile"]'), state = root.find(".match-state"), results = root.find(".match-results"), select = root.find(".existing-applicant");
    let sequence = 0, checked = "", matches = [], valid = false;
    function invalidate() { sequence++; checked = ""; valid = false; matches = []; select.empty().append($("<option>").val("").text("Check phone first")); results.empty(); state.text("Phone changed. Check possible matches again before saving."); }
    phone.on("input", invalidate);
    root.find(".check-applicants").on("click", async function () {
      const raw = phone.val(), seq = ++sequence; checked = ""; valid = false;
      $(this).prop("disabled", true); state.text("Checking permitted enquiries…");
      try {
        const data = await F.api.post(base(company) + "/applicants/matches", { phone: raw });
        if (seq !== sequence || !root[0].isConnected) return;
        checked = raw; valid = data.valid; matches = data.matches || [];
        const unique = [...new Map(matches.map(item => [item.applicant_id, item])).values()];
        select.empty().append($("<option>").val("").text("Choose an existing applicant"));
        unique.forEach(item => select.append($("<option>").val(item.applicant_id).text(item.applicant_name)));
        state.text(!valid ? data.message : `${matches.length} permitted matching enquiries. Default region: ${data.default_region}. ${data.more_permitted_results ? "More permitted results exist; ask an administrator to review." : "No match never proves a new person."}`);
        results.html(matches.length ? `<ul class="related-enquiries">${matches.map(item => `<li><a href="#/leads/${encodeURIComponent(item.lead_id)}">${esc(item.applicant_name)} · ${esc(item.course_name || "No course")} · ${esc(item.status)}</a></li>`).join("")}</ul>` : "");
      } catch (error) { if (seq === sequence) state.text(error.message + " Use Check phone to retry."); }
      finally { root.find(".check-applicants").prop("disabled", false); }
    });
    return {
      values() {
        if (!valid || checked !== phone.val()) throw new Error("Check a valid phone number for possible matches before saving.");
        const decision = root.find('[name="applicant_decision"]').val();
        const selected = matches.find(item => item.applicant_id === select.val());
        if (decision === "SameApplicant" && !selected) throw new Error("Choose an existing applicant from permitted matches.");
        if (decision === "New" && matches.length) throw new Error("Choose same applicant, different applicant sharing this number, or duplicate review.");
        return { applicant_decision: decision, contact_relationship: root.find('[name="contact_relationship"]').val(),
          applicant_id: decision === "SameApplicant" ? selected.applicant_id : null,
          applicant_version: decision === "SameApplicant" ? selected.applicant_version : null };
      }, reset: invalidate
    };
  }

  function detail(root, company, leadId, refresh) {
    let busy = false;
    root.html('<section class="applicant-match-box"><h4>Applicant & shared contact</h4><p class="applicant-state" role="status">Loading applicant…</p><button class="button button-secondary applicant-retry" type="button" hidden>Retry applicant</button><div class="applicant-body"></div></section>');
    const state = root.find(".applicant-state"), body = root.find(".applicant-body"), retry = root.find(".applicant-retry");
    async function load() {
      retry.prop("hidden", true); state.text("Loading applicant…"); body.empty();
      try {
        const data = await F.api.get(base(company) + `/leads/${encodeURIComponent(leadId)}/applicant`);
        if (!root[0].isConnected) return;
        if (data.setup_required) { state.text(data.message); return; }
        const a = data.applicant, c = data.contact;
        state.text(a.needs_review || !c.canonical ? "Needs identity/contact review — no automatic merge has been performed." : "Applicant identity is separate from this course enquiry.");
        body.html(`<dl class="form-grid"><div><dt class="form-label">Applicant</dt><dd>${esc(a.name)}</dd></div><div><dt class="form-label">Current contact</dt><dd>${esc(c.canonical || c.current_raw)} · ${esc(c.relationship)}</dd></div><div><dt class="form-label">Original input</dt><dd>${esc(c.raw)} (${esc(c.default_region)})</dd></div></dl>
          <h4>Related enquiries you can access</h4><ul class="related-enquiries">${data.related_enquiries.map(item => `<li><a href="#/leads/${encodeURIComponent(item.lead_id)}">${esc(item.enquiry_name)} · ${esc(item.course_name || "No course")} · ${esc(item.status)}</a></li>`).join("")}</ul>
          ${data.more_permitted_results ? "<p>Showing the first 100 permitted enquiries.</p>" : ""}
          ${data.can_edit_contact ? `<details><summary>Edit shared contact</summary><form class="login-form shared-contact-form"><p>This changes the contact for ${esc(c.affected_applicants)} linked applicant records and every enquiry using this contact. Historical raw inputs are retained.</p><label class="form-group"><span class="form-label">New phone</span><input class="field" name="phone" type="tel" maxlength="80" value="${esc(c.canonical || c.current_raw)}" required /></label><label class="form-group"><span class="form-label">Reason</span><input class="field" name="reason" maxlength="500" required /></label><label class="checkbox-row"><input name="confirm" type="checkbox" required /> I confirm this shared scope is correct.</label><button class="button button-primary" type="submit">Update shared contact</button></form></details><details><summary>Review applicant identity</summary><p>Keep siblings separate. Merge only after independently confirming these records belong to the same person.</p><form class="login-form identity-review-form"><label class="form-group"><span class="form-label">Review reason</span><input class="field" name="reason" maxlength="500" required /></label><button class="button button-secondary" type="submit">Reviewed — keep applicant separate</button></form>${data.can_merge ? '<button class="button button-secondary merge-load" type="button">Find permitted merge candidates</button><div class="merge-candidates"></div>' : ""}</details>` : ""}
          <p class="applicant-error" role="alert" hidden></p>`);
        async function write(action) {
          if (busy) return; busy = true;
          const controls = body.find("input, select, button"), error = body.find(".applicant-error");
          controls.prop("disabled", true); error.prop("hidden", true);
          try { await action(); if (root[0].isConnected) { F.toast("Applicant/contact decision saved."); refresh(); } }
          catch (failure) { if (root[0].isConnected) error.text(failure.message).prop("hidden", false); }
          finally { busy = false; controls.prop("disabled", false); }
        }
        body.find(".shared-contact-form").on("submit", function (event) {
          event.preventDefault(); if (!this.reportValidity()) return;
          const values = Object.fromEntries(new FormData(this).entries());
          write(() => F.api.patch(base(company) + `/contacts/${encodeURIComponent(c.contact_id)}`, { phone: values.phone, reason: values.reason, expected_version: c.version, confirm_shared_scope: values.confirm === "on" }));
        });
        body.find(".identity-review-form").on("submit", function (event) {
          event.preventDefault(); if (!this.reportValidity()) return;
          const reason = $(this).find('[name="reason"]').val();
          write(() => F.api.post(base(company) + `/applicants/${encodeURIComponent(a.applicant_id)}/review`, { expected_version: a.version, reason }));
        });
        body.find(".merge-load").on("click", async function () {
          const host = body.find(".merge-candidates"); $(this).prop("disabled", true); host.text("Loading possible candidates…");
          try {
            const result = await F.api.post(base(company) + "/applicants/matches", { phone: c.canonical || c.current_raw });
            if (!root[0].isConnected) return;
            const candidates = [...new Map((result.matches || []).filter(x => x.applicant_id !== a.applicant_id).map(x => [x.applicant_id, x])).values()];
            if (!candidates.length) { host.text("No other permitted applicants share this validated contact. Nothing has been merged."); return; }
            host.html(`<form class="login-form merge-form"><label class="form-group"><span class="form-label">Keep this target applicant</span><select class="field" name="target" required><option value="">Choose target</option>${candidates.map(x => `<option value="${esc(x.applicant_id)}">${esc(x.applicant_name)}</option>`).join("")}</select></label><label class="form-group"><span class="form-label">Evidence / reason</span><input class="field" name="reason" maxlength="500" required /></label><label class="checkbox-row"><input name="confirm" type="checkbox" required /> I verified these are the same person, not different students with a shared number. Existing enquiry IDs and history will be retained.</label><button class="button button-primary" type="submit">Confirm applicant merge</button></form>`);
            host.find("form").on("submit", function (event) {
              event.preventDefault(); if (!this.reportValidity()) return;
              const values = Object.fromEntries(new FormData(this).entries()), target = candidates.find(x => x.applicant_id === values.target);
              if (!target) return;
              write(() => F.api.post(base(company) + `/applicants/${encodeURIComponent(a.applicant_id)}/merge`, { target_applicant_id: target.applicant_id, target_version: target.applicant_version,
                expected_version: a.version, reason: values.reason, confirm_same_person: values.confirm === "on" }));
            });
          } catch (failure) { host.text(failure.message); }
          finally { body.find(".merge-load").prop("disabled", false); }
        });
      } catch (failure) { if (root[0].isConnected) { state.text(failure.message); retry.prop("hidden", false); } }
    }
    retry.on("click", load); load();
    return { canLeave: () => !busy };
  }

  function review(root, company) {
    if (!F.leadCreate.canAssign(company)) return;
    root.html('<details class="panel panel-body"><summary>Applicant/contact review queue</summary><p class="review-state" role="status">Open to load records needing review.</p><ul class="related-enquiries review-rows"></ul><button class="button button-secondary review-retry" type="button">Load / refresh review queue</button></details>');
    root.find("button").on("click", async function () {
      $(this).prop("disabled", true); root.find(".review-state").text("Loading…");
      try {
        const result = await F.api.get(base(company) + "/applicants/review");
        if (!root[0].isConnected) return;
        root.find(".review-state").text(`${result.rows.length} applicant(s) need review.${result.more_results ? " More records remain; review these and refresh." : ""}`);
        root.find(".review-rows").html(result.rows.map(row => `<li>${row.lead_id ? `<a href="#/leads/${encodeURIComponent(row.lead_id)}">${esc(row.name)}</a>` : `${esc(row.name)} — no active enquiry; administrator review required`}</li>`).join(""));
      } catch (failure) { root.find(".review-state").text(failure.message); }
      finally { root.find("button").prop("disabled", false); }
    });
  }
  F.applicants = { create, detail, review };
})(window);
