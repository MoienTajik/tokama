// A button with data-copy="<id of a field>" copies that field. Without this script it stays hidden and the reader
// selects the field.
(() => {
  for (const button of document.querySelectorAll('button[data-copy]')) {
    const field = document.getElementById(button.dataset.copy);
    const label = button.querySelector('[data-copy-label]');
    let timer;
    button.hidden = false;
    button.addEventListener('click', async () => {
      field.select();
      // Plain http has no navigator.clipboard, except on localhost.
      if (navigator.clipboard) {
        try {
          await navigator.clipboard.writeText(field.value);
        } catch {
          return; // The field is selected, so the reader can copy it.
        }
      } else if (!document.execCommand('copy')) {
        return;
      }
      if (!label) return;
      label.textContent = 'Copied';
      clearTimeout(timer);
      timer = setTimeout(() => { label.textContent = 'Copy'; }, 2000);
    });
  }
})();
