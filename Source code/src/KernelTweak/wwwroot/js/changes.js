// Pending tweak changes, the bar at the bottom, the review and applying.
import { h, api, act, sheet, closeSheet, toast, runJob, confirmBox, note, icon, plural } from './ui.js';

let tweaks = new Map();
const pending = new Map(); // id -> wanted state
const listeners = new Set();

export const isOn = t => t.status === 'on' || t.status === 'on-elsewhere';
export const wanted = t => pending.get(t.id) ?? isOn(t);
export const onChange = f => { listeners.add(f); return () => listeners.delete(f); };

export async function loadTweaks() {
  const data = await api('tweaks');
  tweaks = new Map(data.tweaks.map(t => [t.id, t]));
  for (const [id, on] of pending) if (!tweaks.has(id) || isOn(tweaks.get(id)) === on) pending.delete(id);
  refresh();
  return data;
}

export function setWanted(t, on) {
  if (isOn(t) === on && t.status !== 'changed') pending.delete(t.id); else pending.set(t.id, on);
  refresh();
}

export function choose(ids) {
  let count = 0;
  for (const id of ids) {
    const t = tweaks.get(id);
    if (t && !t.blocked && !isOn(t)) { pending.set(id, true); count++; }
  }
  refresh();
  return count;
}

export const currentIds = () => [...tweaks.values()].filter(wanted).map(t => t.id);

export function clearPending() { pending.clear(); refresh(); }

function refresh() {
  const bar = document.getElementById('pending');
  const n = pending.size;
  if (n > 0) document.getElementById('pending-count').textContent = plural(n, 'change');
  bar.classList.toggle('show', n > 0);
  bar.inert = n === 0;
  for (const f of listeners) f();
}

const antiCheat = 'Some anti-cheats need VBS, Secure Boot or TPM. Games that use them may refuse to start.';

export async function review({ toApply = false } = {}) {
  const enable = [...pending].filter(([, on]) => on).map(([id]) => id);
  const disable = [...pending].filter(([, on]) => !on).map(([id]) => id);
  if (enable.length + disable.length === 0) return;
  let plan = await api('plan', { enable, disable });
  if (plan.changes.length === 0) {
    clearPending();
    await loadTweaks();
    toast('Everything is already set that way.');
    return;
  }

  const confirmed = new Set();
  let restorePoint = null, keySaved = false, suspend = false;
  const needsKey = plan.touchesBoot && plan.bitLocker !== 'off';

  const apply = h('button', { class: 'button', type: 'button', onclick: act(run) }, plan.protection === 'not-wanted' ? 'Apply' : 'Back up and apply');
  const check = () => { apply.disabled = confirmed.size < plan.extreme.length || !restorePoint || (needsKey && !keySaved); };

  const byTweak = Map.groupBy(plan.changes, c => c.tweakId);
  const list = h('div', {}, [...byTweak.values()].map(cs => h('div', { class: 'change' },
    h('div', { class: 'change-head' }, h('h3', {}, cs[0].tweak), h('span', { class: 'soft small' }, { apply: 'Turn on', undo: 'Back to your original', default: 'Back to the Windows default' }[cs[0].direction])),
    h('ul', {}, cs.map(c => h('li', {}, h('div', { class: 'mono' }, c.setting), h('div', { class: 'mono' }, `${c.from}  →  `, h('b', {}, c.to)),
      c.changedElsewhere && h('div', { class: 'small faint' }, 'Another program changed this after KernelTweak did. Applying replaces that change.')))))));

  const protection = restoreChoice(plan.protection, v => { restorePoint = v; check(); }, () => review(), 'KernelTweak still saves the original value of every setting it changes, so you can undo them.');

  const bitlocker = needsKey && h('div', {},
    note(plan.bitLocker === 'on' ? 'BitLocker is on. After a boot change it can ask for your recovery key.' : 'KernelTweak could not read the BitLocker status. If the drive is encrypted, it can ask for your recovery key.', {
      action: h('button', { class: 'link', type: 'button', onclick: act(() => api('bitlocker/key', {})) }, 'Find my key')
    }),
    confirmBox('I have saved my recovery key', 'Keep it somewhere other than on this PC.', on => { keySaved = on; check(); }),
    plan.bitLocker === 'on' && confirmBox('Pause BitLocker for one restart', 'Recommended. Protection comes back by itself after the restart.', on => { suspend = on; }));

  const extreme = plan.extreme.map(id => {
    const t = tweaks.get(id);
    return confirmBox(`I accept the risk: ${t.name}`, t.breaks, on => { on ? confirmed.add(id) : confirmed.delete(id); check(); }, true);
  });

  const recovery = plan.needsRecovery && recoveryHelp(plan.recovery.path, 'Before applying, KernelTweak writes a recovery script. Take a photo of these steps with your phone:');

  sheet({
    title: 'Review', text: `${plural(plan.changes.length, 'setting')} will change. ${{ none: 'No restart needed.', signout: 'Sign out afterwards to see everything.', restart: 'Restart afterwards to finish.' }[plan.restart]}`,
    body: [list, protection, bitlocker, recovery, plan.extreme.some(id => tweaks.get(id).warnings.includes('anticheat')) && note(antiCheat), extreme.length > 0 && h('div', {}, extreme)],
    foot: [h('button', { class: 'button quiet', type: 'button', onclick: closeSheet }, 'Cancel'), apply]
  });
  check();
  if (toApply) { apply.scrollIntoView(); if (!apply.disabled) apply.focus(); }

  async function run() {
    try {
      const result = await runJob('Applying', () => api('apply', { planId: plan.id, restorePoint, confirmedExtreme: [...confirmed], suspendBitLocker: suspend, recoveryKeySaved: keySaved }));
      pending.clear();
      await loadTweaks();
      showResult(result);
    } catch (e) {
      await loadTweaks();
      sheet({ title: 'Nothing was applied', body: [note(e.message, { bad: true })], foot: [h('button', { class: 'button', type: 'button', onclick: closeSheet }, 'Close')] });
    }
  }
}

