(function (window) {
  "use strict";
  const F = window.FollowUp;

  function get() {
    return F.api.get("/api/auth/me");
  }

  function valid(data, userId) {
    return !!data?.user && data.user.user_id === userId
      && ["name", "email", "mobile"].every(key => typeof data.user[key] === "string")
      && Array.isArray(data.companies) && data.companies.every(company => company
        && typeof company.company_id === "string" && company.company_id
        && typeof company.company_name === "string" && typeof company.role === "string"
        && typeof company.is_primary_owner === "boolean");
  }

  function markup(data, activeCompanyId) {
    const e = F.escapeHtml;
    const fields = [["Name", data.user.name], ["Email", data.user.email], ["Mobile", data.user.mobile]];
    const companies = data.companies.map(company => `<tr><td>${e(company.company_name)}${company.company_id === activeCompanyId ? " (Current workspace)" : ""}</td>
      <td>${e(company.role)}</td><td>${company.is_primary_owner ? "Yes" : "No"}</td></tr>`).join("");
    return `<section class="panel"><header class="panel-header"><h3>My profile</h3></header><div class="panel-body"><dl>
      ${fields.map(([label, value]) => `<dt>${label}</dt><dd class="lead-detail-value">${e(value || "Not provided")}</dd>`).join("")}</dl></div></section>
      <section class="panel"><header class="panel-header"><h3>Active company memberships</h3></header>
        ${companies ? `<div class="table-wrap"><table class="data-table"><caption>Your current memberships and roles</caption><thead><tr><th scope="col">Company</th><th scope="col">Role</th><th scope="col">Primary owner</th></tr></thead><tbody>${companies}</tbody></table></div>` : '<div class="panel-body">No active company membership. Contact your administrator.</div>'}
      </section><p>You can edit your name. Email and mobile are read-only. Use the form below to change your password.</p>
      ${activeCompanyId && !data.companies.some(company => company.company_id === activeCompanyId) ? '<p role="alert">Your current workspace is no longer in your active memberships. Log out and sign in again to refresh your workspace access.</p>' : ""}`;
  }

  function render() {
    F.shell.render({ title: "Settings", subtitle: "General & institute access", content: `<nav class="settings-links" aria-label="Settings areas"><a href="#/team">Team & access</a><a href="#/notifications">Notification preferences</a>${String(F.storage.getCompany()?.role).toLowerCase()==="owner"?`<a href="#/whatsapp?settings=1">Integrations · WhatsApp</a>`:""}</nav><section id="current-user-profile">
      <div class="toolbar"><h2>Account profile</h2><button class="button button-secondary profile-refresh" type="button">Refresh profile</button></div>
      <p class="profile-state" role="status" aria-live="polite"></p><p class="profile-error" role="alert" hidden></p>
      <button class="button button-secondary profile-retry" type="button" hidden>Retry profile</button><div class="profile-content"></div></section><div id="company-details-host"></div><div id="change-password-host"></div>` });
    mount($("#current-user-profile"));
    F.companyDetails.mount($("#company-details-host"));
    F.changePassword.mount($("#change-password-host"));
  }

  function mount(root) {
    const content = root.find(".profile-content"), message = root.find(".profile-state"), error = root.find(".profile-error"), retry = root.find(".profile-retry");
    let sequence = 0, editor = null;
    function load() {
      if (!root[0].isConnected) return;
      if (editor && !editor.canLeave()) return;
      editor = null;
      const session = F.storage.getSession();
      if (!session) { F.router.navigate("/login"); return; }
      const id = ++sequence;
      const current = () => id === sequence && root[0].isConnected && F.storage.getToken() === session.access_token;
      content.empty(); root.attr("aria-busy", "true"); message.text("Loading profile…");
      error.text("").prop("hidden", true); retry.prop("hidden", true);
      get().done(data => {
        if (!current()) return;
        if (!valid(data, session.user.user_id)) {
          message.text(""); error.text("Unexpected profile response. Please retry.").prop("hidden", false); retry.prop("hidden", false); return;
        }
        content.html(markup(data, session.active_company_id) + '<div class="profile-editor-host"></div>'); message.text("Profile up to date.");
        editor = F.profileEditor.mount(content.find(".profile-editor-host"), data.user, () => { editor = null; load(); });
      }).fail(failure => {
        if (!current()) return;
        message.text(""); error.text(failure.message || "Unable to load your profile.").prop("hidden", false); retry.prop("hidden", false);
      }).always(() => { if (current()) root.removeAttr("aria-busy"); });
    }
    root.find(".profile-refresh").on("click", load); retry.on("click", load);
    load();
  }

  F.profileView = { get, valid, markup, render, mount };
})(window);
