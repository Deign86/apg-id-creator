// What only the browser can do, for the C# in Platform/Browser.cs: open
// pictures, draw the card, run the background remover, keep small values,
// hand over a finished file. It decides nothing about the card: what is
// drawn, where and in what order is IdMaker.Core's (Drawing.cs).

/* ---- the card's fonts and artwork --------------------------------- */

// one family for each of the card's fonts, so no browser ever fakes a bold out of a near miss
const FONTS = { Name: 'Poppins-Bold.ttf', Title: 'Montserrat-ExtraBold.ttf', Number: 'Arimo-Regular.ttf' };
const family = (font) => `Card ${font}`;
const art = { front: null, back: null };
const builtIn = { front: null, back: null };

async function picture(url) {
  const answer = await fetch(url);
  if (!answer.ok) throw new Error(`${url} answered ${answer.status}`);
  return createImageBitmap(await answer.blob());
}

/** Fonts and artwork; false for `own` when a design put in by hand has lost its pictures. */
export async function boot(own) {
  await Promise.all(Object.entries(FONTS).map(async ([font, file]) => {
    const face = new FontFace(family(font), `url(fonts/${file})`);
    document.fonts.add(await face.load());
  }));
  [builtIn.front, builtIn.back] = await Promise.all([picture('art/front-template.png'), picture('art/back.png')]);
  Object.assign(art, builtIn);
  if (!own) return true;
  const [front, back] = await Promise.all([kept('art', 'front'), kept('art', 'back')]);
  if (!front || !back) return false;
  [art.front, art.back] = await Promise.all([createImageBitmap(front), createImageBitmap(back)]);
  return true;
}

/* ---- measuring ------------------------------------------------------ */

const ruler = new OffscreenCanvas(8, 8).getContext('2d');
const setFont = (ctx, font, px) => {
  ctx.font = `${px}px "${family(font)}"`;
  ctx.textRendering = 'geometricPrecision';      // widths to a fraction of a pixel, the same on every computer
};
export function wordWidth(font, px, word) { setFont(ruler, font, px); return ruler.measureText(word).width; }
export function inkAbove(font, px, sample) { setFont(ruler, font, px); return ruler.measureText(sample).actualBoundingBoxAscent; }
export function inkBelow(font, px, sample) { setFont(ruler, font, px); return ruler.measureText(sample).actualBoundingBoxDescent; }

/* ---- pictures ------------------------------------------------------- */

// What the card is drawn from: a photo or a scanned signature, by the number C# gave it.
const pictures = new Map();
export function putPicture(id, width, height, rgba) {
  const canvas = new OffscreenCanvas(width, height);
  canvas.getContext('2d').putImageData(new ImageData(new Uint8ClampedArray(rgba.slice()), width, height), 0, 0);
  pictures.set(id, canvas);
}
export function dropPicture(id) { pictures.delete(id); }

// The files chosen in a file box, by the number they are known by in C#. They stay in this page's memory.
const files = new Map();
let fileNumber = 0;
const take = (list) => JSON.stringify([...list].map((file) => {
  files.set(++fileNumber, file);
  return { id: fileNumber, name: file.name, size: file.size };
}));
export function takeChosen(inputId) {
  const input = document.getElementById(inputId);
  const taken = take(input.files);
  input.value = '';                               // so choosing the same file again is a change
  return taken;
}
let dropped = [];
export function takeDropped() { const taken = take(dropped); dropped = []; return taken; }
export function forgetFile(id) { files.delete(id); }
export async function fileText(id) { return files.get(id).text(); }

const MOST_PIXELS = 120_000_000;                  // as the desktop app
let decoded = null;
/**
 * Open a picture, the way up the camera says, no taller than `tallest`
 * (0 for its own size). Its pixels wait for `pixels()`. Answers "width,height", or why not.
 */
