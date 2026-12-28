(function (window) {
  "use strict";

  const keys = {
    session: "followup.auth.session",
    leads: "followup.demo.leads"
  };

  window.FollowUp = window.FollowUp || {};
  window.FollowUp.storage = {
    keys,
    get(key, fallback) {
      try {
        const value = window.localStorage.getItem(key);
        return value === null ? fallback : JSON.parse(value);
      } catch {
        return fallback;
      }
    },
    set(key, value) {
      window.localStorage.setItem(key, JSON.stringify(value));
    },
    remove(key) {
      window.localStorage.removeItem(key);
    },
    getToken() {
      return this.getSession()?.access_token || "";
    },
    getSession() {
      try {
        const raw = window.sessionStorage.getItem(keys.session) || window.localStorage.getItem(keys.session);
        const session = raw ? JSON.parse(raw) : null;
        if (!session || !session.access_token || !session.user || !Array.isArray(session.companies)
          || !Number.isFinite(Date.parse(session.expires_on)) || Date.parse(session.expires_on) <= Date.now()) {
          if (session?.access_token) window.FollowUp.sessionNotice = "Your session has expired. Please sign in again.";
          this.clearSession();
          return null;
        }
        return session;
      } catch {
        return null;
      }
    },
    setSession(session, remember = false) {
      if (!session?.access_token || !session.user || !Array.isArray(session.companies)
        || !Number.isFinite(Date.parse(session.expires_on)) || Date.parse(session.expires_on) <= Date.now()) {
        throw new Error("Invalid login response. Please try again.");
      }
      this.clearSession();
      const storage = remember ? window.localStorage : window.sessionStorage;
      storage.setItem(keys.session, JSON.stringify({
        access_token: session.access_token,
        expires_on: session.expires_on,
        user: session.user,
        companies: session.companies,
        active_company_id: session.companies[0]?.company_id || null
      }));
    },
    updateProfile(user, token) {
      const session = this.getSession();
      if (!session || session.access_token !== token || session.user.user_id !== user.user_id) return;
      session.user = { ...session.user, name: user.name, email: user.email, mobile: user.mobile };
      const target = window.sessionStorage.getItem(keys.session) ? window.sessionStorage : window.localStorage;
      target.setItem(keys.session, JSON.stringify(session));
    },
    updateCompanyName(companyId, name, token) {
      const session = this.getSession();
      if (!session || session.access_token !== token) return;
      const company = session.companies.find(item => item.company_id === companyId);
      if (!company) return;
      company.company_name = name;
      const target = window.sessionStorage.getItem(keys.session) ? window.sessionStorage : window.localStorage;
      target.setItem(keys.session, JSON.stringify(session));
    },
    getUser() {
      const session = this.getSession();
      const company = this.getCompany();
      return { ...session?.user, name: session?.user.name || "User", company: company?.company_name || "No active company" };
    },
    getCompany() {
      const session = this.getSession();
      return session?.companies.find((item) => item.company_id === session.active_company_id) || null;
    },
    async refreshMemberships() {
      const before=this.getSession();if(!before)return false;
      const memberships=await window.FollowUp.api.get('/api/account/memberships');
      if(this.getToken()!==before.access_token)throw new Error("Session changed. Sign in again.");
      if(!memberships.some(x=>x.company_id===before.active_company_id))throw new Error("Your active institute membership is unavailable. Sign in again or select an active institute.");
      const target=window.sessionStorage.getItem(keys.session)?window.sessionStorage:window.localStorage;
      target.setItem(keys.session,JSON.stringify({...before,companies:memberships}));return true;
    },
    async switchCompany(companyId) {
      if(window.FollowUp.drafts && !await window.FollowUp.drafts.confirmLeave())return;
      const before = this.getSession(); if (!before) throw new Error("Sign in again.");
      const memberships = await window.FollowUp.api.get('/api/account/memberships');
      if (this.getToken() !== before.access_token) throw new Error("Session changed. Retry from your current account.");
      if (!memberships.some(x => x.company_id === companyId)) throw new Error("This institute membership is no longer active.");
      const target = window.sessionStorage.getItem(keys.session) ? window.sessionStorage : window.localStorage;
      // A full document reload discards in-flight callbacks, module state and open enquiry details.
      for (const storage of [window.localStorage, window.sessionStorage]) {
        for (const name of Object.keys(storage)) if (name.startsWith('followup.') && name !== keys.session && !name.startsWith('followup.draft.v1.')) storage.removeItem(name);
        storage.removeItem(keys.session);
      }
      target.setItem(keys.session, JSON.stringify({ ...before, companies: memberships, active_company_id: companyId }));
      window.location.replace(window.location.pathname + window.location.search + '#/today');
      window.location.reload();
    },
    clearSession() {
      window.FollowUp.drafts?.clear();
      for (const storage of [window.localStorage, window.sessionStorage]) {
        for(const name of Object.keys(storage))if(name.startsWith('followup.draft.v1.'))storage.removeItem(name);
        storage.removeItem(keys.session);
        storage.removeItem("followup.auth.token");
        storage.removeItem("followup.auth.user");
      }
    }
  };
})(window);
