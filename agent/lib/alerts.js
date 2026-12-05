// What the agent raises: a volume over its warning threshold, a volume that will be full soon at its growth rate (1.1), a drive
// warning / failing, a container unhealthy or exited unexpectedly, a Hallow service down, a backup older than its expected interval,
// an image update or a Hallow service update available (info, 1.1). Each alert has a stable id ("volume:volume1",
// "container:media:exited" ...) and stays until it's resolved; raising and clearing are events that the phone long-polls
// (/api/events), kept 7 days in <data>/events.json.
// 1.1, the alerts centre: every time an alert is raised it is one occurrence in a history (30 days, 500 at most) with the time it
// cleared; an occurrence can be acknowledged (seen - it stops counting as new), and an alert id or a whole kind can be muted for a
// while or until unmuted (still listed and kept in the history, never notified). The PC app and every phone share both. An
// occurrence's "key" is the id of the event that raised it.
import fs from 'node:fs';
import path from 'node:path';

const KEEP_MS = 7 * 86400000, HISTORY_MS = 30 * 86400000, HISTORY_MAX = 500;
const fmtBytes = b => { const u = ['B', 'KB', 'MB', 'GB', 'TB', 'PB']; let i = 0, v = b; while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; } return (i ? v.toFixed(1) : v) + ' ' + u[i]; };
export const KINDS = ['volume', 'storage', 'drive', 'container', 'service', 'backup', 'update'];
const TARGET_RE = /^(kind:[a-z]{1,20}|[A-Za-z0-9:_.-]{1,200})$/;

// the alerts that are true now (id, level "info" | "warning" | "critical", kind, text)
export function currentAlerts(s, { fullPercent = 90, soonDays = 30, stoppedByAgent = new Set() } = {}) {
  const a = [];
  for (const v of s.volumes || []) {
    if (!v.totalBytes) continue;
    const pct = 100 * v.usedBytes / v.totalBytes;
    if (pct >= fullPercent) a.push({ id: `volume:${v.name}`, level: pct >= 97 ? 'critical' : 'warning', kind: 'volume', text: `${v.name} is ${Math.floor(pct)}% full (${fmtBytes(v.totalBytes - v.usedBytes)} free).` });
    else if (v.fullAt && Date.parse(v.fullAt) - s.now < soonDays * 86400000) {
      const days = Math.max(1, Math.round((Date.parse(v.fullAt) - s.now) / 86400000));
      a.push({ id: `storage:${v.name}:soon`, level: 'warning', kind: 'storage', text: `${v.name} will be full in about ${days} day${days === 1 ? '' : 's'} at its current growth (${fmtBytes(v.totalBytes - v.usedBytes)} free).` });
    }
  }
  for (const d of s.drives || []) {
    if (d.health === 'failing') a.push({ id: `drive:${d.name}:failing`, level: 'critical', kind: 'drive', text: `Drive ${d.model ? d.model + ' (' + d.name + ')' : d.name} is failing its health check.` });
    else if (d.health === 'warning') a.push({ id: `drive:${d.name}:warning`, level: 'warning', kind: 'drive', text: `Drive ${d.model ? d.model + ' (' + d.name + ')' : d.name} reports problems in its health data.` });
  }
  for (const c of s.containers || []) {
    if (c.health === 'unhealthy') a.push({ id: `container:${c.name}:unhealthy`, level: 'warning', kind: 'container', text: `${c.name} is unhealthy (its own health check fails).` });
    if (c.state === 'restarting') a.push({ id: `container:${c.name}:restarting`, level: 'warning', kind: 'container', text: `${c.name} keeps restarting.` });
    if ((c.state === 'exited' || c.state === 'dead') && !stoppedByAgent.has(c.name) && (c.hallow || c.oomKilled || ![0, 143].includes(c.exitCode ?? 0)))
      a.push({ id: `container:${c.name}:exited`, level: c.hallow ? 'critical' : 'warning', kind: 'container', text: `${c.name} stopped unexpectedly (${c.oomKilled ? 'out of memory' : 'exit code ' + (c.exitCode ?? '?')}).` });
    if (c.updateAvailable === true) a.push({ id: `update:${c.name}`, level: 'info', kind: 'update', text: `A newer ${c.image} image is available for ${c.name}.` });
  }
  for (const sv of s.services || []) {
    if (!sv.healthy) a.push({ id: `service:${sv.id}:down`, level: 'critical', kind: 'service', text: `${sv.name || sv.id} is down - it doesn't answer at /healthz.` });
    if (sv.version && sv.latest && newer(sv.latest, sv.version)) a.push({ id: `update:service:${sv.id}`, level: 'info', kind: 'update', text: `${sv.name || sv.id} ${sv.latest} is available (the NAS runs ${sv.version}) - the Hallow NAS PC app updates it.` });
  }
  for (const b of s.backups || []) {
    const days = b.staleDays || 8;
    if (!b.found) a.push({ id: `backup:${b.kind}:missing`, level: 'warning', kind: 'backup', text: `The ${b.kind} backup folder isn't readable by the agent.` });
    else if (!b.lastWrite || s.now - Date.parse(b.lastWrite) > days * 86400000) a.push({ id: `backup:${b.kind}:stale`, level: 'warning', kind: 'backup', text: `The ${b.kind} backup hasn't been written for ${b.lastWrite ? Math.floor((s.now - Date.parse(b.lastWrite)) / 86400000) + ' days' : 'a while'} (expected every ${days}).` });
  }
  return a;
}
export function newer(a, b) {
  const p = v => String(v).replace(/^v/i, '').split('.').map(x => parseInt(x, 10) || 0);
  const x = p(a), y = p(b);
  for (let i = 0; i < Math.max(x.length, y.length); i++) { if ((x[i] || 0) !== (y[i] || 0)) return (x[i] || 0) > (y[i] || 0); }
  return false;
}

