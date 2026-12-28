import { h, api, act, icon, fold, sheet, closeSheet, toast, runJob, switchControl, note, plural } from './ui.js';

const days = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

export async function cleaner(ctx) {
  const d = await api('cleaner');
  const chosen = new Set(d.targets.filter(t => t.selected).map(t => t.id));
  const run = h('button', { class: 'button', type: 'button', disabled: chosen.size === 0, onclick: act(() => preview([...chosen], ctx)) }, 'Preview and clean');
  const group = (id, name, about) => {
    const list = d.targets.filter(t => t.group === id);
    const count = h('span', { class: 'count' });
    const update = () => {
      const n = list.filter(t => chosen.has(t.id)).length;
      count.textContent = n ? `${n} selected` : '';
      count.classList.toggle('some', n > 0);
      run.disabled = chosen.size === 0;
    };
    update();
    const head = h('button', { class: 'group-head', type: 'button' }, h('div', {}, h('h3', {}, name), h('p', {}, about)), count, icon('chevron', 'small chevron'));
    return h('section', { class: 'group' }, head, fold(head, () => h('div', { class: 'rows' }, list.map(t => h('label', { class: 'pick' },
      h('input', { type: 'checkbox', class: 'check', checked: chosen.has(t.id), onchange: e => { e.target.checked ? chosen.add(t.id) : chosen.delete(t.id); update(); } }),
      h('div', {}, t.name, h('p', {}, t.about)))))).el);
  };
  return {
    body: [
      h('header', { class: 'head' }, h('div', {}, h('h1', {}, 'Cleaner'), h('p', {}, 'Finds temporary files first and shows them to you. Deleted files cannot be restored.')), run),
      h('div', { class: 'groups' }, group('windows', 'Windows', 'Temporary files, reports and caches'), group('browsers', 'Browsers', 'Saved copies of web pages')),
      schedule(d.schedule, ctx)
    ]
  };
}

async function preview(ids, ctx) {
  const plan = await runJob('Looking for files', () => api('cleaner/preview', { ids }));
  const services = plan.targets.flatMap(t => t.services);
  const nothing = plan.count === 0 && services.length === 0;
  sheet({
    title: nothing ? 'Nothing to clean' : services.length && !plan.count ? 'Stop these services?' : `Delete ${plan.size}?`,
    text: nothing ? 'There are no files that are old enough and not in use.' : plan.count > 0 ? `${plural(plan.count, 'file')} will be deleted for good. Files that are in use are kept.` : 'Windows starts them again when it needs them.',
    body: [
      ...plan.targets.map(t => h('div', { class: 'change' },
        h('div', { class: 'change-head' }, h('h3', {}, t.name), h('span', { class: 'soft small' }, t.skipped ?? (t.services.length ? t.services.join(', ') : `${plural(t.count, 'file')}, ${t.size}`))),
        t.count > 0 && h('details', {}, h('summary', { class: 'small soft' }, t.count > 200 ? 'Show the 200 largest files' : 'Show files'),
          h('ul', { class: 'files' }, t.files.map(f => h('li', { class: 'mono' }, h('span', {}, f.path), h('span', {}, f.size)))))))
    ],
    foot: nothing ? [h('button', { class: 'button', type: 'button', onclick: closeSheet }, 'Close')] : [
      h('button', { class: 'button quiet', type: 'button', onclick: closeSheet }, 'Cancel'),
      h('button', { class: `button${plan.count ? ' danger' : ''}`, type: 'button', onclick: act(() => clean(plan, ctx)) }, plan.count ? 'Delete files' : 'Stop services')]
  });
}

async function clean(plan, ctx) {
  const r = await runJob('Cleaning', () => api('cleaner/run', { id: plan.id }));
  sheet({
    title: 'Finished',
    body: [
      r.deleted > 0 && h('div', {}, h('div', { class: 'freed' }, size(r.freed)), h('p', { class: 'soft' }, `freed by deleting ${plural(r.deleted, 'file')}`)),
      (r.inUse > 0 || r.kept > 0) && h('p', { class: 'soft small' }, [r.inUse && `${plural(r.inUse, 'file')} in use`, r.kept && `${plural(r.kept, 'file')} changed or protected`].filter(Boolean).join(' and ') + ' kept.'),
      r.targets.filter(t => t.note).map(t => note(`${t.name}: ${t.note}`))
    ],
    foot: [h('button', { class: 'button', type: 'button', autofocus: true, onclick: () => { closeSheet(); ctx.reload(); } }, 'Close')]
  });
}

function size(bytes) {
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let u = 0;
  while (bytes >= 1024 && u < 4) { bytes /= 1024; u++; }
  return `${u === 0 || bytes >= 10 ? Math.round(bytes) : bytes.toFixed(1)} ${units[u]}`;
}

function schedule(state, ctx) {
  const o = { frequency: 'login', delayMinutes: 2, hour: 12, weekday: 0, ...state.options };
  const save = async (enabled, message) => {
    try { await api('cleaner/schedule', { enabled, ...o }); toast(message); }
    catch (e) { toast(e.message); }
    await ctx.reload();
  };
  const pick = (name, label, options) => h('label', { class: 'field' }, label, h('select', { onchange: e => { o[name] = name === 'frequency' ? e.target.value : Number(e.target.value); save(true, 'Schedule saved.'); } },
    options.map(([v, text]) => h('option', { value: String(v), selected: o[name] === v }, text))));
  return h('section', { class: 'panel' },
    h('div', { class: 'line' }, h('div', {}, h('h3', {}, 'Clean automatically'), h('p', {}, 'Runs in the background with the items selected above, without asking first.')),
      switchControl(state.enabled, 'Clean automatically', (on, b) => { b.setAttribute('aria-checked', String(on)); save(on, on ? 'Automatic cleaning is on.' : 'Automatic cleaning is off. The scheduled task is gone.'); })),
    state.enabled && h('div', { class: 'actions' },
      pick('frequency', 'When', [['login', 'At sign-in'], ['daily', 'Every day'], ['weekly', 'Every week']]),
      o.frequency === 'login' && pick('delayMinutes', 'Wait', [[0, 'No delay'], [1, '1 minute'], [2, '2 minutes'], [5, '5 minutes'], [15, '15 minutes']]),
      o.frequency === 'weekly' && pick('weekday', 'Day', days.map((d, i) => [i, d])),
      o.frequency !== 'login' && pick('hour', 'Time', Array.from({ length: 24 }, (_, i) => [i, `${String(i).padStart(2, '0')}:00`]))));
}
