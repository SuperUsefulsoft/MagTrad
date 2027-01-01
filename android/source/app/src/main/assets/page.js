// Runs in every web page that the app shows. It finds the comic images near the part that is being read, has the app
// translate them, and puts the translated image in place of the original one.
(function () {
  'use strict';
  const app = window.comicTranslatorApp;
  if (!app || app.onmessage) return;
  const MARK = 'comic-translator';
  let on = false, paused = false, busy = 0, last = 0, waiting = 0;
  const jobs = new Map();      // address of an image -> { state: busy | done | none | failed, out }
  const asked = new Map();     // id -> what to do with the answer
  const outs = new Set();      // addresses of translated images
  const before = new WeakMap(); // image -> its own attributes
  const canvases = new WeakMap();

  const send = m => app.postMessage(JSON.stringify(m));
  const isWeb = s => /^https?:/i.test(s);
  const sameSite = s => { try { return new URL(s).origin === location.origin; } catch (e) { return false; } };
  const ours = s => outs.has(s) || (isWeb(s) && s.includes(MARK + '='));
  const address = img => img.currentSrc || img.src || '';

  function text(blob) {
    return new Promise((ok, no) => { const r = new FileReader(); r.onload = () => ok(String(r.result).replace(/^[^,]*,/, '')); r.onerror = no; r.readAsDataURL(blob); });
  }
  function drawn(source, w, h) {
    return new Promise((ok, no) => {
      const c = document.createElement('canvas'); c.width = w; c.height = h;
      c.getContext('2d').drawImage(source, 0, 0);
      c.toBlob(b => b ? ok(b) : no(new Error('empty')), 'image/png');
    });
  }
  async function load(s, options) {
    const r = await fetch(s, options);
    if (!r.ok) throw new Error('HTTP ' + r.status);
    return r.blob();
  }
  async function bytes(img, s) {
    let b;
    try { b = await load(s, { cache: 'force-cache' }); } catch (e) { b = await drawn(img, img.naturalWidth, img.naturalHeight); }
    // Pages often give up the address of such an image once it is shown. Another one keeps the original at hand.
    return [await text(b), s.startsWith('blob:') ? URL.createObjectURL(b) : null];
  }

  // ---- Which images ----

  /** Comic pages are large on the screen. Logos, covers in lists and wide banners are left alone. */
  function large(box, w, h) {
    return w >= 300 && h >= 200 && w / h < 4 && box.height >= 150 && box.width >= Math.min(innerWidth * 0.55, 420);
  }
  /** How far an image is from what is being read: 0 is on the screen, null is too far. Ahead counts for more than behind. */
  function distance(box) {
    if (box.right <= -innerWidth * 2 || box.left >= innerWidth * 3) return null;
    const side = box.left >= innerWidth ? box.left : box.right <= 0 ? -box.right * 3 : 0;
    if (box.bottom < 0) return box.bottom < -innerHeight ? null : -box.bottom * 3 + side;
    if (box.top > innerHeight) return box.top > innerHeight * 5 ? null : box.top - innerHeight + side;
    return side;
  }

  function tick() {
    last = Date.now();
    if (!on || paused || document.hidden) return;
    const found = [];
    for (const img of document.images) {
      const s = address(img);
      if (!s || !img.complete || !img.naturalWidth || ours(s)) continue;
      const job = jobs.get(s);
      if (job) { if (job.state === 'done') show(img, s, job.out); continue; }
      if (/^data:image\/svg|\.svg(\?|#|$)/i.test(s)) continue;
      const box = img.getBoundingClientRect();
      if (!large(box, img.naturalWidth, img.naturalHeight)) continue;
      const far = distance(box);
      if (far !== null) found.push([far, () => { if (!jobs.has(s)) start(img, s, false); }]);
    }
    for (const c of document.getElementsByTagName('canvas')) {
      const box = c.getBoundingClientRect();
      if (!large(box, c.width, c.height)) continue;
      const far = distance(box);
      if (far !== null && canvasReady(c)) found.push([far, () => startCanvas(c)]);
    }
    found.sort((a, b) => a[0] - b[0]);
    for (const f of found) { if (busy >= 2) break; f[1](); }
  }
  function soon() { if (!waiting) waiting = setTimeout(() => { waiting = 0; tick(); }, Math.max(0, 250 - (Date.now() - last))); }

  // ---- Images ----

  function ask(message, answer) { const id = ++ask.last; busy++; asked.set(id, answer); message.id = id; return id; }
  ask.last = 0;

  async function start(img, s, chosen) {
    jobs.set(s, { state: 'busy' });
    let keep = null;
    const m = { cors: img.crossOrigin !== null, chosen };
    const id = ask(m, async a => {
      if (a.state === 'need') { // the app could not load it, but the page may
        try { send({ id, url: s, data: await text(await load(s, { mode: 'cors', cache: 'force-cache' })), chosen }); } catch (e) { send({ id, lost: true }); }
        return false;
      }
      const job = { state: a.state, keep };
      if (a.state === 'done') {
        if (isWeb(s)) { const [path, hash] = s.split('#'); job.out = path + (path.includes('?') ? '&' : '?') + MARK + '=' + a.token + (hash ? '#' + hash : ''); }
        else if (s.startsWith('blob:')) job.out = URL.createObjectURL(await made(a.data));
        else job.out = 'data:image/jpeg;base64,' + a.data;
        outs.add(job.out);
      }
      jobs.set(s, job);
      if (keep) jobs.set(keep, job);
      return true;
    });
    if (isWeb(s)) m.url = s;
    if (!isWeb(s) || sameSite(s)) {
      try { [m.data, keep] = await bytes(img, s); } catch (e) { if (!isWeb(s)) m.lost = true; }
    }
    send(m);
  }
  async function made(data) {
    const all = atob(data), b = new Uint8Array(all.length);
    for (let i = 0; i < all.length; i++) b[i] = all.charCodeAt(i);
    return new Blob([b], { type: 'image/jpeg' });
  }

  function show(img, s, out) {
    const sources = img.parentElement && img.parentElement.tagName === 'PICTURE' ? [...img.parentElement.querySelectorAll('source')] : [];
    const own = { s, out, src: (jobs.get(s) || {}).keep || img.getAttribute('src'), srcset: img.getAttribute('srcset'), sources: sources.map(e => [e, e.getAttribute('srcset')]), width: img.style.width, height: img.style.height };
    const box = img.getBoundingClientRect();
    before.set(img, own);
    img.addEventListener('load', () => { // the same size on the page as before
      const now = img.getBoundingClientRect();
      if (before.get(img) === own && box.width > 0 && Math.abs(now.width - box.width) > 1 && Math.abs(innerWidth - own.room) < 1) { img.style.width = box.width + 'px'; img.style.height = box.height + 'px'; }
    }, { once: true });
    img.addEventListener('error', () => { if (before.get(img) === own && address(img) === out) { jobs.set(s, { state: 'failed' }); restore(img); } }, { once: true });
    own.room = innerWidth;
    for (const e of sources) e.removeAttribute('srcset');
    img.removeAttribute('srcset');
    img.src = out;
  }
  function restore(img) {
    const own = before.get(img);
    if (!own) return;
    before.delete(img);
    if (!ours(address(img))) return; // the page itself changed it since
    for (const [e, v] of own.sources) if (v !== null) e.setAttribute('srcset', v);
    if (own.srcset !== null) img.setAttribute('srcset', own.srcset);
    img.style.width = own.width; img.style.height = own.height;
    if (own.src !== null) img.setAttribute('src', own.src); else img.removeAttribute('src');
  }

  // ---- Pages drawn on a canvas ----

  const small = document.createElement('canvas'); small.width = small.height = 24;
  const smallContext = small.getContext('2d', { willReadFrequently: true });
  /** A short summary of what is on a canvas: null when it is blank or may not be read. */
  function summary(c) {
    try {
      smallContext.clearRect(0, 0, 24, 24); smallContext.drawImage(c, 0, 0, 24, 24);
      const d = smallContext.getImageData(0, 0, 24, 24).data;
      let sum = 7, same = true;
      for (let i = 0; i < d.length; i++) { sum = (sum * 31 + d[i]) | 0; if (d[i] !== d[i % 4]) same = false; }
      return same ? null : sum;
    } catch (e) { return null; }
  }
  /** Whether a canvas has a new picture on it that is fully drawn: the same twice in a row. */
  function canvasReady(c) {
    const k = canvases.get(c) || {}; canvases.set(c, k);
    if (k.busy) return false;
    const now = summary(c);
    const ready = now !== null && now === k.seen && now !== k.done;
    k.seen = now;
    return ready;
  }
  async function startCanvas(c) {
    const k = canvases.get(c), was = k.seen;
    k.busy = true;
    const m = {};
    ask(m, async a => {
      k.busy = false; k.done = was;
      if (a.state === 'done') {
        const picture = await createImageBitmap(await made(a.data));
        if (on && summary(c) === was) { k.original = await createImageBitmap(c); paint(c, picture); k.shown = k.done = summary(c); }
      }
      return true;
    });
    try { m.data = await text(await drawn(c, c.width, c.height)); } catch (e) { m.lost = true; }
    send(m);
  }
  function paint(c, picture) {
    const x = c.getContext('2d');
    if (!x) return;
    x.save(); x.setTransform(1, 0, 0, 1, 0, 0); x.globalAlpha = 1; x.globalCompositeOperation = 'source-over'; x.filter = 'none';
    x.drawImage(picture, 0, 0, c.width, c.height); x.restore();
  }

  // ---- The app and the person ----

  app.onmessage = async e => {
    const a = JSON.parse(e.data);
    if ('on' in a) {
      on = a.on; paused = false;
      if (a.again) for (const [s, j] of jobs) if (j.state === 'failed') jobs.delete(s);
      if (!on) {
        for (const img of document.images) restore(img);
        for (const c of document.getElementsByTagName('canvas')) { const k = canvases.get(c); if (k && k.original && summary(c) === k.shown) { paint(c, k.original); k.original = null; k.done = null; } }
      }
      return soon();
    }
    const answer = asked.get(a.id);
    if (!answer) return;
    if (a.stop) paused = true;
    let ended = true;
    try { ended = await answer(a); } catch (x) { }
    if (ended) { asked.delete(a.id); busy--; tick(); }
  };

  // Holding a finger on an image translates it, whatever its size, or shows the original again.
  document.addEventListener('contextmenu', e => {
    if (!on) return;
    const img = document.elementsFromPoint(e.clientX, e.clientY).find(x => x.tagName === 'IMG');
    if (!img || !img.naturalWidth) return;
    e.preventDefault();
    const own = before.get(img);
    if (own && ours(address(img))) { jobs.set(own.s, { state: 'none' }); restore(img); return; }
    const s = address(img), job = jobs.get(s);
    if (!s || (job && job.state === 'busy')) return;
    paused = false;
    start(img, s, true);
  }, true);

  document.addEventListener('load', soon, true);
  document.addEventListener('scroll', soon, { capture: true, passive: true });
  document.addEventListener('visibilitychange', soon);
  setInterval(tick, 1000);
  send({ hello: true });
})();
