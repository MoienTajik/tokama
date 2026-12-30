// While the server asks the provider, which can take a while, the button says so and can't be pressed twice.
for (const form of document.querySelectorAll('form[data-key-check]')) {
  const button = form.querySelector('button[data-busy]');
  const ring = button.querySelector('[aria-hidden]');
  const label = button.querySelector('[data-label]');
  const input = form.querySelector('input[name=key]');
  // Only the key field's help, and only in the form with that field.
  const help = input && document.getElementById('key-help');
  const idle = { label: label.textContent, help: help?.textContent };

  const setBusy = (busy) => {
    button.disabled = busy;
    if (busy) {
      button.setAttribute('aria-busy', 'true');
    } else {
      button.removeAttribute('aria-busy');
    }
    ring.hidden = !busy;
    label.textContent = busy ? button.dataset.busy : idle.label;
    if (input) {
      input.readOnly = busy;
    }
    if (help) {
      help.textContent = busy ? 'This can take up to 15 seconds.' : idle.help;
    }
  };

  form.addEventListener('submit', () => {
    setBusy(true);
    // Stop or Esc ends the request without telling the page. By now the server has answered if it is going to.
    setTimeout(setBusy, 20_000, false);
  });
}

// A page that the browser brings back from its history would still look busy.
window.addEventListener('pageshow', (event) => {
  if (event.persisted) {
    location.replace(location.pathname);
  }
});
