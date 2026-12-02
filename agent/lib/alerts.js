// What the agent raises: a volume over 90% full, a drive warning / failing, a container unhealthy or exited unexpectedly, a Hallow
// service down, a backup older than its expected interval, an image update available (info). Each alert has a stable id
// ("volume:volume1", "container:media:exited" ...) and stays until it's resolved; raising and clearing are events that the phone
// long-polls (/api/events), kept 7 days in <data>/events.json.
import fs from 'node:fs';
import path from 'node:path';

const KEEP_MS = 7 * 86400000;
const fmtBytes = b => { const u = ['B', 'KB', 'MB', 'GB', 'TB', 'PB']; let i = 0, v = b; while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; } return (i ? v.toFixed(1) : v) + ' ' + u[i]; };

// the alerts that are true now (id, level "info" | "warning" | "critical", kind, text)
export function currentAlerts(s, { fullPercent = 90, stoppedByAgent = new Set() } = {}) {
  const a = [];
  for (const v of s.volumes || []) {
    if (!v.totalBytes) continue;
    const pct = 100 * v.usedBytes / v.totalBytes;
    if (pct >= fullPercent) a.push({ id: `volume:${v.name}`, level: pct >= 97 ? 'critical' : 'warning', kind: 'volume', text: `${v.name} is ${Math.floor(pct)}% full (${fmtBytes(v.totalBytes - v.usedBytes)} free).` });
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
  for (const sv of s.services || []) if (!sv.healthy) a.push({ id: `service:${sv.id}:down`, level: 'critical', kind: 'service', text: `${sv.name || sv.id} is down - it doesn't answer at /healthz.` });
  for (const b of s.backups || []) {
    const days = b.staleDays || 8;
    if (!b.found) a.push({ id: `backup:${b.kind}:missing`, level: 'warning', kind: 'backup', text: `The ${b.kind} backup folder isn't readable by the agent.` });
    else if (!b.lastWrite || s.now - Date.parse(b.lastWrite) > days * 86400000) a.push({ id: `backup:${b.kind}:stale`, level: 'warning', kind: 'backup', text: `The ${b.kind} backup hasn't been written for ${b.lastWrite ? Math.floor((s.now - Date.parse(b.lastWrite)) / 86400000) + ' days' : 'a while'} (expected every ${days}).` });
  }
  return a;
}

// open alerts (with the time each was first seen) + the raise / clear events, persisted
export function createAlertLog(dataDir, { now = () => Date.now() } = {}) {
  const file = path.join(dataDir, 'events.json');
  let st = { next: 1, open: {}, events: [] };
  try { const j = JSON.parse(fs.readFileSync(file, 'utf8')); if (j && Array.isArray(j.events)) st = { next: j.next || 1, open: j.open || {}, events: j.events }; } catch { }
  const waiters = new Set();
  const save = () => { try { fs.mkdirSync(dataDir, { recursive: true }); const tmp = file + '.tmp'; fs.writeFileSync(tmp, JSON.stringify(st)); fs.renameSync(tmp, file); } catch { } };
  const prune = () => { const cut = now() - KEEP_MS; st.events = st.events.filter(e => Date.parse(e.at) >= cut); };
  return {
    // compare with what's true now: new ones are raised, gone ones cleared; returns the open alerts (with "since")
    update(list) {
      const t = new Date(now()).toISOString(); let changed = false;
      const ids = new Set(list.map(a => a.id));
      for (const a of list) {
        const o = st.open[a.id];
        if (!o) { st.open[a.id] = { ...a, since: t }; st.events.push({ id: st.next++, at: t, type: 'raised', alert: { ...a, since: t } }); changed = true; }
        else if (o.text !== a.text || o.level !== a.level) { st.open[a.id] = { ...a, since: o.since }; }
      }
      for (const id of Object.keys(st.open)) if (!ids.has(id)) { const o = st.open[id]; delete st.open[id]; st.events.push({ id: st.next++, at: t, type: 'cleared', alert: o }); changed = true; }
      if (changed) { prune(); save(); for (const w of [...waiters]) w(); }
      return this.open();
    },
    open: () => Object.values(st.open).sort((x, y) => x.since < y.since ? -1 : x.since > y.since ? 1 : 0),
    since: id => st.events.filter(e => e.id > id),
    last: () => st.next - 1,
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
}
