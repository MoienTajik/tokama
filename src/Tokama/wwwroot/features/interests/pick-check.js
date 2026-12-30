// An answer is a plain form post that loads the page again. This puts the reader back where they were.
(() => {
  const key = 'pick-check-scroll';
  document.addEventListener('submit', (ev) => {
    if (ev.target.matches('[data-answer]')) sessionStorage.setItem(key, String(window.scrollY));
  });
  const at = sessionStorage.getItem(key);
  if (at === null) return;
  sessionStorage.removeItem(key);
  // After the load: the browser's own jump to the address's #a… comes before it.
  window.addEventListener('load', () => window.scrollTo({ top: Number(at), behavior: 'instant' }));
})();
