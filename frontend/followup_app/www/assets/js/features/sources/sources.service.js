(function (window) {
  "use strict";
  const FollowUp = window.FollowUp;
  FollowUp.sources = {
    canManage(company) {
      return !!company && ["owner", "admin"].includes(String(company.role).toLowerCase());
    },
    validate(details) {
      if (!details.source_name.trim()) return "Source name is required.";
      if (details.source_name.length > 150) return "Source name cannot exceed 150 characters.";
      return "";
    },
    create(companyId, details) {
      return FollowUp.api.post(`/api/companies/${encodeURIComponent(companyId)}/lead-sources`, details);
    },
    list(companyId, filters = {}) {
      const query = new URLSearchParams({
        page: filters.page || 1,
        page_size: filters.page_size || 20,
        search: (filters.search || "").trim(),
        status: filters.status || "Active"
      });
      return FollowUp.api.get(`/api/companies/${encodeURIComponent(companyId)}/lead-sources?${query}`);
    },
    update(companyId, sourceId, details) {
      return FollowUp.api.put(`/api/companies/${encodeURIComponent(companyId)}/lead-sources/${encodeURIComponent(sourceId)}`, details);
    },
    canDeactivate(company, source) {
      return this.canManage(company) && !!source && String(source.status).toLowerCase() === "active";
    },
    deactivate(companyId, sourceId) {
      return FollowUp.api.delete(`/api/companies/${encodeURIComponent(companyId)}/lead-sources/${encodeURIComponent(sourceId)}`);
    }
  };
})(window);
