(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const company = () => F.storage.getCompany();
  const base = () => `/api/companies/${company().company_id}/education`;
  const get = path => F.api.get(base() + path);
  const date = value => value ? window.FollowUp.dates.timestamp(value) : "Not scheduled";
  const calendarDate = value => { const p = Object.fromEntries(new Intl.DateTimeFormat("en", { timeZone:F.instituteTimeZone || "Asia/Kolkata", year:"numeric", month:"2-digit", day:"2-digit" }).formatToParts(new Date(value)).map(x => [x.type,x.value])); return `${p.year}-${p.month}-${p.day}`; };
  const local = value => { const d = new Date(value); return new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 16); };
  const options = (items, selected) => items.map(x => `<option value="${e(x.id)}" ${String(x.id) === String(selected) ? "selected" : ""}>${e(x.name)}</option>`).join("");
  const field = (label, name, type, value = "", extra = "") => `<label class="form-group"><span class="form-label">${e(label)}</span><input class="field" name="${name}" type="${type}" value="${e(value)}" ${extra} /></label>`;
  const select = (label, name, items, value) => `<label class="form-group"><span class="form-label">${e(label)}</span><select class="field" name="${name}" required>${options(items, value)}</select></label>`;
  const states = names => names.map(x => ({ id: x, name: x }));
  const pendingMemory = new Map();
  function editor(title, fields, path, build, after, opener, contextId = "") {
    const pendingKey = `followup.education.${F.storage.getUser().user_id}.${company().company_id}.${path}.${contextId}`;
    let pending = pendingMemory.get(pendingKey), busy = false;
    try { pending = JSON.parse(sessionStorage.getItem(pendingKey)) || pending; } catch { /* Memory fallback. */ }
    function remember(value) { pending = value; pendingMemory.set(pendingKey, value); try { if (value) sessionStorage.setItem(pendingKey, JSON.stringify(value)); else sessionStorage.removeItem(pendingKey); } catch { /* Memory fallback. */ } }
    const dialog = $(`<dialog class="dialog outcome-drawer" aria-labelledby="education-title"><header class="dialog-header"><h2 id="education-title">${e(title)}</h2><button type="button" class="icon-button edu-close" aria-label="Close form">${F.ui.icon("close")}</button></header><div class="dialog-body"><form class="login-form">${fields}<p class="edu-error" role="alert" tabindex="-1" hidden></p><p class="edu-pending" role="status"></p><button class="button button-primary" type="submit">Save</button></form></div></dialog>`).appendTo("body");
    const form = dialog.find("form"), error = dialog.find(".edu-error");
    function lock() { form.find("input,select").prop("disabled", busy || !!pending); form.find("button").prop("disabled", busy); dialog.find(".edu-pending").text(pending ? "An earlier request may have completed. Save retries its exact data safely; fields remain locked until reconciled." : ""); }
    form.on("submit", async function (event) {
      event.preventDefault(); if (busy || !this.reportValidity()) return;
      error.prop("hidden", true);
      try { if (!pending) remember({ ...build(Object.fromEntries(new FormData(this))), requestKey: crypto.randomUUID() }); }
      catch (failure) { error.text(failure.message).prop("hidden", false)[0].focus(); return; }
      busy = true; lock();
      try { await F.api.post(base() + path, pending); remember(null); dialog[0].close(); F.toast("Saved. History retained."); after(); }
      catch (failure) { if ([400,403,404,409].includes(failure.status)) remember(null); error.text(failure.message + (failure.status === 409 ? " Close this form, refresh and review the latest record before trying again." : "")).prop("hidden", false)[0].focus(); }
      finally { busy = false; lock(); }
    });
    dialog.find(".edu-close").on("click", () => { if (!busy) dialog[0].close(); });
    dialog.on("cancel", ev => { if (busy) ev.preventDefault(); });
    dialog.on("close", () => { dialog.remove(); if (opener?.isConnected) opener.focus(); });
    dialog[0].showModal(); lock();
  }
  function book(catalog, detail, booking, after, opener) {
    const id = booking?.id, intakeId = booking?.intakeId || detail.intakeId;
    const intake = catalog.intakes.find(x => x.id === intakeId);
    if (!intake) { F.toast("Select an intake for this enquiry first.", "error"); return; }
    const counsellors = catalog.manager ? catalog.counsellors : catalog.counsellors.filter(x => x.id === F.storage.getUser().user_id);
    const fields = `<p>${e(detail.leadName)} · ${e(intake.name)}. Capacity ${intake.demoCapacity} per identical group session. Times below use your device timezone.</p>`
      + select("Counsellor", "counsellorId", counsellors, booking?.counsellorId)
      + field("Starts (device local time)", "starts", "datetime-local", booking ? local(booking.startsAt) : "", "required")
      + field("Ends (device local time)", "ends", "datetime-local", booking ? local(booking.endsAt) : "", "required")
      + field("Location or meeting link", "location", "text", booking?.location || "", 'required maxlength="500"')
      + '<p>Rescheduling replaces old reminders. In-app delivery follows institute working hours; browser push needs setup and permission.</p>';
    editor(id ? "Reschedule demo" : "Book demo", fields, "/demos" + (id ? "/" + id : ""), v => ({ leadId: detail.leadId, intakeId, counsellorId: v.counsellorId,
      startsAt: new Date(v.starts).toISOString(), endsAt: new Date(v.ends).toISOString(), location: v.location, outcome: "Booked", version: booking?.version || 0 }), after, opener, detail.leadId);
  }
  function outcome(booking, value, after, opener) {
    editor("Demo: " + value, `<p>${e(value)} for ${e(date(booking.startsAt))}? This is not admission or payment confirmation.</p>`, "/demos/" + booking.id,
      () => ({ leadId: booking.leadId, intakeId: booking.intakeId, counsellorId: booking.counsellorId, startsAt: booking.startsAt, endsAt: booking.endsAt,
        location: booking.location, outcome: value, version: booking.version }), after, opener);
  }
  function bookingCard(b, student, extra = "") {
    return `<article class="workspace-card demo-booking"><h3 class="directory-entry">${F.ui.avatar(student)}<a href="#/leads/${b.leadId}">${e(student)}</a></h3><p>${e(date(b.startsAt))} – ${e(date(b.endsAt))}</p><p>${e(b.location)} · ${F.ui.badge(b.outcome)}</p>${extra}<div class="transfer-actions">${["Booked", "No-show"].includes(b.outcome) ? `<button class="button button-secondary" data-reschedule="${b.id}">Reschedule</button><button class="button button-danger" data-cancel="${b.id}">Cancel demo</button>` : ""}${b.outcome === "Booked" ? `<button class="button button-primary" data-attend="${b.id}">Attended</button><button class="button button-secondary" data-missed="${b.id}">No-show</button>` : ""}</div></article>`;
  }
  function wire(root, bookings, catalog, load, detail) {
    root.find("[data-reschedule]").on("click", async function () { const b = bookings.find(x => x.id === this.dataset.reschedule); try { book(catalog, detail || await get("/enquiries/" + b.leadId), b, load, this); } catch (failure) { F.toast(failure.message, "error"); } });
    [["cancel", "Cancelled"], ["attend", "Attended"], ["missed", "No-show"]].forEach(([action, label]) => root.find(`[data-${action}]`).on("click", function () { outcome(bookings.find(x => x.id === this.dataset[action]), label, load, this); }));
  }
  function detail(root, tenant, leadId) {
    async function load() {
      root.html('<p role="status">Loading demos and admission…</p>');
      try {
        const [d, c] = await Promise.all([get("/enquiries/" + leadId), get("/catalog")]); if (!root[0].isConnected) return;
        const intake = c.intakes.find(x => x.id === d.intakeId);
        root.html(`<h3>Demos & admission</h3><p><strong>Education:</strong> ${e(d.stage)} · <strong>Sales status:</strong> ${e(d.status)}</p><p><strong>Intake:</strong> ${e(intake?.name || "Not selected")} · <strong>Next action:</strong> ${e(date(d.nextFollowUpDate))}</p><p>${e(d.payment)}</p><div class="transfer-actions"><button class="button button-secondary edu-plan">Choose intake / stage</button><button class="button button-primary edu-book">Book demo</button>${d.manager ? '<button class="button button-secondary edu-admission">Admission / fee commitment</button>' : ""}<button class="button button-secondary edu-refresh">Refresh</button></div>${d.admission ? `<div class="panel panel-body"><strong>Admission ${e(d.admission.state)}</strong><p>Agreed fee: ${new Intl.NumberFormat("en-IN", {style:"currency",currency:"INR"}).format(d.admission.agreedFeePaise/100)} (not collected money)</p><p>Admission date: ${e(F.dates.day(d.admission.admissionDate, undefined, "Not confirmed"))}</p></div>` : '<p>No verified admission yet.</p>'}<div class="edu-bookings">${d.bookings.length ? d.bookings.map(b => bookingCard(b, d.leadName)).join("") : '<p>No demos booked yet.</p>'}</div>`);
        root.find(".edu-refresh").on("click", load);
        root.find(".edu-plan").on("click", function () {
          const choices = c.intakes.filter(x => x.courseId === d.courseId && (x.state === "Active" || x.id === d.intakeId)).map(x => ({id:x.id,name:x.name + " · " + x.state}));
          editor("Intake & education stage", select("Intake", "intakeId", choices, d.intakeId) + select("Education stage", "stage", states(c.stages), d.stage) + '<p>Changing stage can update sales status. Attendance and payment are recorded separately.</p>', "/enquiries/" + leadId + "/plan", v => ({...v,expectedUpdatedOn:d.expectedUpdatedOn}), load, this);
        });
        root.find(".edu-book").on("click", function () { book(c, d, null, load, this); });
        root.find(".edu-admission").on("click", function () {
          if (!d.applicantId || !d.intakeId) { F.toast("Review applicant identity and select an intake first.", "error"); return; }
          const a = d.admission;
          editor("Admission / fee commitment", `<p>Applicant: ${e(d.leadName)} · Intake: ${e(intake?.name)}. Confirming does not record payment.</p>`
            + field("Agreed fee (INR)", "fee", "text", a ? (a.agreedFeePaise/100).toFixed(2) : "", 'required inputmode="decimal"')
            + select("Action", "action", states(["Save pending", "Confirm admission"]))
            + field("Admission date (required to confirm)", "date", "date", a?.admissionDate || "")
            + '<label><input type="checkbox" required /> I reviewed the applicant, course/intake and fee commitment.</label>', "/enquiries/" + leadId + "/admission", v => {
              if (!/^\d{1,9}(\.\d{1,2})?$/.test(v.fee)) throw new Error("Enter a non-negative INR amount with at most two decimal places.");
              const [rupees, paise = ""] = v.fee.split(".");
              return { applicantId:d.applicantId,intakeId:d.intakeId,agreedFeePaise:Number(rupees)*100+Number(paise.padEnd(2,"0")),confirm:v.action === "Confirm admission",admissionDate:v.date || null,version:a?.version || 0 };
            }, load, this);
        });
        wire(root.find(".edu-bookings"), d.bookings, c, load, d);
      } catch (failure) { root.html(`<p role="alert">${e(failure.message)}</p><button class="button button-secondary edu-retry">Retry</button>`); root.find(".edu-retry").on("click", load); }
    }
    load();
  }
  function agenda() {
    const key = "demos." + F.storage.getUser().user_id + "." + company().company_id, saved = F.ui.readContext(key);
    let mode = saved.mode || "List", start = saved.start || calendarDate(new Date()), page = saved.page || 1;
    F.shell.render({title:"Demos",subtitle:"Bookings, attendance and no-show recovery — separate from admissions.",content:`<section class="panel panel-body"><form class="transfer-actions edu-filters">${field("Week starting (institute timezone)","start","date",start,"required")}${select("View","mode",states(["List","Week","No-show recovery"]),mode)}<button class="button button-primary">Apply</button><a href="#/intakes">Manage course intakes</a></form><p class="edu-status" role="status"></p><div class="edu-results"></div><div class="transfer-actions"><button class="button button-secondary edu-prev">Previous</button><span class="edu-page"></span><button class="button button-secondary edu-next">Next</button></div></section>`});
    const root = $(".edu-results"), status = $(".edu-status"); let seq = 0;
    async function load() {
      const n = ++seq; status.text("Loading demo agenda…");
      range.prop("hidden", mode==="No-show recovery").find("h2").text(F.dates.day(start)+" – "+F.dates.day(offset(6)));
      try {
        F.ui.saveContext(key,{mode,start,page});
        const [data,catalog] = await Promise.all([get("/week?" + new URLSearchParams({start,recovery:mode === "No-show recovery",page})),get("/catalog")]);
        if (n !== seq || !root[0].isConnected) return; F.instituteTimeZone = data.timeZone;
        status.text(`${data.total} demos · ${data.timeZone}. ${mode==="No-show recovery"?"All unresolved no-shows.":"Book from an enquiry’s Demos section."}`);
        root.toggleClass("demo-week", mode === "Week");
        const card = x => bookingCard(x.booking,x.student,`<p>${e(x.course)} · ${e(x.intake)} · ${e(x.counsellor)}</p><p>Education: ${e(x.stage || (x.leadStatus === "Won" ? "Legacy won / unverified" : "Not reviewed"))} · Next action: ${e(date(x.nextAction))}</p>`);
        if (mode === "Week") {
          const dateKey = calendarDate;
          root.html(Array.from({length:7},(_,i) => { const day = new Date(start+"T12:00:00Z"); day.setUTCDate(day.getUTCDate()+i); const key=day.toISOString().slice(0,10); const rows=data.rows.filter(x=>dateKey(x.booking.startsAt)===key); return `<section><h3>${e(F.dates.day(key))}</h3>${rows.length?rows.map(card).join(""):'<p>No demos on this page</p>'}</section>`; }).join(""));
        } else root.html(data.rows.length ? data.rows.map((row,i,rows)=> (i && calendarDate(rows[i-1].booking.startsAt)===calendarDate(row.booking.startsAt)?"":"<h3>"+e(F.dates.day(row.booking.startsAt))+"</h3>")+card(row)).join("") : '<div class="empty-state">' + F.ui.icon("today") + '<h3>No demos in this view</h3><p>Choose another week or book from an enquiry.</p><a class="button button-secondary" href="#/leads">Browse enquiries</a></div>');
        $(".edu-page").text(`Page ${page} of ${Math.max(1,Math.ceil(data.total/20))}`); $(".edu-prev").prop("disabled",page<=1); $(".edu-next").prop("disabled",page*20>=data.total);
        wire(root,data.rows.map(x=>x.booking),catalog,load);
      } catch (failure) { status.text(failure.message + " Apply filters to retry. Previously shown results may be stale."); }
    }
    const view=$(".edu-filters [name=mode]"), modes=$('<div class="segments" aria-label="Agenda view"></div>');
    view.closest("label").prop("hidden",true);
    view.find("option").each(function(){modes.append($('<button type="button" class="button">').text(this.value==="List"?"Agenda":this.text).attr("aria-pressed",String(this.selected)).on("click",()=>{
      view.val(this.value);modes.children().attr("aria-pressed","false").eq(this.index).attr("aria-pressed","true");$(".edu-filters").trigger("submit");
    }));});
    const range=$('<div class="week-range"><h2></h2><button class="button button-secondary" data-shift="-7">Previous week</button><button class="button button-secondary" data-shift="0">Today</button><button class="button button-secondary" data-shift="7">Next week</button></div>');
    $(".edu-filters").before(modes,range);
    function offset(days) {
      const day=new Date(start+"T12:00:00Z");
      day.setUTCDate(day.getUTCDate()+days);
      return day.toISOString().slice(0,10);
    }
    range.on("click","button",function(){
      const days=Number(this.dataset.shift);
      $(".edu-filters [name=start]").val(days ? offset(days) : calendarDate(new Date()));
      $(".edu-filters").trigger("submit");
    });
    $(".edu-filters").on("submit",function(ev){ev.preventDefault();F.drafts?.clean(this);const v=Object.fromEntries(new FormData(this));start=v.start;mode=v.mode;page=1;load();});
    $(".edu-prev").on("click",()=>{page--;load();}); $(".edu-next").on("click",()=>{page++;load();}); load();
  }
  function intakes() {
    F.shell.render({title:"Course intakes",subtitle:"Closed intakes retain history. No timetable or LMS.",content:'<section class="panel panel-body" id="intake-list"></section>'});
    const root=$("#intake-list");
    async function load() {
      root.html('<p role="status">Loading intakes…</p>');
      try {
        const c=await get("/catalog"); if(!root[0].isConnected)return;
        root.html(`<div class="transfer-actions">${c.manager?'<button class="button button-primary intake-new">Create intake</button>':""}<a href="#/courses">Courses</a><a href="#/demos">Demo agenda</a></div>${c.intakes.length?c.intakes.map(x=>`<article class="workspace-card"><h3>${e(x.name)}</h3><p>${e(c.courses.find(y=>y.id===x.courseId)?.name)} · ${e(x.state)} · ${e(F.dates.day(x.startsOn))} – ${e(F.dates.day(x.endsOn, undefined, "Open ended"))}</p><p>Demo capacity per group session: ${x.demoCapacity}</p>${c.manager?`<button class="button button-secondary" data-intake="${x.id}">Edit intake</button>`:""}</article>`).join(""):'<p>No intakes yet. An Owner/Admin can create one.</p>'}`);
        function edit(item,opener){editor(item?"Edit intake":"Create intake",select("Course","courseId",c.courses,item?.courseId)+field("Intake name","name","text",item?.name || "",'required maxlength="120"')+field("Starts on","startsOn","date",item?.startsOn || "","required")+field("Ends on (optional)","endsOn","date",item?.endsOn || "")+select("State","state",states(["Active","Closed"]),item?.state)+field("Demo group capacity","demoCapacity","number",item?.demoCapacity || 1,'required min="1" max="500"'),"/intakes"+(item?"/"+item.id:""),v=>({...v,endsOn:v.endsOn||null,demoCapacity:Number(v.demoCapacity),version:item?.version||0}),load,opener);}
        root.find(".intake-new").on("click",function(){edit(null,this);});root.find("[data-intake]").on("click",function(){edit(c.intakes.find(x=>x.id===this.dataset.intake),this);});
      }catch(failure){root.html(`<p role="alert">${e(failure.message)}</p><button class="button button-secondary retry">Retry</button>`);root.find(".retry").on("click",load);}
    } load();
  }
  F.education = { detail, agenda, intakes };
})(window);
