// Starts and stops the translation in tabs, fetches images, and passes them to the MagTrad app.
'use strict';

// From before the app was called MagTrad. The app registers itself under this name.
const HOST = 'app.comictranslator.host';
const MENU = 'translate-image';

// ---- The app on this computer ----

let port = null, idle = 0, lastId = 0;
const waiting = new Map();

function connect() {
  if (port) return port;
  const opened = port = chrome.runtime.connectNative(HOST);
  opened.onMessage.addListener(answer => {
    const job = waiting.get(answer.id);
    if (!job) return;
    if (answer.parts) {
      job.parts[answer.part] = answer.data;
      if (answer.part < answer.parts - 1) return;
      answer = { data: job.parts.join('') };
    }
    waiting.delete(job.id);
    job.done(answer);
    rest();
  });
  opened.onDisconnect.addListener(() => {
    const reason = chrome.runtime.lastError?.message || '';
    if (port === opened) port = null;
    const error = /not found|forbidden/i.test(reason)
      ? 'Open the MagTrad app, click "Websites", and follow the steps there.'
      : 'The MagTrad app stopped. Turn the translation off and on to try again.';
    const jobs = [...waiting.values()];
    waiting.clear();
    for (const job of jobs) job.done({ error, stop: true });
  });
  return port;
}

// The program would otherwise stay open, which gets in the way of updating it.
function rest() {
  clearTimeout(idle);
  idle = setTimeout(() => { if (port && waiting.size === 0) { port.disconnect(); port = null; } }, 20000);
}

function ask(message) {
  return new Promise(done => {
    const id = ++lastId;
    waiting.set(id, { id, done, parts: [] });
    clearTimeout(idle);
    try { connect().postMessage({ ...message, id }); }
    catch (e) { waiting.delete(id); port = null; done({ error: String(e.message || e), stop: true }); }
  });
}

const hello = () => ask({ type: 'hello', browser: navigator.userAgent.includes('Edg/') ? 'Edge' : 'Chrome' });

// ---- Images ----

const referers = new Map();

// Many comic sites only give their images to a visitor who comes from their own pages.
async function sendReferer(url, page) {
  const host = new URL(url).hostname, referer = new URL(page).origin + '/';
  if (referers.get(host) === referer) return;
  const rules = await chrome.declarativeNetRequest.getSessionRules();
  const old = rules.find(r => r.condition.requestDomains[0] === host);
  const id = old ? old.id : Math.max(0, ...rules.map(r => r.id)) + 1;
  await chrome.declarativeNetRequest.updateSessionRules({
    removeRuleIds: old ? [id] : [],
    addRules: [{
      id, priority: 1,
      condition: { requestDomains: [host], initiatorDomains: [chrome.runtime.id], resourceTypes: ['xmlhttprequest'] },
      action: { type: 'modifyHeaders', requestHeaders: [{ header: 'referer', operation: 'set', value: referer }] },
    }],
  });
  referers.set(host, referer);
}

async function toBase64(blob) {
  const bytes = new Uint8Array(await blob.arrayBuffer());
  let text = '';
  for (let i = 0; i < bytes.length; i += 32768) text += String.fromCharCode.apply(null, bytes.subarray(i, i + 32768));
  return btoa(text);
}

async function getImage({ url, data, page }) {
  let blob;
  if (data) blob = await (await fetch(data)).blob();
  else {
    await sendReferer(url, page);
    const answer = await fetch(url, { credentials: 'include', cache: 'force-cache' });
    if (!answer.ok) throw new Error('The website did not give the image (' + answer.status + ').');
    blob = await answer.blob();
  }
  const head = new Uint8Array(await blob.slice(0, 4).arrayBuffer());
  const jpeg = head[0] === 0xFF && head[1] === 0xD8, png = head[0] === 0x89 && head[1] === 0x50;
  if ((jpeg || png) && blob.size < 40e6) return toBase64(blob);
  // Windows cannot open every format that a browser can, such as AVIF.
  const picture = await createImageBitmap(blob);
  const canvas = new OffscreenCanvas(picture.width, picture.height);
  const draw = canvas.getContext('2d');
  draw.fillStyle = '#fff';
  draw.fillRect(0, 0, canvas.width, canvas.height);
  draw.drawImage(picture, 0, 0);
  return toBase64(await canvas.convertToBlob({ type: 'image/jpeg', quality: 0.95 }));
}

