(function (window) {
  "use strict";

  window.FollowUp = window.FollowUp || {};
  window.FollowUp.toast = function (message, type) {
    const toast = $("<div>", {
      class: `toast${type === "error" ? " is-error" : ""}`,
      text: message
    });

    $("#toast-region").append(toast);
    window.setTimeout(() => {
      if (window.matchMedia?.("(prefers-reduced-motion: reduce)").matches) toast.remove();
      else toast.fadeOut(180, () => toast.remove());
    }, 5000);
  };
})(window);
