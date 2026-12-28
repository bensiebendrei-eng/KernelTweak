import { h, api, act, icon, sheet, closeSheet, toast, runJob, fold, note, confirmBox, plural } from './ui.js';
import { loadTweaks, showResult } from './changes.js';
import { tweakGroups } from './tweaklist.js';

let tab = 'apps';
const chosen = new Set();

export async function debloat(ctx) {
  const tabs = [['apps', 'Apps'], ['windows', 'Ads and privacy'], ['inbox', 'Edge and OneDrive']];
  const bar = h('div', { class: 'tabs', role: 'tablist' }, tabs.map(([id, name]) =>
    h('button', { type: 'button', role: 'tab', 'aria-selected': String(id === tab), onclick: () => { tab = id; ctx.reload(); } }, name)));
  const part = await { apps, windows, inbox }[tab](ctx);
  return { dispose: part.dispose, body: [h('header', { class: 'head' }, h('div', {}, h('h1', {}, 'Debloat'), h('p', {}, part.text)), part.action), bar, part.body] };
}

async function windows() {
  const list = tweakGroups(await loadTweaks(), 'debloat');
  return { text: 'Turn off ads, suggestions and data collection. All of this can be undone.', body: list.el, dispose: list.dispose };
}

async function apps(ctx) {
  const data = await api('apps');
  for (const id of [...chosen]) if (!data.apps.some(a => a.id === id)) chosen.delete(id);
  const remove = h('button', { class: 'button', type: 'button', onclick: () => confirmRemove(data, ctx) });
  const update = () => { remove.textContent = chosen.size ? `Remove ${plural(chosen.size, 'app')}` : 'Remove'; remove.disabled = data.managed || chosen.size === 0; };
  update();
  const kinds = [
    ['safe', 'Safe to remove', 'Promotions, retired apps and things a website does as well'],
    ['optional', 'Optional', 'Useful to some people. Check before you remove them'],
    ['risky', 'Risky', 'Games, drivers or everyday tasks can depend on them']
  ];
  const groups = kinds.map(([id, name, about]) => {
    const list = data.apps.filter(a => a.group === id);
    if (!list.length) return null;
    const head = h('button', { class: 'group-head', type: 'button' }, h('div', {}, h('h3', {}, name), h('p', {}, about)), h('span', { class: 'count' }, String(list.length)), icon('chevron', 'small chevron'));
    return h('section', { class: 'group' }, head, fold(head, () => h('div', { class: 'rows' }, list.map(a => h('label', { class: 'pick' },
      h('input', { type: 'checkbox', class: 'check', checked: chosen.has(a.id), disabled: data.managed, onchange: e => { e.target.checked ? chosen.add(a.id) : chosen.delete(a.id); update(); } }),
      h('div', {}, a.name, h('p', {}, a.about)))))).el);
  }).filter(Boolean);
  const gone = data.removed.length > 0 && h('section', { class: 'panel' }, h('h3', {}, 'Removed with KernelTweak'),
    h('div', {}, data.removed.map(a => h('div', { class: 'line' }, a.name, h('button', { class: 'button quiet', type: 'button', onclick: act(async () => {
      const r = await api('apps/reinstall', { id: a.id });
      toast(r.how === 'store' ? 'Finish the installation in the Microsoft Store.' : `${a.name} is back.`);
      ctx.reload();
    }) }, 'Reinstall')))));
  return {
    text: 'Remove apps you do not need. Your settings and files outside the apps stay.', action: remove,
    body: [data.managed && note('This PC is managed by a company or school, so apps cannot be removed here.'), groups.length ? h('div', { class: 'groups' }, groups) : h('p', { class: 'soft' }, 'There is nothing to remove.'), gone]
  };
}

/** Restore point choice shared by app removals. Calls back with "create", "skip" or null. */
function protectionChoice(protection, set, retry) {
  set(protection === 'on' ? 'create' : protection === 'blocked' ? 'skip' : null);
  return protection === 'off' && h('div', {},
    note('System Protection is off, so Windows cannot make a restore point.', { action: h('button', { class: 'button quiet', type: 'button', onclick: act(async () => { await api('protection/enable', {}); toast('System Protection is on.'); retry(); }) }, 'Turn it on') }),
    confirmBox('Continue without a restore point', 'KernelTweak still saves a list of your installed apps.', on => set(on ? 'skip' : null)));
}

function confirmRemove(data, ctx) {
  const list = data.apps.filter(a => chosen.has(a.id));
  let block = true, restorePoint = null;
  const go = h('button', { class: 'button danger', type: 'button', onclick: act(async () => {
    try {
      const result = await runJob('Removing apps', () => api('apps/remove', { ids: list.map(a => a.id), block, restorePoint }));
      chosen.clear();
      await ctx.reload();
      showResult(result);
    } catch (e) { toast(e.message); await ctx.reload(); }
  }) }, `Remove ${plural(list.length, 'app')}`);
  const choice = protectionChoice(data.protection, v => { restorePoint = v; go.disabled = !v; }, async () => confirmRemove(await api('apps'), ctx));
  const risky = list.filter(a => a.group === 'risky');
  sheet({
    title: 'Remove these apps?', text: 'This removes them for everyone on this PC and deletes the data they keep. To get one back you have to install it again.',
    body: [
      h('ul', {}, list.map(a => h('li', { class: 'outcome' }, h('span', { class: `badge ${{ risky: 'extreme', optional: 'advanced', safe: '' }[a.group]}` }, { risky: 'Risky', optional: 'Optional', safe: 'Safe' }[a.group]), h('div', {}, a.name, a.group === 'risky' && h('p', {}, a.about))))),
      risky.length > 0 && note(`${plural(risky.length, 'app')} in this list can break games, drivers or everyday tasks.`),
      h('label', { class: 'confirm' }, h('input', { type: 'checkbox', class: 'check', checked: true, onchange: e => { block = e.target.checked; } }), h('span', {}, h('b', {}, 'Stop Windows from adding them again'), 'New accounts and large updates start without them. A few updates can still bring an app back.')),
      choice
    ],
    foot: [h('button', { class: 'button quiet', type: 'button', onclick: closeSheet }, 'Cancel'), go]
  });
}

