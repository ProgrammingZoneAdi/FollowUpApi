(function (window) {
  "use strict";
  const F = window.FollowUp, e = F.escapeHtml;
  const base = () => "/api/companies/" + F.storage.getCompany().company_id + "/capture";
  const options = (items, selected) => items.map(x => '<option value="' + e(x.id) + '" ' + (String(x.id) === String(selected) ? "selected" : "") + '>' + e(x.name) + '</option>').join("");
  const field = (label, name, value = "", type = "text", extra = "") => '<label class="form-group"><span class="form-label">' + e(label) + '</span><input class="field" name="' + name + '" type="' + type + '" value="' + e(value) + '" ' + extra + ' /></label>';
  function publicRequest(key, method, data) {
    return $.ajax({ url: F.config.apiBaseUrl.replace(/\/+$/,"") + "/api/public/enquiry-forms/" + encodeURIComponent(key) + (method === "POST" ? "/submissions" : "/"), method, contentType:"application/json",dataType:"json",timeout:20000,data:data ? JSON.stringify(data) : undefined })
      .then(r => r.data, xhr => { const err = new Error(xhr.responseJSON?.message || (xhr.status === 0 ? "Connection interrupted. Retry the same submission when online." : "Request could not be processed. Please retry.")); err.status=xhr.status; return $.Deferred().reject(err).promise(); });
  }
  async function publicForm() {
    const key = new URLSearchParams(window.location.hash.split("?")[1] || "").get("form");
    const storageKey="followup.capture.pending."+key;
    let pending; try { pending=JSON.parse(sessionStorage.getItem(storageKey)); } catch { /* Memory-only fallback. */ }
    $("#app").html('<main class="capture-public"><a class="capture-wordmark" href="#/login">AdmitOrbit · Enquiry</a><section class="panel panel-body"><p id="capture-state" role="status">Loading enquiry form…</p><div id="capture-public-content"></div></section></main>');
    if (!key) { $("#capture-state").text("This enquiry link is incomplete. Please ask the institute for a new link."); return; }
    try {
      const data = await publicRequest(key,"GET");
      $("#capture-state").text("");
      $("#capture-public-content").html('<p class="capture-institute">' + e(data.brandName) + '</p><h1>' + e(data.title) + '</h1><p>' + e(data.description) + '</p><form class="login-form" id="capture-submit"><h2>Student & contact</h2>' +
        field("Student name","name",pending?.name || "","text",'required maxlength="150" autocomplete="name"') +
        field("Student / parent phone","phone",pending?.phone || "","tel",'required maxlength="50" autocomplete="tel"') +
        '<p>Use a country code for numbers outside ' + e(data.region) + '. A shared parent number does not combine students.</p><label class="form-group"><span class="form-label">Whose number is this?</span><select class="field" name="relationship">' + options(["Self","Parent","Guardian"].map(x=>({id:x,name:x})),pending?.relationship || "Self") + '</select></label>' +
        '<h2>Course interest</h2><label class="form-group"><span class="form-label">Course</span><select class="field" name="courseId" required><option value="">Choose a course</option>' + options(data.courses,pending?.courseId) + '</select></label>' +
        (data.allowIntake ? '<label class="form-group"><span class="form-label">Intake (optional)</span><select class="field" name="intakeId"></select></label>' : "") +
        (data.allowEmail ? field("Email (optional)","email",pending?.email || "","email",'maxlength="254" autocomplete="email"') : "") +
        '<label class="capture-trap" aria-hidden="true">Leave this field blank<input name="website" tabindex="-1" autocomplete="off" /></label><label class="checkbox-row"><input type="checkbox" name="contactPermission" required ' + (pending?.contactPermission ? "checked" : "") + ' /><span>' + e(data.consentText) + '</span></label><p>General contact permission does not grant WhatsApp or marketing permission.</p>' + (data.allowWhatsApp ? '<label class="checkbox-row"><input type="checkbox" name="whatsAppPermission" ' + (pending?.whatsAppPermission ? "checked" : "") + ' /><span>' + e(data.whatsAppConsentText) + '</span></label>' : "") + '<p id="capture-error" role="alert" tabindex="-1"></p><p id="capture-pending" role="status"></p><button class="button button-primary" type="submit">Send enquiry</button></form>');
      const form=$("#capture-submit"); let busy=false;
      function intakes() { form.find('[name="intakeId"]').html('<option value="">Not sure yet</option>'+options(data.intakes.filter(x=>x.courseId===form.find('[name="courseId"]').val()),pending?.intakeId)); }
      form.find('[name="courseId"]').on("change",intakes);intakes();
      function lock() { form.find("input,select").prop("disabled",busy || !!pending);form.find('button').prop("disabled",busy || !data.courses.length);$("#capture-pending").text(pending ? "A previous request may have completed. Retry sends exactly the same details; fields stay locked until its result is known." : ""); }
      function remember(value) { pending=value;try { if(value)sessionStorage.setItem(storageKey,JSON.stringify(value));else sessionStorage.removeItem(storageKey); } catch { /* Exact retry retained in memory. */ } }
      form.on("submit",async function(ev){
        ev.preventDefault();if(busy || !pending && !this.reportValidity())return;
        if(!pending){const v=Object.fromEntries(new FormData(this));remember({eventKey:crypto.randomUUID(),challenge:data.challenge,name:v.name,phone:v.phone,courseId:v.courseId,intakeId:v.intakeId||null,email:v.email||"",relationship:v.relationship,contactPermission:v.contactPermission==="on",whatsAppPermission:v.whatsAppPermission==="on",website:v.website||""});}
        busy=true;lock();$("#capture-error").text("");
        try { const result=await publicRequest(key,"POST",pending);remember(null);$("#capture-public-content").html('<h1>Thank you</h1><p role="status">' + e(result.message) + '</p><p>This is an enquiry, not admission or payment confirmation.</p><button class="button button-secondary" id="capture-another">Enquire about another course or student</button>');$("#capture-another").on("click",publicForm); }
        catch(err){
          if([400,404,409,429].includes(err.status))remember(null);
          if(err.status===400){
            try { const refreshed=await publicRequest(key,"GET");data.challenge=refreshed.challenge; }
            catch { /* Keep the entered fields; the visible error still explains retry/reload. */ }
          }
          $("#capture-error").text(err.message)[0].focus();
        }
        finally{busy=false;lock();}
      });
      lock();
      if(!data.courses.length)$("#capture-error").text("No courses are currently open. Please contact the institute.");
    }catch(err){$("#capture-state").text(err.message);$("#capture-public-content").html('<button class="button button-secondary" id="capture-reload">Reload form</button>');$("#capture-reload").on("click",publicForm);}
  }
  function dialog(title,body,submit,after){
    const opener=document.activeElement;
    const root=$('<dialog class="dialog outcome-drawer"><header class="dialog-header"><h2>'+e(title)+'</h2><button type="button" class="icon-button capture-close" aria-label="Close form">'+F.ui.icon("close")+'</button></header><div class="dialog-body"><form class="login-form">'+body+'<p class="capture-error" role="alert" tabindex="-1"></p><button class="button button-primary" type="submit">Save</button></form></div></dialog>').appendTo("body");
    let busy=false;const form=root.find("form");
    form.on("submit",async function(ev){ev.preventDefault();if(busy||!this.reportValidity())return;busy=true;form.find("button").prop("disabled",true);try{await submit(new FormData(this),root);root[0].close();after();}catch(err){root.find(".capture-error").text(err.message)[0].focus();}finally{busy=false;form.find("button").prop("disabled",false);}});
    root.find(".capture-close").on("click",()=>{if(!busy)root[0].close();});root.on("cancel",ev=>{if(busy)ev.preventDefault();});
    root.on("close",()=>{root.remove();if(opener?.isConnected)opener.focus();});root[0].showModal();return root;
  }
  async function render() {
    if(String(F.storage.getCompany()?.role).toLowerCase()!=="owner"){F.shell.render({title:"Enquiry capture",content:'<section class="panel panel-body"><h2>Owner access required</h2><p>Ask the institute owner to configure public capture.</p></section>'});return;}
    F.shell.render({title:"Enquiry capture",subtitle:"Website and QR enquiries, assignment and review",content:'<section class="panel panel-body"><div class="transfer-actions"><h2>Public forms</h2><button class="button button-primary" id="capture-create" disabled>Create form</button><button class="button button-secondary" id="capture-refresh">Refresh</button></div><p id="capture-owner-state" role="status">Loading…</p><div id="capture-forms"></div></section><section class="panel panel-body"><h2>Capture health & review</h2><p>Meta Lead Ads: deferred — not connected.</p><p id="capture-health" role="status"></p><a href="#/today?queue=unassigned">Open Today workspace for unassigned enquiries</a><div id="capture-events"></div><div class="transfer-actions"><button class="button button-secondary" id="capture-prev">Previous</button><span id="capture-page"></span><button class="button button-secondary" id="capture-next">Next</button></div></section>'});
    let catalog,forms=[],page=1;
    async function load(){
      try {
        [catalog,forms]=await Promise.all([F.api.get(base()+"/catalog"),F.api.get(base()+"/forms")]);
        $("#capture-create").prop("disabled",!catalog.courses.length||!catalog.sources.length);
        $("#capture-owner-state").text(!catalog.courses.length||!catalog.sources.length ? "Create an active course and lead source before creating a form." : forms.length+" form(s). Public links must be deployed before sharing externally.");
        $("#capture-forms").html(forms.length?forms.map(f=>'<article class="workspace-card"><h3>'+e(f.title)+'</h3><p>'+e(f.brandName)+' · '+(f.active?"Open":"Closed")+' · '+e(f.campaign||"No campaign label")+'</p><p>'+e(f.setup)+'</p>'+(f.url?'<label class="form-group"><span class="form-label">Shareable link</span><input class="field" readonly value="'+e(f.url)+'" /></label><div class="transfer-actions"><a class="button button-secondary" href="'+e(f.url)+'" target="_blank" rel="noopener">Open public form</a><a class="button button-secondary" href="'+e(F.config.apiBaseUrl.replace(/\/+$/,"")+"/api/public/enquiry-forms/"+f.publicKey+"/qr.svg")+'" target="_blank" rel="noopener">Open QR</a></div>':"")+'<button class="button button-secondary" data-edit-form="'+f.id+'">Branding, fields & assignment</button></article>').join(""):'<p>No public forms yet. Create one to start capturing enquiries.</p>');
        $("[data-edit-form]").on("click",function(){edit(forms.find(f=>f.id===this.dataset.editForm));});
        await events();
      }catch(err){$("#capture-owner-state").text(err.message+" Use Refresh to retry.");}
    }
    function edit(f){
      const selected=f?.courseIds || [];
      const body=field("Form title","title",f?.title||"Request course information","text",'required maxlength="100"')+field("Institute / brand name","brandName",f?.brandName||F.storage.getUser().company||"","text",'required maxlength="100"')+
        '<label class="checkbox-row"><input type="checkbox" name="allowWhatsApp" '+(f?.allowWhatsApp?'checked':'')+' /> Offer optional WhatsApp Utility acknowledgement and follow-up consent (not marketing)</label>'+field("Introduction","description",f?.description||"Tell us what you would like to learn.","text",'maxlength="1000"')+field("Contact permission wording","consentText",f?.consentText||"I permit this institute to call me about this enquiry.","text",'required maxlength="500"')+
        '<label class="form-group"><span class="form-label">Original source</span><select class="field" name="sourceId" required>'+options(catalog.sources,f?.sourceId)+'</select></label>'+field("Campaign label (optional)","campaign",f?.campaign||"","text",'maxlength="150"')+
        '<fieldset><legend>Allowed courses</legend>'+catalog.courses.map(c=>'<label class="checkbox-row"><input type="checkbox" name="courseId" value="'+c.id+'" '+(selected.includes(c.id)?"checked":"")+' />'+e(c.name)+'</label>').join("")+'</fieldset>'+
        '<label class="checkbox-row"><input type="checkbox" name="allowIntake" '+(f?.allowIntake!==false?"checked":"")+' />Allow optional intake</label><label class="checkbox-row"><input type="checkbox" name="allowEmail" '+(f?.allowEmail?"checked":"")+' />Allow optional email</label><label class="checkbox-row"><input type="checkbox" name="active" '+(f?.active?"checked":"")+' />Open for public submissions</label><h3>Assignment teams</h3><p>One rule per course; a default rule is optional. Within a team, the active member with least open work is selected. No eligible member means visible Unassigned work.</p><div class="capture-rules"></div><button type="button" class="button button-secondary capture-add-rule">Add team rule</button>';
      const d=dialog(f?"Edit capture form":"Create capture form",body,async(v,root)=>{
        const rules=root.find(".capture-rule").toArray().map(row=>({courseId:$(row).find('[name="ruleCourse"]').val()||null,teamName:$(row).find('[name="teamName"]').val(),members:$(row).find('[name="member"]:checked').toArray().map(x=>x.value)}));
        const payload={version:f?.version||0,title:v.get("title"),brandName:v.get("brandName"),description:v.get("description"),consentText:v.get("consentText"),sourceId:v.get("sourceId"),campaign:v.get("campaign"),courseIds:v.getAll("courseId"),allowIntake:v.has("allowIntake"),allowEmail:v.has("allowEmail"),allowWhatsApp:v.has("allowWhatsApp"),active:v.has("active"),rules};
        if(f)await F.api.put(base()+"/forms/"+f.id,payload);else await F.api.post(base()+"/forms",payload);
      },load);
      function add(rule={}){const row=$('<fieldset class="capture-rule"><legend>Team rule</legend><label class="form-group"><span class="form-label">Course</span><select class="field" name="ruleCourse"><option value="">Default team</option>'+options(catalog.courses,rule.courseId)+'</select></label>'+field("Team name","teamName",rule.teamName||"","text",'required maxlength="80"')+catalog.members.map(m=>'<label class="checkbox-row"><input type="checkbox" name="member" value="'+m.id+'" '+(rule.members?.includes(m.id)?"checked":"")+' />'+e(m.name+" · "+m.role)+'</label>').join("")+'<button type="button" class="button button-secondary">Remove rule</button></fieldset>');row.find("button").on("click",()=>row.remove());d.find(".capture-rules").append(row);}
      (f?.rules||[]).forEach(add);d.find(".capture-add-rule").on("click",()=>add());
    }
    async function events(){
      try {
        const data=await F.api.get(base()+"/events?page="+page);
        $("#capture-health").text(data.total+" received · "+data.rejected+" rejected · "+data.unassigned+" currently unassigned. Last received: "+(data.lastReceived?window.FollowUp.dates.timestamp(data.lastReceived):"No submissions yet"));
        $("#capture-page").text("Page "+page);$("#capture-prev").prop("disabled",page===1);$("#capture-next").prop("disabled",page*20>=data.total);
        $("#capture-events").html(data.rows.length?data.rows.map(row=>{const request=JSON.parse(row.effectiveJson);return '<article class="workspace-card"><h3>'+e(request.name||"Rejected submission")+'</h3><p>'+e(row.state+" · "+row.originalSource+" · "+row.campaign)+'</p><p>'+e(row.result)+" "+e(row.whatsAppResult||"")+'</p><p>Received '+e(window.FollowUp.dates.timestamp(row.createdOn))+' · Contact permission: '+(row.contactPermission?"self-reported":"not given")+'</p>'+(row.leadId?'<a href="#/leads/'+row.leadId+'">Open enquiry / applicant review</a>':'')+(row.state==="Rejected"?'<button class="button button-secondary" data-recover="'+row.id+'">Review rejected event</button>':'')+'</article>';}).join(""):'<p>No capture events yet. Submit a test enquiry using an open public link.</p>');
        $("[data-recover]").on("click",function(){recover(data.rows.find(x=>x.id===this.dataset.recover));});
      }catch(err){$("#capture-health").text(err.message+" Refresh to retry.");}
    }
    function recover(item){
      const v=JSON.parse(item.effectiveJson);
      dialog("Review rejected enquiry",'<p>Original submission and attribution remain in the audit history. Recovery never supplies missing contact permission. Shared phones create separate applicants for review.</p><label class="form-group"><span class="form-label">Decision</span><select class="field" name="action"><option>Retry</option><option>Discard</option></select></label>'+field("Student name","name",v.name)+field("Phone","phone",v.phone)+field("Email","email",v.email||"","email")+
        '<label class="form-group"><span class="form-label">Course</span><select class="field" name="courseId">'+options(catalog.courses,v.courseId)+'</select></label><label class="form-group"><span class="form-label">Number belongs to</span><select class="field" name="relationship">'+options(["Self","Parent","Guardian"].map(x=>({id:x,name:x})),v.relationship)+'</select></label><label class="checkbox-row"><input type="checkbox" name="clearIntake" />Clear unavailable intake (otherwise preserve original)</label>'+field("Reason for decision","reason","","text",'required maxlength="500"'),async(data)=>{
          await F.api.post(base()+"/events/"+item.id+"/recover",{version:item.version,action:data.get("action"),reason:data.get("reason"),corrected:{...v,challenge:"",name:data.get("name"),phone:data.get("phone"),email:data.get("email"),courseId:data.get("courseId"),relationship:data.get("relationship"),intakeId:data.has("clearIntake")?null:v.intakeId,website:""}});
        },load);
    }
    $("#capture-create").on("click",()=>edit());$("#capture-refresh").on("click",load);
    $("#capture-prev").on("click",()=>{page--;events();});$("#capture-next").on("click",()=>{page++;events();});
    load();
  }
  F.capture={render,publicForm};
})(window);
