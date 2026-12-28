import { h, api, act, sheet, closeSheet, toast, runJob, note, plural, when } from './ui.js';
import { loadTweaks, showResult, recoveryHelp } from './changes.js';

export async function backups(ctx) {
  const d = await api('backups');
  const revert = h('button', { class: 'button', type: 'button', disabled: d.applied === 0, onclick: act(() => ask('Revert everything?', 'Every tweak goes back to the value it had before KernelTweak changed it. Removed apps and cleaned files do not come back.', 'revert-all', {}, ctx)) }, 'Revert everything');
  return {
    body: [
      h('header', { class: 'head' }, h('div', {}, h('h1', {}, 'Backups'), h('p', {}, d.fullBackups ? 'One is made before every change. The newest ten are kept, and the very first one always stays.' : 'Full backups are off in Settings. Before a change, only the original values are saved.')), revert),
      d.backups.length === 0 ? h('p', { class: 'soft' }, 'No backups yet. The first one is made when you apply something.') : h('div', { class: 'timeline' }, d.backups.map(b => moment(b, ctx))),
      d.recovery.exists && h('section', {}, recoveryHelp(d.recovery.path, 'KernelTweak has written a recovery script on this PC. Copy it to a USB stick to be safe.'),
        h('p', {}, h('br'), h('button', { class: 'button quiet', type: 'button', onclick: act(async () => { const r = await api('recovery/export', {}); if (r.ok) toast(`Copied to ${r.path}`); }) }, 'Copy recovery files')))
    ]
  };
}

function moment(b, ctx) {
  const mixed = b.items.some(i => i.endsWith(': on')) && b.items.some(i => i.endsWith(': off'));
  const shown = b.items.slice(0, 4).map(i => i.replace(/: (on|off)$/, mixed ? ' ($1)' : ''));
  const more = b.items.length - shown.length;
  const outcome = { partial: 'Some of these changes failed.', failed: 'These changes failed.', started: 'KernelTweak was closed before this finished.' }[b.outcome];
  const point = b.restorePoint?.status === 'created' ? 'With Windows restore point.' : { skipped: 'Without Windows restore point.', 'not-wanted': 'Original values only.' }[b.restorePoint?.status] ?? '';
  return h('article', { class: 'moment' },
    h('time', { datetime: b.createdAt }, when(b.createdAt), b.first && ' · First backup'),
    h('h3', {}, b.title),
    b.readable ? h('p', {}, shown.join(', '), more > 0 && ` and ${more} more`, shown.length > 0 && '. ', point, outcome && ` ${outcome}`) : h('p', {}, 'This backup is damaged and cannot be restored.'),
    h('div', { class: 'actions' },
      b.readable && h('button', { class: 'link', type: 'button', onclick: act(() => ask('Restore this backup?', b.kind === 'apps' ? 'This brings back settings, not the apps that were removed. Reinstall those on the Debloat page.' : 'Settings that KernelTweak changed go back to how they were at that time.', 'backups', { id: b.id }, ctx)) }, 'Restore'),
      b.readable && h('button', { class: 'link', type: 'button', onclick: act(async () => { const r = await api('backups/export', { id: b.id }); if (r.ok) toast(`Copied to ${r.path}`); }) }, 'Export'),
      h('button', { class: 'link', type: 'button', onclick: () => remove(b, ctx) }, 'Delete')));
}

async function ask(title, text, path, body, ctx) {
  const { changes } = await api(`${path}/preview`, body);
  if (changes.length === 0) { toast('Everything already matches. There is nothing to restore.'); await ctx.reload(); return; }
  const go = act(async () => {
    try {
      const result = await runJob('Restoring', () => api(path === 'backups' ? 'backups/restore' : path, body));
      await loadTweaks();
      await ctx.reload();
      showResult(result);
    } catch (e) { toast(e.message); await ctx.reload(); }
  });
  sheet({
    title, text,
    body: [h('p', { class: 'small faint' }, `${plural(changes.length, 'setting')} will change. The present state is saved first.`),
      h('div', {}, [...Map.groupBy(changes, c => c.tweak)].map(([name, cs]) => h('div', { class: 'change' }, h('h3', {}, name),
        h('ul', {}, cs.map(c => h('li', {}, h('div', { class: 'mono' }, c.setting), h('div', { class: 'mono' }, `${c.from}  →  `, h('b', {}, c.to))))))))],
    foot: [h('button', { class: 'button quiet', type: 'button', onclick: closeSheet }, 'Cancel'), h('button', { class: 'button', type: 'button', onclick: go }, 'Restore')]
  });
}

function remove(b, ctx) {
  sheet({
    title: 'Delete this backup?', text: `${b.title}, ${when(b.createdAt)}`,
    body: [b.first ? note('This is your very first backup, from before KernelTweak changed anything. Better keep it.') : h('p', { class: 'soft' }, 'You can still undo single tweaks afterwards. Their original values are saved separately.')],
    foot: [h('button', { class: 'button quiet', type: 'button', onclick: closeSheet }, 'Cancel'),
      h('button', { class: 'button danger', type: 'button', onclick: act(async () => { await api('backups/delete', { id: b.id }); closeSheet(); toast('Backup deleted.'); await ctx.reload(); }) }, 'Delete')]
  });
}
