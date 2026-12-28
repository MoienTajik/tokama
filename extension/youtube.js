// Reads the transcript of a YouTube video. Injected into a watch page only after the click on Save.
//
// It opens the transcript panel of the page and reads what YouTube loads there, in the reader's own session. It calls
// no caption endpoint of YouTube.
//
// Ported from Implighter, src/features/summarize/youtube.js (https://github.com/MojtabaTajik/Implighter):
//
// MIT License
//
// Copyright (c) 2026 Moji Tajik
//
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
// documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
// rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to
// permit persons to whom the Software is furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
// Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
// WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
// COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
// OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
//
// A classic script with no top-level const or let: it can be injected into the same tab twice.

// The part that needs upkeep: YouTube changes its page.
var YOUTUBE = {
  // The whole label, never a part of it: the Subscribe button's label holds the channel's name.
  button: ['ytd-video-description-transcript-section-renderer button', "button[aria-label='Show transcript' i]"],
  // The first that finds segments is used. The first line is the markup of 2026-12-22; the others are Implighter's.
  // Only the page that a visitor without an account gets was seen, and YouTube rolls out page versions step by step.
  markup: [
    ['transcript-segment-view-model', '.ytwTranscriptSegmentViewModelTimestamp', ':scope > .ytAttributedStringHost'],
    ['ytd-transcript-segment-renderer', '.segment-timestamp', '.segment-text'],
    ['ytd-transcript-body-renderer .segment', '.segment-timestamp', '.segment-text'],
    ["[class*='transcript-segment']", '.segment-timestamp', '.segment-text'],
  ],
  openPanel: "ytd-engagement-panel-section-list-renderer[visibility='ENGAGEMENT_PANEL_VISIBILITY_EXPANDED']",
  closeButton: '#visibility-button button', // not by its label: that is in the reader's language
  title: 'h1.ytd-watch-metadata',
  page: 'ytd-watch-flexy[video-id]', // which video the page shows now
};

// What the last read in this tab returned, to know it again. `var` without a value: a second injection keeps it.
var lastTranscript;

// YouTube goes from video to video without loading a page. For a second or two the address names the next video while
// the page still shows the one before, with its transcript.
function showsVideo(video) {
  const shown = document.querySelector(YOUTUBE.page)?.getAttribute('video-id');
  return new URLSearchParams(location.search).get('v') === video && (!shown || shown === video);
}

// "1:02:03" is 3723. Null for anything else, never a number that only looks right.
function transcriptSeconds(label) {
  if (!/^(\d+:)?\d+:\d\d$/.test(label)) return null;
  return label.split(':').reduce((total, part) => total * 60 + Number(part), 0);
}

function transcriptSegments() {
  for (const [segment, time, text] of YOUTUBE.markup) {
    const read = [...document.querySelectorAll(segment)].flatMap((element) => {
      const t = transcriptSeconds(element.querySelector(time)?.textContent.trim() ?? '');
      const said = element.querySelector(text)?.textContent.replace(/\s+/g, ' ').trim();
      return t === null || !said ? [] : [{ t, text: said }];
    });
    if (read.length) return read;
  }
  return [];
}

// Caption fragments are a few words each, thousands of them in a long video. Spans of about 220 characters, each with
// the second where it starts, keep a two-hour video far below the server's 5,000 segments.
function mergeSegments(segments) {
  const merged = [];
  for (const { t, text } of segments) {
    const last = merged.at(-1);
    if (last && last.text.length + text.length + 1 <= 220) last.text += ` ${text}`;
    else merged.push({ t, text });
  }
  // The server's limits for one segment and for their number.
  return merged.slice(0, 5000).map(({ t, text }) => ({ t, text: text.slice(0, 1000).toWellFormed() }));
}

// Returns { url, title, segments }, with no segments for a video without a transcript; { changed: true } when the page
// went to another video, or had not arrived at this one; null on any other page.
async function readVideo() {
  if (location.origin !== 'https://www.youtube.com' || location.pathname !== '/watch') return null;
  const video = new URLSearchParams(location.search).get('v');
  if (!video) return null;

  const pause = () => new Promise((resolve) => setTimeout(resolve, 150));
  for (const deadline = Date.now() + 4000; !showsVideo(video) && Date.now() < deadline; ) await pause();
  if (!showsVideo(video)) return { changed: true };

  // Never the transcript that another video had, should a panel keep it.
  const own = () => {
    const read = transcriptSegments();
    return lastTranscript && lastTranscript.video !== video && lastTranscript.text === JSON.stringify(read) ? [] : read;
  };
  let segments = own();
  if (!segments.length) {
    const button = YOUTUBE.button.map((selector) => document.querySelector(selector)).find(Boolean);
    if (button) {
      const before = new Set(document.querySelectorAll(YOUTUBE.openPanel));
      // Leave the page as it was found: close what this click opened.
      const close = () => {
        const opened = [...document.querySelectorAll(YOUTUBE.openPanel)].filter((panel) => !before.has(panel));
        for (const panel of opened) panel.querySelector(YOUTUBE.closeButton)?.click();
        return opened.length;
      };
      button.click();
      for (const deadline = Date.now() + 4000; !segments.length && showsVideo(video) && Date.now() < deadline; ) {
        await pause();
        segments = own();
      }
      // A slow page opens its panel late. Not on another video: that panel is not this read's.
      if (!close() && !segments.length) setTimeout(() => showsVideo(video) && close(), 3000);
    }
  }
  if (!showsVideo(video)) return { changed: true };
  if (segments.length) lastTranscript = { video, text: JSON.stringify(segments) };

  const title = document.querySelector(YOUTUBE.title)?.textContent.trim()
    || document.title.replace(/^\(\d+\) | - YouTube$/g, '');
  // The video's address and nothing else: one video is one save, and no search words or playlist go along.
  const url = `https://www.youtube.com/watch?v=${encodeURIComponent(video)}`;
  return { url, title: title.toWellFormed(), segments: mergeSegments(segments) };
}
