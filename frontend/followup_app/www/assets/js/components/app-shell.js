(function (window) {
  "use strict";
  const F = window.FollowUp;
  const navigation = [
    { path: "/today", label: "Today", icon: "agenda" },
    { path: "/leads", label: "Enquiries", icon: "enquiries" },
    { path: "/whatsapp", label: "Inbox", icon: "inbox" },
    { path: "/payments", label: "Payments", icon: "payments" },
    { path: "/automations", label: "Automations", icon: "flow", admin: true, restricted: true },
    { path: "/setup", label: "Institute setup", icon: "settings", admin: true, restricted: true },
    { path: "/dashboard", label: "Reports", icon: "dashboard" },
    { path: "/demos", label: "Demos", icon: "today" },
    { path: "/follow-ups", label: "Follow-up calendar", icon: "agenda" },
    { path: "/whatsapp?settings=1", label: "WhatsApp connection", icon: "inbox", admin: true, owner: true },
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
      if (active === "/follow-ups" || active.startsWith("/follow-ups/")) active = "/today";
      if (active.startsWith("/leads/") || active === "/enquiries") active = "/leads";
      const link = item => '<a class="nav-link' + (active === item.path ? ' is-active' : '') + '" title="' + item.label + '" aria-label="' + item.label + '" href="#' + item.path + '" ' + (active === item.path ? 'aria-current="page"' : '') + '><span class="nav-icon">' + F.ui.icon(item.icon) + '</span><span>' + item.label + '</span></a>';
      const role = String(F.storage.getCompany()?.role).toLowerCase();
      const allowed = item => (!item.owner || role === "owner") && (!item.restricted || ["owner","admin"].includes(role));
      const tools = navigation.filter(item => item.admin && !["/automations","/settings"].includes(item.path) && allowed(item));
      const preference = "followup.rail." + user.user_id + "." + F.storage.getCompany()?.company_id;
      const group = (title, paths) => {
        const items = paths.map(path => navigation.find(item => item.path === "/" + path))
          .filter(allowed);
        return items.length ? '<div class="nav-label">'+title+'</div>'+items.map(link).join("") : "";
      };
      const inSetup = tools.some(item => item.path === active);
      const area = inSetup ? "Setup" : ["/settings", "/automations"].includes(active) ? "Management"
        : active === "/dashboard" ? "Insights" : "Workspace";
      const embeddedTitle = active === "/leads" || F.router.currentPath() === "/today";
      const title = e(options.title);
      const section = inSetup
        ? '<button class="setup-menu" type="button">Setup</button>'
        : '<span>' + area + '</span>';
      if (window.document) window.document.title = options.title + " · AdmitOrbit";
      window.document?.body?.classList.remove("sidebar-open");
      $("#app").html(`
        <a class="skip-link" href="#page-content">Skip to content</a>
        <div class="app-frame">
          <aside class="sidebar" id="workspace-navigation" aria-label="Workspace navigation">
            <div class="brand"><div class="brand-mark" aria-hidden="true">A</div><div class="brand-copy"><strong>AdmitOrbit</strong><span>Admissions workspace</span></div></div>
            <button class="icon-button nav-close" type="button" aria-label="Close navigation">${F.ui.icon("close")}</button>
            <div class="workspace-chip"><div class="institute-name">${F.ui.icon("institute")}<strong>${e(user.company || "Your institute")}</strong></div></div>
            <nav class="nav-list" aria-label="Primary">
              ${group("Workspace",["today","leads","whatsapp","demos","payments"])}
              ${group("Insights",["dashboard"])}
              ${group("Management",["automations"]) || '<div class="nav-label">Management</div>'}
              <button class="nav-link setup-menu${tools.some(i=>i.path===active)?" is-active":""}" title="Setup" aria-label="Setup">${F.ui.icon("courses")}<span>Setup</span>${F.ui.icon("next")}</button></nav>
            <div class="sidebar-footer">${link(navigation.find(x=>x.path==="/settings"))}<div class="campus" aria-hidden="true"></div></div>
          </aside>
          <button class="sidebar-scrim" id="sidebar-scrim" aria-label="Close navigation" tabindex="-1"></button>
          <main class="main-area">
            <header class="topbar">
              <button class="icon-button mobile-menu-button" id="mobile-menu" aria-label="Open navigation" aria-controls="workspace-navigation" aria-expanded="false">${F.ui.icon("menu")}</button>
              <button type="button" class="icon-button rail-toggle" aria-label="Collapse navigation" title="Collapse navigation">${F.ui.icon("panel")}</button>
              <div class="topbar-title">${section}${F.ui.icon("next")}<strong>${title}</strong></div>
              <div class="mobile-brand"><span class="brand-mark" aria-hidden="true"></span>AdmitOrbit</div>
              <div class="topbar-actions"><button class="button button-secondary command-open" aria-label="Search pages and actions">${F.ui.icon("search")} <span>Search workspace…</span><kbd>Ctrl K</kbd></button><a class="bell icon-button" href="#/notifications" aria-label="Notifications">${F.ui.icon("bell")}</a><details class="account"><summary class="avatar-button" aria-label="Account menu"><span class="avatar">${e(initials(user.name))}</span>${F.ui.icon("down")}</summary>
                <div><strong>${e(user.name)}</strong><small>${e(user.company || "Your institute")}</small>
                <a href="#/settings">${F.ui.icon("settings")} Account settings</a>
                <button class="button button-ghost" id="logout-button" type="button">${F.ui.icon("logout")} Log out</button></div></details></div>
            </header>
            <div class="page-content" id="page-content" tabindex="-1">
              ${embeddedTitle ? "" : '<div class="section-heading"><h1>' + title + '</h1>' + (inSetup ? '<button class="button button-secondary setup-menu">Setup menu</button>' : '') + '</div>'}
              ${options.content}
            </div>
          </main>
          <nav class="mobile-nav" aria-label="Mobile">
            ${navigation.slice(0,3).map(link).join("")}
            <button class="more-menu" type="button" aria-controls="workspace-navigation" aria-expanded="false">${F.ui.icon("menu")}<span>More</span></button>
          </nav>
        </div>`);
      const frame = $(".app-frame");
      function rail(collapsed) {
        frame.toggleClass("rail", collapsed);
        const label = collapsed ? "Expand navigation" : "Collapse navigation";
        $(".rail-toggle").attr({"aria-label":label,title:label,"aria-expanded":String(!collapsed)});
      }
      rail(F.storage.get(preference,false) === true);
      $(".rail-toggle").on("click", () => {
        const collapsed = !frame.hasClass("rail");
        rail(collapsed);
        try { F.storage.set(preference,collapsed); } catch { /* Keep the in-memory layout in private browsing. */ }
      });
      function directory(setup) {
        if (!frame[0]?.isConnected || document.querySelector("dialog[open]")) return;
        const origin = document.activeElement;
        const choices = setup ? tools : [...navigation.filter(allowed),{path:"/leads?new=1",label:"New enquiry",icon:"plus"}];
        const title = setup ? "Setup" : "Search pages and actions";
        const d = $('<dialog class="dialog directory" aria-labelledby="directory-title"><header class="dialog-header"><h2 id="directory-title">'+title+'</h2><button class="icon-button" aria-label="Close">'+F.ui.icon("close")+'</button></header><div class="dialog-body"><input type="search" class="field" aria-label="Filter destinations" placeholder="Type a page or action…" autofocus><nav></nav><p role="status"></p></div></dialog>').appendTo("body");
        const groups = setup ? [["Institute & people",["/setup","/team"]],["Courses & batches",["/courses","/intakes"]],["Sources & data",["/sources","/capture","/data"]],["Integrations",["/whatsapp?settings=1"]]] : [["",choices.map(i=>i.path)]];
        function filter() {
          const q = d.find("input").val().trim().toLowerCase();
          const nav = d.find("nav").empty();
          for (const [heading,paths] of groups) {
            const matches = choices.filter(i=>paths.includes(i.path) && (heading+" "+i.label).toLowerCase().includes(q));
            if(matches.length && heading) nav.append($("<h3>").text(heading));
            nav.append(matches.map(link).join(""));
          }
          d.find("[role=status]").text(nav.children().length ? "" : "No matching destinations.");
        }
        d.find("input").on("input",filter);
        d.on("click","a,button",function(){d[0].close();if(this.matches("a"))closeMenu();});
        d.on("close",()=>{d.remove();if(origin?.isConnected)origin.focus();});
        d.on("keydown",ev=>{
          const links=d.find("a").toArray(), at=links.indexOf(document.activeElement);
          if(!links.length)return;
          if(ev.key==="Enter" && at<0 && ev.target.matches("input")){ev.preventDefault();links[0].click();}
          if(["ArrowDown","ArrowUp"].includes(ev.key)){
            ev.preventDefault();
            links[(at+(ev.key==="ArrowDown"?1:at<0?0:-1)+links.length)%links.length].focus();
          }
        });
        filter(); d[0].showModal();
      }
      $(".setup-menu").on("click",()=>directory(true));
      $(".command-open").on("click",()=>directory(false));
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
      $("a.nav-link").on("click", closeMenu);
      $(window.document).off("keydown.shell").on("keydown.shell", function (event) {
        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase()==="k" && frame[0].isConnected) {
          event.preventDefault(); directory(false); return;
        }
        if (window.document.querySelector("dialog[open]")) return;
        if(event.key==="Escape" && $(".account").prop("open")) { $(".account").prop("open",false).find("summary")[0].focus(); }
        if (!$("body").hasClass("sidebar-open")) return;
        if (event.key === "Escape") { event.preventDefault(); closeMenu(); }
        if (event.key === "Tab") {
          const items = $(".sidebar").find("button,a,select").filter(":visible").toArray();
          const first = items[0], last = items[items.length-1];
          if (event.shiftKey && window.document.activeElement === first) { event.preventDefault(); last.focus(); }
          else if (!event.shiftKey && window.document.activeElement === last) { event.preventDefault(); first.focus(); }
        }
      });
      $(".skip-link").on("click", function(event) { event.preventDefault(); $("#page-content")[0].focus(); });
      $("#profile-button").on("click", () => F.router.navigate("/settings"));
      F.notifications?.watchBadge();
      F.instituteSetup?.switcher();
      $("#logout-button,.mobile-logout").on("click", async () => {
        if(F.drafts && !await F.drafts.confirmLeave())return;
        if (window.confirm("Log out of AdmitOrbit?")) { closeMenu(); F.storage.clearSession(); F.router.navigate("/login"); }
      });
    }
  };
})(window);
