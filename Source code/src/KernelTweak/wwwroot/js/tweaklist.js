// The expanding list of tweak categories, used on Tweaks and Debloat.
import { h, icon, fold, switchControl } from './ui.js';
import { isOn, wanted, setWanted, onChange } from './changes.js';

const open = new Set(); // categories that stay open between visits

const evidence = {
  documented: 'Documented by Microsoft', established: 'Long-known setting with a visible effect', unproven: 'Unproven. No solid measurement shows a benefit'
};
const restart = { none: 'Right away', signout: 'After you sign out and back in', restart: 'After a restart' };

export function tweakGroups(data, page) {
  const cleanups = [];
  const groups = data.categories.filter(c => c.page === page).map(c => {
    const all = data.tweaks.filter(t => t.category === c.id);
    const list = all.filter(t => t.risk !== 'Extreme' || data.extremeUnlocked || isOn(t) || t.applied);
    if (list.length === 0) return null;
    const count = h('span', { class: 'count' });
    const head = h('button', { class: 'group-head', type: 'button' }, h('div', {}, h('h3', {}, c.name), h('p', {}, c.summary)), count, icon('chevron', 'small chevron'));
    const update = () => {
      const on = list.filter(wanted).length;
      count.textContent = on > 0 ? `${on} on` : '';
      count.classList.toggle('some', on > 0);
    };
    update();
    cleanups.push(onChange(update));
    const f = fold(head, () => h('div', { class: 'rows' }, list.map(t => row(t, cleanups))), open.has(c.id));
    head.addEventListener('click', () => head.getAttribute('aria-expanded') === 'true' ? open.add(c.id) : open.delete(c.id));
    return h('section', { class: 'group' }, head, f.el);
  }).filter(Boolean);
  return { el: h('div', { class: 'groups' }, groups), dispose: () => cleanups.forEach(f => f()) };
}

function status(t) {
  if (t.blocked) return t.blocked;
  if (t.status === 'on-elsewhere') return t.canTurnOff ? 'Already set this way' : 'Already set this way, outside KernelTweak';
  if (t.status === 'changed') return 'Another program changed this. Turn it on to apply it again.';
  if (t.status === 'partial') return 'Partly set';
  return null;
}

function row(t, cleanups) {
  const info = status(t);
  const locked = (t.blocked && !t.applied) || (isOn(t) && !t.canTurnOff);
  const name = h('button', { class: 'row-name', type: 'button' }, t.name, info && h('small', {}, info));
  const toggle = switchControl(wanted(t), t.name, on => setWanted(t, on), { disabled: Boolean(locked) });
  const el = h('div', { class: `row${t.blocked && !t.applied ? ' off' : ''}` },
    h('div', { class: 'row-line' }, name, h('span', { class: `badge ${t.risk.toLowerCase()}` }, t.risk), toggle));
  const details = fold(name, () => h('div', { class: 'details' },
    h('p', {}, t.description),
    h('dl', {},
      h('dt', {}, 'Benefit'), h('dd', {}, t.benefit),
      h('dt', {}, 'What can break'), h('dd', {}, t.breaks),
      h('dt', {}, 'Evidence'), h('dd', {}, evidence[t.evidence]),
      h('dt', {}, 'Takes effect'), h('dd', {}, restart[t.restart])),
    t.status === 'changed' && h('div', { class: 'actions' }, h('button', { class: 'link', type: 'button', onclick: () => setWanted(t, false) }, 'Go back to the original value'))));
  name.addEventListener('click', () => el.classList.toggle('open', name.getAttribute('aria-expanded') === 'true'));
  el.append(details.el);
  cleanups.push(onChange(() => {
    toggle.setAttribute('aria-checked', String(wanted(t)));
    toggle.classList.toggle('changed', wanted(t) !== isOn(t));
  }));
  toggle.classList.toggle('changed', wanted(t) !== isOn(t));
  return el;
}
