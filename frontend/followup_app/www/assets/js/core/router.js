(function (window) {
  "use strict";

  const routes = {};
  let renderedHash="", generation=0;
  const context=new Map();

  function normalize(hash) {
    const path = (hash || "#/dashboard").replace(/^#/, "");
    return path.startsWith("/") ? path : `/${path}`;
  }

  function currentPath() {
    return normalize(window.location.hash).split("?")[0];
  }

  async function render() {
    const request=++generation, next=window.location.hash;
    if(renderedHash && window.FollowUp.drafts && !await window.FollowUp.drafts.confirmLeave()){
      window.history.replaceState(null,"",renderedHash);return;
    }
    if(request!==generation)return;
    const path = currentPath();
    const route = routes[path] || (/^\/leads\/[0-9a-f-]{36}$/i.test(path) ? routes["/leads/:id"] : null) || routes["/not-found"];

    if (!route) return;

    if (route.requiresAuth !== false && !window.FollowUp.storage.getToken()) {
      navigate("/login");
      return;
    }

    if(route.requiresAuth!==false && window.FollowUp.storage.refreshMemberships){
      try { await window.FollowUp.storage.refreshMemberships(); }
      catch(error){
        if(request!==generation)return;
        document.querySelectorAll("dialog").forEach(d=>{d.close();d.remove();});
        $("#app").empty().append($("<main class='panel panel-body'><h1>Access needs review</h1></main>").append($("<p role='alert'></p>").text(error.message)).append($("<button class='button button-primary'>Retry access check</button>").on("click",render)).append($("<a href='#/login'>Sign in again</a>")));return;
      }
    }
    if(request!==generation)return;
    if(renderedHash)context.set(renderedHash,{scroll:window.scrollY,focus:document.activeElement?.id});
    document.querySelectorAll("dialog").forEach(d=>{d.close();d.remove();});
    renderedHash=next; route.render(path);
    const previous=context.get(next);if(previous)window.setTimeout(()=>{if(renderedHash!==next)return;window.scrollTo(0,previous.scroll);if(previous.focus)document.getElementById(previous.focus)?.focus({preventScroll:true});},200);
  }

  function navigate(path) {
    const target = path.startsWith("/") ? path : `/${path}`;
    if (currentPath() === target) {
      render();
      return;
    }
    window.location.hash = target;
  }

  window.FollowUp = window.FollowUp || {};
  window.FollowUp.router = {
    register(path, definition) {
      routes[path] = definition;
    },
    navigate,
    currentPath,
    start() {
      $(window).on("hashchange", render);
      if (!window.location.hash) {
        navigate(window.FollowUp.storage.getToken() ? "/today" : "/login");
      } else {
        render();
      }
    }
  };
})(window);
