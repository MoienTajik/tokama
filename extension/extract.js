// Injected into the tab after vendor/Readability.js, only after the click on Save. A classic script with no
// top-level const or let: it can be injected into the same tab twice.
// Returns { url, title, text }, or null when the tab holds nothing that can be saved.
function extract() {
  const type = document.contentType; // Chrome's PDF viewer is a page too; its type is application/pdf.
  if (!/^https?:$/.test(location.protocol) || !(type.startsWith('text/') || type === 'application/xhtml+xml')) {
    return null;
  }

  let text = '';
  try {
    // textContent puts nothing between blocks: without this, the last word of one joins the first of the next.
    const copy = document.cloneNode(true);
    for (const block of copy.querySelectorAll('p, div, li, h1, h2, h3, h4, h5, h6, td, th, dt, dd, pre, blockquote, figcaption')) {
      block.append('\n');
    }
    for (const br of copy.querySelectorAll('br')) br.after('\n');
    text = new Readability(copy).parse()?.textContent ?? '';
  } catch {
    // Readability gave up: take the page's own text.
  }

  if (!text.trim()) {
    // The live page, not the copy: innerText needs layout.
    text = (document.querySelector('article, main') ?? document.body)?.innerText ?? '';
  }

  // toWellFormed: a cut through an emoji leaves half of it, which is not valid JSON text.
  return { url: location.href, title: document.title.toWellFormed(), text: text.slice(0, 100000).toWellFormed() };
}
