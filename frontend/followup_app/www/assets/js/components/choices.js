(function (window) {
  "use strict";
  const F = window.FollowUp;
  const fields = {
    course: ["courses", "courses"], source: ["sources", "sources"],
    assignee: ["team", "people"], intake: ["today", "intakes"]
  };
  const controls = new WeakMap();
  let serial = 0;

  // The select remains the only named field. An unconfirmed search never
  // changes the selection, participates in FormData, or creates a draft.
  function enhance(select, kind) {
    if (!select || !("showPopover" in HTMLElement.prototype)) return;
    if (controls.has(select)) return controls.get(select)();
    const label = select.closest("label");
    if (!label || !select.form || select.multiple || select.required) return;
    const [icon, group] = fields[kind];
    const name = label.querySelector("span").textContent;
    const id = "choice-" + (++serial);
    const wrapper = document.createElement("span");
    wrapper.className = "choice-field";
    wrapper.innerHTML = F.ui.icon(icon) +
      '<input type="text" class="field" role="combobox" autocomplete="off" spellcheck="false" aria-autocomplete="list" aria-expanded="false">' +
      F.ui.icon("down");
    const input = wrapper.querySelector("input");
    input.id = id;
    input.setAttribute("aria-controls", id + "-options");
    label.htmlFor = id;
    const menu = document.createElement("div");
    menu.className = "choice-popup";
    menu.popover = "manual";
    menu.innerHTML = '<div class="choice-caption" role="status" aria-live="polite"></div><div class="choice-options" role="listbox"></div>';
    const list = menu.lastElementChild;
    list.id = id + "-options";
    list.setAttribute("aria-label", name);
    select.after(wrapper);
    select.form.after(menu);
    select.hidden = true;
    let open = false, items = [], current = -1, listeners;

    function sync() {
      if (open) return close();
      input.disabled = select.disabled;
      input.value = select.selectedOptions[0]?.text || "";
      input.placeholder = select.disabled ? "Loading…" : "All " + group;
      input.title = input.value;
      wrapper.classList.toggle("has-value", Boolean(select.value));
    }
    function close() {
      if (!open) return;
      open = false;
      listeners.abort();
      menu.hidePopover();
      input.setAttribute("aria-expanded", "false");
      input.removeAttribute("aria-activedescendant");
      list.replaceChildren();
      sync();
    }
    function choose(index) {
      const option = items[index];
      if (!option || option.disabled) return;
      const changed = option.index !== select.selectedIndex;
      select.selectedIndex = option.index;
      close();
      if (changed) {
        select.dispatchEvent(new Event("input", { bubbles: true }));
        select.dispatchEvent(new Event("change", { bubbles: true }));
      }
    }
    function highlight(index) {
      list.children[current]?.classList.remove("is-current");
      current = index;
      const row = list.children[index];
      if (!row) return input.removeAttribute("aria-activedescendant");
      row.classList.add("is-current");
      input.setAttribute("aria-activedescendant", row.id);
      if (row.offsetTop < list.scrollTop) list.scrollTop = row.offsetTop;
      else if (row.offsetTop + row.offsetHeight > list.scrollTop + list.clientHeight)
        list.scrollTop = row.offsetTop + row.offsetHeight - list.clientHeight;
    }
    function place(event) {
      if (!open || (event?.target instanceof Node && menu.contains(event.target))) return;
      const rect = input.getBoundingClientRect(), view = window.visualViewport;
      // Use the remaining visible space between the sticky header, the on-screen
      // keyboard and mobile navigation. The popover itself is in the top layer.
      const header = document.querySelector(".topbar")?.getBoundingClientRect();
      const nav = document.querySelector(".mobile-nav")?.getBoundingClientRect();
      const left = view?.offsetLeft || 0;
      const top = Math.max(view?.offsetTop || 0, header?.bottom || 0);
      const bottom = Math.min((view?.offsetTop || 0) + (view?.height || window.innerHeight),
        nav?.height ? nav.top : window.innerHeight);
      const width = Math.min(Math.max(rect.width, 264), (view?.width || window.innerWidth) - 24);
      if (!input.isConnected || rect.top > bottom || rect.bottom < top || !rect.width) return close();
      const above = rect.top - top - 16, below = bottom - rect.bottom - 16;
      const desired = Math.min(338, list.scrollHeight + menu.firstElementChild.offsetHeight + 2);
      const flip = below < desired && above > below;
      menu.style.width = width + "px";
      menu.style.left = Math.max(left + 12, Math.min(rect.left, left + (view?.width || window.innerWidth) - width - 12)) + "px";
      menu.style.maxHeight = Math.max(80, Math.min(338, flip ? above : below)) + "px";
      menu.style.top = (flip ? rect.top - menu.offsetHeight - 6 : rect.bottom + 6) + "px";
    }
    function render() {
      const term = input.value.toLowerCase().trim();
      items = Array.from(select.options).filter(o => !o.disabled && !o.hidden && (!term || o.text.toLowerCase().includes(term)));
      const selected = items.findIndex(o => o.selected);
      menu.firstElementChild.textContent = items.length
        ? name + " · " + items.length + (items.length === 1 ? " option" : " options")
        : "No matches. Try a different name.";
      list.innerHTML = items.map((o, index) => {
        const prefix = kind === "assignee" && o.value ? F.ui.avatar(o.text) : F.ui.icon(o.value ? icon : "filter");
        return '<div role="option" id="' + id + '-' + index + '" aria-selected="' + o.selected + '">' +
          prefix + '<span>' + F.escapeHtml(o.text) + '</span>' + (o.selected ? F.ui.icon("check") : "") + '</div>';
      }).join("");
      list.scrollTop = 0;
      place();
      highlight(selected < 0 ? 0 : selected);
    }
    function show(typed) {
      if (open || select.disabled) return;
      open = true;
      input.value = typed || "";
      input.removeAttribute("title");
      input.placeholder = "Find " + group + "…";
      input.setAttribute("aria-expanded", "true");
      menu.showPopover();
      listeners = new AbortController();
      const options = { signal: listeners.signal };
      window.addEventListener("resize", place, options);
      window.addEventListener("scroll", place, { ...options, capture: true });
      window.visualViewport?.addEventListener("resize", place, options);
      window.visualViewport?.addEventListener("scroll", place, options);
      window.addEventListener("hashchange", close, options);
      render();
    }
    input.addEventListener("click", () => show());
    input.addEventListener("focus", () => input.select());
    input.addEventListener("keydown", event => {
      if (!open && event.key.length === 1 && !event.ctrlKey && !event.metaKey && !event.altKey) input.select();
    });
    input.addEventListener("input", () => open ? render() : show(input.value));
    input.addEventListener("blur", close);
    input.addEventListener("keydown", event => {
      if (event.isComposing) return;
      const key = event.key;
      if (!open && ["Enter", "ArrowDown", "ArrowUp", " "].includes(key)) {
        event.preventDefault(); show(); return;
      }
      if (!open || !["ArrowDown", "ArrowUp", "Enter", "Escape"].includes(key)) return;
      event.preventDefault();
      event.stopPropagation();
      if (key === "Escape") close();
      else if (key === "Enter") choose(current);
      else if (items.length) highlight(Math.max(0, Math.min(items.length - 1, current + (key === "ArrowDown" ? 1 : -1))));
    });
    menu.addEventListener("mousedown", event => event.preventDefault());
    list.addEventListener("click", event => {
      const row = event.target.closest('[role="option"]');
      if (row) choose(Array.from(list.children).indexOf(row));
    });
    select.addEventListener("change", sync);
    select.form.addEventListener("reset", () => queueMicrotask(sync));
    controls.set(select, sync);
    sync();
  }
  F.choices = { enhance };
})(window);
