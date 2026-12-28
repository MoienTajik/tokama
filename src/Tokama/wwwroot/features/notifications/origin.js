// The address the owner opens Tokama at, for the links in emails. Right behind a proxy too, which the server cannot
// know. Without this script the server takes the address of the request.
for (const field of document.querySelectorAll('input[data-origin]')) {
  field.value = location.origin;
}
