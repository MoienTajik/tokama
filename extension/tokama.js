// What the popup and the options page share.

// The level of the API this extension is written for. Tokama names its own in Tokama-Api on every answer under /api.
export const LEVEL = 1;

const CODE = /^tks_[A-Za-z0-9_-]{43}$/;

export const isCode = (text) => CODE.test(text ?? '');

// The connection text that Tokama shows: its address, "#" and a code. Null for anything else. The host decides which
// address Chrome is asked for, so it is a plain name or an IP address: "*" is valid in a URL and would mean every site.
export function readText(text) {
  const value = text.trim();
  if (value.length > 300) return null;
  let url;
  try {
    url = new URL(value);
  } catch {
    return null;
  }

  const plain = (url.protocol === 'http:' || url.protocol === 'https:') && !url.username && !url.password &&
    url.pathname === '/' && !url.search && /^([a-z0-9._-]+|\[[0-9a-f:.]+\])$/.test(url.hostname);
  const code = url.hash.slice(1);
  return plain && isCode(code) ? { address: url.origin, code } : null;
}

// The permission for one address. The port is always written: a pattern without one means every port.
export function pattern(address) {
  const { protocol, hostname, port } = new URL(address);
  return `${protocol}//${hostname}:${port || (protocol === 'https:' ? 443 : 80)}/*`;
}

export const reachable = (address) => chrome.permissions.contains({ origins: [pattern(address)] });

// The connection: the address, the code for it, and the level of the last answer. storage.local, never storage.sync:
// that would copy the code to the browser vendor's servers.
export const read = () => chrome.storage.local.get(['address', 'code', 'level']);
export const store = (connection) => chrome.storage.local.set(connection);

export async function keepLevel(code, level) {
  if ((await read()).code === code) await chrome.storage.local.set({ level });
}

// Forgets the connection and gives Chrome's permission back. Only while this code is still the stored one: a late answer
// about an old code must not undo a newer connection. False when it did nothing.
export async function forget(code) {
  const stored = await read();
  if (stored.code !== code) return false;
  await chrome.storage.local.remove(['address', 'code', 'level']);
  await chrome.permissions.remove({ origins: [pattern(stored.address)] });
  return true;
}

// Null when there is no answer. The code goes to its own address only: no cookies, and no redirect takes it elsewhere.
export async function call({ address, code }, method, path, body) {
  try {
    return await fetch(address + path, {
      method,
      headers: { Authorization: `Bearer ${code}`, ...(body && { 'Content-Type': 'application/json' }) },
      body: body && JSON.stringify(body),
      credentials: 'omit',
      redirect: 'error',
      cache: 'no-store',
      signal: AbortSignal.timeout(30_000),
    });
  } catch {
    return null;
  }
}

// The level an answer names, or null when it names none: then something else than Tokama answered.
export function levelOf(response) {
  const value = response?.headers.get('Tokama-Api') ?? '';
  return /^\d{1,4}$/.test(value) ? Number(value) : null;
}

// Tokama and the extension are updated apart: the one before this level is fine too.
export const inRange = (level) => level === LEVEL || level === LEVEL - 1;

// The first of these that the browser says it is.
const BROWSERS = ['Microsoft Edge', 'Brave', 'Opera', 'Vivaldi', 'Google Chrome', 'Chromium'];

// Connects, and tells Tokama the names of this browser and system, so that the reader can tell their browsers apart.
export function sayWhichBrowser(connection) {
  const data = navigator.userAgentData;
  const browser = BROWSERS.find((name) => data?.brands?.some(({ brand }) => brand === name || (name === 'Opera' && brand.startsWith('Opera'))));
  return call(connection, 'POST', '/api/saves/connection', { browser, system: data?.platform || undefined });
}

// The links to pages of the person's Tokama: the stored address and a fixed path.
export const linkTo = (root, address) => {
  for (const link of root.querySelectorAll('a[data-site]')) link.href = address + link.dataset.site;
};
