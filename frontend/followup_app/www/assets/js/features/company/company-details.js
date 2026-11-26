(function (window) {
  "use strict";
  const F = window.FollowUp;

  function get(companyId) {
    return F.api.get(`/api/companies/${encodeURIComponent(companyId)}`);
  }

  function valid(data, companyId) {
    const date = value => typeof value === "string" && !Number.isNaN(Date.parse(value));
    return !!data && data.company_id === companyId
      && ["company_name", "owner_name", "mobile", "email", "status"].every(key => typeof data[key] === "string")
      && date(data.created_on) && (data.updated_on === null || date(data.updated_on));
  }

  function markup(data) {
    const fields = [["Company name", data.company_name], ["Owner name", data.owner_name],
      ["Company mobile", data.mobile], ["Company email", data.email], ["Status", data.status],
      ["Company ID", data.company_id], ["Created on", F.leadDetails.dateText(data.created_on)],
      ["Last updated", data.updated_on ? F.leadDetails.dateText(data.updated_on) : "Not updated yet"]];
    return `<dl>${fields.map(([label, value]) => `<dt>${label}</dt><dd class="lead-detail-value">${F.escapeHtml(value || "Not provided")}</dd>`).join("")}</dl>
      <p>Dates use your device timezone. Company contact details may differ from your account profile. Only Owner or Admin can edit these details.</p>`;
  }

  function mount(root) {
    root.html(`<section class="panel"><header class="panel-header"><h3>Company details</h3><button class="button button-secondary company-refresh" type="button">Refresh company</button></header>
      <div class="panel-body"><p class="company-state" role="status" aria-live="polite"></p><p class="company-error" role="alert" hidden></p>
      <button class="button button-secondary company-retry" type="button" hidden>Retry company</button><div class="company-content"></div></div></section>`);
    const content = root.find(".company-content"), message = root.find(".company-state"), error = root.find(".company-error"), retry = root.find(".company-retry");
    let sequence = 0, editor = null;
    function load() {
      if (!root[0].isConnected) return;
      if (editor && !editor.canLeave()) return;
      editor = null;
      const id = ++sequence;
      content.empty(); error.text("").prop("hidden", true); retry.prop("hidden", true);
      root.removeAttr("aria-busy");
      const token = F.storage.getToken(), company = F.storage.getCompany();
      if (!token) { F.router.navigate("/login"); return; }
      if (!company) { message.text("No active company is available. Contact your administrator."); return; }
      const current = () => id === sequence && root[0].isConnected && F.storage.getToken() === token
        && F.storage.getCompany()?.company_id === company.company_id;
      root.attr("aria-busy", "true"); message.text("Loading company details…");
      get(company.company_id).done(data => {
        if (!current()) return;
        if (!valid(data, company.company_id)) {
          message.text(""); error.text("Unexpected company response. Please retry.").prop("hidden", false); retry.prop("hidden", false); return;
        }
        content.html(markup(data) + '<div class="company-editor-host"></div>'); message.text("Current workspace company details loaded from the API.");
        editor = F.companyEditor.mount(content.find(".company-editor-host"), company, data, () => { editor = null; load(); });
      }).fail(failure => {
        if (!current()) return;
        message.text(""); error.text(failure.message || "Unable to load company details.").prop("hidden", false); retry.prop("hidden", false);
      }).always(() => { if (current()) root.removeAttr("aria-busy"); });
    }
    root.find(".company-refresh").on("click", load); retry.on("click", load);
    load();
  }

  F.companyDetails = { get, valid, markup, mount };
})(window);
