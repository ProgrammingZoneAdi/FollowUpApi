(function (window) {
  "use strict";
  const F = window.FollowUp;
  const months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
  const formatters = new Map();

  // Calendar dates have no timezone. Only instants should cross a day boundary.
  function format(value, includeTime, zone, fallback) {
    if (value == null || value === "") return fallback;
    const plain = typeof value === "string" && /^\d{4}-\d{2}-\d{2}$/.test(value);
    const date = new Date(value);
    if (Number.isNaN(date.getTime())) return fallback;
    if (plain && date.toISOString().slice(0, 10) !== value) return fallback;
    const timeZone = plain ? "UTC" : zone || F.instituteTimeZone || "Asia/Kolkata";
    if (!formatters.has(timeZone)) {
      formatters.set(timeZone, new Intl.DateTimeFormat("en-IN", {
        timeZone, day: "2-digit", month: "2-digit", year: "numeric",
        hour: "numeric", minute: "2-digit", second: "2-digit", hour12: true, timeZoneName: "short"
      }));
    }
    const parts = Object.fromEntries(formatters.get(timeZone).formatToParts(date).map(p => [p.type, p.value]));
    const day = parts.day + "-" + months[Number(parts.month) - 1] + "-" + parts.year;
    if (!includeTime || plain) return day;
    return day + ", " + parts.hour + ":" + parts.minute + ":" + parts.second
      + " " + parts.dayPeriod.toUpperCase() + " " + parts.timeZoneName;
  }
  F.dates = {
    day: (value, zone, fallback = "—") => format(value, false, zone, fallback),
    timestamp: (value, zone, fallback = "—") => format(value, true, zone, fallback)
  };
})(window);
