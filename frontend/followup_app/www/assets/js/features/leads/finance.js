(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const money = value => new Intl.NumberFormat("en-IN", { style: "currency", currency: "INR" }).format(value / 100);
  const field = (label, name, value = "", type = "text", extra = "") => `<label class="form-group"><span class="form-label">${e(label)}</span><input class="field" name="${name}" value="${e(value)}" type="${type}" ${extra} /></label>`;
  function amount(value) {
    if (!/^\d{1,9}(\.\d{1,2})?$/.test(value)) throw new Error("Enter INR with no more than two decimal places.");
    const [rupees, paise = ""] = value.split("."); return Number(rupees) * 100 + Number(paise.padEnd(2, "0"));
  }
  function modal(title, body, save, after) {
    const opener = document.activeElement, key = crypto.randomUUID(); let busy = false, payload;
    const d = $(`<dialog class="dialog outcome-drawer" aria-labelledby="fee-dialog-title"><header class="dialog-header"><h2 id="fee-dialog-title">${e(title)}</h2><button class="icon-button fee-close" aria-label="Close">${F.ui.icon("close")}</button></header><div class="dialog-body"><form class="login-form">${body}<p class="fee-error" role="alert" tabindex="-1"></p>${save ? '<button class="button button-primary" type="submit">Save</button>' : ""}</form></div></dialog>`).appendTo("body");
    d.find(".fee-close").on("click", () => { if (!busy) d[0].close(); });
    d.on("cancel", ev => { if (busy) ev.preventDefault(); });
    d.on("close", () => { d.remove(); if (opener?.isConnected) opener.focus(); });
    d.find("form").on("submit", async function (ev) {
      ev.preventDefault(); if (!save || busy || !payload && !this.reportValidity()) return;
      busy = true; d.find("button[type=submit]").prop("disabled", true);
      try { payload ||= Object.fromEntries(new FormData(this)); await save(payload, key); d[0].close(); after(); }
      catch (err) { if (err.status === undefined || [400,403,404].includes(err.status)) payload = null; d.find(".fee-error").text(err.message + " Refresh/review if data changed. An interrupted request must be retried with the same details.")[0].focus(); }
      finally { busy = false; d.find("button[type=submit]").prop("disabled", false); }
    });
    // Preserve the request key but allow corrected form values after explicit client edits.
    d.find("input,select").on("input change", () => { if (!busy) payload = null; });
    d[0].showModal();
  }
  function detail(root, company, leadId) {
    root.addClass("finance-host");
    const tenant = company.company_id, base = "/api/companies/" + tenant + "/finance", path = base + "/enquiries/" + leadId;
    let sequence = 0;
    async function load() {
      const seq = ++sequence; root.html('<p role="status">Loading admission fees…</p>');
      try {
        const d = await F.api.get(path); if (seq !== sequence || !root[0].isConnected || F.storage.getCompany().company_id !== tenant) return;
        root.html(`<h3>Admission fees</h3><p>${e(d.setup)}</p><p>Admission: <strong>${e(d.admission?.state || "Not recorded")}</strong>. Payment never confirms admission automatically.</p>${d.account ? `<div class="workspace-counters">${[["Agreed fee",d.totals.agreed],["Current charges",d.totals.charges],["Deposit received",d.totals.depositReceived],["Net collections",d.totals.net],["Outstanding",d.totals.outstanding],["Credit balance",d.totals.credit]].map(([label,value])=>`<div class="panel panel-body"><span>${label}</span><strong>${money(value)}</strong></div>`).join("")}</div><p>Due: ${e(d.account.dueAt ? new Date(d.account.dueAt).toLocaleString() : "Not scheduled")} · ${e(d.allocation)}</p><p class="notice">Sandbox only: ${money(d.testTotals.net)} simulated net payments. Excluded from real collections and balance.</p>` : '<p>No fee ledger yet. Create a pending admission under Demos & admission, then save its fee plan here.</p>'}<div class="transfer-actions">${d.collect && d.admission ? '<button class="button button-secondary fee-plan">Fee plan</button>' : ""}${d.collect && d.account ? '<button class="button button-primary fee-collect">Record cash / bank</button><button class="button button-secondary fee-link">Create TEST payment link</button><button class="button button-secondary fee-remind">Internal fee reminder</button>' : ""}${d.adjust && d.account ? '<button class="button button-secondary fee-adjust">Adjustment / manual refund</button>' : ""}<button class="button button-secondary fee-refresh">Refresh</button></div><h3>Payment links</h3><div>${d.links.length ? d.links.map(l=>`<article class="workspace-card"><p>${money(l.amountPaise)} · ${e(l.state)} · TEST MODE</p><p>${e(l.result)}</p>${l.url ? `<a class="button button-secondary" target="_blank" rel="noopener noreferrer" href="${e(l.url)}">Open test payment link</a>` : ""}</article>`).join("") : '<p>No payment links. A screenshot or browser redirect is not proof of payment.</p>'}</div><h3>Receipts & corrections</h3>${d.entries.length ? d.entries.map(r=>`<article class="workspace-card"><h4>${e(r.kind)} · ${money(r.amountPaise)}</h4><p>${e(r.evidence)} · ${e(r.method)} · ${e(new Date(r.occurredAt).toLocaleString())}</p><p>${e(r.reason)}</p><button class="button button-secondary" data-fee-receipt="${r.id}">View receipt / entry</button></article>`).join("") : '<p>No money recorded. Pending and authorized payments are not collections.</p>'}<div class="fee-health"></div>`);
        root.find(".fee-refresh").on("click", load);
        if(String(company.role).toLowerCase()==="owner") {
          const links=d.links.filter(x=>["Unknown","Ready","PartiallyPaid","Paid"].includes(x.state));
          root.find(".fee-refresh").after(links.map(x=>`<button class="button button-secondary" data-link-reconcile="${x.id}">Reconcile ${e(x.state.toLowerCase())} link</button>`).join(""));
          root.find("[data-link-reconcile]").on("click",async function(){this.disabled=true;try{await F.api.post(base+"/links/"+this.dataset.linkReconcile+"/reconcile",{});load();}catch(err){F.toast(err.message,"error");this.disabled=false;}});
        }
        root.find("[data-fee-receipt]").each(function(){const r=d.entries.find(x=>x.id===this.dataset.feeReceipt);$(this).before('<p>Recorded by: '+e(r.createdBy ? d.actors?.[r.createdBy] || "Former user" : "Verified provider reconciliation")+'</p>');});
        root.find(".fee-plan").on("click", () => modal("Fee plan", field("Deposit target (INR)","deposit",((d.account?.depositPaise || 0)/100).toFixed(2),"text",'required inputmode="decimal"') + field("Due date/time (your device timezone)","due","","datetime-local") + '<p>Saving snapshots the agreed admission fee. Charges and credits preserve that original commitment.</p>', v => F.api.post(path+"/plan",{version:d.account?.version || 0,depositPaise:amount(v.deposit),dueAt:v.due?new Date(v.due).toISOString():d.account?.dueAt || null}),load));
        function manual(adjust) {
          const choices=adjust ? ["Refund","Charge","Credit"] : ["Receipt"];
          modal(adjust ? "Audited correction" : "Record manual collection", '<label class="form-group"><span class="form-label">Entry type</span><select class="field" name="kind">'+choices.map(x=>`<option>${x}</option>`).join("")+'</select></label>'+field("Amount (INR)","amount","","text",'required inputmode="decimal"')+'<label class="form-group"><span class="form-label">Method</span><select class="field" name="method"><option>Cash</option><option>Bank</option></select></label>'+field("Reference / receipt number","reference","","text",'required maxlength="120"')+field("Reason / evidence description","reason","","text",'required maxlength="500"')+field("Received / correction time (device timezone)","at","","datetime-local","required")+(adjust?'<label class="form-group"><span class="form-label">Original manual receipt (refund only)</span><select class="field" name="receipt"><option value="">Not applicable</option>'+d.entries.filter(x=>x.kind==="Receipt"&&x.evidence==="Manual").map(x=>`<option value="${x.id}">${e(x.reference)} · ${money(x.amountPaise)}</option>`).join("")+'</select></label>':"")+ '<p>Manual evidence is not provider verification. Corrections add entries; nothing is overwritten.</p>', (v,key)=>F.api.post(path+"/manual",{requestKey:key,version:d.account.version,kind:v.kind,amountPaise:amount(v.amount),receiptId:v.kind==="Refund"?v.receipt || null:null,method:v.method,reference:v.reference,reason:v.reason,occurredAt:new Date(v.at).toISOString()}),load);
        }
        root.find(".fee-collect").on("click",()=>manual(false));root.find(".fee-adjust").on("click",()=>manual(true));
        root.find(".fee-link").prop("disabled",!d.ready).on("click",()=>modal("Create Razorpay TEST link",field("Link amount (INR)","amount",(d.testTotals.outstanding/100).toFixed(2),"text",'required inputmode="decimal"')+'<p>Partial payments enabled. No student SMS/email is sent automatically. This is a test link, not a live collection.</p>',(v,key)=>F.api.post(path+"/links",{requestKey:key,version:d.account.version,amountPaise:amount(v.amount)}),load));
        root.find(".fee-remind").on("click",()=>modal("Internal fee reminder",'<p>Notify your signed-in finance user at the fee due time/working hours. This does not send a message to the student.</p>',()=>F.api.post(path+"/reminder",{version:d.account.version,depositPaise:0,dueAt:null}),load));
        root.find("[data-fee-receipt]").on("click",function(){const r=d.entries.find(x=>x.id===this.dataset.feeReceipt);modal("Receipt / ledger entry",`<p><strong>${e(d.student)}</strong></p><dl><dt>Type</dt><dd>${e(r.kind)}</dd><dt>Amount</dt><dd>${money(r.amountPaise)}</dd><dt>Evidence</dt><dd>${e(r.evidence)} / ${e(r.method)}</dd><dt>Reference</dt><dd>${e(r.reference)}</dd><dt>Date</dt><dd>${e(new Date(r.occurredAt).toLocaleString())}</dd><dt>Reason</dt><dd>${e(r.reason)}</dd></dl><p>Allocated to this admission only, deposit first. This view is not a tax invoice. Test entries are not real money.</p>`,null,load);});
        if(String(company.role).toLowerCase()==="owner") {
          try { const health=await F.api.get(base+"/health");if(!root[0].isConnected)return;root.find(".fee-health").html(`<h3>Payment connection health</h3><p>${e(health.setup)}</p><p>Webhook path: ${e(health.webhook)}</p>${health.events.filter(x=>["Review","Rejected"].includes(x.state)).map(x=>`<p>${e(x.state)} · ${e(x.result)} <button class="button button-secondary" data-fee-retry="${x.id}">Retry reconciliation</button></p>`).join("")}`);root.find("[data-fee-retry]").on("click",async function(){this.disabled=true;try{await F.api.post(base+"/events/"+this.dataset.feeRetry+"/retry",{});load();}catch(err){F.toast(err.message,"error");this.disabled=false;}}); } catch(err){root.find(".fee-health").text(err.message);}
        }
      } catch(err) { if(!root[0].isConnected)return;root.html(`<p role="alert">${e(err.message)}</p><button class="button button-secondary fee-retry">Retry</button>`);root.find(".fee-retry").on("click",load); }
    }
    load();
  }
  function workspace() {
    const company = F.storage.getCompany(); if (!company) return;
    const tenant = company.company_id;
    const key = tenant + ":" + F.storage.getUser().user_id + ":payments";
    const saved = F.ui.readContext(key);
    const state = { search: String(saved.search || "").slice(0,120), state: ["all","outstanding","settled"].includes(saved.state) ? saved.state : "outstanding", page: Number.isInteger(saved.page) && saved.page > 0 ? saved.page : 1 };
    F.shell.render({ title: "Payments", subtitle: "Admission commitments, collections and balances", content: `<section class="panel panel-body"><form id="payment-filters" class="form-grid">${field("Student name","search",state.search,"search",'maxlength="120"')}<label class="form-group"><span class="form-label">Balance</span><select class="field" name="state"><option value="outstanding">Outstanding</option><option value="settled">Settled / credit</option><option value="all">All</option></select></label><button class="button button-primary" type="submit">Apply filters</button></form><p>Manual receipts remain manual evidence. Sandbox payments are excluded; payment does not automatically confirm admission.</p><div id="payment-results" aria-live="polite"></div><div id="payment-detail" hidden></div></section>` });
    const form = $("#payment-filters"), results = $("#payment-results");
    form.find('[name="state"]').val(state.state);
    let sequence = 0;
    async function load() {
      const current = ++sequence; F.ui.saveContext(key, state);
      results.html('<p role="status">Loading payment accounts…</p>' + F.ui.skeleton());
      try {
        const data = await F.api.get("/api/companies/" + tenant + "/finance/workspace?" + new URLSearchParams(state));
        if (current !== sequence || !results[0].isConnected || F.storage.getCompany()?.company_id !== tenant) return;
        results.html(`<p>${e(data.scope)} · ${data.total} account(s). Page ${data.page} of ${data.pages}.</p><p class="text-muted">${e(data.definition)}</p>${data.items.length ? data.items.map(row=>`<article class="workspace-card"><h2>${e(row.student)}</h2><dl class="form-grid">${[["Agreed fee",row.agreed],["Deposit received",row.depositReceived],["Net collections",row.net],["Outstanding",row.outstanding],["Credit",row.credit]].map(([label,value])=>`<div><dt>${label}</dt><dd>${money(value)}</dd></div>`).join("")}</dl><p>Due: ${e(row.dueAt ? new Date(row.dueAt).toLocaleString("en-IN",{timeZone:F.instituteTimeZone || "Asia/Kolkata",timeZoneName:"short"}) : "Not scheduled")}</p><button class="button button-primary" data-payment-open="${row.leadId}">View fees and receipts</button> <a class="button button-secondary" href="#/leads/${row.leadId}">Open enquiry</a></article>`).join("") : F.ui.empty("No matching payment accounts", "Change the filters, or create a pending admission and fee plan from an enquiry.")}<div class="transfer-actions"><button class="button button-secondary" id="payment-prev" ${data.page <= 1 ? "disabled" : ""}>Previous</button><button class="button button-secondary" id="payment-next" ${data.page >= data.pages ? "disabled" : ""}>Next</button></div>`);
        results.find("#payment-prev").on("click",()=>{state.page--;load();});
        results.find("#payment-next").on("click",()=>{state.page++;load();});
        results.find("[data-payment-open]").on("click",function(){
          const panel=$("#payment-detail").prop("hidden",false);
          panel.html('<button class="button button-secondary" id="payment-back">Back to payment accounts</button><div id="payment-ledger"></div>');
          results.prop("hidden",true); form.prop("hidden",true);
          detail($("#payment-ledger"),company,this.dataset.paymentOpen);
          panel.find("#payment-back").on("click",()=>{panel.empty().prop("hidden",true);results.prop("hidden",false);form.prop("hidden",false);load();form.find("input")[0].focus();});
          panel.find("#payment-back")[0].focus();
        });
      } catch(err) {
        if(current !== sequence || !results[0].isConnected)return;
        results.html(`<p role="alert">${e(err.message)}</p><button class="button button-secondary" id="payment-retry">Retry</button>`);
        results.find("#payment-retry").on("click",load);
      }
    }
    form.on("submit",function(ev){ev.preventDefault();state.search=form.find('[name="search"]').val().trim();state.state=form.find('[name="state"]').val();state.page=1;load();});
    load();
  }
  F.finance={detail,amount,workspace};
})(window);
