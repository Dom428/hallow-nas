// 1.1 - history for the graphs: the NAS's CPU, memory and network and each container's CPU and memory, kept by the agent in two small
// ring buffers - 5-minute averages for 24 hours (288) and 1-hour averages for 7 days (168) - in <data>/history.json (written when a
// 5-minute bucket closes, so a restart loses at most 5 minutes). Numbers only: no file, path, address or log line is kept.
//   sample({ cpu, mem, rxBps, txBps, containers: [{ name, cpu, memBytes }] })   one look (every poll, 60 s by default)
//   get('24h' | '7d')   { range, stepSeconds, times: [ms...], host: { cpu, mem, rxBps, txBps }, containers: [{ name, cpu, memBytes }] }
//                       every series has one value per bucket of the whole window (null where nothing was seen), oldest first
import fs from 'node:fs';
import path from 'node:path';

export const RANGES = { '24h': { step: 5 * 60000, count: 288 }, '7d': { step: 3600000, count: 168 } };
const HOST_KEYS = ['cpu', 'mem', 'rxBps', 'txBps'];
const MAX_CONTAINERS = 60;
const NAME_RE = /^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$/;

const fin = v => typeof v === 'number' && Number.isFinite(v);
const round = (v, d = 1) => { const f = 10 ** d; return Math.round(v * f) / f; };

// one bucket: sums and counts per series (so averages stay right when the agent restarts half-way through a bucket)
function add(b, key, v) { if (!fin(v)) return; const s = b.s[key] || (b.s[key] = [0, 0]); s[0] += v; s[1]++; }
function avg(b, key) { const s = b && b.s[key]; return s && s[1] ? s[0] / s[1] : null; }

export function createHistory(dataDir, { now = () => Date.now() } = {}) {
  const file = path.join(dataDir, 'history.json');
  const rings = { '24h': [], '7d': [] };
  try {
    const j = JSON.parse(fs.readFileSync(file, 'utf8'));
    for (const r of Object.keys(RANGES)) if (Array.isArray(j?.[r])) rings[r] = j[r].filter(b => b && fin(b.t) && b.s && typeof b.s === 'object');
  } catch { }
  let dirty = false, lastFine = rings['24h'].at(-1)?.t ?? null;
  const save = () => { try { fs.mkdirSync(dataDir, { recursive: true }); const t = file + '.tmp'; fs.writeFileSync(t, JSON.stringify(rings)); fs.renameSync(t, file); dirty = false; } catch { } };
  function trim(r, t) {
    const { step, count } = RANGES[r]; const cut = Math.floor(t / step) * step - (count - 1) * step;
    const ring = rings[r]; let i = 0; while (i < ring.length && ring[i].t < cut) i++;
    if (i) ring.splice(0, i);
  }
  function bucket(r, t) {
    const start = Math.floor(t / RANGES[r].step) * RANGES[r].step, ring = rings[r];
    let b = ring.at(-1);
    if (!b || b.t !== start) {
      if (b && b.t > start) return null;   // the clock went back: skip rather than reorder
      b = { t: start, s: {} }; ring.push(b); trim(r, t);
    }
    return b;
  }
  return {
    sample(x = {}) {
      const t = now();
      for (const r of Object.keys(RANGES)) {
        const b = bucket(r, t); if (!b) continue;
        for (const k of HOST_KEYS) add(b, k, x[k]);
        for (const c of (x.containers || []).slice(0, MAX_CONTAINERS)) {
          if (!c || !NAME_RE.test(String(c.name || ''))) continue;
          add(b, 'c:' + c.name + ':cpu', c.cpu); add(b, 'c:' + c.name + ':mem', c.memBytes);
        }
      }
      dirty = true;
      const fine = Math.floor(t / RANGES['24h'].step) * RANGES['24h'].step;
      if (lastFine !== null && fine !== lastFine) save();   // a 5-minute bucket closed
      lastFine = fine;
    },
    get(range = '24h') {
      const r = RANGES[range] ? range : '24h', { step, count } = RANGES[r];
      const end = Math.floor(now() / step) * step, start = end - (count - 1) * step;
      const by = new Map(rings[r].map(b => [b.t, b]));
      const times = Array.from({ length: count }, (_, i) => start + i * step);
      const host = {};
      for (const k of HOST_KEYS) host[k] = times.map(t => { const v = avg(by.get(t), k); return v === null ? null : k === 'cpu' || k === 'mem' ? round(v) : Math.round(v); });
      const names = new Set();
      for (const b of rings[r]) if (b.t >= start) for (const k of Object.keys(b.s)) if (k.startsWith('c:')) names.add(k.slice(2, k.lastIndexOf(':')));
      const containers = [...names].sort((a, b) => a.localeCompare(b)).map(name => ({
        name,
        cpu: times.map(t => { const v = avg(by.get(t), 'c:' + name + ':cpu'); return v === null ? null : round(v); }),
        memBytes: times.map(t => { const v = avg(by.get(t), 'c:' + name + ':mem'); return v === null ? null : Math.round(v); }),
      }));
      return { range: r, stepSeconds: step / 1000, times, host, containers };
    },
    flush() { if (dirty) save(); },
  };
}

// network bytes of the NAS's own interfaces from /proc/<pid>/net/dev (not lo, Docker's bridges and veths, or tunnels)
export function parseNetDev(text) {
  let rx = 0, tx = 0, n = 0;
  for (const line of String(text || '').split('\n')) {
    const m = /^\s*([^:\s]+):\s*(.*)$/.exec(line); if (!m) continue;
    const name = m[1];
    if (/^(lo|docker\d*|veth.*|br-.*|virbr.*|tun\d*|tap.*|wg\d*|zt.*|tailscale\d*|dummy\d*|sit\d*|ip6tnl\d*|bond_slave.*)$/.test(name)) continue;
    const f = m[2].trim().split(/\s+/).map(Number);
    if (f.length < 9 || !fin(f[0]) || !fin(f[8])) continue;
    rx += f[0]; tx += f[8]; n++;
  }
  return n ? { rx, tx } : null;
}

// a container's CPU (percent of the whole NAS) and memory (without the page cache) from two Docker stats answers
export function containerUse(prev, cur) {
  const cu = cur?.cpu_stats, ms = cur?.memory_stats || {};
  const st = ms.stats || {};
  const cache = fin(st.inactive_file) ? st.inactive_file : fin(st.total_inactive_file) ? st.total_inactive_file : fin(st.cache) ? st.cache : 0;
  const memBytes = fin(ms.usage) ? Math.max(0, ms.usage - cache) : null;
  let cpu = null;
  const pu = prev?.cpu_stats;
  if (cu && pu && fin(cu.cpu_usage?.total_usage) && fin(pu.cpu_usage?.total_usage) && fin(cu.system_cpu_usage) && fin(pu.system_cpu_usage)) {
    const d = cu.cpu_usage.total_usage - pu.cpu_usage.total_usage, sys = cu.system_cpu_usage - pu.system_cpu_usage;
    if (d >= 0 && sys > 0) cpu = Math.min(100, 100 * d / sys);
  }
  return { cpu, memBytes };
}
