// A button with data-copy="<id>" copies that field, or the text of an element that is no form field. Without this
// script it stays hidden and the reader selects the text.
(() => {
  for (const button of document.querySelectorAll('button[data-copy]')) {
    const field = document.getElementById(button.dataset.copy);
    const label = button.querySelector('[data-copy-label]');
    let timer;
    button.hidden = false;
    button.addEventListener('click', async () => {
      const isField = 'value' in field;
      if (isField) {
        field.select();
      } else {
        getSelection().selectAllChildren(field);
      }
      // Plain http has no navigator.clipboard, except on localhost.
      if (navigator.clipboard) {
        try {
          await navigator.clipboard.writeText(isField ? field.value : field.textContent);
        } catch {
          return; // The text is selected, so the reader can copy it.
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