async function translate(message) {
  let data;
  try { data = await getImage(message); }
  catch (e) { return { error: String(e.message || e) }; }
  return ask({ type: 'translate', data, always: !!message.always });
}

// ---- Tabs ----

const originOf = url => { try { const u = new URL(url); return /^https?:$/.test(u.protocol) ? u.origin : null; } catch { return null; } };
const getOn = async () => (await chrome.storage.session.get('on')).on || {};
const getSites = async () => (await chrome.storage.local.get('sites')).sites || [];

async function setOn(tabId, origin) {
  const on = await getOn();
  if (origin) on[tabId] = origin; else delete on[tabId];
  await chrome.storage.session.set({ on });
  await chrome.action.setBadgeText({ tabId, text: origin ? 'ON' : '' }).catch(() => {});
}

async function start(tabId, origin) {
  await setOn(tabId, origin);
  const always = (await getSites()).includes(origin);
  await chrome.scripting.executeScript({ target: { tabId, allFrames: true }, files: ['page.js'] });
  await chrome.tabs.sendMessage(tabId, { type: 'start', always }).catch(() => {});
}

async function stop(tabId) {
  await setOn(tabId, null);
  await chrome.tabs.sendMessage(tabId, { type: 'stop' }).catch(() => {});
}

chrome.action.onClicked.addListener(async tab => {
  const origin = originOf(tab.url);
  if (!origin) return;
  if ((await getOn())[tab.id]) await stop(tab.id);
  else await start(tab.id, origin).catch(() => setOn(tab.id, null)); // the browser's own pages and its store cannot be changed
});

// Goes on with the next chapter: the same website in the same tab, or a website chosen for always.
chrome.tabs.onUpdated.addListener(async (tabId, change, tab) => {
  if (change.status !== 'loading' && change.status !== 'complete') return;
  const origin = originOf(tab.url), on = await getOn();
  if (origin && (on[tabId] === origin || (await getSites()).includes(origin))) await start(tabId, origin).catch(() => {});
  else if (on[tabId]) await setOn(tabId, null);
});
chrome.tabs.onRemoved.addListener(tabId => setOn(tabId, null));

chrome.runtime.onMessage.addListener((message, sender, reply) => {
  const tabId = sender.tab?.id;
  if (tabId === undefined) return;
  if (message.type === 'translate') { translate({ ...message, page: sender.tab.url }).then(reply); return true; }
  if (message.type === 'count') chrome.tabs.sendMessage(tabId, { ...message, frame: sender.frameId }, { frameId: 0 }).catch(() => {});
  if (message.type === 'original') chrome.tabs.sendMessage(tabId, message).catch(() => {});
  if (message.type === 'off') stop(tabId);
  if (message.type === 'always') {
    const origin = originOf(sender.tab.url);
    getSites().then(sites => chrome.storage.local.set({ sites: message.on ? [...new Set([...sites, origin])] : sites.filter(s => s !== origin) }));
  }
});

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.create({ id: MENU, title: 'Translate this image', contexts: ['image'] }, () => chrome.runtime.lastError);
  chrome.action.setBadgeBackgroundColor({ color: '#26A3DD' });
  hello();
});
chrome.runtime.onStartup.addListener(hello);

chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  const origin = originOf(tab.url);
  if (!origin) return;
  const target = { tabId: tab.id, frameIds: [info.frameId || 0] };
  await chrome.scripting.executeScript({ target: { tabId: tab.id, allFrames: true }, files: ['page.js'] });
  await chrome.tabs.sendMessage(tab.id, { type: 'one', url: info.srcUrl }, { frameId: target.frameIds[0] }).catch(() => {});
});
