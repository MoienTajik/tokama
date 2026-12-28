// Runs on /settings/extension in the answer that shows the connection text. That answer came from a POST: without this,
// a reload would post again and make another code.
history.replaceState(null, '', location.pathname);

// The address in the text is the one this browser reached the page at. Behind a proxy only the browser knows it.
const field = document.querySelector('[data-connection-text]');
field.value = location.origin + field.value.slice(field.value.indexOf('/#'));
