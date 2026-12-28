(function (window) {
  "use strict";

  const FollowUp = window.FollowUp;

  function render() {
    if (FollowUp.storage.getToken()) {
      FollowUp.router.navigate("/today");
      return;
    }

    $("#app").html(`
      <main class="login-page">
        <section class="login-visual">
          <div class="login-brand"><span class="brand-mark" aria-hidden="true">A</span> AdmitOrbit</div>
          <div class="login-story">
            <div class="eyebrow">Admissions workspace</div>
            <h1>From first enquiry to admission.</h1>
            <ul class="login-steps">
              <li>${FollowUp.ui.icon("agenda")} Plan the day’s follow-ups</li>
              <li>${FollowUp.ui.icon("today")} Manage demos and admissions</li>
              <li>${FollowUp.ui.icon("payments")} Track payments and balances</li>
            </ul>
          </div>
        </section>
        <section class="login-form-side">
          <div class="login-card">
            <h2>Welcome back</h2>
            <p>Sign in to your institute workspace.</p>
            <p id="session-notice" role="status" hidden></p>
            <form class="login-form" id="login-form">
              <label class="form-group">
                <span class="form-label">Email or mobile number</span>
                <input class="field" id="identification" autocomplete="username" required
                  placeholder="owner@example.com" />
              </label>
              <div class="form-group">
                <label class="form-label" for="password">Password</label>
                <div class="password-field">
                <input class="field" id="password" type="password" autocomplete="current-password"
                  minlength="8" required placeholder="Enter your password" />
                  <button class="password-toggle" id="toggle-password" type="button" aria-label="Show password" aria-controls="password" aria-pressed="false" title="Show password">
                    <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12Z"/><circle cx="12" cy="12" r="3"/><path class="eye-slash" d="M3 3l18 18" hidden /></svg>
                  </button>
                </div>
              </div>
              <div class="login-meta">
                <label class="checkbox-row"><input id="remember-me" type="checkbox" /> Remember me</label>
                <a href="#/forgot-password">Forgot password?</a>
              </div>
              <button class="button button-primary full-width" id="login-button" type="submit">
                Sign in
              </button>
              <p id="login-error" role="alert" hidden></p>
            </form>
            <p><a href="#/onboard">Create your institute account</a></p>
          </div>
        </section>
      </main>
    `);

    if (FollowUp.sessionNotice) {
      $("#session-notice").text(FollowUp.sessionNotice).prop("hidden", false);
      FollowUp.sessionNotice = "";
    }
    $("#toggle-password").on("click", function () {
      const visible = $("#password").attr("type") === "password";
      $("#password").attr("type", visible ? "text" : "password");
      $(this).attr("aria-pressed", String(visible)).attr("aria-label", visible ? "Hide password" : "Show password").attr("title", visible ? "Hide password" : "Show password");
      $(this).find(".eye-slash").attr("hidden", visible ? null : "hidden");
    });

    let submitting = false;
    function completeLogin(credentials) {
      if (submitting) return;
      submitting = true;
      const remember = $("#remember-me").prop("checked");
      const errorMessage = $("#login-error").text("").prop("hidden", true);
      const button = $("#login-button").prop("disabled", true).text("Signing in…");
      FollowUp.auth
        .login(credentials)
        .done((session) => {
          try {
            FollowUp.storage.setSession(session, remember);
            $("#password").val("");
            FollowUp.router.navigate("/today");
          } catch (error) {
            errorMessage.text(error.message || "Unable to save session. Check browser storage settings.").prop("hidden", false);
          }
        })
        .fail((error) => errorMessage.text(error.message || "Unable to sign in.").prop("hidden", false))
        .always(() => {
          submitting = false;
          button.prop("disabled", false).text("Sign in");
        });
    }

    $("#login-form").on("submit", function (event) {
      event.preventDefault();
      if (!this.reportValidity()) return;
      completeLogin({
        identification: $("#identification").val().trim(),
        password: $("#password").val()
      });
    });

  }

  FollowUp.authView = { render };
})(window);
