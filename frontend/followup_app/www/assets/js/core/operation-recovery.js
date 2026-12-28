(function (window) {
  "use strict";
  const F = window.FollowUp;
  function base(tenant) { return "/api/companies/" + tenant + "/operations/recovery"; }
  function active(tenant) { return F.storage.getCompany()?.company_id === tenant; }
  async function current(tenant, kind, scope) { return (await F.api.get(base(tenant) + "/" + kind + "/" + scope)).operation; }
  async function send(tenant, kind, scope, payload) {
    const row = await F.api.post(base(tenant) + "/" + kind + "/" + scope, payload);
    if (!active(tenant)) throw new Error("Institute changed. Reconcile this operation when you return.");
    const resolved = await F.api.post(base(tenant) + "/" + row.id + "/resolve", {});
    if (resolved.state !== "Confirmed") throw new Error(resolved.result || "Operation requires reconciliation.");
    return resolved;
  }
  async function mount(root, tenant, kind, scope, onReady) {
    root.html(kind==="manual" ? '<p role="status">Checking the earlier payment…</p>' : '<p role="status">Checking the earlier message…</p>');
    try {
      const row = await current(tenant, kind, scope);
      if (!root[0].isConnected || !active(tenant)) return;
      if (!row) { root.empty(); onReady(); return; }
      root.html('<section class="notice"><h3>Earlier submission</h3><p>Do not enter it again. Reconcile the original request, then acknowledge its result before starting a new one.</p><p class="operation-summary"></p><details><summary>Exact submission details</summary><pre class="operation-payload"></pre><pre class="operation-evidence"></pre></details><p class="operation-result" role="status"></p><button class="button button-primary operation-resolve">Reconcile original request</button><button class="button button-secondary operation-ack">Acknowledge result; start a new operation</button><p class="operation-error" role="alert"></p></section>');
      // Server-stored exact payload; no sensitive operation data is cached in browser storage.
      root.find(".operation-payload").text(JSON.stringify(JSON.parse(row.payload), null, 2));
      const submitted=JSON.parse(row.payload);
      const amount=Number(submitted.amountPaise);
      root.find(".operation-summary").text(kind==="manual" && Number.isSafeInteger(amount)
        ? [submitted.kind, new Intl.NumberFormat("en-IN",{style:"currency",currency:"INR"}).format(amount/100),submitted.method,submitted.reference].filter(Boolean).join(" · ")
        : submitted.template || submitted.body || "Review the original submission.");
      root.find(".operation-evidence").text(row.result || "");
      root.find(".operation-result").text(row.state==="Confirmed" ? (kind==="manual" ? "Recorded in the ledger." : "Queue entry confirmed. Delivery is separate.") : row.state==="Pending" ? "Outcome unknown. Reconcile before starting another request." : row.result || row.state);
      root.find(".operation-resolve").prop("disabled", row.state !== "Pending").on("click", async function () {
        this.disabled = true;
        try { await F.api.post(base(tenant) + "/" + row.id + "/resolve", {}); await mount(root, tenant, kind, scope, onReady); }
        catch (err) { root.find(".operation-error").text(err.message); this.disabled = false; }
      });
      root.find(".operation-ack").prop("disabled", row.state === "Pending").on("click", async function () {
        this.disabled = true;
        try { await F.api.post(base(tenant) + "/" + row.id + "/acknowledge", {}); await mount(root, tenant, kind, scope, onReady); }
        catch (err) { root.find(".operation-error").text(err.message); this.disabled = false; }
      });
    } catch (err) {
      if (!root[0].isConnected || !active(tenant)) return;
      root.html('<p role="alert"></p><button class="button button-secondary">Retry operation lookup</button>'); root.find("p").text(err.message);
      root.find("button").on("click", () => mount(root, tenant, kind, scope, onReady));
    }
  }
  F.operations = { current, send, mount };
})(window);
