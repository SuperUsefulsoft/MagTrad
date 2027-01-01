// Runs in the page: finds the comic images, and puts the translated ones in their place.
'use strict';

(() => {
  if (globalThis.comicTranslator) return; // added again after a click or a reload
  globalThis.comicTranslator = true;

  const SMALLEST = 250, TOGETHER = 2;
  const top = window === window.top;
  const known = new Map(); // element → what is known of its image
  const queue = [];
  let on = false, original = false, working = 0, run = 0, problem = '';
  const send = message => { try { return chrome.runtime.sendMessage(message); } catch { return Promise.resolve({ error: 'The add-on was updated. Reload this page.', stop: true }); } };

  // ---- Images ----

  const isCanvas = el => el instanceof HTMLCanvasElement;
  const sourceOf = el => isCanvas(el) ? '' : el.currentSrc || el.src;

  function isComic(el) {
    if (isCanvas(el)) return el.width >= SMALLEST && el.height >= SMALLEST;
    if (!el.complete || el.naturalWidth < SMALLEST || el.naturalHeight < SMALLEST) return false;
    return !/^data:image\/(svg|gif)|\.(svg|gif)([?#]|$)/i.test(sourceOf(el));
  }

  /** Looks at an image again: it can be new, or have got another picture. */
  function look(el, always = false) {
    if (!on && !always) return;
    let item = known.get(el);
    if (item?.ours && !isCanvas(el) && el.getAttribute('srcset') === item.ours && el.getAttribute('src') === item.src) return;
    if (item && !item.ours && !always && item.source === sourceOf(el) && !isCanvas(el)) return;
    if (item) forget(el);
    if (!always && !isComic(el)) return;
    item = { el, source: sourceOf(el), state: 'seen', always };
    known.set(el, item);
    if (always) add(item); else near.observe(el);
  }

  function forget(el) {
    const item = known.get(el);
    if (!item) return;
    near.unobserve(el);
    hide(item);
    if (item.url) URL.revokeObjectURL(item.url);
    item.state = 'gone';
    known.delete(el);
  }

  function add(item) {
    item.state = 'waiting';
    queue.push(item);
    work();
  }

  // Only what is on screen or comes soon is translated, so that a long page does not use up the daily limit.
  const near = new IntersectionObserver(entries => {
    for (const entry of entries) {
      const item = known.get(entry.target);
      if (!item || !entry.isIntersecting || item.state !== 'seen' || entry.boundingClientRect.width < 120) continue;
      near.unobserve(item.el);
      add(item);
    }
  }, { rootMargin: '50% 0px 150% 0px' });

  const distance = item => { const r = item.el.getBoundingClientRect(); return r.bottom < 0 ? 2 * -r.bottom : Math.max(0, r.top); };

  function work() {
    while (working < TOGETHER && queue.length > 0) {
      queue.sort((a, b) => distance(a) - distance(b));
      const item = queue.shift();
      if (item.state !== 'waiting') continue;
      if (!item.el.isConnected) { known.delete(item.el); continue; }
      working++;
      item.state = 'working';
      tell();
      const now = run;
      translate(item).catch(e => ({ error: String(e.message || e) })).then(async answer => {
        working--;
        if (now !== run && !item.always || item.state !== 'working') return;
        if (answer.data) {
          const blob = toBlob(answer.data);
          item.picture = await createImageBitmap(blob);
          item.url = URL.createObjectURL(blob);
          item.state = 'done';
          if (!original) show(item);
        }
        else {
          item.state = answer.none ? 'none' : 'failed';
          if (answer.error && (answer.stop || item.always)) problem = answer.error;
          if (answer.none && item.always) problem = 'No text to translate was found in that image.';
          if (answer.stop) for (const other of queue.splice(0)) other.state = 'failed';
        }
      }).finally(() => { tell(); work(); });
    }
  }

  function toBlob(base64) {
    const text = atob(base64), bytes = new Uint8Array(text.length);
    for (let i = 0; i < text.length; i++) bytes[i] = text.charCodeAt(i);
    return new Blob([bytes], { type: 'image/jpeg' });
  }

  const toData = blob => new Promise((done, fail) => { const r = new FileReader(); r.onload = () => done(r.result); r.onerror = () => fail(r.error); r.readAsDataURL(blob); });

  async function translate(item) {
    const message = { type: 'translate', always: item.always };
    if (isCanvas(item.el)) {
      // Fails when the picture on it comes from another website. There is no way around that.
      const blob = await new Promise(done => item.el.toBlob(done, 'image/png'));
      if (!blob) return { error: 'This image cannot be read.' };
      item.before = await createImageBitmap(blob);
      message.data = await toData(blob);
    }
    else if (/^(blob|data):/.test(item.source)) message.data = await toData(await (await fetch(item.source)).blob());
    else message.url = item.source;
    return send(message);
  }

  // ---- Showing ----

  function show(item) {
    const el = item.el;
    if (isCanvas(el)) { draw(item, item.picture); return; }
    if (item.ours) return;
    // "srcset" wins from "src", so what the page itself uses stays. That is only sure with widths ("w"): next to a density ("2x"),
    // "src" counts as "1x" and can be chosen. "sizes" keeps the image at its own size, also when the translated one has more pixels.
    item.src = el.getAttribute('src');
    item.srcset = el.getAttribute('srcset');
    item.sizes = el.getAttribute('sizes');
    item.sources = el.parentElement?.tagName === 'PICTURE' ? [...el.parentElement.querySelectorAll('source')].map(s => [s, s.getAttribute('srcset')]) : [];
    const width = el.naturalWidth;
    item.ours = item.url + ' ' + item.picture.width + 'w';
    for (const [source] of item.sources) source.removeAttribute('srcset');
    el.setAttribute('sizes', width + 'px');
    el.setAttribute('srcset', item.ours);
  }

  function hide(item) {
    const el = item.el;
    if (isCanvas(el)) { if (item.before && item.drawn) draw(item, item.before); return; }
    if (!item.ours) return;
    // Unless the page has put another picture there itself.
    if (el.getAttribute('srcset') === item.ours) {
      for (const [source, srcset] of item.sources) if (srcset !== null) source.setAttribute('srcset', srcset);
      if (item.sizes !== null) el.setAttribute('sizes', item.sizes); else el.removeAttribute('sizes');
      if (item.srcset !== null) el.setAttribute('srcset', item.srcset); else el.removeAttribute('srcset');
    }
    item.ours = null;
  }

  function draw(item, picture) {
    const g = item.el.getContext('2d');
    if (!g) return;
    g.save();
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.globalAlpha = 1;
    g.globalCompositeOperation = 'source-over';
    g.drawImage(picture, 0, 0, item.el.width, item.el.height);
    g.restore();
    item.drawn = picture === item.picture;
    item.look = signature(item.el);
  }

  // A page turn in a reader that uses a canvas gives no event, so its look is compared from time to time.
  const small = document.createElement('canvas');
  small.width = small.height = 12;
  const smallDraw = small.getContext('2d', { willReadFrequently: true });
  function signature(canvas) {
    try { smallDraw.clearRect(0, 0, 12, 12); smallDraw.drawImage(canvas, 0, 0, 12, 12); return smallDraw.getImageData(0, 0, 12, 12).data.join(); }
    catch { small.width = 12; return null; } // a picture from another website
  }

  function checkCanvases() {
    if (!on) return;
    for (const canvas of document.querySelectorAll('canvas')) {
      if (canvas.width < SMALLEST || canvas.height < SMALLEST) continue;
      const item = known.get(canvas), now = signature(canvas);
      if (now === null || item && item.look === now || item?.state === 'working') continue;
      // Twice the same, so that it is not in the middle of a page turn.
      if (canvas.comicLook !== now) { canvas.comicLook = now; continue; }
      if (new Set(now.split(',')).size < 4) continue; // still empty
      if (item) { item.drawn = false; forget(canvas); }
      look(canvas);
      const fresh = known.get(canvas);
      if (fresh) fresh.look = now;
    }
  }

  // ---- The page ----

  const scan = root => {
    if (root instanceof HTMLImageElement) look(root);
    else if (root.querySelectorAll) for (const el of root.querySelectorAll('img')) look(el);
  };
  const changes = new MutationObserver(list => {
    for (const change of list) {
      if (change.type === 'attributes') {
        // The new picture is looked at when it has loaded. Until then the old translation must not stay in front of it.
        const el = change.target, item = known.get(el);
        if (item?.ours && (el.getAttribute('srcset') !== item.ours || el.getAttribute('src') !== item.src)) forget(el);
      }
      else {
        for (const node of change.addedNodes) scan(node);
        for (const node of change.removedNodes)
          for (const el of node instanceof HTMLImageElement ? [node] : node.querySelectorAll?.('img') || []) if (!el.isConnected) forget(el);
      }
    }
  });
  const loaded = e => { if (e.target instanceof HTMLImageElement) look(e.target); };
  let timer = 0;

  function start() {
    if (on) return;
    on = true; original = false; problem = '';
    run++;
    document.addEventListener('load', loaded, true);
    changes.observe(document, { subtree: true, childList: true, attributes: true, attributeFilter: ['src', 'srcset'] });
    timer = setInterval(checkCanvases, 1000);
    scan(document);
    tell();
  }

  function stop() {
    on = false; run++; problem = '';
    document.removeEventListener('load', loaded, true);
    changes.disconnect();
    clearInterval(timer);
    queue.length = 0;
    for (const el of [...known.keys()]) forget(el);
    counts.clear();
    pill?.remove();
    pill = null;
  }

  function showOriginal(yes) {
    original = yes;
    for (const item of known.values()) if (item.state === 'done') if (yes) hide(item); else show(item);
    tell();
  }

  // ---- The small bar in the corner ----

  const counts = new Map(); // per frame, in the top frame
  let pill = null, parts = null, always = false;

  function tell() {
    const states = [...known.values()].map(i => i.state), count = s => states.filter(x => x === s).length;
    const mine = { done: count('done'), busy: count('working') + count('waiting'), none: count('none'), failed: count('failed'), problem };
    if (top) { counts.set(0, mine); paint(); } else send({ type: 'count', ...mine });
  }

  function paint() {
    if (!top) return;
    const sum = name => [...counts.values()].reduce((n, c) => n + c[name], 0);
    const done = sum('done'), busy = sum('busy'), failed = sum('failed'), trouble = [...counts.values()].map(c => c.problem).find(p => p);
    if (!on && !busy && !done && !trouble) return;
    if (!pill) build();
    const images = n => n === 1 ? '1 image' : n + ' images';
    parts.text.textContent = trouble || (busy ? `Translating ${images(busy)}...` + (done ? ` ${done} done` : '')
      : done ? images(done) + ' translated' + (failed ? `, ${failed} could not be done` : '')
      : failed ? images(failed) + ' could not be translated'
      : 'Nothing to translate found in images here yet');
    parts.bar.classList.toggle('busy', busy > 0 && !trouble);
    parts.swap.textContent = original ? 'Translation' : 'Original';
    parts.swap.hidden = done === 0;
    parts.label.hidden = !on;
    parts.box.checked = always;
  }

  function build() {
    pill = document.createElement('div');
    pill.style.cssText = 'all: initial; position: fixed; right: 16px; bottom: 16px; z-index: 2147483647;';
    const shadow = pill.attachShadow({ mode: 'closed' });
    const sheet = new CSSStyleSheet();
    sheet.replaceSync(`
      .bar { display: flex; align-items: center; gap: 10px; max-width: min(560px, calc(100vw - 32px)); box-sizing: border-box; padding: 8px 8px 8px 14px; border-radius: 12px;
        background: #1b2133; color: #e8ebf2; font: 13px/1.4 "Segoe UI", system-ui, sans-serif; box-shadow: 0 4px 18px rgba(0, 0, 0, .35); border: 1px solid #333c55; }
      .dot { flex: none; width: 8px; height: 8px; border-radius: 50%; background: #fcd32a; }
      .busy .dot { animation: pulse 1s infinite alternate; }
      @keyframes pulse { to { opacity: .2; } }
      @media (prefers-reduced-motion: reduce) { .busy .dot { animation: none; } }
      button { flex: none; font: inherit; color: inherit; background: #2b3450; border: 0; border-radius: 8px; padding: 5px 10px; cursor: pointer; }
      button:hover { background: #394566; }
      button:focus-visible, input:focus-visible { outline: 2px solid #26a3dd; outline-offset: 1px; }
      label { flex: none; display: flex; align-items: center; gap: 5px; color: #aab3c8; cursor: pointer; }
      input { margin: 0; accent-color: #26a3dd; }
      [hidden] { display: none; }`);
    shadow.adoptedStyleSheets = [sheet];
    const make = (tag, text = '', name = '') => { const el = document.createElement(tag); el.textContent = text; el.className = name; return el; };
    const bar = make('div', '', 'bar'), text = make('span'), swap = make('button'), label = make('label'), box = make('input'), close = make('button', '✕');
    bar.setAttribute('role', 'status');
    box.type = 'checkbox';
    label.append(box, 'Always on this site');
    close.title = 'Stop translating';
    close.setAttribute('aria-label', close.title);
    // Only real clicks count, not ones that the page makes up.
    swap.addEventListener('click', e => { if (e.isTrusted) send({ type: 'original', on: !original }); });
    box.addEventListener('change', e => { if (e.isTrusted) { always = box.checked; send({ type: 'always', on: always }); } });
    close.addEventListener('click', e => { if (e.isTrusted) { if (always) send({ type: 'always', on: false }); send({ type: 'off' }); } });
    bar.append(make('span', '', 'dot'), text, swap, label, close);
    shadow.append(bar);
    parts = { bar, text, swap, label, box };
    (document.body || document.documentElement).append(pill);
  }

  chrome.runtime.onMessage.addListener(message => {
    switch (message.type) {
      case 'start': always = message.always; start(); paint(); break;
      case 'stop': stop(); break;
      case 'original': showOriginal(message.on); break;
      case 'count': if (top && message.frame) { counts.set(message.frame, message); paint(); } break;
      case 'one': {
        const el = [...document.images].find(i => sourceOf(i) === message.url || i.src === message.url);
        problem = '';
        if (el && known.get(el)?.state !== 'done') look(el, true);
        tell();
      }
    }
  });
})();