/** Restore point part of every review. Calls `set` with "create", "skip" or null while a decision is missing. */
export function restoreChoice(protection, set, retry, stillThere) {
  set({ on: 'create', blocked: 'skip', 'not-wanted': 'skip' }[protection] ?? null);
  const goOn = () => confirmBox('Continue without a restore point', stillThere, on => set(on ? 'skip' : null));
  if (protection === 'not-wanted') return note(`Full backups are off in Settings, so there is no restore point. ${stillThere}`);
  if (protection === 'blocked') return note(`Your administrator has blocked restore points. ${stillThere}`);
  if (protection === 'silent') return h('div', {}, note('Windows Management (WMI) is not answering, so Windows cannot make a restore point. Restarting the PC usually helps.'), goOn());
  return protection === 'off' && h('div', {},
    note('System Protection is off, so Windows cannot make a restore point.', {
      action: h('button', { class: 'button quiet', type: 'button', onclick: act(async () => { await api('protection/enable', {}); toast('System Protection is on.'); await retry(); }) }, 'Turn it on')
    }), goOn());
}

export function recoveryHelp(path, intro) {
  return h('div', { class: 'panel' },
    h('h3', {}, 'If Windows does not start'),
    h('p', {}, intro),
    h('ol', { class: 'steps' },
      h('li', {}, 'Turn the PC off while Windows is starting, three times in a row. Windows Recovery opens.'),
      h('li', {}, 'Choose Troubleshoot, Advanced options, Command Prompt. Enter your BitLocker key if asked.'),
      h('li', {}, 'Type this and press Enter: ', h('span', { class: 'mono' }, path)),
      h('li', {}, 'If the file is not found, try the same path with D: or E: at the start. The drive letter can differ in Windows Recovery.')));
}

export function showResult(result, title) {
  const bad = result.outcomes.filter(o => !o.ok).length;
  const later = { none: null, signout: 'Sign out and back in to see everything.', restart: 'Restart the PC to finish.' }[result.restart];
  sheet({
    title: title ?? (bad === 0 ? 'Done' : bad === result.outcomes.length ? 'That did not work' : 'Partly done'),
    text: bad === 0 ? 'Every change was read back from Windows and checked.' : `${plural(bad, 'item')} failed. The rest was checked.`,
    body: [
      h('ul', {}, [...result.outcomes].sort((a, b) => a.ok - b.ok).map(o => h('li', { class: `outcome${o.ok ? '' : ' bad'}` }, icon(o.ok ? 'check' : 'alert'), h('div', {}, o.name, !o.ok && h('p', {}, o.message))))),
      later && note(later)
    ],
    foot: [h('button', { class: 'button', type: 'button', autofocus: true, onclick: closeSheet }, 'Close')]
  });
}

document.getElementById('pending-clear').addEventListener('click', clearPending);
// Applying always goes through the review, so nothing changes unseen.
document.getElementById('pending-review').addEventListener('click', act(() => review()));
document.getElementById('pending-apply').addEventListener('click', act(() => review({ toApply: true })));
