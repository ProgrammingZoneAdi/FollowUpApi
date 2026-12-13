(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const field = (name, label, type = "text", value = "", extra = "") => '<label class="form-group"><span class="form-label">' + e(label) + '</span><input class="field" name="' + name + '" type="' + type + '" value="' + e(value) + '" ' + extra + ' /></label>';
  function render() {
    const company = F.storage.getCompany(); if (!company) return;
    const base = "/api/companies/" + company.company_id + "/whatsapp";
    let health, page = 1, threadPage = 1, selected = null, current, members = [], generation = 0;
    const active = () => F.router.currentPath() === "/whatsapp" && F.storage.getCompany()?.company_id === company.company_id;
    F.shell.render({ title: "WhatsApp inbox", subtitle: "Official communication · private enquiry context", content: '<section class="panel panel-body"><div class="transfer-actions"><h2>Institute connection</h2><button id="wa-refresh" class="button button-secondary">Refresh</button></div><p id="wa-health" role="status">Checking connection…</p><div id="wa-setup"></div></section><div class="wa-inbox"><section class="panel panel-body wa-list"><h2>Conversations</h2><p>Messages stay in manager triage until explicitly shared with an enquiry. Assignment alone never opens the full thread.</p><div id="wa-open"></div><p id="wa-list-state" role="status">Loading…</p><div id="wa-list"></div><div class="transfer-actions"><button id="wa-prev" class="button button-secondary">Previous</button><button id="wa-next" class="button button-secondary">Next</button></div></section><section class="panel panel-body wa-thread" id="wa-thread" aria-label="Conversation"><p>Select a conversation to begin.</p></section></div>' });
    function bindForm(selector, action) {
      $(selector).off("submit").on("submit", async function (ev) {
        ev.preventDefault(); if (!this.reportValidity() || this.dataset.busy === "yes") return;
        this.dataset.busy = "yes"; const f = $(this); f.find('button[type="submit"]').prop("disabled", true);
        f.find('[role="alert"]').text("");
        try { await action(new FormData(this), this); }
        catch (err) { f.find('[role="alert"]').text(err.message + (err.status === 409 ? " Refresh to review current state. Your unsent fields remain here." : " Your fields are preserved; retry only after reviewing the result.")); }
        finally { this.dataset.busy = "no"; f.find('button[type="submit"]').prop("disabled", false); }
      });
    }
    async function setup() {
      try {
        health = await F.api.get(base + "/health"); if (!active()) return;
        $("#wa-health").text((health.testMode ? "TEST MODE · " : "LIVE MODE · ") + (health.enabled ? "Enabled · " : "Paused · ") + health.health + " Daily cap: " + health.dailyLimit + ".");
        if (health.manager) {
          members = await F.api.get(base + "/members"); if (!active()) return;
          $("#wa-open").html('<form id="wa-open-form">' + field("recipient", "Start recipient triage (country code + number)", "tel", "", 'required maxlength="16" placeholder="+919876543210"') + '<button type="submit" class="button button-secondary">Open triage</button><p role="alert"></p></form>');
          bindForm("#wa-open-form", async d => { const r = await F.api.post(base + "/conversations", { recipient: d.get("recipient") }); await list(); await thread(r.id); });
        }
        if (!health.owner) return;
        $("#wa-setup").html('<details><summary>Connection and usage settings</summary><p>Use your institute-owned Meta Cloud API account. Credentials are encrypted on the server and never returned. Sync checks account ownership and approved templates; it does not prove delivery.</p>' + (health.accountId ? '<p>Webhook path: <code>/api/whatsapp/webhook/' + e(health.accountId) + '</code></p>' : '') + '<form id="wa-config"><div class="form-grid">' + field("wabaId", "WhatsApp business account ID", "text", health.wabaId || "", "required") + field("phoneId", "Business phone number ID", "text", health.phoneId || "", "required") + field("graphVersion", "Supported Graph API version", "text", health.graphVersion || "", 'required placeholder="vXX.0"') + field("token", "Access token (leave blank to keep saved credentials)", "password", "", 'autocomplete="new-password"') + field("appSecret", "Meta app secret", "password", "", 'autocomplete="new-password"') + field("verifyToken", "Webhook verification token", "password", "", 'autocomplete="new-password"') + field("testRecipients", "Authorized test numbers, comma separated", "text", health.testRecipients || "") + field("dailyLimit", "Daily queued-message cap", "number", health.dailyLimit, 'min="1" max="1000" required') + '</div><label class="checkbox-row"><input name="testMode" type="checkbox" ' + (health.testMode ? "checked" : "") + '> Test mode (send only to allowlisted numbers)</label><label class="checkbox-row"><input name="enabled" type="checkbox" ' + (health.enabled ? "checked" : "") + '> Enable sending; I authorize this account and its recipients</label><p>Turning off test mode permits real sends and provider charges. Keep test mode on until an authorized recipient test succeeds.</p><button type="submit" class="button button-primary">Save connection</button><p role="alert"></p></form><button id="wa-sync" class="button button-secondary">Verify connection & sync templates</button><p id="wa-sync-result" role="status"></p></details>');
        bindForm("#wa-config", async d => { const r = Object.fromEntries(d); r.version = health.version; r.dailyLimit = Number(r.dailyLimit); r.enabled = d.has("enabled"); r.testMode = d.has("testMode"); await F.api.post(base + "/setup", r); await setup(); });
        $("#wa-sync").on("click", async function () { $(this).prop("disabled", true); try { await F.api.post(base + "/sync", {}); await setup(); } catch (err) { $("#wa-sync-result").text(err.message); } finally { $(this).prop("disabled", false); } });
      } catch (err) { $("#wa-health").text(err.message + " Use Refresh to retry."); }
    }
    async function list() {
      $("#wa-list-state").text("Loading conversations…");
      try {
        const d = await F.api.get(base + "/conversations?page=" + page); if (!active()) return;
        $("#wa-list-state").text(d.total ? d.total + " permitted conversations · page " + page : "No permitted conversations yet. New inbound messages appear in manager triage.");
        $("#wa-list").html(d.rows.map(c => '<button class="wa-conversation button button-secondary" data-conversation="' + c.id + '"><strong>+' + e(c.recipient) + '</strong><span>' + (c.broadOptOut ? "Opted out" : c.ownerId ? "Assigned · scoped access" : "Manager triage") + '</span></button>').join(""));
        $("#wa-prev").prop("disabled", page <= 1); $("#wa-next").prop("disabled", page * 20 >= d.total);
        $("[data-conversation]").on("click", function () { threadPage = 1; thread(this.dataset.conversation); });
      } catch (err) { $("#wa-list-state").text(err.message + " Use Refresh to retry."); $("#wa-list").empty(); }
    }
    async function thread(id) {
      selected = id; const request = ++generation; $(".wa-inbox").addClass("has-thread");
      $("#wa-thread").html('<p role="status">Loading permitted messages…</p>');
      try {
        const d = await F.api.get(base + "/conversations/" + id + "?page=" + threadPage); if (!active() || request !== generation) return; current = d;
        const c = d.conversation, opts = '<option value="">Manager-only / no shared context</option>' + d.leads.map(l => '<option value="' + l.id + '">' + e(l.leadName) + '</option>').join("");
        const templates = (health?.templates || []).filter(t => t.status === "APPROVED" && !JSON.stringify(t).includes("{{") && ["UTILITY", "MARKETING"].includes(t.category));
        $("#wa-thread").html('<div class="transfer-actions"><button id="wa-back" class="button button-secondary">Back to conversations</button><h2 tabindex="-1" id="wa-thread-title">+' + e(c.recipient) + '</h2></div><p>' + (c.broadOptOut ? "Recipient opted out. Sending is blocked." : "Consent is checked for every send.") + '</p><p>Only explicitly permitted message context is shown. Attachment download is unavailable; no thread previews are sent to notifications.</p><div class="wa-messages" role="region" tabindex="0" aria-label="Permitted message history">' + d.rows.slice().reverse().map(m => '<article class="wa-message ' + (m.direction === "Outgoing" ? "is-outgoing" : "") + '"><p><strong>' + e(m.direction + " · " + m.state + " · " + (d.actors[m.createdBy] || "Verified provider event")) + '</strong></p><p class="wa-message-text">' + e(m.body || (m.template ? "Template: " + m.template : "No text content")) + '</p><small>' + e(new Date(m.occurredAt).toLocaleString("en-IN")) + ' · ' + e(m.result) + '</small>' + (d.manager && m.kind !== "Attachment" ? '<details class="wa-context"><summary>Review enquiry sharing</summary><form class="wa-share" data-message="' + m.id + '"><label class="form-group"><span class="form-label">Explicit enquiry context (one message only)</span><select class="field" name="leadId">' + opts + '</select></label>' + field("reason", "Reason for sharing/unsharing", "text", "", 'required maxlength="1000"') + '<button class="button button-secondary" type="submit">Apply context</button><p role="alert"></p></form></details>' : '') + '</article>').join("") + (d.rows.length ? "" : '<p>No messages in your permitted context.</p>') + '</div><div class="transfer-actions"><button id="wa-newer" class="button button-secondary">Newer</button><span>Page ' + threadPage + '</span><button id="wa-older" class="button button-secondary">Older</button></div><form id="wa-compose"><h3>Reply or approved template</h3><label class="form-group"><span class="form-label">Enquiry context</span><select class="field" name="leadId">' + opts + '</select></label><label class="form-group"><span class="form-label">Message type</span><select name="templateIndex" class="field"><option value="">Service reply (24-hour window)</option>' + templates.map((t, i) => '<option value="' + i + '">' + e(t.name + " · " + t.language + " · " + t.category) + '</option>').join("") + '</select></label><label class="form-group"><span class="form-label">Reply text (not used for template sends)</span><textarea class="field" name="body" maxlength="4096" rows="4"></textarea></label><p>Only static approved templates are supported in this release. Outside the reply window choose a template. Queued/accepted does not mean delivered.</p><button class="button button-primary" type="submit" ' + (c.broadOptOut || !health?.enabled ? "disabled" : "") + '>Queue message</button><p role="alert"></p></form><div id="wa-triage"></div>');
        $("#wa-thread-title")[0].focus();
        $("#wa-back").on("click", () => { generation++; selected = null; $(".wa-inbox").removeClass("has-thread"); $("[data-conversation]").first().trigger("focus"); });
        $("#wa-newer").prop("disabled", threadPage <= 1).on("click", () => { threadPage--; thread(id); });
        $("#wa-older").prop("disabled", threadPage * 40 >= d.total).on("click", () => { threadPage++; thread(id); });
        let key = F.ui?.requestKey ? F.ui.requestKey() : window.crypto.randomUUID(); let pending;
        bindForm("#wa-compose", async (form, element) => {
          if (!pending) { const t = form.get("templateIndex") === "" ? null : templates[Number(form.get("templateIndex"))]; pending = { requestKey: key, leadId: form.get("leadId") || null, body: t ? "" : form.get("body"), purpose: t ? t.category.charAt(0) + t.category.slice(1).toLowerCase() : "Service", template: t?.name || "", language: t?.language || "" }; }
          try { await F.api.post(base + "/conversations/" + id + "/messages", pending); await thread(id); }
          catch (err) { if ([400,403,409].includes(err.status)) pending = null; else $(element).find("input,select,textarea").prop("disabled", true); throw err; }
        });
        $(".wa-share").each(function () { const m = d.rows.find(x => x.id === this.dataset.message); $(this).find('[name="leadId"]').val(m.leadId || ""); bindForm(this, async form => { await F.api.post(base + "/messages/" + m.id + "/context", { version: m.version, leadId: form.get("leadId") || null, reason: form.get("reason") }); await thread(id); }); });
        if (d.manager) {
          $("#wa-triage").html('<details><summary>Consent, ownership & private triage notes</summary><form id="wa-consent"><h3>Record consent evidence</h3><label class="form-group"><span class="form-label">Scope</span><select class="field" name="purpose"><option>All</option><option>Service</option><option>Utility</option><option>Marketing</option></select></label><label class="form-group"><span class="form-label">Decision</span><select class="field" name="granted"><option value="false">Withdraw permission</option><option value="true">Explicit renewed permission</option></select></label>' + field("source", "Evidence / source", "text", "", 'required maxlength="1000"') + field("evidenceAt", "Permission time (device timezone)", "datetime-local", "", "required") + '<p>All-scope withdrawal blocks every linked applicant/enquiry. A new enquiry never resets it. Renew All explicitly only with evidence.</p><button class="button button-secondary" type="submit">Save consent evidence</button><p role="alert"></p></form><form id="wa-handoff"><h3>Ownership & manager note</h3><label class="form-group"><span class="form-label">Owner (does not grant full history)</span><select class="field" name="ownerId"><option value="">Unassigned triage</option>' + members.map(m => '<option value="' + m.id + '">' + e(m.name + " · " + m.role) + '</option>').join("") + '</select></label>' + field("note", "Private manager note / handoff reason", "text", "", 'required maxlength="2000"') + '<button class="button button-secondary" type="submit">Save handoff / note</button><p role="alert"></p></form><h3>Manager audit</h3>' + d.audit.map(a => '<p><strong>' + e(a.kind) + '</strong> · ' + e(d.actors[a.createdBy] || "Provider") + ' · ' + e(new Date(a.createdOn).toLocaleString("en-IN")) + '<br>' + e(a.detail) + '</p>').join("") + '</details>');
          $("#wa-handoff [name=ownerId]").val(c.ownerId || "");
          bindForm("#wa-consent", async form => { await F.api.post(base + "/conversations/" + id + "/consent", { version:c.version, purpose:form.get("purpose"), granted:form.get("granted") === "true", source:form.get("source"), evidenceAt:new Date(form.get("evidenceAt")).toISOString() }); await thread(id); await list(); });
          bindForm("#wa-handoff", async form => { await F.api.post(base + "/conversations/" + id + "/handoff", { version:c.version, ownerId:form.get("ownerId") || null, note:form.get("note") }); await thread(id); await list(); });
        }
      } catch (err) { if (request === generation) $("#wa-thread").html('<p role="alert">' + e(err.message) + '</p><button id="wa-thread-retry" class="button button-secondary">Retry conversation</button>'); $("#wa-thread-retry").on("click", () => thread(id)); }
    }
    $("#wa-refresh").on("click", async () => { await setup(); await list(); if (selected) await thread(selected); });
    $("#wa-prev").on("click", () => { page--; list(); }); $("#wa-next").on("click", () => { page++; list(); });
    setup(); list();
  }
  F.whatsapp = { render };
})(window);
