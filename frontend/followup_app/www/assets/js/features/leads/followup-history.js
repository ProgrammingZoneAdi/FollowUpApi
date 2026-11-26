(function (window) {
  "use strict";
  const F = window.FollowUp;
  function list(companyId, leadId, page = 1, pageSize = 20) {
    const query = new URLSearchParams({ page, page_size: pageSize });
    return F.api.get(`/api/companies/${encodeURIComponent(companyId)}/leads/${encodeURIComponent(leadId)}/follow-ups?${query}`);
  }
  function rowsMarkup(rows) {
    const e = F.escapeHtml;
    return rows.map(item => `<article class="panel panel-body">
      <h4>${e(item.follow_up_type)} · ${e(F.leadDetails.dateText(item.follow_up_date))}</h4>
      <p class="lead-detail-value">${e(item.remark)}</p>
      <p>Outcome: ${e(item.status_after_follow_up)}</p>
      <p>Next appointment recorded then: ${e(item.next_follow_up_date ? F.leadDetails.dateText(item.next_follow_up_date) : "Not scheduled")}</p>
      <p>Recorded by (user ID): ${e(item.created_by || "Not recorded")}</p>
    </article>`).join("");
  }
  function mount(root, company, leadId) {
    root.html(`<section><h3>Follow-up history</h3>
      <p>Newest interactions first. Dates use your device timezone. Historical next appointments may differ from the lead's current schedule.</p>
      <div class="toolbar"><label class="form-group"><span class="form-label">Per page</span><select class="field history-size"><option>10</option><option selected>20</option><option>50</option><option>100</option></select></label>
        <button class="button button-secondary history-refresh" type="button">Refresh history</button></div>
      <p class="history-state" role="status" aria-live="polite"></p><p class="history-error" role="alert" hidden></p>
      <button class="button button-secondary history-retry" type="button" hidden>Retry history</button>
      <div class="history-rows"></div><div class="toolbar">
        <button class="button button-secondary history-prev" type="button" disabled>Previous</button><span class="history-page" aria-live="polite"></span>
        <button class="button button-secondary history-next" type="button" disabled>Next</button></div></section>`);
    const rows = root.find(".history-rows"), message = root.find(".history-state"), error = root.find(".history-error");
    const retry = root.find(".history-retry"), prev = root.find(".history-prev"), next = root.find(".history-next");
    let page = 1, pageSize = 20, pages = 0, sequence = 0, loading = false;
    function load() {
      if (!root[0].isConnected) return;
      if (!F.storage.getToken()) { F.router.navigate("/login"); return; }
      if (F.storage.getCompany()?.company_id !== company.company_id) { F.router.navigate("/leads"); return; }
      const id = ++sequence;
      const current = () => id === sequence && root[0].isConnected;
      loading = true; root.attr("aria-busy", "true"); rows.empty(); message.text("Loading follow-up history…");
      error.text("").prop("hidden", true); retry.prop("hidden", true); prev.add(next).prop("disabled", true); root.find(".history-page").text("");
      list(company.company_id, leadId, page, pageSize).done(data => {
        if (!current()) return;
        if (!data || !Array.isArray(data.rows) || !Number.isInteger(data.total_count) || data.total_count < 0
          || data.rows.some(item => item.company_id !== company.company_id || item.lead_id !== leadId)) {
          message.text(""); error.text("Unexpected history response. Please retry.").prop("hidden", false); retry.prop("hidden", false); return;
        }
        pages = Math.ceil(data.total_count / pageSize);
        if (page > Math.max(1, pages)) { page = Math.max(1, pages); load(); return; }
        rows.html(rowsMarkup(data.rows));
        message.text(data.rows.length ? `${data.total_count} follow-up(s).` : "No follow-ups recorded for this lead yet.");
        root.find(".history-page").text(pages ? `Page ${page} of ${pages}` : "0 records");
        prev.prop("disabled", page <= 1); next.prop("disabled", page >= pages);
      }).fail(failure => {
        if (!current()) return;
        message.text(""); error.text(failure.message || "Unable to load history. The lead may no longer be accessible.").prop("hidden", false); retry.prop("hidden", false);
      }).always(() => { if (current()) { loading = false; root.removeAttr("aria-busy"); } });
    }
    root.find(".history-size").on("change", function () { pageSize = Number($(this).val()); page = 1; load(); });
    root.find(".history-refresh").on("click", () => { page = 1; load(); });
    retry.on("click", load);
    prev.on("click", () => { if (!loading && page > 1) { page--; load(); } });
    next.on("click", () => { if (!loading && page < pages) { page++; load(); } });
    load();
  }
  F.followUpHistory = { list, rowsMarkup, mount };
})(window);
