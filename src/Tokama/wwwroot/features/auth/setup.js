// Chooses the browser's time zone on the first visit. The server checks whatever is posted.
(() => {
  const list = document.querySelector('select[data-auth-zone]');
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  if (!list || !zone) return;
  if (![...list.options].some((option) => option.value === zone)) list.add(new Option(zone, zone));
  list.value = zone;
})();
