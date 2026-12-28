(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const base = () => "/api/companies/" + F.storage.getCompany().company_id + "/notifications";
  let badgeTimer, badgeGeneration = 0;
  function watchBadge() {
    if (badgeTimer) window.clearTimeout(badgeTimer);
    const current = ++badgeGeneration;
    const company = F.storage.getCompany(), token = F.storage.getToken();
    if (!company || !token) return;
    async function poll() {
      if (current !== badgeGeneration || F.storage.getToken() !== token || F.storage.getCompany()?.company_id !== company.company_id) return;
      try {
        const result = await F.api.get(base() + "/?page=1");
        if (current !== badgeGeneration || F.storage.getToken() !== token) return;
        const link = $('.topbar a[href="#/notifications"]');
        link.find(".reminder-count").remove();
        link.append('<span class="reminder-count badge badge-new" aria-label="' + result.unread + ' unread">' + result.unread + '</span>');
        link.attr("aria-label","Notifications, "+result.unread+" unread").attr("title", "Current unread reminders; checked " + new Date().toLocaleTimeString());
      } catch {
        $('.reminder-count').remove();
        $('.topbar a[href="#/notifications"]').attr("title", "Reminder count unavailable. Open Notifications to retry.");
      }
      if (current === badgeGeneration) badgeTimer = window.setTimeout(poll, 60000);
    }
    poll();
  }
  function render() {
    let page = 1, status;
    F.shell.render({ title: "Notifications", subtitle: "Reminders, delivery history and quiet hours", content: '<section class="panel panel-body"><h2>Your work reminders</h2><button id="reminder-refresh" class="button button-secondary">Refresh</button><p id="reminder-summary" role="status">Loading…</p><div id="reminder-rows"></div><div class="transfer-actions"><button id="reminder-prev" class="button button-secondary">Previous</button><span id="reminder-page"></span><button id="reminder-next" class="button button-secondary">Next</button></div></section><section class="panel panel-body"><h2>Browser notifications</h2><p>Enable push to receive work reminders outside the app. Declining never hides your in-app tasks. Provider acceptance is not proof of display or reading.</p><p id="push-setup" role="status">Checking setup…</p><div class="transfer-actions"><button id="push-enable" class="button button-primary" disabled>Enable this browser</button><button id="push-disable" class="button button-secondary">Disable account push</button></div><p id="push-result" role="status"></p></section><section id="reminder-preferences" class="panel panel-body" hidden></section>' });
    const date = v => window.FollowUp.dates.timestamp(v);
    async function load() {
      $("#reminder-summary").text("Loading reminders…");
      try {
        const d = await F.api.get(base() + "/?page=" + page);
        if (F.router.currentPath() !== "/notifications") return;
        $("#reminder-summary").text(d.unread + " unread · " + d.total + " records · " + d.time_zone);
        $(".reminder-count").text(d.unread).attr("aria-label",d.unread + " unread");
        $("#reminder-page").text("Page " + page);
        $("#reminder-prev").prop("disabled", page <= 1); $("#reminder-next").prop("disabled", page * 20 >= d.total);
        $("#reminder-rows").html(d.rows.length ? d.rows.map(r => '<article class="workspace-card"><h3><a href="#/leads/' + e(r.leadId) + '">' + e(r.student) + '</a></h3><p><strong>' + e(r.sourceKind + " · " + r.purpose + " · " + r.state) + '</strong></p><p>' + e(date(r.dueAt)) + '</p><p>' + e(r.result) + '</p>' + r.push.map(p => '<p>Push: ' + e(p.state + " — " + p.result) + '</p>').join("") + (r.state === "Delivered" && !r.readOn ? '<button class="button button-secondary" data-read="' + r.id + '">Mark read</button>' : "") + (["Pending","Delivered"].includes(r.state) ? '<form class="transfer-actions" data-snooze="' + r.id + '"><label class="form-group"><span class="form-label">Snooze until (device time)</span><input class="field" name="until" type="datetime-local" required /></label><button class="button button-secondary">Snooze</button><p>Moves only this reminder; the enquiry deadline stays unchanged. Quiet hours apply.</p></form>' : "") + '<p class="reminder-error" role="alert"></p></article>').join("") : '<p>No reminders yet. Assigned enquiries with a next action and booked demos appear after processing.</p>');
        async function act(id, action, until, card) {
          card.find("button").prop("disabled", true);
          try { await F.api.post(base() + "/" + id + "/" + action, { version: d.rows.find(r => r.id === id).version, until }); await load(); $("#reminder-summary").attr("tabindex","-1")[0].focus(); }
          catch (err) { card.find(".reminder-error").text(err.message + (err.status === 409 ? " Refresh to review current state." : " Retry keeps the selected time.")); }
          finally { card.find("button").prop("disabled", false); }
        }
        $("[data-read]").on("click", function () { act(this.dataset.read, "read", null, $(this).closest("article")); });
        $("[data-snooze]").on("submit", function (ev) { ev.preventDefault(); if (this.reportValidity()) act(this.dataset.snooze, "snooze", new Date(this.elements.until.value).toISOString(), $(this).closest("article")); });
      } catch (err) { $("#reminder-summary").text(err.message + " Use Refresh to retry; existing fields are preserved."); }
    }
    async function setup() {
      try {
        status = await F.api.get(base() + "/status");
        const supported = window.isSecureContext && "Notification" in window && "serviceWorker" in navigator && "PushManager" in window;
        const denied = supported && Notification.permission === "denied";
        $("#push-setup").text((!supported ? "Push unavailable: use a supported browser on HTTPS or localhost." : denied ? "Permission denied. Enable notifications in this site's browser settings." : status.setup) + " In-app reminders remain available.");
        $("#push-enable").prop("disabled", !supported || denied || !status.pushReady);
        if (!status.workerEnabled || status.error) $("#push-result").text("Worker needs attention: " + (status.error || "disabled by configuration") + ". Committed jobs remain queued.");
        if (status.manager) preferences(status.settings);
      } catch (err) { $("#push-setup").text(err.message + " Refresh to retry."); }
    }
    function preferences(s) {
      const fields = [["Start hour","startHour",0,23],["End hour","endHour",1,24],["Demo lead minutes","demoLeadMinutes",0,1440],["Escalation delay minutes","escalateAfterMinutes",15,10080]];
      $("#reminder-preferences").prop("hidden",false).html('<h2>Institute preferences</h2><p>Timezone: ' + e(status.time_zone) + '. No overnight working window. Deadlines are not changed.</p><form class="login-form">' + fields.map(([label,key,min,max]) => '<label class="form-group"><span class="form-label">' + label + '</span><input class="field" type="number" name="' + key + '" value="' + s[key] + '" min="' + min + '" max="' + max + '" required /></label>').join("") + '<fieldset><legend>Working days</legend>' + ["Sun","Mon","Tue","Wed","Thu","Fri","Sat"].map((day,i) => '<label class="checkbox-row"><input type="checkbox" name="day" value="' + (1<<i) + '" ' + (s.daysMask & (1<<i) ? "checked" : "") + ' /> ' + day + '</label>').join("") + '</fieldset><label class="checkbox-row"><input type="checkbox" name="escalationsEnabled" ' + (s.escalationsEnabled ? "checked" : "") + ' /> Owner escalations</label><button class="button button-primary">Save preferences</button><p class="preference-result" role="alert"></p></form>');
      $("#reminder-preferences form").on("submit", async function (ev) {
        ev.preventDefault(); if (!this.reportValidity()) return;
        const f = $(this), values = new FormData(this), request = { version:s.version, daysMask:values.getAll("day").reduce((a,b)=>a|Number(b),0), escalationsEnabled:values.has("escalationsEnabled") };
        fields.forEach(([,key]) => request[key] = Number(values.get(key)));
        f.find("button").prop("disabled",true);
        try { const saved = await F.api.post(base()+"/preferences",request); s.version=saved.version; f.find(".preference-result").text("Saved."); await load(); }
        catch(err) { f.find(".preference-result").text(err.message); }
        finally { f.find("button").prop("disabled",false); }
      });
    }
    $("#push-enable").on("click", async function () {
      $(this).prop("disabled",true);
      try {
        if (await Notification.requestPermission() !== "granted") throw new Error("Permission not granted. In-app reminders remain available.");
        const reg = await Promise.race([navigator.serviceWorker.ready, new Promise((_, reject) => window.setTimeout(() => reject(new Error("Service worker is not ready. Reload the app and retry; in-app reminders remain available.")), 10000))]), key = status.publicKey.replace(/-/g,"+").replace(/_/g,"/");
        const bytes = Uint8Array.from(atob(key.padEnd(Math.ceil(key.length/4)*4,"=")),c=>c.charCodeAt(0));
        const sub = await reg.pushManager.getSubscription() || await reg.pushManager.subscribe({userVisibleOnly:true,applicationServerKey:bytes});
        const json=sub.toJSON(); await F.api.post(base()+"/subscribe",{endpoint:json.endpoint,p256dh:json.keys.p256dh,auth:json.keys.auth});
        $("#push-result").text("Browser registered. Real due-reminder delivery still needs verification.");
      } catch(err) { $("#push-result").text(err.message); }
      finally { $("#push-enable").prop("disabled",Notification.permission==="denied"); }
    });
    $("#push-disable").on("click", async function () {
      $(this).prop("disabled",true);
      try {
        await F.api.post(base()+"/disable-push",{});
        if ("serviceWorker" in navigator) { const reg=await navigator.serviceWorker.getRegistration(), sub=await reg?.pushManager.getSubscription(); if(sub) await sub.unsubscribe(); }
        $("#push-result").text("Account push disabled; in-app reminders remain.");
      } catch(err) { $("#push-result").text(err.message+" Retry to finish disabling."); }
      finally { $(this).prop("disabled",false); }
    });
    $("#reminder-refresh").on("click",()=>{load();setup();});
    $("#reminder-prev").on("click",()=>{page--;load();}); $("#reminder-next").on("click",()=>{page++;load();});
    load();setup();
  }
  F.notifications={render,watchBadge};
})(window);