export async function decode(id, tallest) {
  decoded = null;
  const file = files.get(id);
  let bitmap;
  try { bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' }); }
  catch { return 'This file couldn’t be opened as a picture. Try saving it again as PNG or JPG.'; }
  try {
    if (bitmap.width * bitmap.height > MOST_PIXELS) {
      return `This picture is ${bitmap.width} × ${bitmap.height} pixels, which is more than this app can open. Save a smaller copy and use that.`;
    }
    const k = tallest > 0 ? Math.min(1, tallest / bitmap.height) : 1;
    const width = Math.max(1, Math.round(bitmap.width * k)), height = Math.max(1, Math.round(bitmap.height * k));
    const ctx = new OffscreenCanvas(width, height).getContext('2d', { willReadFrequently: true });
    ctx.imageSmoothingQuality = 'high';
    ctx.drawImage(bitmap, 0, 0, width, height);
    decoded = ctx.getImageData(0, 0, width, height).data;
    return `${width},${height}`;
  } finally { bitmap.close(); }
}
export function pixels() { const data = new Uint8Array(decoded.buffer); decoded = null; return data; }

/* ---- drawing -------------------------------------------------------- */

const path = (ctx, polygons, ppm) => {
  ctx.beginPath();
  for (const poly of polygons) {
    poly.forEach(([x, y], i) => (i === 0 ? ctx.moveTo(x * ppm, y * ppm) : ctx.lineTo(x * ppm, y * ppm)));
    ctx.closePath();
  }
};

function ink(ctx, op) {
  const { ox, oy, scale, widthScale, color, segments } = op;
  ctx.strokeStyle = ctx.fillStyle = color;
  ctx.lineCap = ctx.lineJoin = 'round';
  // nine numbers a segment: from, two handles, to, width; a dot has its width negative
  for (let i = 0; i < segments.length; i += 9) {
    const [x1, y1, c1x, c1y, c2x, c2y, x2, y2, w] = segments.slice(i, i + 9);
    ctx.beginPath();
    if (w < 0) {
      ctx.arc(ox + x1 * scale, oy + y1 * scale, (-w * widthScale) / 2, 0, Math.PI * 2);
      ctx.fill();
      continue;
    }
    ctx.lineWidth = w * widthScale;
    ctx.moveTo(ox + x1 * scale, oy + y1 * scale);
    ctx.bezierCurveTo(ox + c1x * scale, oy + c1y * scale, ox + c2x * scale, oy + c2y * scale, ox + x2 * scale, oy + y2 * scale);
    ctx.stroke();
  }
}

const draw = {
  art(ctx, op, ppm, w, h) {
    ctx.save();
    if (op.clip) { path(ctx, op.clip, ppm); ctx.clip(); }
    ctx.drawImage(art.front, 0, 0, w, h);
    ctx.restore();
  },
  photo(ctx, op, ppm, w, h) {
    let source = pictures.get(op.picture), [x, y, pw, ph] = [op.x, op.y, op.w, op.h];
    if (op.fades) {
      // kept only where a white-to-clear gradient is
      const layer = new OffscreenCanvas(w, h), on = layer.getContext('2d');
      on.imageSmoothingQuality = 'high';
      on.drawImage(source, x, y, pw, ph);
      const fade = on.createLinearGradient(0, op.fadeFrom, 0, op.fadeTo);
      fade.addColorStop(0, '#fff');
      fade.addColorStop(1, 'rgba(255,255,255,0)');
      on.globalCompositeOperation = 'destination-in';
      on.fillStyle = fade;
      on.fillRect(0, 0, w, h);
      [source, x, y, pw, ph] = [layer, 0, 0, w, h];
    }
    ctx.save();
    path(ctx, [op.clip], ppm);
    ctx.clip();
    ctx.drawImage(source, x, y, pw, ph);
    ctx.restore();
  },
  word(ctx, op) {
    setFont(ctx, op.font, op.px);
    ctx.textBaseline = 'alphabetic';
    ctx.fillStyle = op.color;
    ctx.fillText(op.word, op.x, op.y);
  },
  ink,
  scan(ctx, op) { ctx.drawImage(pictures.get(op.picture), op.x, op.y, op.w, op.h); },
  qr(ctx, op, ppm) {
    ctx.fillStyle = op.background;
    ctx.fillRect(op.x * ppm, op.y * ppm, op.side * ppm, op.side * ppm);
    ctx.fillStyle = op.color;
    // one path for the whole code: neighbouring modules share an edge exactly, so no hairlines between them
    ctx.beginPath();
    for (const [row, start, end] of op.runs) {
      const px = (op.left + start * op.module) * ppm, py = (op.top + row * op.module) * ppm;
      const qx = (op.left + (end + 1) * op.module) * ppm, qy = (op.top + (row + 1) * op.module) * ppm;
      ctx.moveTo(px, py); ctx.lineTo(qx, py); ctx.lineTo(qx, qy); ctx.lineTo(px, qy); ctx.closePath();
    }
    ctx.fill();
  },
};

const surface = (w, h) => {
  const canvas = new OffscreenCanvas(w, h), ctx = canvas.getContext('2d', { willReadFrequently: true });
  ctx.imageSmoothingQuality = 'high';
  return [canvas, ctx];
};

function front(job) {
  const [canvas, ctx] = surface(job.w, job.h);
  for (const op of job.ops) draw[op.t](ctx, op, job.ppm, job.w, job.h);
  return canvas;
}
function back(job) {
  const [canvas, ctx] = surface(job.w, job.h);
  if (job.upsideDown) { ctx.translate(job.w, job.h); ctx.rotate(Math.PI); }
  ctx.drawImage(art.back, 0, 0, job.w, job.h);
  return canvas;
}
function sheet(job) {
  const [canvas, ctx] = surface(job.w, job.h), { ppm } = job;
  ctx.fillStyle = '#fff';
  ctx.fillRect(0, 0, job.w, job.h);
  // each card is drawn once however many copies of it there are, and let go with the page
  const drawn = new Map();
  const side = (key) => {
    if (!drawn.has(key)) drawn.set(key, key === 'back' ? back(job.back) : front(job.fronts[key]));
    return drawn.get(key);
  };
  ctx.strokeStyle = '#000';
  ctx.lineWidth = Math.max(1, 0.1 * ppm);
  for (const slot of job.slots) {
    ctx.save();
    ctx.translate(slot.x * ppm, slot.y * ppm);
    // the card is drawn upright, then turned into a landscape slot
    if (job.turned) { ctx.translate(job.cardW * ppm, 0); ctx.rotate(Math.PI / 2); }
    ctx.drawImage(side(slot.side), 0, 0, job.uprightW * ppm, job.uprightH * ppm);
    ctx.restore();
    ctx.beginPath();
    for (const [x1, y1, x2, y2] of slot.marks) { ctx.moveTo(x1 * ppm, y1 * ppm); ctx.lineTo(x2 * ppm, y2 * ppm); }
    ctx.stroke();
  }
  return canvas;
}
// a scanned signature to look at, in the white it prints in, on a dark ground
function proof(job) {
  const [canvas, ctx] = surface(job.w, job.h);
  ctx.fillStyle = '#1F1F1F';
  ctx.fillRect(0, 0, job.w, job.h);
  ctx.drawImage(pictures.get(job.picture), 0, 0);
  return canvas;
}
const render = (json) => { const job = JSON.parse(json); return { front, back, sheet, proof }[job.t](job); };

/** Draw a card side or a sheet onto a canvas on the page. */
export function show(canvasId, json) {
  const target = document.getElementById(canvasId);
  // the same card on the same artwork is already there
  if (!target || (target.drawnFrom === json && target.drawnOn === art.front)) return;
  target.drawnFrom = json;
  target.drawnOn = art.front;
  const drawn = render(json);
  target.width = drawn.width;
  target.height = drawn.height;
  target.getContext('2d').drawImage(drawn, 0, 0);
}
/** The same as opaque RGB, which is what the PDF stores. */
export function rgb(json) {
  const drawn = render(json);
  const on = new OffscreenCanvas(drawn.width, drawn.height).getContext('2d', { willReadFrequently: true });
  on.fillStyle = '#fff';
  on.fillRect(0, 0, drawn.width, drawn.height);
  on.drawImage(drawn, 0, 0);
  const { data } = on.getImageData(0, 0, drawn.width, drawn.height);
  const out = new Uint8Array((data.length / 4) * 3);
  for (let i = 0, j = 0; i < data.length; i += 4, j += 3) { out[j] = data[i]; out[j + 1] = data[i + 1]; out[j + 2] = data[i + 2]; }
  return out;
}
export async function downloadPng(json, name) { save(await render(json).convertToBlob({ type: 'image/png' }), name); }

/** The signature pad: paper, the line to sign on, the words while it is empty, and the ink. */
export function showPad(canvasId, hint, units, aspect, strokesJson) {
  const canvas = document.getElementById(canvasId);
  if (!canvas) return;
  canvas.drawnFrom = null;
  const width = Math.max(1, Math.round(canvas.clientWidth * devicePixelRatio)), height = Math.round(width / aspect);
  canvas.width = width;
  canvas.height = height;
  const ctx = canvas.getContext('2d');
  ctx.fillStyle = '#fff';
  ctx.fillRect(0, 0, width, height);
  const y = height * 0.74;
  ctx.strokeStyle = '#C9C4B8';
  ctx.lineWidth = Math.max(1, height / 180);
  ctx.beginPath(); ctx.moveTo(width * 0.08, y); ctx.lineTo(width * 0.92, y); ctx.stroke();
  const segments = JSON.parse(strokesJson);
  if (segments.length === 0) {
    ctx.fillStyle = '#66625A';
    ctx.font = `${Math.max(13 * devicePixelRatio, height / 9)}px Poppins, sans-serif`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'bottom';
    ctx.fillText(hint, width / 2, y - height * 0.06);
    return;
  }
  ink(ctx, { ox: 0, oy: 0, scale: width / units, widthScale: width / units, color: '#1D1C1A', segments });
}

/* ---- pen, finger and mouse ------------------------------------------ */

// Every place the pointer has been since C# last asked, not only the latest: a pen reports far more often than the
// page is told. Three numbers each: across and down as shares of the element, and pressure (-1 when it has none).
let trail = [];
const pressure = (e) => (e.pointerType === 'pen' && e.pressure > 0 ? e.pressure : -1);
/** Follow the pointer over an element, and keep it even when it leaves. */
export function follow(id) {
  const el = document.getElementById(id);
  if (!el || el.dataset.followed) return;
  el.dataset.followed = 'yes';
  const note = (e) => {
    const box = el.getBoundingClientRect();
    for (const p of e.getCoalescedEvents?.().length ? e.getCoalescedEvents() : [e]) {
      trail.push((p.clientX - box.left) / box.width, (p.clientY - box.top) / box.height, pressure(p));
    }
  };
  el.addEventListener('pointerdown', (e) => {
    trail = [];
    if (e.button === 0) { try { el.setPointerCapture(e.pointerId); } catch { /* the pointer is already up */ } }
    note(e);
  });
  el.addEventListener('pointermove', (e) => { if (e.buttons) note(e); });
  // the wheel over the card sizes what is on it instead of scrolling the page
  el.addEventListener('wheel', (e) => { if (el.classList.contains('sizes')) e.preventDefault(); }, { passive: false });
}
export function trailSoFar() { const was = trail; trail = []; return was; }

/* ---- the background remover ------------------------------------------ */

let worker = null, waiting = null, matte = null;
/**
 * Find the person in a photo, in a worker so the page stays alive. The model and its runtime (37 MB) are fetched the
 * first time a photo needs them. No photo leaves this page. Answers "" or what went wrong; the answer waits for `matteBytes()`.
 */
export function findPerson(input, width, height) {
  matte = null;
  const copy = input.slice();                     // C#'s memory can move: the worker gets bytes of its own
  return new Promise((resolve) => {
    if (!worker) {
      worker = new Worker('js/vision.worker.js', { type: 'module' });
      worker.onmessage = ({ data }) => { matte = data.matte ?? null; waiting?.(data.error ?? ''); };
      // a worker that could not start is let go, so the next photo tries again
      worker.onerror = (e) => { e.preventDefault(); worker = null; waiting?.(e.message || 'it could not start'); };
    }
    waiting = resolve;
    worker.postMessage({ input: copy.buffer, width, height }, [copy.buffer]);
  });
}
export function matteBytes() { const was = matte; matte = null; return new Uint8Array(was); }

/* ---- keeping things --------------------------------------------------- */

export function getItem(key) { try { return localStorage.getItem(key); } catch { return null; } }
export function setItem(key, value) {
  // storage that is full or turned off forgets, as the desktop app's file store does
  try { if (value === null) localStorage.removeItem(key); else localStorage.setItem(key, value); } catch { /* as above */ }
}

const open = () => new Promise((resolve, reject) => {
  const asked = indexedDB.open('idmaker', 1);
  asked.onupgradeneeded = () => { asked.result.createObjectStore('art'); asked.result.createObjectStore('keys'); };
  asked.onsuccess = () => resolve(asked.result);
  asked.onerror = () => reject(asked.error);
});
async function inStore(store, mode, work) {
  const db = await open();
  try {
    return await new Promise((resolve, reject) => {
      const tx = db.transaction(store, mode), request = work(tx.objectStore(store));
      tx.oncomplete = () => resolve(request.result);
      tx.onerror = tx.onabort = () => reject(tx.error);
    });
  } finally { db.close(); }
}
const kept = async (store, key) => { try { return await inStore(store, 'readonly', (s) => s.get(key)); } catch { return undefined; } };

// The sign-in, kept as the desktop app keeps it: wrapped with a key that stays on this device. The key is made here
// and marked as never to be handed out, so a copy of this site's saved data does not hold the sign-in.
async function wrappingKey() {
  const had = await kept('keys', 'sign-in');
  if (had) return had;
  const made = await crypto.subtle.generateKey({ name: 'AES-GCM', length: 256 }, false, ['encrypt', 'decrypt']);
  await inStore('keys', 'readwrite', (s) => s.put(made, 'sign-in'));
  return made;
}
const SECRET = 'idmaker.secret.';
export async function keepSecret(name, secret) {
  try {
    const key = await wrappingKey(), iv = crypto.getRandomValues(new Uint8Array(12));
    const sealed = new Uint8Array(await crypto.subtle.encrypt({ name: 'AES-GCM', iv }, key, new TextEncoder().encode(secret)));
    for (const old of Object.keys(localStorage)) if (old.startsWith(SECRET)) localStorage.removeItem(old);
    localStorage.setItem(SECRET + name, btoa(String.fromCharCode(...iv, ...sealed)));
  } catch { /* it lasts until this page is closed, and is asked for again next time */ }
}
/** What was kept, as JSON: name to secret. One that will not open (another browser's data) is left out. */
export async function keptSecrets() {
  const found = {};
  try {
    for (const item of Object.keys(localStorage).filter((k) => k.startsWith(SECRET))) {
      const bytes = Uint8Array.from(atob(localStorage.getItem(item)), (c) => c.charCodeAt(0));
      const plain = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: bytes.slice(0, 12) }, await wrappingKey(), bytes.slice(12));
      found[item.slice(SECRET.length)] = new TextDecoder().decode(plain);
    }
  } catch { /* as if nobody had signed in */ }
  return JSON.stringify(found);
}

