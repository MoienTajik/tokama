// The rail of /today. It changes attributes only, and never puts the address hash into a selector.
(() => {
  const tabs = Array.from(document.querySelectorAll('[data-tab]'));
  if (tabs.length > 0) {
    const keys = tabs.map((t) => t.dataset.tab);
    const show = (key) => {
      const selected = keys.includes(key) ? key : keys[0];
      for (const t of tabs) {
        const on = t.dataset.tab === selected;
        t.setAttribute('aria-selected', on ? 'true' : 'false');
        t.tabIndex = on ? 0 : -1;
        const panel = document.getElementById(t.getAttribute('aria-controls'));
        if (panel) panel.hidden = !on;
        // On a phone the tabs are a scrolling row: bring the chosen one into it.
        if (on) t.parentElement.scrollLeft = t.offsetLeft - 16;
      }
    };
    const fromHash = () => {
      let key = '';
      try { key = decodeURIComponent(location.hash.slice(1)); } catch { key = ''; }
      show(key);
    };
    const choose = (t) => {
      show(t.dataset.tab);
      history.replaceState(null, '', t.getAttribute('href'));
      // The rail is sticky, so a tab is often chosen far down a list: show the new one from its top.
      const layout = t.closest('.digest-page__layout');
      if (layout && layout.getBoundingClientRect().top < 0) layout.scrollIntoView();
    };
    const steps = { ArrowDown: 1, ArrowRight: 1, ArrowUp: -1, ArrowLeft: -1 };
    for (const t of tabs) {
      t.addEventListener('click', (ev) => { ev.preventDefault(); choose(t); });
      t.addEventListener('keydown', (ev) => {
        let j;
        if (ev.key === 'Home') j = 0;
        else if (ev.key === 'End') j = tabs.length - 1;
        else if (Object.hasOwn(steps, ev.key)) j = (tabs.indexOf(t) + steps[ev.key] + tabs.length) % tabs.length;
        else return;
        ev.preventDefault();
        tabs[j].focus();
        choose(tabs[j]);
      });
    }
    window.addEventListener('hashchange', fromHash); // also serves "See what was left out" (#not-picked)
    fromHash();
  }

  // ?wait= belongs to one view: after a reload the button is live again.
  if (location.search) history.replaceState(null, '', location.pathname + location.hash);
})();
