(function (window) {
  "use strict";
  const FollowUp = window.FollowUp;
  const escape = FollowUp.escapeHtml;

  function rowsMarkup(rows, company, currentUserId) {
    return rows.map((user, index) => {
      const joined = new Date(user.joined_on);
      const deactivateControl = FollowUp.team.canDeactivate(company, user, currentUserId)
        ? `<button class="button button-secondary team-deactivate" data-index="${index}" type="button">Deactivate</button>`
        : "—";
      const roleControl = FollowUp.team.canChangeRole(company, user, currentUserId)
        ? `<select class="field team-role" aria-label="New role for member ${index + 1}">${["Admin", "Counsellor", "Staff"].map((role) => `<option${role.toLowerCase() === String(user.role).toLowerCase() ? " selected" : ""}>${role}</option>`).join("")}</select>
          <button class="button button-secondary team-save-role" data-index="${index}" type="button">Save role</button>`
        : "—";
      return `<tr><td data-label="Name"><span class="directory-entry">${FollowUp.ui.avatar(user.name)}${escape(user.name)}</span>${user.is_primary_owner ? "<small class=\"owner-note\">Primary owner</small>" : ""}</td>
        <td data-label="Email">${escape(user.email)}</td><td data-label="Mobile">${escape(user.mobile)}</td><td data-label="Role">${escape(user.role)}</td>
        <td data-label="Status">${FollowUp.ui.badge(user.status)}</td><td data-label="Joined">${Number.isNaN(joined.getTime()) ? "—" : escape(FollowUp.dates.day(joined))}</td><td data-label="Change role">${roleControl}</td><td data-label="Membership">${deactivateControl}</td></tr>`;
    }).join("");
  }

  function mount(root, company) {
    root.html(`<section class="panel">
      <div class="panel-header"><h3>Team members</h3></div>
      <div class="panel-body">
        <form class="admin-search toolbar" id="team-filters">
          <label class="form-group"><span class="form-label">Search name, email or mobile</span>
            <input class="field" name="search" maxlength="100" type="search" /></label>
          <label class="form-group"><span class="form-label">Role</span>
            <select class="field" name="role"><option>All</option><option>Owner</option><option>Admin</option><option>Counsellor</option><option>Staff</option></select></label>
          <label class="form-group"><span class="form-label">Status</span>
            <select class="field" name="status"><option>Active</option><option>Inactive</option><option>All</option></select></label>
          <label class="form-group"><span class="form-label">Per page</span>
            <select class="field" name="page_size"><option>10</option><option selected>20</option><option>50</option><option>100</option></select></label>
          <button class="button button-primary" type="submit">Apply filters</button>
        </form>
        <p class="team-list-message" role="status" aria-live="polite"></p>
        <p class="team-list-error" role="alert" hidden></p>
        <p class="team-role-result" role="status" aria-live="polite" hidden></p>
        <button class="button button-secondary team-retry" type="button" hidden>Retry</button>
        <div class="table-wrap" hidden><table class="data-table admin-table"><caption class="sr-only">Team members</caption>
          <thead><tr><th scope="col">Name</th><th scope="col">Email</th><th scope="col">Mobile</th><th scope="col">Role</th><th scope="col">Status</th><th scope="col">Joined</th><th scope="col">Change role</th><th scope="col">Membership</th></tr></thead><tbody></tbody></table></div>
        <div class="toolbar"><button class="button button-secondary team-prev" type="button" disabled>Previous</button>
          <span class="team-page" aria-live="polite"></span>
          <button class="button button-secondary team-next" type="button" disabled>Next</button></div>
      </div></section>`);

    const filters = root.find("#team-filters");
    const message = root.find(".team-list-message");
    const error = root.find(".team-list-error");
    const retry = root.find(".team-retry");
    const previous = root.find(".team-prev");
    const next = root.find(".team-next");
    const table = root.find(".table-wrap");
    let state = { page: 1, page_size: 20, search: "", role: "All", status: "Active" };
    let sequence = 0;
    let totalPages = 0;
    let loading = false;
    let savingRole = false;
    let visibleRows = [];

    function load() {
      if (!root[0].isConnected || savingRole) return;
      const requestId = ++sequence;
      if (!FollowUp.storage.getToken()) {
        FollowUp.router.navigate("/login");
        return;
      }
      if (FollowUp.storage.getCompany()?.company_id !== company.company_id) {
        FollowUp.router.navigate("/team");
        return;
      }
      loading = true;
      root.attr("aria-busy", "true");
      message.text("Loading members…");
      error.prop("hidden", true).text("");
      retry.prop("hidden", true);
      table.prop("hidden", true);
      root.find("tbody").empty();
      root.find(".team-page").text("");
      previous.add(next).prop("disabled", true);
      const current = () => requestId === sequence && root[0].isConnected;
      FollowUp.team.list(company.company_id, { ...state })
        .done((data) => {
          if (!current()) return;
          if (!data || !Array.isArray(data.rows) || !Number.isInteger(data.total_count) || data.total_count < 0) {
            message.text("");
            error.text("Unexpected member-list response. Please retry.").prop("hidden", false);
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
          root.find("tbody").html(rowsMarkup(data.rows, FollowUp.storage.getCompany(), FollowUp.storage.getUser().user_id));
          table.prop("hidden", data.rows.length === 0);
          message.text(data.rows.length ? `${data.total_count} member(s) found.` : "No members match these filters.");
          root.find(".team-page").text(totalPages ? `Page ${state.page} of ${totalPages}` : "0 results");
          previous.prop("disabled", state.page <= 1);
          next.prop("disabled", state.page >= totalPages);
        })
        .fail((failure) => {
          if (!current()) return;
          message.text("");
          error.text(failure.message || "Unable to load members.").prop("hidden", false);
          retry.prop("hidden", false);
        })
        .always(() => {
          if (!current()) return;
          loading = false;
          root.removeAttr("aria-busy");
        });
    }

    filters.on("submit", function (event) {
      event.preventDefault();
      if (savingRole) return;
      if (!this.reportValidity()) return;
      state = {
        page: 1,
        page_size: Number(filters.find('[name="page_size"]').val()),
        search: filters.find('[name="search"]').val().trim(),
        role: filters.find('[name="role"]').val(),
        status: filters.find('[name="status"]').val()
      };
      load();
    });
    root.on("click", ".team-save-role, .team-deactivate", function () {
      if (loading || savingRole) return;
      const button = $(this);
      const deactivating = button.hasClass("team-deactivate");
      const user = visibleRows[Number(button.attr("data-index"))];
      const activeCompany = FollowUp.storage.getCompany();
      const notice = root.find(".team-role-result");
      if (!FollowUp.storage.getToken()) {
        FollowUp.router.navigate("/login");
        return;
      }
      if (activeCompany?.company_id !== company.company_id
        || !(deactivating ? FollowUp.team.canDeactivate(activeCompany, user, FollowUp.storage.getUser().user_id)
          : FollowUp.team.canChangeRole(activeCompany, user, FollowUp.storage.getUser().user_id))) {
        error.text("This member cannot be changed with your current session. Reload the page.").prop("hidden", false);
        return;
      }
      const role = button.closest("tr").find(".team-role").val();
      if (deactivating && FollowUp.instituteSetup) { FollowUp.instituteSetup.handover(user); return; }
      if (!deactivating && !["Admin", "Counsellor", "Staff"].includes(role)) return;
      if (!deactivating && role.toLowerCase() === String(user.role).toLowerCase()) {
        notice.text("This member already has the selected role.").prop("hidden", false);
        return;
      }
      const confirmation = deactivating
        ? `Deactivate ${user.name} in ${company.company_name}? They will lose access to this institute. Their account and other institute memberships will not be deleted. Any active assigned leads must be reassigned first.`
        : `Change ${user.name}'s role from ${user.role} to ${role}?`;
      if (!window.confirm(confirmation)) return;
      savingRole = true;
      let saved = false;
      const previousDisabled = previous.prop("disabled");
      const nextDisabled = next.prop("disabled");
      root.find("button, select, input").prop("disabled", true);
      button.text(deactivating ? "Deactivating…" : "Saving…");
      error.text("").prop("hidden", true);
      notice.text("").prop("hidden", true);
      const request = deactivating
        ? FollowUp.team.deactivate(company.company_id, user.user_id)
        : FollowUp.team.updateRole(company.company_id, user.user_id, role);
      request
        .done((updated) => {
          saved = true;
          if (!root[0].isConnected) return;
          notice.text(deactivating
            ? `${updated.name}'s company membership is now ${updated.status}. Use the Inactive or All filter to view it.`
            : `${updated.name}'s role updated to ${updated.role}.`).prop("hidden", false);
        })
        .fail((failure) => {
          if (!root[0].isConnected) return;
          error.text(failure.message || "Unable to update company member.").prop("hidden", false);
        })
        .always(() => {
          savingRole = false;
          if (!root[0].isConnected) return;
          root.find("button, select, input").prop("disabled", false);
          previous.prop("disabled", previousDisabled);
          next.prop("disabled", nextDisabled);
          button.text(deactivating ? "Deactivate" : "Save role");
          if (saved) load();
        });
    });
    previous.on("click", () => { if (!loading && !savingRole && state.page > 1) { state.page--; load(); } });
    next.on("click", () => { if (!loading && !savingRole && state.page < totalPages) { state.page++; load(); } });
    retry.on("click", load);
    load();
    return () => { state.page = 1; load(); };
  }

  FollowUp.teamList = { mount, rowsMarkup };
})(window);
