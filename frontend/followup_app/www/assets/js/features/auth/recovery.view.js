(function (window) {
  "use strict";
  const F = window.FollowUp;
  function render(mode) {
    const forgot = mode === "forgot-password", invite = mode === "accept-invitation";
    let token = new URLSearchParams(window.location.hash.split("?")[1] || "").get("token") || "";
    const title = forgot ? "Forgot your password?" : invite ? "Join your institute" : "Reset your password";
    $("#app").html(`<main class="login-page">
      <section class="login-visual"><div class="login-brand"><span class="brand-mark" aria-hidden="true">A</span> AdmitOrbit</div>
        <div class="login-story"><div class="eyebrow">Your secure workspace</div><h1>Access your institute securely.</h1><p>Use only the latest link from your email. Never share a password, reset link or invitation.</p></div></section>
      <section class="login-form-side"><div class="login-card"><h2 tabindex="-1" id="recovery-title">${title}</h2>
        <p>${forgot ? "Enter your account email. For your privacy, we never confirm whether an account exists." : invite ? "New here? Choose a password. Already have an AdmitOrbit account? Enter your current password; your account will not be reset." : "Choose 8–128 characters with uppercase, lowercase, a number and a special character. All previous sessions will end."}</p>
        <p id="recovery-setup" role="status">Checking recovery setup…</p>
        <form class="login-form" id="recovery-form">
          ${forgot ? '<label class="form-group"><span class="form-label">Account email</span><input class="field" name="email" type="email" autocomplete="email" maxlength="254" required /></label>' : `<label class="form-group"><span class="form-label">${invite ? "Password" : "New password"}</span><input class="field" name="password" type="password" autocomplete="${invite ? "current-password" : "new-password"}" maxlength="128" required /></label><label class="form-group"><span class="form-label">Confirm password</span><input class="field" name="confirm" type="password" autocomplete="new-password" maxlength="128" required /></label><label class="checkbox-row"><input id="recovery-show" type="checkbox" /> Show passwords</label>`}
          <p id="recovery-error" role="alert" hidden></p><p id="recovery-result" role="status" hidden></p>
          <button class="button button-primary" type="submit" disabled>${forgot ? "Send reset link" : invite ? "Accept invitation" : "Reset password"}</button>
        </form><p><a href="#/login">Back to sign in</a></p>${!forgot ? '<p><a href="#/forgot-password">Request a new reset link</a></p>' : ""}
      </div></section></main>`);
    const form = $("#recovery-form"), button = form.find("button"), error = $("#recovery-error"), setup = $("#recovery-setup");
    $("#recovery-title")[0].focus();
    let busy = false;
    $("#recovery-show").on("change", function () { form.find('[name="password"], [name="confirm"]').attr("type", this.checked ? "text" : "password"); });
    if (!forgot && !/^[a-f0-9]{64}$/i.test(token)) {
      setup.text("This link is missing or invalid. Request a new reset link, or ask your administrator for a new invitation."); return;
    }
    F.api.get("/api/auth/recovery-configuration").done(config => {
      if (!form[0].isConnected) return;
      setup.text(config.test_delivery_only ? "Local test delivery only — no email is sent. Links are placed in the server test mailbox." : !config.enabled ? "Email delivery is not configured. Contact your institute administrator." : "Links are temporary and can be used only once.");
      button.prop("disabled", forgot && !config.enabled);
    }).fail(failure => { if (form[0].isConnected) setup.text(failure.message + " Reload this page to retry."); });
    form.on("submit", function (event) {
      event.preventDefault();
      if (busy || !this.reportValidity()) return;
      error.prop("hidden", true);
      const values = Object.fromEntries(new FormData(this).entries());
      if (!forgot && values.password !== values.confirm) { error.text("Passwords do not match.").prop("hidden", false); return; }
      busy = true; button.prop("disabled", true); form.attr("aria-busy", "true");
      F.api.post(`/api/auth/${mode}`, forgot ? { email: values.email.trim() } : { token, password: values.password })
        .done(data => {
          if (!form[0].isConnected) return;
          form[0].reset();
          if (forgot) $("#recovery-result").text(data.message).prop("hidden", false);
          else {
            token = ""; F.storage.clearSession();
            window.history.replaceState(null, "", window.location.pathname + window.location.search + "#/login");
            F.sessionNotice = invite ? "Invitation accepted. Sign in to your institute." : "Password reset. Sign in with your new password. Previous sessions are revoked.";
            F.router.navigate("/login");
          }
        }).fail(failure => { if (form[0].isConnected) error.text(failure.message).prop("hidden", false); })
        .always(() => { busy = false; button.prop("disabled", false); form.removeAttr("aria-busy"); });
    });
  }
  F.recoveryView = { render };
})(window);
