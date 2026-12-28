// Small helpers. Text always goes in as text, never as HTML.

export function h(tag, props = {}, ...children) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props ?? {})) {
    if (v == null || v === false) continue;
    if (k === 'class') el.className = v;
    else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k in el && typeof v !== 'string') el[k] = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  el.append(...children.flat(Infinity).filter(c => c != null && c !== false));
  return el;
}

export function icon(name, extra = '') {
  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  svg.setAttribute('class', `icon ${extra}`.trim());
  svg.setAttribute('aria-hidden', 'true');
  const use = document.createElementNS(ns, 'use');
  use.setAttribute('href', `#i-${name}`);
  svg.append(use);
  return svg;
}

export class ApiError extends Error {
  constructor(message, code) { super(message); this.code = code; }
}

export async function api(path, body) {
  let res;
  try {
    res = await fetch(`/api/${path}`, body === undefined ? {} : { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  } catch { throw new ApiError('KernelTweak is not answering. Close the window and start it again.', 'offline'); }
  const data = await res.json().catch(() => null);
  if (!res.ok) throw new ApiError(data?.error ?? 'That did not work.', data?.code ?? 'failed');
  return data;
}

let toastTimer;
export function toast(text) {
  const el = document.getElementById('toast');
  // A popover opened now sits above any open sheet.
  if (el.matches(':popover-open')) el.hidePopover();
  el.showPopover();
  el.textContent = text;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => el.hidePopover(), Math.max(4200, text.length * 70));
}

/** Runs a click handler, locks its button meanwhile and shows errors in plain words. */
export function act(work) {
  return async event => {
    const button = event?.currentTarget;
    if (button) button.disabled = true;
    try { await work(event); }
    catch (e) { toast(e.message); }
    finally { if (button?.isConnected) button.disabled = false; }
  };
}

const dialog = () => document.getElementById('sheet');
let locked = false;

/** Shows a sheet. `lock` keeps it open until the code closes it, for example while a job runs. */
export function sheet({ title, text, body = [], foot = [], lock = false, className = '' }) {
  const d = dialog();
  locked = lock;
  d.className = className;
  d.replaceChildren(...[
    h('div', { class: 'sheet-head' },
      h('div', {}, h('h2', { id: 'sheet-title' }, title), text && h('p', {}, text)),
      !lock && h('button', { type: 'button', 'aria-label': 'Close', onclick: closeSheet }, icon('close'))),
    h('div', { class: 'sheet-body' }, body),
    foot.some(Boolean) && h('div', { class: 'sheet-foot' }, foot)
  ].filter(Boolean));
  if (!d.open) d.showModal();
  (d.querySelector('[autofocus]') ?? d).focus();
  return d;
}

export function closeSheet() { locked = false; if (dialog().open) dialog().close(); }

document.getElementById('sheet').addEventListener('cancel', e => { if (locked) e.preventDefault(); });
document.getElementById('sheet').addEventListener('keydown', e => { if (e.key === 'Escape' && locked) e.preventDefault(); });

export function switchControl(on, label, onchange, { disabled = false, changed = false } = {}) {
  const b = h('button', { type: 'button', role: 'switch', class: `switch${changed ? ' changed' : ''}`, 'aria-checked': String(on), 'aria-label': label, disabled });
  b.addEventListener('click', () => onchange(b.getAttribute('aria-checked') !== 'true', b));
  return b;
}

export function confirmBox(title, text, onchange, extreme = false) {
  return h('label', { class: `confirm${extreme ? ' extreme' : ''}` },
    h('input', { type: 'checkbox', class: 'check', onchange: e => onchange(e.target.checked) }),
    h('span', {}, h('b', {}, title), text));
}

export function note(text, { bad = false, action } = {}) {
  return h('div', { class: `note${bad ? ' bad' : ''}` }, icon('alert'), h('span', {}, text), action);
}

/** Follows a job until it ends. The sheet shows the current step. */
export async function runJob(title, start) {
  const bar = h('i');
  const step = h('p', { class: 'soft' }, 'Starting');
  sheet({ title, lock: true, body: [h('div', { class: 'progress', role: 'progressbar', 'aria-label': title }, bar), step] });
  try {
    let job = await start();
    while (true) {
      bar.style.transform = `scaleX(${job.percent / 100})`;
      step.textContent = job.step;
      if (job.state !== 'running') break;
      await new Promise(r => setTimeout(r, 220));
      job = await api(`jobs/${job.id}`);
    }
    if (job.state === 'failed') throw new ApiError(job.error, job.code);
    await new Promise(r => setTimeout(r, 260));
    return job.result;
  } catch (e) { closeSheet(); throw e; }
}

export const plural = (n, one, many = one + 's') => `${n} ${n === 1 ? one : many}`;

export function when(iso) {
  const d = new Date(iso);
  const days = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(iso).setHours(0, 0, 0, 0)) / 864e5);
  const time = d.toLocaleTimeString('en', { hour: '2-digit', minute: '2-digit', hour12: false });
  if (days === 0) return `Today, ${time}`;
  if (days === 1) return `Yesterday, ${time}`;
  return `${d.toLocaleDateString('en', { day: 'numeric', month: 'long', year: 'numeric' })}, ${time}`;
}

/** A section that opens and closes. `render` fills it the first time it opens. */
export function fold(button, render, open = false) {
  const inner = h('div');
  const el = h('div', { class: 'fold' }, inner);
  let filled = false;
  const set = on => {
    if (on && !filled) { inner.append(...[render()].flat()); filled = true; }
    button.setAttribute('aria-expanded', String(on));
    requestAnimationFrame(() => el.classList.toggle('open', on));
  };
  button.addEventListener('click', () => set(button.getAttribute('aria-expanded') !== 'true'));
  set(open);
  if (open) el.classList.add('open');
  return { el, set };
}
