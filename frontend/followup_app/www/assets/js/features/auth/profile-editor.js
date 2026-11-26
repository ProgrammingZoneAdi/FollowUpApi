(function (window) {
  "use strict";
  const F = window.FollowUp;
  function payload(values) {
    const name = (values.name || "").trim();
    if (!name || name.length > 150) throw new Error("Name is required (maximum 150 characters).");
    return { name };
  }
  function update(values) {
    return F.api.patch("/api/auth/me", payload(values));
  }
  function mount(root, user, onSaved) {
    root.html(`<button class="button button-secondary profile-edit" type="button">Edit my name</button>
      <form class="login-form profile-edit-form" hidden><p>Only your display name can be changed here. Email and mobile remain unchanged.</p>
        <label class="form-group"><span class="form-label">Name</span><input class="field" name="name" autocomplete="name" maxlength="150" required /></label>
        <div class="toolbar"><button class="button button-primary" type="submit">Save name</button><button class="button button-secondary profile-cancel" type="button">Cancel</button></div>
        <p class="profile-edit-state" role="status" aria-live="polite"></p><p class="profile-edit-error" role="alert" hidden></p></form>`);
    const form = root.find("form"), input = form.find('[name="name"]'), error = root.find(".profile-edit-error"), message = root.find(".profile-edit-state");
    let editing = false, saving = false;
    const canLeave = () => !saving && (!editing || input.val() === user.name || window.confirm("Discard unsaved profile changes?"));
    root.find(".profile-edit").on("click", function () {
      input.val(user.name); editing = true; form.prop("hidden", false); $(this).prop("hidden", true);
    });
    root.find(".profile-cancel").on("click", () => {
      if (!canLeave()) return;
      editing = false; form.prop("hidden", true); error.text("").prop("hidden", true); message.text(""); root.find(".profile-edit").prop("hidden", false);
    });
    form.on("submit", function (event) {
      event.preventDefault(); if (saving || !this.reportValidity()) return;
      const session = F.storage.getSession();
      if (!session) { F.router.navigate("/login"); return; }
      if (session.user.user_id !== user.user_id) { error.text("Your account has changed. Refresh the profile before editing.").prop("hidden", false); return; }
      const current = () => root[0].isConnected && F.storage.getToken() === session.access_token;
      let body;
      error.text("").prop("hidden", true);
      try { body = payload({ name: input.val() }); } catch (failure) { error.text(failure.message).prop("hidden", false); return; }
      if (body.name === user.name) { message.text("No name changes to save."); return; }
      saving = true; form.find("input, button").prop("disabled", true); message.text("Saving name…");
      F.api.patch("/api/auth/me", body).done(result => {
        if (!current()) return;
        if (!result || result.user_id !== user.user_id || !["name", "email", "mobile"].every(key => typeof result[key] === "string")) {
          error.text("Unexpected response. Your name may have saved; refresh the profile before retrying.").prop("hidden", false); return;
        }
        saving = false; editing = false;
        let notice = "Profile name updated successfully.";
        try { F.storage.updateProfile(result, session.access_token); }
        catch { notice += " Sign in again to refresh your cached profile."; }
        $("#profile-button .avatar-label").text(result.name);
        $("#profile-button .avatar").text(result.name.split(/\s+/).slice(0, 2).map(part => part.charAt(0)).join("").toUpperCase());
        F.toast(notice); onSaved(result);
      }).fail(failure => {
        if (current()) error.text(`${failure.message || "Unable to update profile."} If the connection was interrupted, refresh your profile before retrying.`).prop("hidden", false);
      }).always(() => {
        saving = false;
        if (current()) { form.find("input, button").prop("disabled", false); message.text(""); }
      });
    });
    return { canLeave };
  }
  F.profileEditor = { payload, update, mount };
})(window);