/** New artwork at the printing size. Answers "front width,height,back width,height", or why not. Nothing is kept yet. */
let offered = null;
export async function offerArt(frontFile, backFile) {
  offered = null;
  try {
    const [f, b] = await Promise.all([frontFile, backFile].map((id) => createImageBitmap(files.get(id))));
    offered = { front: f, back: b };
    return `${f.width},${f.height},${b.width},${b.height}`;
  } catch (e) { return `!${e.message}`; }
}
export async function useArt(width, height) {
  const sized = {};
  for (const side of ['front', 'back']) {
    const [canvas, ctx] = surface(width, height);
    ctx.drawImage(offered[side], 0, 0, width, height);
    sized[side] = canvas;
  }
  for (const side of ['front', 'back']) {
    const blob = await sized[side].convertToBlob({ type: 'image/png' });
    await inStore('art', 'readwrite', (s) => s.put(blob, side));
    art[side] = sized[side];
  }
  offered = null;
}
export async function builtInArt() {
  Object.assign(art, builtIn);
  try { await inStore('art', 'readwrite', (s) => s.clear()); } catch { /* pictures nothing points at are harmless */ }
}
/** The front artwork's pixels at the printing size, to judge whether text reads on it. */
export function artPixels(width, height) {
  const [, ctx] = surface(width, height);
  ctx.drawImage(art.front, 0, 0, width, height);
  return new Uint8Array(ctx.getImageData(0, 0, width, height).data.buffer);
}

