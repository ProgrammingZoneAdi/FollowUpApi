(function (window) {
  "use strict";

  const FollowUp = window.FollowUp;

  function buildUrl(path) {
    const base = FollowUp.config.apiBaseUrl.replace(/\/+$/, "");
    const endpoint = path.startsWith("/") ? path : `/${path}`;
    return `${base}${endpoint}`;
  }

  function request(options) {
    if (FollowUp.config.configurationError) {
      return $.Deferred().reject(new Error(FollowUp.config.configurationError)).promise();
    }
    const token = FollowUp.storage.getToken();

    return $.ajax({
      url: buildUrl(options.path),
      method: options.method || "GET",
      timeout: FollowUp.config.requestTimeoutMs,
      contentType: "application/json",
      dataType: "json",
      headers: token ? { Authorization: `Bearer ${token}` } : {},
      data: options.data === undefined ? undefined : JSON.stringify(options.data)
    }).then((response) => {
      if (response && Object.prototype.hasOwnProperty.call(response, "success")) {
        if (!response.success) {
          return $.Deferred().reject(new Error(response.message || "Request failed")).promise();
        }
        if (response.data?.time_zone) {
          FollowUp.instituteTimeZone = response.data.time_zone;
        }
        return response.data;
      }
      return response;
    }, (xhr, status) => {
      if (xhr.status === 401 && token && FollowUp.storage.getToken() === token) {
        FollowUp.storage.clearSession();
        FollowUp.sessionNotice = "Your session expired or access was revoked. Please sign in again.";
        FollowUp.router.navigate("/login");
      }
      const message = xhr.responseJSON && xhr.responseJSON.message;
      const fallback = status === "timeout"
        ? "Request timed out. The request may have completed; check before retrying."
        : xhr.status === 0
          ? (FollowUp.config.environment === "development"
            ? "Cannot reach " + FollowUp.config.apiBaseUrl + ". Check dotnet run and npm start on the laptop. Use the address printed by npm start."
            : "Cannot reach the API. Check your connection and make sure the backend is running.")
          : "Request failed. Please try again.";
      const failure = new Error(xhr.status === 409
        ? (message || "The record changed.") + " Close and reopen the details to reload; your changes have not been automatically retried."
        : message || fallback);
      failure.status = xhr.status;
      return $.Deferred().reject(failure).promise();
    });
  }

  FollowUp.api = {
    get(path) {
      return request({ path });
    },
    post(path, data) {
      return request({ path, method: "POST", data });
    },
    put(path, data) {
      return request({ path, method: "PUT", data });
    },
    patch(path, data) {
      return request({ path, method: "PATCH", data });
    },
    delete(path) {
      return request({ path, method: "DELETE" });
    }
  };
})(window);