// open alerts (with the time each was first seen) + the raise / clear events, persisted; 1.1: the history, acknowledgements, mutes
export function createAlertLog(dataDir, { now = () => Date.now() } = {}) {
  const file = path.join(dataDir, 'events.json');
  let st = { next: 1, open: {}, events: [], history: [], mutes: {} };
  try {
    const j = JSON.parse(fs.readFileSync(file, 'utf8'));
    if (j && Array.isArray(j.events)) st = { next: j.next || 1, open: j.open || {}, events: j.events, history: Array.isArray(j.history) ? j.history : [], mutes: j.mutes && typeof j.mutes === 'object' ? j.mutes : {} };
  } catch { }
  // 1.0 data: its open alerts become occurrences
  for (const o of Object.values(st.open)) if (!o.key) { o.key = st.next++; st.history.push({ key: o.key, id: o.id, level: o.level, kind: o.kind, text: o.text, since: o.since, cleared: null, ack: null }); }
  const waiters = new Set();
  const save = () => { try { fs.mkdirSync(dataDir, { recursive: true }); const tmp = file + '.tmp'; fs.writeFileSync(tmp, JSON.stringify(st)); fs.renameSync(tmp, file); } catch { } };
  const prune = () => {
    const t = now(), cut = t - KEEP_MS, hcut = t - HISTORY_MS;
    st.events = st.events.filter(e => Date.parse(e.at) >= cut);
    const openKeys = new Set(Object.values(st.open).map(o => o.key));
    st.history = st.history.filter(h => openKeys.has(h.key) || Date.parse(h.cleared || h.since) >= hcut);
    if (st.history.length > HISTORY_MAX) { let drop = st.history.length - HISTORY_MAX; st.history = st.history.filter(h => openKeys.has(h.key) || drop-- <= 0); }
    for (const [k, m] of Object.entries(st.mutes)) if (m.until && Date.parse(m.until) <= t) delete st.mutes[k];
  };
  const mutedNow = a => { const t = now(); return [a.id, 'kind:' + a.kind].some(k => { const m = st.mutes[k]; return !!m && (!m.until || Date.parse(m.until) > t); }); };
  const hist = key => st.history.find(h => h.key === key);
  const view = o => { const h = hist(o.key); return { id: o.id, level: o.level, kind: o.kind, text: o.text, since: o.since, key: o.key, ack: h?.ack || null, muted: mutedNow(o) }; };
  const log = {
    // compare with what's true now: new ones are raised, gone ones cleared; returns the open alerts (with "since")
    update(list) {
      const t = new Date(now()).toISOString(); let changed = false;
      const ids = new Set(list.map(a => a.id));
      for (const a of list) {
        const o = st.open[a.id];
        if (!o) {
          const key = st.next++;
          st.open[a.id] = { ...a, since: t, key };
          st.history.push({ key, id: a.id, level: a.level, kind: a.kind, text: a.text, since: t, cleared: null, ack: null });
          st.events.push({ id: key, at: t, type: 'raised', alert: { ...a, since: t, key, muted: mutedNow(a) } }); changed = true;
        }
        else if (o.text !== a.text || o.level !== a.level) { st.open[a.id] = { ...a, since: o.since, key: o.key }; const h = hist(o.key); if (h) { h.text = a.text; h.level = a.level; } }   // saved with the next change
      }
      for (const id of Object.keys(st.open)) if (!ids.has(id)) {
        const o = st.open[id]; delete st.open[id];
        const h = hist(o.key); if (h) h.cleared = t;
        st.events.push({ id: st.next++, at: t, type: 'cleared', alert: { id: o.id, level: o.level, kind: o.kind, text: o.text, since: o.since, key: o.key } }); changed = true;
      }
      if (changed) { prune(); save(); for (const w of [...waiters]) w(); }
      return log.open();
    },
    open: () => Object.values(st.open).sort((x, y) => x.since < y.since ? -1 : x.since > y.since ? 1 : 0).map(view),
    since: id => st.events.filter(e => e.id > id),
    last: () => st.next - 1,
    // the alerts centre: the open ones, the history (newest first, `days` back - open ones always), the mutes in force
    centre(days = 7) {
      prune();
      const cut = now() - Math.max(1, Math.min(30, days)) * 86400000;
      const openKeys = new Set(Object.values(st.open).map(o => o.key));
      return {
        open: log.open(),
        history: st.history.filter(h => openKeys.has(h.key) || Date.parse(h.cleared || h.since) >= cut).slice().reverse()
          .map(h => ({ key: h.key, id: h.id, level: h.level, kind: h.kind, text: h.text, since: h.since, cleared: h.cleared, ack: h.ack, open: openKeys.has(h.key), muted: mutedNow(h) })),
        mutes: log.mutes(),
      };
    },
    // acknowledge one occurrence (key), the open occurrence of an alert (id), or every open one (all) - returns how many
    ack({ key, id, all } = {}, who = '?') {
      const at = new Date(now()).toISOString(); let n = 0;
      const targets = all ? Object.values(st.open).map(o => o.key) : key != null ? [Number(key)] : id && st.open[id] ? [st.open[id].key] : [];
      for (const k of targets) { const h = hist(k); if (h && !h.ack) { h.ack = { at, by: String(who).slice(0, 64) }; n++; } }
      if (n) save();
      return n;
    },
    // mute an alert id or "kind:<kind>" for `hours` (null = until unmuted); null when the target or hours aren't valid
    mute(target, hours, who = '?') {
      const tg = String(target || '');
      if (!TARGET_RE.test(tg)) return null;
      if (tg.startsWith('kind:') && !KINDS.includes(tg.slice(5))) return null;
      const h = hours == null ? null : Number(hours);
      if (h !== null && !(h > 0 && h <= 24 * 366)) return null;
      st.mutes[tg] = { until: h === null ? null : new Date(now() + h * 3600000).toISOString(), by: String(who).slice(0, 64), at: new Date(now()).toISOString() };
      save();
      return log.mutes();
    },
    unmute(target) { if (!st.mutes[String(target || '')]) return false; delete st.mutes[String(target)]; save(); return true; },
    mutes() { prune(); return Object.entries(st.mutes).map(([target, m]) => ({ target, until: m.until, by: m.by, at: m.at })).sort((a, b) => a.target.localeCompare(b.target)); },
    isMuted: mutedNow,
    // resolves when there is something newer than `id` (or after ms)
    wait(id, ms) {
      return new Promise(resolve => {
        if (st.events.some(e => e.id > id)) return resolve();
        const done = () => { clearTimeout(timer); waiters.delete(done); resolve(); };
        const timer = setTimeout(done, ms); waiters.add(done);
      });
    },
    wake: () => { for (const w of [...waiters]) w(); },
    prune,
  };
  return log;
}
