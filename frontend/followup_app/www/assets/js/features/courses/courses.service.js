(function (window) {
  "use strict";
  const FollowUp = window.FollowUp;
  FollowUp.courses = {
    canManage(company) {
      return !!company && ["owner", "admin"].includes(String(company.role).toLowerCase());
    },
    validate(details) {
      if (!details.course_name.trim() || details.course_name.length > 200) return "Course name is required (maximum 200 characters).";
      if (!details.duration.trim() || details.duration.length > 100) return "Duration is required (maximum 100 characters).";
      if (details.fees !== null && (!Number.isFinite(details.fees) || details.fees < 0 || details.fees > 100000000)) {
        return "Fees must be between 0 and 100000000, or left blank.";
      }
      return "";
    },
    create(companyId, details) {
      return FollowUp.api.post(`/api/companies/${encodeURIComponent(companyId)}/courses`, details);
    },
    update(companyId, courseId, details) {
      return FollowUp.api.put(`/api/companies/${encodeURIComponent(companyId)}/courses/${encodeURIComponent(courseId)}`, details);
    },
    canDeactivate(company, course) {
      return this.canManage(company) && !!course && String(course.status).toLowerCase() === "active";
    },
    deactivate(companyId, courseId) {
      return FollowUp.api.delete(`/api/companies/${encodeURIComponent(companyId)}/courses/${encodeURIComponent(courseId)}`);
    },
    list(companyId, filters = {}) {
      const query = new URLSearchParams({
        page: filters.page || 1,
        page_size: filters.page_size || 20,
        search: (filters.search || "").trim(),
        status: filters.status || "Active"
      });
      return FollowUp.api.get(`/api/companies/${encodeURIComponent(companyId)}/courses?${query}`);
    }
  };
})(window);
