(function (window) {
  "use strict";

  const FollowUp = window.FollowUp;

  function render() {
    $("#app").html(`
      <main class="login-page">
        <section class="login-visual">
          <div class="login-brand"><span class="brand-mark" aria-hidden="true">A</span> AdmitOrbit</div>
          <div class="login-story">
            <div class="eyebrow">Institute setup</div>
            <h1>Start with your institute.</h1>
            <p>After registration, sign in to add courses, invite your team and create your first enquiry.</p>
          </div>
        </section>
        <section class="login-form-side">
          <div class="login-card">
            <h2>Create your institute</h2>
            <p>These details create the first owner account.</p>
            <form class="login-form" id="onboard-form">
              <label class="form-group"><span class="form-label">Institute name</span>
                <input class="field" name="company_name" autocomplete="organization" maxlength="200" required /></label>
              <label class="form-group"><span class="form-label">Owner name</span>
                <input class="field" name="owner_name" autocomplete="name" maxlength="150" required /></label>
              <label class="form-group"><span class="form-label">Mobile number</span>
                <input class="field" name="mobile" type="tel" autocomplete="tel" maxlength="30" required /></label>
              <label class="form-group"><span class="form-label">Email</span>
                <input class="field" name="email" type="email" autocomplete="email" maxlength="254" required /></label>
              <label class="form-group"><span class="form-label">Password</span>
                <input class="field" name="password" type="password" autocomplete="new-password" minlength="8" required aria-describedby="password-help" /></label>
              <small id="password-help">At least 8 characters, including uppercase, lowercase, a number and a special character.</small>
              <label class="form-group"><span class="form-label">Confirm password</span>
                <input class="field" name="confirm_password" type="password" autocomplete="new-password" required /></label>
              <p id="onboard-error" role="alert" hidden></p>
              <button class="button button-primary full-width" type="submit">Create institute</button>
            </form>
            <section id="onboard-success" role="status" hidden>
              <h3>Institute created</h3>
              <p>Your owner account is ready. Sign in with the email/mobile and password you just registered.</p>
            </section>
            <p><a href="#/login">Back to sign in</a></p>
          </div>
        </section>
      </main>
    `);

    const form = $("#onboard-form");
    const error = $("#onboard-error");
    const button = form.find("button[type=submit]");
    let submitting = false;

    form.on("submit", function (event) {
      event.preventDefault();
      if (submitting || !this.reportValidity()) return;

      const value = (name) => form.find(`[name="${name}"]`).val();
      const details = {
        company_name: value("company_name").trim(),
        owner_name: value("owner_name").trim(),
        mobile: value("mobile").replace(/\D/g, ""),
        email: value("email").trim().toLowerCase(),
        password: value("password")
      };
      let message = "";
      if (!details.company_name || !details.owner_name) message = "Company and owner names are required.";
      else if (!/^\d{10,15}$/.test(details.mobile)) message = "Mobile number must contain 10 to 15 digits.";
      else if (details.password.length < 8 || !/\p{Lu}/u.test(details.password) || !/\p{Ll}/u.test(details.password)
        || !/\p{Nd}/u.test(details.password) || !/[^\p{L}\p{N}]/u.test(details.password)) message = "Password must meet all the requirements shown above.";
      else if (details.password !== value("confirm_password")) message = "Passwords do not match.";

      error.text(message).prop("hidden", !message);
      if (message) return;

      submitting = true;
      button.prop("disabled", true).text("Creating company…");
      form.attr("aria-busy", "true");
      FollowUp.auth.onboard(details)
        .done((result) => {
          form[0].reset();
          form.prop("hidden", true);
          $("#onboard-success").prop("hidden", false);
        })
        .fail((failure) => error.text(failure.message || "Unable to create company.").prop("hidden", false))
        .always(() => {
          submitting = false;
          form.removeAttr("aria-busy");
          button.prop("disabled", false).text("Create institute");
        });
    });
  }

  FollowUp.onboardView = { render };
})(window);
