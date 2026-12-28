// "Show the password", for every password field of its form. Without this script the box stays hidden.
(() => {
  for (const box of document.querySelectorAll('input[data-show-password]')) {
    const fields = box.form.querySelectorAll('input[type="password"]');
    const show = () => { fields.forEach(field => { field.type = box.checked ? 'text' : 'password'; }); };
    box.closest('[data-show-password-row]').hidden = false;
    box.addEventListener('change', show);
    show(); // A browser may keep the box ticked when it goes back to the page.
  }
})();
