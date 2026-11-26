(function (window) {
  "use strict";

  const FollowUp = window.FollowUp;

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
  FollowUp.router.register("/follow-ups", { render: FollowUp.followUpAgenda.render });
  FollowUp.router.register("/team", { render: FollowUp.teamView.render });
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
    FollowUp.router.start();

    if ("serviceWorker" in navigator && window.location.protocol !== "file:") {
      navigator.serviceWorker.register("./service-worker.js").catch(() => {
        FollowUp.toast("Offline support could not be enabled.", "error");
      });
    }
  });
})(window);
