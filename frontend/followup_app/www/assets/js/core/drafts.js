(function (window) {
  "use strict";
  const F = window.FollowUp, forms = new Map(); let leaving;
  const prefix = "followup.draft.v1.";
  const values = form => Array.from(form.elements).filter(x => x.name && !["file","submit","button"].includes(x.type)).map(x => [x.name,x.type === "checkbox" || x.type === "radio" ? x.checked : x.value]);
  const key = form => prefix + F.storage.getUser().user_id + "." + F.storage.getCompany()?.company_id + "." + form.dataset.draftId;
  function clean(form) { forms.delete(form); }
  function dirty() { for(const form of forms.keys())if(!form.isConnected)forms.delete(form);return [...forms].filter(([f,v])=>JSON.stringify(values(f))!==v).map(([f])=>f); }
  function restoreValues(form, rows) { for(const [name,value] of rows){const field=Array.from(form.elements).find(x=>x.name===name);if(!field)continue;if(field.type==="checkbox"||field.type==="radio")field.checked=value;else field.value=value;} }
  function discard(form) { const original=forms.get(form);if(original)restoreValues(form,JSON.parse(original));forms.delete(form);if(form.dataset.draftId)sessionStorage.removeItem(key(form)); }
  function forget(form) { clean(form);if(form.dataset.draftId)sessionStorage.removeItem(key(form)); }
  function recover(form) {
    if(!form.dataset.draftId)return false;
    try { const saved=JSON.parse(sessionStorage.getItem(key(form)));if(!saved)return false;
      if(saved.expires<Date.now()){sessionStorage.removeItem(key(form));return false;}
      forms.set(form,JSON.stringify(values(form))); restoreValues(form,saved.values);return true;
    } catch { return false; }
  }
  function confirmLeave() {
    const changed=dirty();if(!changed.length)return Promise.resolve(true);if(leaving)return leaving;
    const persist=changed.every(f=>f.dataset.draftId && !f.querySelector('input[type="password"]'));
    leaving=new Promise(resolve=>{
      const opener=document.activeElement, dialog=document.createElement("dialog");dialog.className="dialog";dialog.setAttribute("aria-labelledby","leave-title");
      dialog.innerHTML='<div class="dialog-body"><h2 id="leave-title">Unsaved changes</h2><p>Stay to finish your changes, or discard them. Saved local drafts are not server submissions. Submitted payments/messages are recovered separately from the server.</p><p role="alert"></p><div class="transfer-actions">'+(persist?'<button class="button button-primary" data-choice="save">Save draft & leave</button>':'')+'<button class="button button-secondary" data-choice="discard">Discard & leave</button><button class="button button-secondary" data-choice="stay" autofocus>Stay</button></div></div>';
      document.body.append(dialog);
      function finish(ok){dialog.close();dialog.remove();leaving=null;if(!ok&&opener?.isConnected)opener.focus();resolve(ok);}
      dialog.addEventListener("cancel",e=>{e.preventDefault();finish(false);});
      dialog.addEventListener("click",e=>{const choice=e.target.dataset.choice;if(!choice)return;if(choice==="stay"){finish(false);return;}
        if(changed.some(f=>f.getAttribute("aria-busy")==="true"||f.dataset.busy==="yes")){dialog.querySelector('[role="alert"]').textContent="A request is processing. Wait for its result before leaving.";return;}
        try { for(const form of changed){if(choice==="save"){sessionStorage.setItem(key(form),JSON.stringify({expires:Date.now()+4*60*60*1000,values:values(form)}));clean(form);}else discard(form);}finish(true); }
        catch {dialog.querySelector('[role="alert"]').textContent="Local draft storage is unavailable. Stay and finish, or explicitly discard.";}
      });dialog.showModal();
    });return leaving;
  }
  document.addEventListener("focusin", event => {
    const form = event.target.form;
    // Read-only filters are navigation controls, never a record to save or discard.
    if (!form || form.hasAttribute?.("data-filter-only")) return;
    if (F.storage.getToken() && !forms.has(form)) forms.set(form, JSON.stringify(values(form)));
  });
  document.addEventListener("reset",e=>{if(e.target.tagName==="FORM")clean(e.target);});
  window.addEventListener("beforeunload",e=>{if(dirty().length){e.preventDefault();e.returnValue="";}});
  F.drafts={confirmLeave,dirty,clean,forget,recover,clear:()=>forms.clear()};
})(window);