async function inbox(ctx) {
  const [d, a] = await Promise.all([api('inbox'), api('apps')]);
  const { edge, oneDrive } = d;
  const edgePanel = h('section', { class: 'panel' }, h('h3', {}, 'Microsoft Edge'), h('p', {}, edge.reason),
    edge.installed && !edge.otherBrowser && note('Edge is the only browser on this PC. Install another one before you remove it.'),
    h('div', { class: 'actions' },
      edge.uninstallSupported && h('button', { class: 'button quiet', type: 'button', disabled: !edge.otherBrowser, onclick: act(async () => { await api('edge/uninstall', {}); edgeSteps(); }) }, 'Uninstall Edge'),
      edge.installed && h('button', { class: 'button quiet', type: 'button', onclick: () => { tab = 'windows'; ctx.reload(); toast('Look for "No Edge in the background" under Built-in extras.'); } }, 'Stop background activity'),
      !edge.installed && h('button', { class: 'button quiet', type: 'button', onclick: act(() => api('edge/reinstall', {})) }, 'Get Edge again')),
    h('p', { class: 'small' }, 'The WebView2 Runtime always stays, because KernelTweak and many other programs need it.'));
  const waiting = !oneDrive.checkComplete ? 'KernelTweak could not check every file in time. Some may not be in the cloud yet.' : oneDrive.notSynced > 0 ? `${plural(oneDrive.notSynced, 'file')} not in the cloud yet, for example ${oneDrive.examples.join(', ')}.` : 'All files are in the cloud.';
  const drivePanel = h('section', { class: 'panel' }, h('h3', {}, 'OneDrive'),
    h('p', {}, !oneDrive.installed ? 'OneDrive is not installed.' : oneDrive.foldersRedirected ? 'OneDrive holds your Desktop, Documents or Pictures folder. Turn off folder backup in the OneDrive settings first, so those files stay on this PC.' : `Removing it does not delete your files. ${waiting}`),
    h('div', { class: 'actions' }, oneDrive.installed
      ? h('button', { class: 'button quiet', type: 'button', disabled: oneDrive.foldersRedirected, onclick: () => removeOneDrive(oneDrive, a.protection, waiting, ctx) }, 'Uninstall OneDrive')
      : h('button', { class: 'button quiet', type: 'button', onclick: act(async () => { await api('onedrive/reinstall', {}); toast('The OneDrive installer is starting.'); }) }, 'Reinstall OneDrive')));
  return { text: 'These two need more care than other apps.', body: [edgePanel, drivePanel] };
}

function edgeSteps() {
  sheet({
    title: 'Finish in Windows Settings', text: 'Windows has its own way to uninstall Edge, and KernelTweak uses that one.',
    body: [h('ol', { class: 'steps' }, h('li', {}, 'Find Microsoft Edge in the list that just opened.'), h('li', {}, 'Choose the three dots next to it, then Uninstall.'), h('li', {}, 'Leave "Microsoft Edge WebView2 Runtime" installed.'))],
    foot: [h('button', { class: 'button', type: 'button', onclick: closeSheet }, 'Close')]
  });
}

function removeOneDrive(state, protection, waiting, ctx) {
  const unsafe = state.notSynced > 0 || !state.checkComplete;
  let restorePoint = null, confirmed = false;
  const go = h('button', { class: 'button danger', type: 'button', onclick: act(async () => {
    try {
      const result = await runJob('Uninstalling OneDrive', () => api('onedrive/uninstall', { confirmed, restorePoint }));
      await ctx.reload();
      showResult(result);
    } catch (e) { toast(e.message); await ctx.reload(); }
  }) }, 'Uninstall');
  const check = () => { go.disabled = !restorePoint || (unsafe && !confirmed); };
  const choice = protectionChoice(protection, v => { restorePoint = v; check(); }, async () => removeOneDrive(state, (await api('apps')).protection, waiting, ctx));
  sheet({
    title: 'Uninstall OneDrive?', text: 'Files that are only online stay on onedrive.com. Files on this PC stay in the OneDrive folder but are no longer synced.',
    body: [unsafe && note(waiting), unsafe && confirmBox('I have copies of these files', 'They stay on this PC, but not in the cloud.', on => { confirmed = on; check(); }), choice],
    foot: [h('button', { class: 'button quiet', type: 'button', onclick: closeSheet }, 'Cancel'), go]
  });
  check();
}