/* ---- the page --------------------------------------------------------- */

function save(blob, name) {
  const link = document.createElement('a');
  link.href = URL.createObjectURL(blob);
  link.download = name;
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
}
export function download(name, type, bytes) { save(new Blob([bytes.slice()], { type }), name); }
/** Put the cursor on the first of these that is there ("one,other"). */
export function focus(ids) { ids.split(',').map((id) => document.getElementById(id)).find((el) => el)?.focus(); }
export function reveal(id) { document.getElementById(id)?.scrollIntoView({ block: 'nearest' }); }
export function scrollTop(id) { document.getElementById(id)?.scrollTo(0, 0); }
export function modal(id) { const box = document.getElementById(id); if (box && !box.open) box.showModal(); }
// The signing screen's keys, when no button has the focus: a button there already answers to them itself.
addEventListener('keydown', (e) => {
  const on = e.target;
  // Escape puts the open tool away; an open dialog answers to it itself
  if (e.key === 'Escape' && !document.querySelector('dialog[open]')) document.getElementById('tool-close')?.click();
  if (on instanceof HTMLDialogElement) {
    const id = { Enter: on.dataset.enter, Backspace: on.dataset.backspace, Delete: on.dataset.backspace }[e.key];
    if (id) { e.preventDefault(); document.getElementById(id)?.click(); }
  }
  // the arrows move a box on the card, not the page
  if (on instanceof Element && on.matches('.box') && e.key.startsWith('Arrow')) e.preventDefault();
});
export function press(id) { document.getElementById(id)?.click(); }
export async function copy(text) { try { await navigator.clipboard.writeText(text); return true; } catch { return false; } }
export function selectAll(id) { const box = document.getElementById(id); box?.focus(); box?.select(); }
export function setTheme(choice) {
  if (choice === 'system') delete document.documentElement.dataset.theme; else document.documentElement.dataset.theme = choice;
}
// A card half made is only in this page: leaving asks first.
// This page is looked at again, after another tab or a closed lid.
export function whenSeen(seen) { document.addEventListener('visibilitychange', () => { if (!document.hidden) seen(); }); }

let guarded = false;
export function guard(on) { guarded = on; }
addEventListener('beforeunload', (e) => { if (guarded) e.preventDefault(); });

// A file dropped anywhere but on the photo step would otherwise replace the page with the picture.
addEventListener('dragover', (e) => e.preventDefault());
addEventListener('drop', (e) => { e.preventDefault(); dropped = [...(e.dataTransfer?.files ?? [])]; }, { capture: true });
