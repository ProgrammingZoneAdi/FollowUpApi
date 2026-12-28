(function (window) {
  "use strict";

  const FollowUp = window.FollowUp;
  ["forgot-password", "reset-password", "accept-invitation"].forEach(mode => {
    FollowUp.router.register("/" + mode, { requiresAuth: false, render: () => FollowUp.recoveryView.render(mode) });
  });

  FollowUp.router.register("/login", {
    requiresAuth: false,
    render: FollowUp.authView.render
  });
  FollowUp.router.register("/dashboard", { render: FollowUp.dashboardView.render });
  FollowUp.router.register("/onboard", {
    requiresAuth: false,
    render: FollowUp.onboardView.render
  });
  FollowUp.router.register("/leads", { render: FollowUp.leadCreate.render });
  FollowUp.router.register("/data", { render: FollowUp.dataTransfer.render });
  FollowUp.router.register("/enquiries", { render: FollowUp.leadCreate.render });
  FollowUp.router.register("/today", { render: FollowUp.workspace.render });
  FollowUp.router.register("/demos", { render: FollowUp.education.agenda });
  FollowUp.router.register("/payments", { render: FollowUp.finance.workspace });
  FollowUp.router.register("/notifications", { render: FollowUp.notifications.render });
  FollowUp.router.register("/whatsapp", { render: FollowUp.whatsapp.render });
  FollowUp.router.register("/automations", { render: FollowUp.automations.render });
  FollowUp.router.register("/capture", { render: FollowUp.capture.render });
  FollowUp.router.register("/enquire", { requiresAuth: false, render: FollowUp.capture.publicForm });
  FollowUp.router.register("/intakes", { render: FollowUp.education.intakes });
  FollowUp.router.register("/leads/:id", { render: path => {
    const company = FollowUp.storage.getCompany();
    if (!company) { FollowUp.router.navigate("/leads"); return; }
    FollowUp.shell.render({ title: "Enquiry details", content: '<div class="transfer-actions"><button class="button button-secondary" id="enquiry-back">Back</button><a href="#/leads">All enquiries</a><a href="#/today">Today workspace</a></div><div id="route-enquiry-detail"></div>' });
    $("#enquiry-back").on("click", () => window.history.length > 1 ? window.history.back() : FollowUp.router.navigate("/today"));
    FollowUp.leadDetails.mount($("#route-enquiry-detail"), company, () => {}, () => FollowUp.router.navigate("/leads"), true).open(path.split("/")[2]);
  } });
  FollowUp.router.register("/follow-ups", { render: FollowUp.followUpAgenda.render });
  FollowUp.router.register("/follow-ups/needs-scheduling", { render: () => FollowUp.followUpAgenda.render("needs-scheduling") });
  FollowUp.router.register("/follow-ups/late-today", { render: () => FollowUp.followUpAgenda.render("late-today") });
  FollowUp.router.register("/team", { render: FollowUp.teamView.render });
  FollowUp.router.register("/setup", { render: FollowUp.instituteSetup.render });
  FollowUp.router.register("/courses", { render: FollowUp.coursesView.render });
  FollowUp.router.register("/sources", { render: FollowUp.sourcesView.render });
  FollowUp.router.register("/settings", { render: FollowUp.profileView.render });

  Object.keys(FollowUp.featurePages.definitions).forEach((path) => {
    FollowUp.router.register(path, {
      render: () => FollowUp.featurePages.render(path)
    });
  });

  FollowUp.router.register("/not-found", {
    requiresAuth: false,
    render: () => FollowUp.router.navigate(FollowUp.storage.getToken() ? "/dashboard" : "/login")
  });

  $(function () {
    function connectionState() {
      $("#network-status").prop("hidden", navigator.onLine !== false)
        .text("You are offline. Only the saved app shell may open; records and changes need an internet connection. Unsaved entries are not synchronised.");
    }
    $(window).on("online offline", connectionState);
    connectionState();
    if (FollowUp.config.configurationError) {
      // Runtime configuration deliberately stays network-only. A cached shell
      // cannot choose an API or restore private data on an offline cold start.
      if (navigator.onLine === false && !window.FollowUpRuntime) {
        $("#app").html(`<main class="login-form-side"><section class="login-card">
          <h1>Connection required</h1>
          <p>Reconnect to load your institute and continue. No changes can be saved offline.</p>
          <button class="button button-primary" id="retry-startup">Retry connection</button>
        </section></main>`);
        $("#retry-startup").on("click", () => window.location.reload());
        return;
      }
      $("#app").html('<main class="panel panel-body" role="alert"><h1>Setup required</h1><p>' + FollowUp.escapeHtml(FollowUp.config.configurationError) + '</p></main>');
      return;
    }
    FollowUp.router.start();

    if ("serviceWorker" in navigator && window.location.protocol !== "file:") {
      navigator.serviceWorker.register("./service-worker.js").catch(() => {
        FollowUp.toast("Offline support could not be enabled.", "error");
      });
    }
  });
})(window);
