(function (window) {
  "use strict";
  const F = window.FollowUp;

  function payload(values) {
    const current = values.current_password || "", password = values.new_password || "";
    if (!current.trim() || !password.trim()) throw new Error("Current and new passwords are required.");
    if (password.length < 8 || password.length > 128) throw new Error("New password must contain 8 to 128 characters.");
    if (!/\p{Lu}/u.test(password) || !/\p{Ll}/u.test(password) || !/\p{Nd}/u.test(password) || !/[^\p{L}\p{Nd}]/u.test(password)) {
      throw new Error("New password must include uppercase, lowercase, number and special character.");
    }
    if (password === current) throw new Error("New password must be different from your current password.");
    if (password !== values.confirm_password) throw new Error("New password and confirmation do not match.");
    return { current_password: current, new_password: password };
  }

  function change(values) {
    return F.api.post("/api/auth/change-password", payload(values));
  }

  function mount(root) {
    const fields = [["current_password", "Current password", "current-password"], ["new_password", "New password", "new-password"], ["confirm_password", "Confirm new password", "new-password"]];
    root.html(`<section class="panel"><header class="panel-header"><h3>Change password</h3></header><div class="panel-body">
      <p>Use 8–128 characters with uppercase, lowercase, a number and a special character. Changing your password signs you out on all devices.</p>
      <form class="login-form password-change-form">${fields.map(([name, label, autocomplete]) => `<div class="form-group"><label class="form-label" for="change-${name}">${label}</label>
        <div class="password-field"><input class="field" id="change-${name}" name="${name}" type="password" autocomplete="${autocomplete}" ${name === "current_password" ? "" : 'minlength="8" maxlength="128"'} required />
          <button class="password-toggle" type="button" data-field="${name}" aria-label="Show ${label.toLowerCase()}" aria-controls="change-${name}" aria-pressed="false">
            <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12Z"/><circle cx="12" cy="12" r="3"/><path class="eye-slash" d="M3 3l18 18" hidden /></svg>
          </button></div></div>`).join("")}
        <div class="toolbar"><button class="button button-primary password-save" type="submit">Change password</button><button class="button button-secondary password-clear" type="button">Clear fields</button></div>
        <p class="password-state" role="status" aria-live="polite"></p><p class="password-error" role="alert" hidden></p>
      </form></div></section>`);
    const form = root.find("form"), message = root.find(".password-state"), error = root.find(".password-error");
    const controls = form.find("input, button"), button = root.find(".password-save");
    let saving = false;
    function clear() {
      form[0].reset(); form.find("input").val("").attr("type", "password");
      fields.forEach(([name, label]) => root.find(`[data-field="${name}"]`).attr("aria-pressed", "false").attr("aria-label", `Show ${label.toLowerCase()}`));
      root.find(".eye-slash").attr("hidden", "hidden");
    }
    root.on("click", ".password-toggle", function () {
      const name = $(this).attr("data-field"), field = fields.find(item => item[0] === name);
      if (!field || saving) return;
      const input = form.find(`[name="${name}"]`), visible = input.attr("type") === "password";
      input.attr("type", visible ? "text" : "password");
      $(this).attr("aria-pressed", String(visible)).attr("aria-label", `${visible ? "Hide" : "Show"} ${field[1].toLowerCase()}`);
      $(this).find(".eye-slash").attr("hidden", visible ? null : "hidden");
    });
    root.find(".password-clear").on("click", () => {
      if (saving) return;
      clear(); message.text(""); error.text("").prop("hidden", true);
    });
    form.on("submit", function (event) {
      event.preventDefault();
      if (saving || !this.reportValidity()) return;
      const session = F.storage.getSession();
      if (!session) { clear(); F.router.navigate("/login"); return; }
      const current = () => root[0].isConnected && F.storage.getToken() === session.access_token;
      error.text("").prop("hidden", true); message.text("");
      let body;
      try { body = payload(Object.fromEntries(new window.FormData(this).entries())); }
      catch (failure) { error.text(failure.message).prop("hidden", false); return; }
      saving = true; controls.prop("disabled", true); button.text("Changing password…");
      F.api.post("/api/auth/change-password", body).done(data => {
        if (!current()) return;
        clear();
        if (!data || data.user_id !== session.user.user_id || !data.updated_on || Number.isNaN(Date.parse(data.updated_on))) {
          error.text("Unexpected response. Your password may have changed. Verify by signing in before trying again.").prop("hidden", false); return;
        }
        F.storage.clearSession();
        F.sessionNotice = "Password changed. All previous sessions have been revoked. Sign in with your new password.";
        F.router.navigate("/login");
      }).fail(failure => {
        if (!current()) return;
        error.text(`${failure.message || "Unable to change password."} If the connection was interrupted, the change may have saved. Verify by signing in before retrying.`).prop("hidden", false);
      }).always(() => {
        saving = false;
        if (!current()) { clear(); return; }
        controls.prop("disabled", false); button.text("Change password");
      });
    });
  }

  F.changePassword = { payload, change, mount };
})(window);
