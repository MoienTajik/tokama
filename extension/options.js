import {
  call, forget, isCode, keepLevel, levelOf, linkTo, pattern, reachable, read, readText, sayWhichBrowser, store,
} from './tokama.js';

const $ = (id) => document.getElementById(id);
const input = $('code');
const button = $('paste').querySelector('button');

const NOT_A_TEXT = 'That isn’t a connection text. Copy it again under Settings, Extension, in your Tokama.';
const NOT_ALLOWED = 'Chrome didn’t allow it, so nothing is connected. Press Connect again and choose Allow. Save to Tokama asks for this one address only.';
const REFUSED = 'Your Tokama doesn’t accept this text. Each one works once, for 15 minutes. Make a new one under Settings, Extension. If you didn’t use this one yourself, look at the browsers listed there and remove any that isn’t yours.';
const noAnswer = (host) => `No answer from ${host}. Is Tokama running, and can this computer reach it?`;

// The connection on screen, or none.
function show(connection, justDisconnected = false) {
  $('removed').hidden = true;
  $('connected').hidden = !connection;
  $('not-connected').hidden = Boolean(connection);
  $('disconnected').hidden = !justDisconnected;
  if (!connection) return;
  $('where').textContent = new URL(connection.address).host;
  linkTo(document, connection.address);
}

function fieldError(text) {
  $('code-error').hidden = !text;
  $('code-error-text').textContent = text ?? '';
  $('code-help').hidden = Boolean(text);
  input.setAttribute('aria-invalid', String(Boolean(text)));
  input.setAttribute('aria-describedby', text ? 'code-error' : 'code-help');
}

function waiting(isWaiting) {
  button.disabled = isWaiting;
  button.textContent = isWaiting ? 'Waiting for Chrome…' : 'Connect';
}

// Trades the code of the text for one of this browser's own. Gives the sentence to show when that fails.
async function connect(target) {
  const host = new URL(target.address).host;
  let allowed = false;
  try {
    // The first thing awaited after the click: Chrome asks only while it still counts as one.
    allowed = await chrome.permissions.request({ origins: [pattern(target.address)] });
  } catch {
    // Same as a refusal.
  }
  if (!allowed) return NOT_ALLOWED;

  const response = await sayWhichBrowser(target);
  const level = levelOf(response);
  const code = level !== null && response.status === 200 ? (await response.json().catch(() => null))?.code : null;
  const before = await read();
  if (!isCode(code)) {
    // The permission goes back, except where a stored connection needs it.
    if (before.address !== target.address) await chrome.permissions.remove({ origins: [pattern(target.address)] });
    return level !== null && response.status === 401 ? REFUSED : noAnswer(host);
  }

  await store({ address: target.address, code, level });
  // An earlier code for this address removes its own row. Its answer doesn't matter. A code of another address stays
  // where it is: it goes nowhere else.
  if (before.address === target.address) call(before, 'DELETE', '/api/saves/connection');
}

$('paste').addEventListener('submit', async (event) => {
  event.preventDefault();
  const target = readText(input.value);
  if (!target) return fieldError(NOT_A_TEXT);

  waiting(true);
  const error = await connect(target);
  waiting(false);
  if (error) return fieldError(error);
  input.value = '';
  fieldError(null);
  show(await read());
});

$('disconnect').addEventListener('click', async () => {
  await forget((await read()).code);
  show(null, true);
});

const stored = await read();
const connected = Boolean(stored.code) && (await reachable(stored.address));
show(connected ? stored : null);

// Also how Tokama learns a browser's new name. Only its own 401 says the code is gone: no answer does not.
if (connected) {
  const response = await sayWhichBrowser(stored);
  const level = levelOf(response);
  if (level !== null) await keepLevel(stored.code, level);
  if (level !== null && response.status === 401 && (await forget(stored.code))) {
    show(null);
    $('removed').hidden = false;
  }
}
