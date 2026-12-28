(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const money = value => new Intl.NumberFormat("en-IN", { style: "currency", currency: "INR" }).format(value / 100);
  const field = (label, name, value = "", type = "text", extra = "") => `<label class="form-group"><span class="form-label">${e(label)}</span><input class="field" name="${name}" value="${e(value)}" type="${type}" ${extra} /></label>`;
  function amount(value) {
    if (!/^\d{1,9}(\.\d{1,2})?$/.test(value)) throw Object.assign(new Error("Enter INR with no more than two decimal places."), {localValidation:true});
    const [rupees, paise = ""] = value.split("."); return Number(rupees) * 100 + Number(paise.padEnd(2, "0"));
  }
  function modal(title, body, save, after, durable = false) {
    const opener = document.activeElement, key = crypto.randomUUID(); let busy = false, payload;
    const d = $(`<dialog class="dialog outcome-drawer" aria-labelledby="fee-dialog-title"><header class="dialog-header"><h2 id="fee-dialog-title">${e(title)}</h2><button class="icon-button fee-close" aria-label="Close">${F.ui.icon("close")}</button></header><div class="dialog-body"><form class="login-form">${body}<p class="fee-error" role="alert" tabindex="-1"></p>${save ? '<button class="button button-primary" type="submit">Save</button>' : ""}</form></div></dialog>`).appendTo("body");
    async function leave() { if(!busy && (!F.drafts || await F.drafts.confirmLeave()))d[0].close(); }
    d.find(".fee-close").on("click", leave);
    d.on("cancel", ev => { ev.preventDefault();leave(); });
    d.on("close", () => { d.remove(); after(); if (opener?.isConnected) opener.focus(); });
    d.find("form").on("submit", async function (ev) {
      ev.preventDefault(); if (!save || busy || !payload && !this.reportValidity()) return;
      busy = true; d.find("button[type=submit]").prop("disabled", true);
      try { payload ||= Object.fromEntries(new FormData(this)); await save(payload, key); d[0].close(); }
      catch (err) { if(err.localValidation || !durable && [400,409].includes(err.status)){payload=null;d.find(".fee-error").text(err.message)[0].focus();return;} d.find("input,select").prop("disabled", true); d.find(".fee-error").text(err.message + " Close this dialog and reconcile the previous submitted operation before trying different details.")[0].focus(); }
      finally { busy = false; d.find("button[type=submit]").prop("disabled", false); }
    });
    // A submitted operation is immutable; reconciliation is separate from an editable draft.
    d[0].showModal();
    return d;
  }
  function collectionForm(tenant, leadId, fees, student, catalog, refresh, reload) {
    const { admission, account, totals } = fees;
    const intakeId = admission?.intakeId || student.intakeId;
    const course = catalog.courses.find(x => x.id === (admission?.courseId || student.courseId));
    const intakes = catalog.intakes.filter(x => x.courseId === course?.id &&
      (!intakeId || intakeId === x.id) && (admission || x.state === "Active"));
    function help(message) {
      modal("Collect Fees", "<p>" + e(message) + "</p>", null, reload);
    }
    if (!course) return help("Edit this enquiry and select a course first.");
    if (!student.applicantId) return help("Review the applicant identity in Overview first.");
    if (!admission && !student.manager) return help("An owner or admin needs to set the agreed fee first.");
    if (!admission && ["Lost","Won"].includes(student.status))
      return help("Review the closed enquiry in Demos & admission before setting fees.");
    if (!intakes.length) return help("Create an active batch for " + course.name + " in Intakes, or review the selected batch in Demos & admission.");
    if (admission && !admission.agreedFeePaise) return help("The agreed fee is zero. Review the commitment under Demos & admission.");
    if (account && !totals.outstanding) return help("No outstanding fees. Review receipts in Payments.");
    const local = value => {
      const date = new Date(value);
      return new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0,16);
    };
    const originalDue = account?.dueAt ? local(account.dueAt) : "";
    const agreed = admission ? (admission.agreedFeePaise / 100).toFixed(2) : "";
    let saved = false;
    const body = `
      <div><strong>${e(student.leadName)}</strong> · ${e(course.name)}</div>
      <label class="form-group"><span class="form-label">Intake / batch</span>
        <select class="field" name="intake" required>
          ${intakeId ? "" : '<option value="">Choose batch</option>'}
          ${intakes.map(x => `<option value="${e(x.id)}">${e(x.name)}</option>`).join("")}
        </select>
      </label>
      ${field("Total agreed fee (INR)", "total", agreed, "text", admission ? "readonly" : 'required inputmode="decimal"')}
      ${account ? `<p>Net collected: ${money(totals.net)} · Outstanding: ${money(totals.outstanding)}</p>` : ""}
      ${field("Received now (INR)", "received", "0", "text", 'required inputmode="decimal"')}
      <output class="notice" aria-live="polite"></output>
      <div class="receipt-fields login-form" hidden>
        <label class="form-group"><span class="form-label">Payment mode</span>
          <select class="field" name="method" required><option value="">Choose method</option><option>Cash</option><option>Bank</option></select>
        </label>
        ${field("Receipt no. / bank reference", "reference", "", "text", 'required maxlength="120"')}
        ${field("Payment note", "reason", "Course fee", "text", 'required maxlength="500"')}
        ${field("Received at (device time)", "at", local(Date.now()), "datetime-local", "required")}
      </div>
      ${field("Next due (device time, optional)", "due", originalDue, "datetime-local")}
      <label><input type="checkbox" required> I reviewed the fee and actual amount received. ${admission ? "" : "Create a pending admission (Qualified)."} This does not confirm admission.</label>`;
    const dialog = modal("Collect Fees", body, async (v, requestKey) => {
      const { total, paid, remaining } = preview(v);
      if (paid && (!v.reference.trim() || !v.reason.trim() || new Date(v.at) > new Date()))
        invalid("Enter a reference, payment note and a receipt time that is not in the future.");
      if (account && !paid && v.due === originalDue) invalid("Enter an amount or change the due date.");
      if (F.storage.getCompany()?.company_id !== tenant) throw new Error("Institute changed.");
      const result = await F.operations.send(tenant, "manual", leadId, {
        requestKey, version: account?.version || 0, kind: "Collect", amountPaise: paid, receiptId: null,
        method: v.method || "", reference: v.reference?.trim() || "", reason: v.reason?.trim() || "",
        occurredAt: paid ? new Date(v.at).toISOString() : new Date(0).toISOString(),
        collection: {
          applicantId: student.applicantId, intakeId: v.intake, agreedPaise: total,
          admissionVersion: admission?.version || 0, expectedUpdatedOn: student.expectedUpdatedOn,
          dueAt: remaining && v.due ? (v.due === originalDue ? account.dueAt : new Date(v.due).toISOString()) : null
        }
      });
      saved = true;
      F.toast((paid ? "Payment recorded. " : "Fee plan saved. ") + "Outstanding: " + money(remaining));
      try { await F.api.post("/api/companies/"+tenant+"/operations/recovery/"+result.id+"/acknowledge", {}); }
      catch { F.toast("Saved. Review the confirmed submission in Payments before the next entry."); }
    }, () => saved ? refresh() : reload(), true);
    function invalid(message) { throw Object.assign(new Error(message), { localValidation: true }); }
    function preview(v) {
      const total = amount(v.total), paid = amount(v.received);
      if (!total || total > 10000000000) invalid("Enter a positive total up to ₹10 crore.");
      const remaining = (totals?.outstanding ?? total) - paid;
      if (remaining < 0) invalid("Amount exceeds the outstanding fee.");
      return { total, paid, remaining };
    }
    function update() {
      const v = Object.fromEntries(new FormData(dialog.find("form")[0]));
      const receipt = Number(v.received) > 0;
      dialog.find(".receipt-fields").prop("hidden", !receipt).find("input,select").prop("disabled", !receipt);
      let settled = false;
      try {
        const { remaining } = preview(v);
        settled = !remaining;
        dialog.find("output").text("Remaining: " + money(remaining) + (receipt ? "" : " · No receipt will be created."));
      } catch (err) { dialog.find("output").text(v.total ? err.message : "Enter total fees to see the remaining balance."); }
      dialog.find('[name="due"]').prop("disabled", settled);
      dialog.find("[type=submit]").text(receipt ? "Save payment" : "Save fee plan");
    }
    dialog.find('[name="received"],[name="total"]').on("input", update);
    update();
  }
  function feeIllustration() {
    return `<svg viewBox="0 0 96 92" class="fee-illustration" aria-hidden="true">
      <circle cx="47" cy="46" r="41" fill="#f8dfe9"/>
      <g stroke-linejoin="round" stroke-linecap="round" stroke-width="2">
        <rect x="25" y="18" width="46" height="58" rx="5" fill="#e9aabe" transform="rotate(13 48 47)"/>
        <g transform="rotate(-8 44 45)">
          <rect x="22" y="13" width="45" height="62" rx="5" fill="white" stroke="#a33158"/>
          <path d="M31 46h26M31 53h26M31 60h15" stroke="#d8a4b7"/>
          <path d="M32 24h12m-12 5h12m-8-5c8 0 8 10 0 10h-3l8 7" fill="none" stroke="#931e46"/>
        </g>
        <circle cx="68" cy="65" r="13" fill="#931e46" stroke="white"/>
        <path d="M62 65h12m-6-6v12M77 13v9m-4.5-4.5h9" stroke="white"/>
        <path d="M83 24v8m-4-4h8M10 55v6m-3-3h6" stroke="#bc5679"/>
      </g>
    </svg>`;
  }

  function feeSummary(d, canStart) {
    if (!d.account) {
      const help = d.admission
        ? (d.collect ? "Save the fee plan for this admission to track receipts and the outstanding balance." : "Ask a finance user to save the fee plan for this admission.")
        : (canStart ? "Set the agreed fee and save a pending admission. Record a payment now or leave the balance due." : "An owner or admin must first create a pending admission in Demos &amp; admission, then save the fee plan.");
      return `<div class="fee-start">
        ${feeIllustration()}
        <div>
          <h4>No fee ledger yet</h4>
          <p>${help}</p>
          ${canStart ? '<button type="button" class="button button-primary fee-start-plan">' + F.ui.icon("plus") + ' Set up fees</button>' : ''}
          ${d.admission && d.collect ? '<button type="button" class="button button-primary fee-plan">' + F.ui.icon("plus") + ' Fee plan</button>' : ''}
        </div>
      </div>`;
    }

    const t = d.totals;
    const totals = [
      ["Agreed fee", t.agreed, "payments", "base"],
      ["Net collections", t.net, "check", "collected"],
      ["Outstanding", t.outstanding, "clock", t.outstanding ? "due" : "base"],
      ["Current charges", t.charges],
      ["Deposit received", t.depositReceived],
      ["Credit balance", t.credit]
    ];
    return `<div class="fee-totals">${totals.map(([label, value, icon, tone]) =>
      `<div class="${icon ? "fee-highlight fee-" + tone : "fee-subtotal"}">
        <span>${icon ? F.ui.icon(icon) : ""}${label}</span>
        <strong>${money(value)}</strong>
      </div>`).join("")}</div>
      <div class="fee-dates">
        <span>${F.ui.icon("today")} Due: ${e(d.account.dueAt ? F.dates.timestamp(d.account.dueAt) : "Not scheduled")}</span>
        <details><summary>How fees are allocated</summary><p>${e(d.allocation)}</p></details>
      </div>
      <p class="fee-sandbox"><strong>Sandbox only: ${money(d.testTotals.net)}</strong> simulated net payments. Excluded from real collections and balance.</p>`;
  }

  function feeOverview(d, canStart) {
    const icon = F.ui.icon;
    const mode = (d.mode || "test").toUpperCase();
    const linkIcon = `<svg class="ui-icon" viewBox="0 0 24 24" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" fill="none" aria-hidden="true"><path d="m9 15 6-6m-5 0 4-4a4 4 0 1 1 5 6l-3 3m-2 1-4 4a4 4 0 1 1-5-6l3-3"/></svg>`;
    const link = l => `<article class="fee-link-item">
      <div class="fee-line"><strong>${money(l.amountPaise)}</strong>
        <span class="fee-flag">${e(l.state)} · ${e(l.mode.toUpperCase())} MODE</span>
      </div>
      <p>${e(l.result)}</p>
      ${l.url ? `<a class="button button-secondary" target="_blank" rel="noopener noreferrer" href="${e(l.url)}">Open ${e(l.mode)} payment link ${icon("arrow")}</a>` : ""}
    </article>`;
    return `<div class="fee-board">
      <div class="fee-line fee-heading">
        <div><h3>Admission fees</h3><p>${e(d.student)}</p></div>
        <button type="button" class="button button-secondary fee-refresh">${icon("refresh")} Refresh</button>
      </div>
      <div class="fee-line fee-admission">
        <span class="fee-flag">${icon("courses")} Admission: ${e(d.admission?.state || "Not recorded")}</span>
        <p>Payment never confirms admission automatically.</p>
      </div>
      ${feeSummary(d, canStart)}
      <div class="transfer-actions fee-actions">
        ${d.collect && d.account ? `<button type="button" class="button button-primary fee-collect">${icon("plus")} Record payment</button>` : ""}
        ${d.collect && d.admission && d.account ? `<button type="button" class="button button-secondary fee-plan">${icon("settings")} Fee plan</button>` : ""}
        ${d.collect && d.account ? `<button type="button" class="button button-secondary fee-remind">${icon("bell")} Internal fee reminder</button>` : ""}
        ${d.adjust && d.account ? '<button type="button" class="button button-secondary fee-adjust">Adjustment / manual refund</button>' : ""}
      </div>
      <div class="fee-history${d.entries.length || d.links.length ? ' fee-has-history' : ''}">
        <section class="fee-box">
          <div class="fee-line">
            <h4><span class="fee-mark">${linkIcon}</span> Payment links <span class="fee-count">${d.links.length}</span></h4>
            ${d.collect && d.account ? '<button type="button" class="button button-secondary fee-link" disabled>Create TEST payment link</button>' : ""}
          </div>
          ${d.links.length ? d.links.map(link).join("") : '<p>No payment links yet.</p>'}
          <p class="fee-caution">A screenshot or browser redirect is not proof of payment.</p>
          <div class="fee-reconcile"></div>
        </section>
        <section class="fee-box">
          <h4><span class="fee-mark">${icon("payments")}</span> Receipts &amp; corrections <span class="fee-count">${d.entries.length}</span></h4>
          ${d.entries.length ? ledger(d) : '<p>No money recorded.</p><p class="fee-caution">Pending and authorized payments are not collections.</p>'}
        </section>
      </div>
      <section class="fee-provider">
        <div class="fee-line">
          <h4>${icon("flow")} Razorpay</h4>
          <span class="fee-flag${d.ready ? '' : ' fee-setup'}">${e(mode)} · ${d.ready ? "Configured" : "Setup required"}</span>
        </div>
        <p>${e(d.setup)}</p>
        <div class="fee-health"></div>
      </section>
    </div>`;
  }

  function detail(root, company, leadId, collect, refreshEnquiry) {
    root.addClass("finance-host");
    const tenant = company.company_id, base = "/api/companies/" + tenant + "/finance", path = base + "/enquiries/" + leadId;
    let sequence = 0;
    async function load() {
      collect?.prop("hidden", true).off("click");
      const seq = ++sequence; root.html('<p role="status">Loading admission fees…</p>');
      try {
        const d = await F.api.get(path); if (seq !== sequence || !root[0].isConnected || F.storage.getCompany().company_id !== tenant) return;
        const canStart = collect && d.collect && !d.admission && !d.account && ["owner", "admin"].includes(String(company.role).toLowerCase());
        root.html(feeOverview(d, canStart));
        root.find(".fee-refresh").on("click", load);
        if (collect && d.collect) collect.prop("hidden", false).on("click", async function () {
          this.disabled = true;
          try {
            if (F.drafts && !await F.drafts.confirmLeave()) return;
            const pending = await F.operations.current(tenant, "manual", leadId);
            if (!this.isConnected || F.storage.getCompany()?.company_id !== tenant) return;
            if (pending) {
              root.closest("[data-detail-section]").siblings(".detail-sections").find('[data-section="payments"]').trigger("click");
              F.toast("Review the earlier submission in Payments before collecting again.");
              return;
            }
            const edu = base.replace(/finance$/, "education");
            const [fees, student, catalog] = await Promise.all([F.api.get(path), F.api.get(edu+"/enquiries/"+leadId), F.api.get(edu+"/catalog")]);
            if (this.isConnected && fees.collect && F.storage.getCompany()?.company_id === tenant)
              collectionForm(tenant, leadId, fees, student, catalog, refreshEnquiry, load);
          } catch (err) { F.toast(err.message, "error"); }
          finally { this.disabled = false; }
        });
        if (canStart) root.find(".fee-start-plan").on("click", () => collect.trigger("click"));
        if(String(company.role).toLowerCase()==="owner") {
          const links=d.links.filter(x=>["Unknown","Ready","PartiallyPaid","Paid"].includes(x.state));
          root.find(".fee-reconcile").html(links.map(x=>`<button class="button button-secondary" data-link-reconcile="${x.id}">Reconcile ${e(x.state.toLowerCase())} link</button>`).join(""));
          root.find("[data-link-reconcile]").on("click",async function(){this.disabled=true;try{await F.api.post(base+"/links/"+this.dataset.linkReconcile+"/reconcile",{});load();}catch(err){F.toast(err.message,"error");this.disabled=false;}});
        }
        root.find(".fee-plan").on("click", () => modal("Fee plan", field("Deposit target (INR)","deposit",((d.account?.depositPaise || 0)/100).toFixed(2),"text",'required inputmode="decimal"') + field("Due date/time (your device timezone)","due","","datetime-local") + '<p>Saving snapshots the agreed admission fee. Charges and credits preserve that original commitment.</p>', v => F.api.post(path+"/plan",{version:d.account?.version || 0,depositPaise:amount(v.deposit),dueAt:v.due?new Date(v.due).toISOString():d.account?.dueAt || null}),load));
        function manual(adjust) {
          const choices=adjust ? ["Refund","Charge","Credit"] : ["Receipt"];
          modal(adjust ? "Audited correction" : "Record payment", '<strong>'+e(d.student)+' · Outstanding '+money(d.totals.outstanding)+'</strong><label class="form-group"><span class="form-label">Entry type</span><select class="field" name="kind">'+choices.map(x=>`<option>${x}</option>`).join("")+'</select></label>'+field("Amount (INR)","amount","","text",'required inputmode="decimal"')+'<label class="form-group"><span class="form-label">Method</span><select class="field" name="method"><option>Cash</option><option>Bank</option></select></label>'+field("Reference / receipt number","reference","","text",'required maxlength="120"')+field("Reason / evidence description","reason","","text",'required maxlength="500"')+field("Received / correction time (device timezone)","at","","datetime-local","required")+(adjust?'<label class="form-group"><span class="form-label">Original manual receipt (refund only)</span><select class="field" name="receipt"><option value="">Not applicable</option>'+d.entries.filter(x=>x.kind==="Receipt"&&x.evidence==="Manual").map(x=>`<option value="${x.id}">${e(x.reference)} · ${money(x.amountPaise)}</option>`).join("")+'</select></label>':"")+ '<label><input type="checkbox" required> I reviewed this manual entry and its evidence. Corrections preserve the original.</label>', (v,key)=>F.operations.send(tenant,"manual",leadId,{requestKey:key,version:d.account.version,kind:v.kind,amountPaise:amount(v.amount),receiptId:v.kind==="Refund"?v.receipt || null:null,method:v.method,reference:v.reference,reason:v.reason,occurredAt:new Date(v.at).toISOString()}),load,true);
        }
        const recovery = $('<div class="fee-operation-recovery"></div>').insertBefore(root.find(".transfer-actions").first());
        root.find(".fee-collect,.fee-adjust").prop("disabled", true);
        if (d.collect) F.operations.mount(recovery, tenant, "manual", leadId, () => root.find(".fee-collect,.fee-adjust").prop("disabled", false));
        root.find(".fee-collect").on("click",()=>manual(false));root.find(".fee-adjust").on("click",()=>manual(true));
        root.find(".fee-link").text("Create "+(d.mode||"test").toUpperCase()+" payment link").prop("disabled",!d.ready).on("click",()=>modal("Create Razorpay "+(d.mode||"test").toUpperCase()+" link",field("Link amount (INR)","amount",((d.mode==="live"?d.totals.outstanding:d.testTotals.outstanding)/100).toFixed(2),"text",'required inputmode="decimal"')+'<p>Partial payments enabled. No student SMS/email is sent automatically. '+(d.mode==='live'?'LIVE link: captures reconcile into real collections.':'TEST link: simulated collections only.')+'</p>',(v,key)=>F.api.post(path+"/links",{requestKey:key,version:d.account.version,amountPaise:amount(v.amount)}),load));
        root.find(".fee-remind").on("click",()=>modal("Internal fee reminder",'<p>Notify your signed-in finance user at the fee due time/working hours. This does not send a message to the student.</p>',()=>F.api.post(path+"/reminder",{version:d.account.version,depositPaise:0,dueAt:null}),load));
        root.find("[data-fee-receipt]").on("click",function(){const r=d.entries.find(x=>x.id===this.dataset.feeReceipt);modal("Receipt / ledger entry",`<p><strong>${e(d.student)}</strong></p><dl><dt>Type</dt><dd>${e(r.kind)}</dd><dt>Amount</dt><dd>${money(r.amountPaise)}</dd><dt>Evidence</dt><dd>${e(r.evidence)} / ${e(r.method)}</dd><dt>Reference</dt><dd>${e(r.reference)}</dd><dt>Date</dt><dd>${e(window.FollowUp.dates.timestamp(r.occurredAt))}</dd><dt>Reason</dt><dd>${e(r.reason)}</dd></dl><p>Allocated to this admission only, deposit first. This view is not a tax invoice. Test entries are not real money.</p>`,null,load);});
        if(String(company.role).toLowerCase()==="owner") {
          try { const health=await F.api.get(base+"/health");if(seq!==sequence||!root[0].isConnected)return;root.find(".fee-health").html(`<details><summary>Payment connection health</summary><p>${e(health.setup)}</p><p>Webhook path: ${e(health.webhook)}</p>${health.events.filter(x=>["Review","Rejected"].includes(x.state)).map(x=>`<p>${e(x.state)} · ${e(x.result)} <button class="button button-secondary" data-fee-retry="${x.id}">Retry reconciliation</button></p>`).join("")}`);root.find("[data-fee-retry]").on("click",async function(){this.disabled=true;try{await F.api.post(base+"/events/"+this.dataset.feeRetry+"/retry",{});load();}catch(err){F.toast(err.message,"error");this.disabled=false;}}); } catch(err){root.find(".fee-health").text(err.message);}
        }
      } catch(err) { if(!root[0].isConnected)return;root.html(`<p role="alert">${e(err.message)}</p><button class="button button-secondary fee-retry">Retry</button>`);root.find(".fee-retry").on("click",load); }
    }
    load();
    return load;
  }
  function ledger(data) {
    return `<div class="table-wrap"><table class="data-table ledger"><thead><tr>
      <th>Received / recorded</th><th>Entry & reference</th><th>Method & evidence</th><th>Amount</th><th>Details</th>
      </tr></thead><tbody>${data.entries.map(r=>`<tr>
        <td>${e(F.dates.timestamp(r.occurredAt))}<small>${e(r.createdBy ? data.actors?.[r.createdBy] || "Former user" : "Verified provider reconciliation")}</small></td>
        <td><strong>${e(r.kind)}</strong> · ${e(r.reference)}<small>${e(r.reason)}</small></td>
        <td>${e(r.method)}<small>${e(r.evidence)}${r.mode==="test"?" · Sandbox":""}</small></td>
        <td>${money(r.amountPaise)}</td>
        <td><button class="button button-secondary" data-fee-receipt="${e(r.id)}">View entry</button></td></tr>`).join("")}</tbody></table></div>`;
  }
  function accounts(rows) {
    const columns=["Agreed","Deposit","Collected (net)","Outstanding","Credit"];
    return `<div class="table-wrap"><table class="data-table balances"><thead><tr><th>Student / next due</th>
      ${columns.map(x=>"<th>"+x+"</th>").join("")}<th>Details</th></tr></thead>
      <tbody>${rows.map(r=>`<tr><th scope="row"><div class="balance-student">${F.ui.avatar(r.student)}<div><a href="#/leads/${e(r.leadId)}">${e(r.student)}</a>
      <small>${r.dueAt?e(F.dates.timestamp(r.dueAt)):"Not scheduled"}</small></div></div></th>
      ${[r.agreed,r.depositReceived,r.net,r.outstanding,r.credit].map((v,i)=>`<td data-label="${columns[i]}">${i === 4 || i === 3 ? `<span class="amount-chip${v > 0 ? (i === 3 ? " amount-due" : " amount-credit") : ""}">${money(v)}</span>` : money(v)}</td>`).join("")}
      <td><button class="button button-secondary" data-payment-open="${e(r.leadId)}">View fees ${F.ui.icon("next")}</button></td></tr>`).join("")}</tbody></table></div>`;
  }
  function workspace() {
    const company = F.storage.getCompany(); if (!company) return;
    const tenant = company.company_id;
    const key = tenant + ":" + F.storage.getUser().user_id + ":payments";
    const saved = F.ui.readContext(key);
    const state = { search: String(saved.search || "").slice(0,120), state: ["all","outstanding","settled"].includes(saved.state) ? saved.state : "outstanding", page: Number.isInteger(saved.page) && saved.page > 0 ? saved.page : 1 };
    F.shell.render({ title: "Payments", subtitle: "Admission commitments, collections and balances", content: `<section class="panel panel-body"><form id="payment-filters" data-filter-only class="form-grid">${field("Student name","search",state.search,"search",'maxlength="120"')}<label class="form-group"><span class="form-label">Balance</span><select class="field" name="state"><option value="outstanding">Outstanding</option><option value="settled">Settled / credit</option><option value="all">All</option></select></label><button class="button button-primary" type="submit">Apply filters</button></form><div id="payment-results" aria-live="polite"></div><div id="payment-detail" hidden></div></section>` });
    const form = $("#payment-filters"), results = $("#payment-results");
    form.find('[name="state"]').val(state.state);
    let sequence = 0;
    async function load() {
      const current = ++sequence; F.ui.saveContext(key, state);
      results.html('<p role="status">Loading payment accounts…</p>' + F.ui.skeleton());
      try {
        const data = await F.api.get("/api/companies/" + tenant + "/finance/workspace?" + new URLSearchParams(state));
        if (current !== sequence || !results[0].isConnected || F.storage.getCompany()?.company_id !== tenant) return;
        results.html(`<div class="balance-info"><span>${e(data.scope)} · ${data.total} account${data.total === 1 ? "" : "s"}</span>
          <details><summary>About these balances</summary><p>${e(data.definition)}</p></details></div>${data.items.length ? accounts(data.items) : F.ui.empty("No matching payment accounts", "Change the filters, or create a pending admission and fee plan from an enquiry.")}<div class="transfer-actions balance-pages"><button class="button button-secondary" id="payment-prev" ${data.page <= 1 ? "disabled" : ""}>Previous</button><small>Page ${data.page} of ${Math.max(1,data.pages)}</small><button class="button button-secondary" id="payment-next" ${data.page >= data.pages ? "disabled" : ""}>Next</button></div>`);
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
    form.on("submit",function(ev){ev.preventDefault();F.drafts?.clean(this);state.search=form.find('[name="search"]').val().trim();state.state=form.find('[name="state"]').val();state.page=1;load();});
    load();
  }
  F.finance={detail,amount,workspace};
})(window);
