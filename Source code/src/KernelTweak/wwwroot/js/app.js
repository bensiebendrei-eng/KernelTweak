import { h, api, act, icon, sheet, closeSheet, toast, note, plural, when } from './ui.js';
import { loadTweaks, choose, currentIds, review } from './changes.js';
import { tweakGroups } from './tweaklist.js';
import { debloat } from './debloat.js';
import { cleaner } from './cleaner.js';
import { backups } from './backups.js';
import { settings } from './settings.js';

const pages = {
  home: { name: 'Home', render: home },
  tweaks: { name: 'Tweaks', render: tweaks },
  debloat: { name: 'Debloat', render: debloat },
  cleaner: { name: 'Cleaner', render: cleaner },
  backups: { name: 'Backups', render: backups },
  settings: { name: 'Settings', render: settings }
};
const main = document.getElementById('page');
let current, dispose, visit = 0;

export async function go(id, options) {
  const mine = ++visit;
  for (const b of document.querySelectorAll('.rail-item')) { if (b.dataset.page === id) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current'); }
  dispose?.();
  dispose = null;
  const view = h('div', { class: `view ${id}` }, h('p', { class: 'loading' }, 'Loading'));
  if (current !== id) main.replaceChildren(view);
  try {
    const result = await pages[id].render({ go, options, reload: () => go(id) });
    if (mine !== visit) { result.dispose?.(); return; }
    dispose = result.dispose;
    view.replaceChildren(...[result.body].flat(Infinity).filter(Boolean));
    const top = main.scrollTop;
    if (!view.isConnected) { view.style.animation = 'none'; main.replaceChildren(view); main.scrollTop = top; }
    else main.scrollTop = 0;
    current = id;
  } catch (e) {
    if (mine !== visit) return;
    view.replaceChildren(h('h1', {}, pages[id].name), h('div', { class: 'note bad' }, icon('alert'), h('span', {}, e.message), h('button', { class: 'link', type: 'button', onclick: () => go(id) }, 'Try again')));
    main.replaceChildren(view);
    current = null;
  }
}

async function home() {
  const [d] = await Promise.all([api('home'), loadTweaks()]);
  const s = d.system;
  const on = d.applied;
  return {
    body: [
      h('section', { class: 'hero' },
        h('h1', {}, on === 0 ? 'No tweaks on yet.' : `${plural(on, 'tweak')} on.`),
        h('p', {}, on === 0 ? 'Pick a preset and check every change before it happens. You can undo all of it later.' : 'Every original value is saved. You can undo a single tweak or everything at once.'),
        h('button', { class: 'button big', type: 'button', onclick: () => presets(go) }, 'Optimize')),
      h('div', {},
        d.simulated && note('This is a simulated PC. Nothing you do here changes Windows.'),
        d.protection === 'silent' && note('Windows Management (WMI) is not answering, so Windows cannot make restore points right now. Restarting the PC usually helps. You can also continue without one.'),
        s.managed && note(`${s.managedReason} Only some safe tweaks are available here.`),
        d.restartNeeded ? note('Restart the PC to finish your last changes.') : d.signOutNeeded && note('Sign out and back in to finish your last changes.'),
        h('dl', { class: 'facts' },
          fact('This PC', `${s.windows} ${s.displayVersion}`, `Build ${s.build}.${s.revision}, ${s.ramGb} GB memory`),
          fact('Protection', { on: 'BitLocker on', off: 'BitLocker off', unknown: 'BitLocker unknown' }[s.bitLocker], `Memory Integrity ${s.memoryIntegrityRunning ? 'on' : 'off'}`),
          fact('Last backup', d.lastBackup ? when(d.lastBackup.createdAt) : 'None yet', d.lastBackup ? d.lastBackup.title : 'Made before every change')))
    ]
  };
}

const fact = (name, value, extra) => h('div', {}, h('dt', {}, name), h('dd', {}, value, h('span', {}, extra)));

async function presets(go) {
  const data = await loadTweaks();
  const pick = ids => act(async () => {
    const n = choose(ids);
    closeSheet();
    if (n === 0) { toast('Everything in this preset is already on, or does not fit this PC.'); return; }
    await go('tweaks');
    await review();
  });
  const byId = new Map(data.tweaks.map(t => [t.id, t]));
  sheet({
    title: 'Choose a preset', text: 'Next you see every single change. Nothing happens before you apply it.',
    body: [h('div', {},
      data.presets.map(p => {
        const fits = p.tweaks.filter(id => !byId.get(id).blocked || byId.get(id).applied);
        // Extreme tweaks stay out of any selection. They are added one at a time on the Tweaks page.
        const usable = fits.filter(id => byId.get(id).risk !== 'Extreme');
        const locked = p.id === 'extreme' && !data.extremeUnlocked;
        return h('button', { class: 'choice', type: 'button', disabled: locked, onclick: p.id === 'extreme' ? () => extremePreset(p, fits, byId, pick) : pick(usable) },
          h('h3', {}, p.name), h('p', {}, locked ? 'Unlock Extreme tweaks in Settings first.' : p.description), h('span', { class: 'faint' }, locked ? icon('lock', 'small') : plural(fits.length, 'tweak')));
      }),
      h('div', { class: 'choice' }, h('h3', {}, 'Custom'), h('p', {}, 'Load a preset file, or save what is on now.'),
        h('div', { class: 'faint actions' },
          h('button', { class: 'button quiet', type: 'button', onclick: act(importPreset) }, 'Import'),
          h('button', { class: 'button quiet', type: 'button', onclick: act(async () => { if ((await api('presets/export', { ids: currentIds() })).ok) toast('Preset saved.'); }) }, 'Export'))))]
  });

  async function importPreset() {
    const r = await api('presets/import', {});
    if (!r.ok) return;
    const left = [r.unavailable.length && `${r.unavailable.length} do not fit this PC`, r.extreme && `${r.extreme} are Extreme and locked`, r.unknown && `${r.unknown} are unknown`].filter(Boolean);
    if (left.length) toast(`Left out: ${left.join(', ')}.`);
    if (r.accepted.length === 0) { if (!left.length) toast('That preset is empty.'); return; }
    await pick(r.accepted)();
  }
}

/** Every extreme tweak in the preset is its own decision. */
function extremePreset(preset, fits, byId, pick) {
  const chosen = new Set(fits.filter(id => byId.get(id).risk !== 'Extreme'));
  const extreme = fits.map(id => byId.get(id)).filter(t => t.risk === 'Extreme');
  const box = t => {
    const input = h('input', { type: 'checkbox', class: 'check', onchange: e => e.target.checked ? chosen.add(t.id) : chosen.delete(t.id) });
    return h('label', { class: 'confirm extreme' }, input, h('span', {}, h('b', {}, t.name), t.breaks));
  };
  sheet({
    title: 'Extreme', text: `Includes ${plural(chosen.size, 'tweak')} from Gaming. Choose the extreme ones yourself. None is selected for you.`,
    body: [note('Some anti-cheats need VBS, Secure Boot or TPM. Games that use them may refuse to start.'), h('div', {}, extreme.map(box))],
    foot: [h('button', { class: 'button quiet', type: 'button', onclick: closeSheet }, 'Cancel'), h('button', { class: 'button', type: 'button', onclick: e => pick([...chosen])(e) }, 'Continue')]
  });
}

async function tweaks() {
  const data = await loadTweaks();
  const list = tweakGroups(data, 'tweaks');
  return {
    dispose: list.dispose,
    body: [
      h('header', { class: 'head' }, h('div', {}, h('h1', {}, 'Tweaks'), h('p', {}, 'Kernel-level and desktop settings. Choose a name to read what it does and what it can break.'))),
      list.el,
      !data.extremeUnlocked && h('p', { class: 'faint small', style: null }, h('br'), 'Extreme tweaks are hidden. You can unlock them in Settings.')
    ]
  };
}

function welcome(text) {
  return new Promise(done => {
    const d = sheet({
      title: 'Before you start', lock: true, className: 'welcome',
      body: [h('ul', {},
        h('li', {}, h('b', {}, 'KernelTweak changes Windows settings'), 'Most are harmless. Some can turn off features, and Extreme ones can lower security or stop Windows from starting.'),
        h('li', {}, h('b', {}, 'A backup comes first'), 'It includes a restore point and the original value of each setting. If the backup fails, nothing is changed. You can turn full backups off in Settings.'),
        h('li', {}, h('b', {}, 'Two things cannot be undone'), 'Removed apps have to be installed again, and files deleted by the cleaner are gone.'),
        h('li', {}, h('b', {}, 'You use it at your own risk'), 'Keep your own copy of important files. ', h('button', { class: 'link', type: 'button', onclick: e => { e.target.closest('ul').replaceWith(h('div', { class: 'document' }, text)); } }, 'Read the full disclaimer')))],
      foot: [h('button', { class: 'button', type: 'button', autofocus: true, onclick: act(async () => { await api('settings', { welcomeAccepted: true }); closeSheet(); done(); }) }, 'I understand')]
    });
    d.scrollTop = 0;
  });
}

// ---- Start ----

const rail = document.getElementById('rail');
for (const id of ['home', 'tweaks', 'debloat', 'cleaner', 'backups'])
  rail.append(h('button', { class: 'rail-item', type: 'button', 'data-page': id }, icon(id), pages[id].name));
for (const b of document.querySelectorAll('.rail-item')) b.addEventListener('click', () => go(b.dataset.page));

// The background only moves while someone is looking.
let hostActive = true;
const pause = () => document.documentElement.classList.toggle('paused', document.hidden || !hostActive);
document.addEventListener('visibilitychange', pause);
if (window.chrome?.webview) window.chrome.webview.addEventListener('message', e => { hostActive = e.data?.active !== false; pause(); });
else for (const [name, on] of [['focus', true], ['blur', false]]) window.addEventListener(name, () => { hostActive = on; pause(); });

/** Follows the first look at the PC. The time left comes from the last start on this PC. */
async function starting() {
  const ring = document.getElementById('start-ring');
  const fill = ring.querySelector('.fill');
  const step = document.getElementById('start-step');
  const left = document.getElementById('start-left');
  let shown = 0;
  while (true) {
    const s = await api('start');
    shown = Math.max(shown, s.percent);
    fill.style.opacity = shown > 0 ? 1 : 0;
    fill.style.strokeDashoffset = 100 - shown;
    ring.setAttribute('aria-valuenow', shown);
    if (step.textContent !== s.step) step.textContent = s.step;
    left.textContent = s.ready ? '' : s.late ? 'This takes longer than usual' : s.secondsLeft > 1 ? `About ${s.secondsLeft} seconds left` : 'Almost done';
    if (s.ready) return;
    await new Promise(r => setTimeout(r, 200));
  }
}

function reveal() {
  const start = document.getElementById('start');
  document.getElementById('shell').hidden = false;
  start.classList.add('done');
  setTimeout(() => start.remove(), 320);
}

(async () => {
  try {
    await starting();
    const d = await api('home');
    document.documentElement.classList.toggle('still', !d.settings.backgroundMotion);
    await go('home');
    reveal();
    if (!d.settings.welcomeAccepted) await welcome((await api('disclaimer')).text);
  } catch (e) {
    reveal();
    main.replaceChildren(h('div', { class: 'view' }, h('h1', {}, 'KernelTweak could not load'), h('p', { class: 'soft' }, e.message)));
  }
})();
