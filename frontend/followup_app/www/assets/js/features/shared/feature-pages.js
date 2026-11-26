(function (window) {
  "use strict";

  const FollowUp = window.FollowUp;
  const pages = {
  };

  FollowUp.featurePages = {
    definitions: pages,
    render(path) {
      const page = pages[path];
      FollowUp.shell.render({
        title: page.title,
        content: `
          <section class="panel feature-placeholder">
            <div>
              <div class="feature-placeholder-mark">${page.icon}</div>
              <h2>${page.title} foundation is ready</h2>
              <p>${page.text} The navigation and responsive shell already support this feature; API work can be added without restructuring the app.</p>
            </div>
          </section>`
      });
    }
  };
})(window);
