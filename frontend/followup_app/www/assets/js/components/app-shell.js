(function (window) {
  "use strict";
  const F = window.FollowUp;
  const navigation = [
    { path: "/today", label: "Today", icon: "today" },
    { path: "/leads", label: "Enquiries", icon: "enquiries" },
    { path: "/whatsapp", label: "Inbox", icon: "bell" },
    { path: "/payments", label: "Payments", icon: "payments" },
    { path: "/automations", label: "Automations", icon: "settings", admin: true, restricted: true },
    { path: "/setup", label: "Institute setup", icon: "settings", admin: true, restricted: true },
    { path: "/dashboard", label: "Dashboard", icon: "dashboard" },
    { path: "/demos", label: "Demos", icon: "today" },
    { path: "/notifications", label: "Notifications", icon: "bell" },
    { path: "/capture", label: "Enquiry capture", icon: "sources", admin: true, owner: true },
    { path: "/intakes", label: "Intakes", icon: "courses", admin: true },
    { path: "/courses", label: "Courses", icon: "courses", admin: true },
    { path: "/sources", label: "Sources", icon: "sources", admin: true },
    { path: "/team", label: "Team", icon: "team", admin: true },
    { path: "/data", label: "Import & export", icon: "enquiries", admin: true, restricted: true },
    { path: "/settings", label: "Settings", icon: "settings", admin: true }
  ];
  function initials(name) { return String(name || "User").split(/\s+/).slice(0,2).map(p => p.charAt(0)).join("").toUpperCase(); }
  F.shell = {
    render(options) {
      const user = F.storage.getUser(), e = F.escapeHtml;
      let active = F.router.currentPath();
      if (active === "/follow-ups") active = "/today";
      if (active.startsWith("/follow-ups/")) active = "/follow-ups";
      if (active.startsWith("/leads/") || active === "/enquiries") active = "/leads";
      const link = item => '<a class="nav-link' + (active === item.path ? ' is-active' : '') + '" href="#' + item.path + '" ' + (active === item.path ? 'aria-current="page"' : '') + '><span class="nav-icon">' + F.ui.icon(item.icon) + '</span><span>' + item.label + '</span></a>';
      $("#app").html(`
        <a class="skip-link" href="#page-content">Skip to content</a>
        <div class="app-frame">
          <aside class="sidebar" id="workspace-navigation" aria-label="Workspace navigation">
            <div class="brand"><div class="brand-mark">F</div><div class="brand-copy"><strong>FollowUp</strong><span>Admissions workspace</span></div></div>
            <button class="icon-button nav-close" type="button" aria-label="Close navigation">${F.ui.icon("close")}</button>
            <nav class="nav-list" aria-label="Primary"><div class="nav-label">Workspace</div>${navigation.filter(x => !x.admin).map(link).join("")}
              <div class="nav-label">Administration</div>${navigation.filter(x => x.admin && (!x.owner || String(F.storage.getCompany()?.role).toLowerCase() === "owner") && (!x.restricted || ["owner", "admin"].includes(String(F.storage.getCompany()?.role).toLowerCase()))).map(link).join("")}</nav>
            <div class="sidebar-footer"><div class="workspace-chip"><small>Current institute</small><strong>${e(user.company || "Your institute")}</strong></div>
              <button class="button button-ghost mobile-logout" type="button">Log out</button></div>
          </aside>
          <button class="sidebar-scrim" id="sidebar-scrim" aria-label="Close navigation" tabindex="-1"></button>
          <main class="main-area">
            <header class="topbar">
              <button class="icon-button mobile-menu-button" id="mobile-menu" aria-label="Open navigation" aria-controls="workspace-navigation" aria-expanded="false">${F.ui.icon("menu")}</button>
              <div class="topbar-title"><h1>${e(options.title)}</h1><p>${e(options.subtitle || user.company || "Keep every next action visible.")}</p></div>
              <div class="topbar-actions"><button class="avatar-button" id="profile-button" type="button" aria-label="Open account settings"><span class="avatar">${e(initials(user.name))}</span><span class="avatar-label">${e(user.name)}</span></button><button class="button button-secondary" id="logout-button" type="button">Log out</button></div>
            </header>
            <div class="page-content" id="page-content" tabindex="-1">${options.content}</div>
          </main>
          <nav class="mobile-nav" aria-label="Mobile">
            ${navigation.slice(0,3).map(link).join("")}
            <button class="more-menu" type="button" aria-controls="workspace-navigation" aria-expanded="false">${F.ui.icon("menu")}<span>More</span></button>
          </nav>
        </div>`);
      let returnFocus = null;
      function closeMenu() {
        $("body").removeClass("sidebar-open");
        $("#mobile-menu,.more-menu").attr("aria-expanded","false");
        $(".main-area,.mobile-nav").prop("inert",false);
        returnFocus?.focus(); returnFocus = null;
      }
      $("#mobile-menu,.more-menu").on("click", function () {
        returnFocus = this;
        $("body").addClass("sidebar-open");
        $("#mobile-menu,.more-menu").attr("aria-expanded","true");
        $(".main-area,.mobile-nav").prop("inert",true);
        $(".nav-close")[0].focus();
      });
      $("#sidebar-scrim,.nav-close").on("click", closeMenu);
      $(window).off("resize.shell").on("resize.shell", () => {
        if (window.innerWidth > 820 && $("body").hasClass("sidebar-open")) closeMenu();
      });
      $(".nav-link").on("click", closeMenu);
      $(window.document).off("keydown.shell").on("keydown.shell", function (event) {
        if (!$("body").hasClass("sidebar-open")) return;
        if (event.key === "Escape") { event.preventDefault(); closeMenu(); }
        if (event.key === "Tab") {
          const items = $(".sidebar").find("a,button").filter(":visible").toArray();
          const first = items[0], last = items[items.length-1];
          if (event.shiftKey && window.document.activeElement === first) { event.preventDefault(); last.focus(); }
          else if (!event.shiftKey && window.document.activeElement === last) { event.preventDefault(); first.focus(); }
        }
      });
      $(".skip-link").on("click", function(event) { event.preventDefault(); $("#page-content")[0].focus(); });
      $("#profile-button").on("click", () => F.router.navigate("/settings"));
      F.notifications?.watchBadge();
      F.instituteSetup?.switcher();
      $("#logout-button,.mobile-logout").on("click", () => {
        if (window.confirm("Log out of FollowUp?")) { closeMenu(); F.storage.clearSession(); F.router.navigate("/login"); }
      });
    }
  };
})(window);
