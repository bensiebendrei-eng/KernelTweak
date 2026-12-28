import { h, api, act, sheet, closeSheet, toast, switchControl, confirmBox } from './ui.js';

export async function settings(ctx) {
  const [d, logs] = await Promise.all([api('home'), api('logs')]);
  const s = d.settings;
  const save = async change => { try { await api('settings', change); } catch (e) { toast(e.message); } await ctx.reload(); };
  const line = (title, text, control) => h('div', { class: 'line' }, h('div', {}, h('h3', {}, title), h('p', {}, text)), control);
  const log = h('div', { class: 'log mono', tabindex: '0' }, logs.lines.join('\n') || 'The log is empty.');
  requestAnimationFrame(() => { log.scrollTop = log.scrollHeight; });
  const text = async (title, path) => sheet({ title, body: [h('div', { class: 'document' }, (await api(path)).text)], foot: [h('button', { class: 'button', type: 'button', onclick: closeSheet }, 'Close')] });
  return {
    body: [
      h('header', { class: 'head' }, h('div', {}, h('h1', {}, 'Settings'), h('p', {}, `KernelTweak ${d.version}${d.simulated ? ', running on a simulated PC. Nothing here changes Windows.' : ''}`))),
      h('section', { class: 'panel' },
        line('Full backup before every change', 'Restore point, boot configuration and lists of services, tasks and apps. If it fails, nothing is changed. When this is off, only the original values are saved, so you can still undo tweaks.',
          switchControl(s.fullBackups, 'Full backup before every change', on => on ? save({ fullBackups: true }) : skipBackups(save))),
        line('Moving background', 'It also stops by itself while you use another window.', switchControl(s.backgroundMotion, 'Moving background', on => { document.documentElement.classList.toggle('still', !on); save({ backgroundMotion: on }); })),
        line('Extreme tweaks', 'Shows tweaks that can lower security or stop Windows from starting.', switchControl(s.extremeUnlocked, 'Extreme tweaks', on => on ? unlock(save) : save({ extremeUnlocked: false })))),
      h('section', { class: 'panel' },
        h('div', { class: 'line' }, h('div', {}, h('h3', {}, 'Log'), h('p', {}, 'Your user name and PC name are never written to it.')),
          h('button', { class: 'button quiet', type: 'button', onclick: act(async () => { if ((await api('logs/export', {})).ok) toast('Log saved.'); }) }, 'Export')),
        h('br'), log),
      h('section', { class: 'panel' }, h('h3', {}, 'About'), h('p', {}, 'KernelTweak sends no data anywhere and has no ads or accounts.'),
        h('div', { class: 'actions' },
          h('button', { class: 'link', type: 'button', onclick: act(() => text('Disclaimer', 'disclaimer')) }, 'Disclaimer'),
          h('button', { class: 'link', type: 'button', onclick: act(() => text('Licenses', 'licenses')) }, 'Licenses')))
    ]
  };
}

function skipBackups(save) {
  sheet({
    title: 'Turn off full backups?', text: 'There will be no restore point and no copy of the boot configuration. If a tweak causes trouble, you can still undo it here, but Windows itself has nothing to go back to.',
    foot: [h('button', { class: 'button quiet', type: 'button', onclick: closeSheet }, 'Cancel'),
      h('button', { class: 'button', type: 'button', onclick: act(async () => { closeSheet(); await save({ fullBackups: false }); toast('Full backups are off.'); }) }, 'Turn off')]
  });
}

function unlock(save) {
  let sure = false;
  const go = h('button', { class: 'button danger', type: 'button', disabled: true, onclick: act(async () => { closeSheet(); if (sure) { await save({ extremeUnlocked: true }); toast('Extreme tweaks are now shown on the Tweaks page.'); } }) }, 'Unlock');
  sheet({
    title: 'Unlock Extreme tweaks?', text: 'They can open security holes, make the PC run hot, or stop Windows from starting. You confirm each one again before it is applied.',
    body: [confirmBox('I can repair Windows myself', 'I know how to open Windows Recovery and have copies of my important files.', on => { sure = on; go.disabled = !on; })],
    foot: [h('button', { class: 'button quiet', type: 'button', onclick: closeSheet }, 'Cancel'), go]
  });
}
