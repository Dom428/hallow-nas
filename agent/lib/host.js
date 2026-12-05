// The NAS itself, from what the container can read: the host's /proc and /sys (mounted read-only at /host/proc and /host/sys),
// the size of each volume (statfs on a folder of that volume), the drives the kernel lists (model, temperature) and their health
// only where a smartctl JSON file was left for the agent (UGOS doesn't let a container run smartctl), and the backup folders
// (newest write time and total size - metadata only, no file is opened).
// 1.1: the network bytes of the NAS's own interfaces (/proc/1/net/dev - the host's network, not the container's) and a CPU / memory
// sampler of its own for the history (so the graphs' CPU is the average between two looks, whoever else asked in between).
import fs from 'node:fs';
import path from 'node:path';
import { parseNetDev } from './history.js';

const read = f => { try { return fs.readFileSync(f, 'utf8'); } catch { return null; } };
const list = d => { try { return fs.readdirSync(d); } catch { return []; } };

export function createHost({ proc = '/host/proc', sys = '/host/sys', volumes = [], smartDir = '', backups = [], now = () => Date.now() } = {}) {
  let lastCpu = null;
  function cpuTimes() {
    const l = (read(path.join(proc, 'stat')) || '').split('\n').find(x => /^cpu\s/.test(x));
    if (!l) return null;
    const n = l.trim().split(/\s+/).slice(1).map(Number);
    const idle = (n[3] || 0) + (n[4] || 0), total = n.slice(0, 8).reduce((a, b) => a + (b || 0), 0);
    return { idle, total };
  }
  function cpuCount() {
    const st = read(path.join(proc, 'stat')) || '';
    const n = st.split('\n').filter(x => /^cpu\d+\s/.test(x)).length;
    if (n) return n;
    return (read(path.join(proc, 'cpuinfo')) || '').split('\n').filter(x => /^processor\s*:/.test(x)).length || null;
  }
  function stats() {
    const first = t => parseFloat(String(t || '').trim().split(/\s+/)[0]);   // NaN when the file isn't there
    const up = first(read(path.join(proc, 'uptime')));
    const load1 = first(read(path.join(proc, 'loadavg')));
    const cpus = cpuCount();
    let cpu = null; const t = cpuTimes();
    if (t && lastCpu && t.total > lastCpu.total) cpu = 100 * (1 - (t.idle - lastCpu.idle) / (t.total - lastCpu.total));
    else if (Number.isFinite(load1) && cpus) cpu = Math.min(100, 100 * load1 / cpus);
    if (t) lastCpu = t;
    const mi = read(path.join(proc, 'meminfo')) || '';
    const kb = k => { const m = new RegExp('^' + k + ':\\s+(\\d+)', 'm').exec(mi); return m ? Number(m[1]) * 1024 : null; };
    const total = kb('MemTotal'), avail = kb('MemAvailable');
    return {
      uptime: Number.isFinite(up) ? Math.round(up) : null,
      cpu: cpu === null ? null : Math.round(Math.max(0, Math.min(100, cpu))),
      mem: total && avail !== null ? Math.round(100 * (total - avail) / total) : null,
      temp: hottest(),
      cpus, load1: Number.isFinite(load1) ? load1 : null, memTotalBytes: total, memUsedBytes: total && avail !== null ? total - avail : null,
    };
  }
  // the hottest sensible sensor (thermal zones and hwmon), in degrees C
  function hottest() {
    const vals = [];
    for (const z of list(path.join(sys, 'class/thermal'))) if (z.startsWith('thermal_zone')) vals.push(Number(read(path.join(sys, 'class/thermal', z, 'temp'))));
    for (const h of list(path.join(sys, 'class/hwmon'))) for (const f of list(path.join(sys, 'class/hwmon', h))) if (/^temp\d+_input$/.test(f)) vals.push(Number(read(path.join(sys, 'class/hwmon', h, f))));
    const c = vals.filter(v => Number.isFinite(v) && v > 0).map(v => v / 1000).filter(v => v > 0 && v < 120);
    return c.length ? Math.round(Math.max(...c) * 10) / 10 : null;
  }
  function vols() {
    return volumes.map(v => {
      try { const s = fs.statfsSync(v.path); return { name: v.name, usedBytes: (s.blocks - s.bfree) * s.bsize, totalBytes: s.blocks * s.bsize }; }
      catch { return { name: v.name, usedBytes: null, totalBytes: null }; }
    });
  }
  function driveTemp(dev) {
    const dirs = [path.join(sys, 'block', dev, 'device', 'hwmon'), path.join(sys, 'block', dev, 'device')];
    for (const d of dirs) for (const h of list(d)) if (/^hwmon\d+$/.test(h)) { const v = Number(read(path.join(d, h, 'temp1_input'))); if (v > 0) return Math.round(v / 1000); }
    return null;
  }
  // health from <smartDir>/<dev>.json (smartctl --json output), else "unknown"
  function smartHealth(dev) {
    if (!smartDir) return 'unknown';
    const j = (() => { try { return JSON.parse(read(path.join(smartDir, dev + '.json')) || ''); } catch { return null; } })();
    if (!j) return 'unknown';
    if (j.smart_status && j.smart_status.passed === false) return 'failing';
    const attr = id => (j.ata_smart_attributes?.table || []).find(a => a.id === id)?.raw?.value || 0;
    const nv = j.nvme_smart_health_information_log || {};
    if (attr(5) > 0 || attr(197) > 0 || attr(198) > 0 || (nv.media_errors || 0) > 0 || (nv.percentage_used || 0) >= 90 || (nv.critical_warning || 0) > 0) return 'warning';
    return j.smart_status ? 'ok' : 'unknown';
  }
  function drives() {
    return list(path.join(sys, 'block')).filter(d => /^(sd[a-z]{1,2}|nvme\d+n\d+|sata\d+)$/.test(d)).sort().map(d => ({
      name: d, model: (read(path.join(sys, 'block', d, 'device', 'model')) || '').trim() || null, temp: driveTemp(d), health: smartHealth(d),
    }));
  }
  // newest write and total size of each backup folder (stat only, at most 200 000 entries)
  function backupInfo() {
    return backups.map(b => {
      let newest = 0, size = 0, files = 0, found = true;
      const walk = (d, depth) => {
        let ents; try { ents = fs.readdirSync(d, { withFileTypes: true }); } catch { if (depth === 0) found = false; return; }
        for (const e of ents) {
          if (files > 200000) return;
          const p = path.join(d, e.name);
          if (e.isDirectory()) { walk(p, depth + 1); continue; }
          if (!e.isFile()) continue;
          try { const s = fs.statSync(p); files++; size += s.size; if (s.mtimeMs > newest) newest = s.mtimeMs; } catch { }
        }
      };
      walk(b.path, 0);
      return { kind: b.kind, lastWrite: newest ? new Date(newest).toISOString() : null, sizeBytes: found ? size : null, files, found, staleDays: b.days };
    });
  }
  // the host's network counters: pid 1's view is the host's network namespace (the container's own /proc/net would be its own)
  function net() {
    for (const f of [path.join(proc, '1', 'net', 'dev'), path.join(proc, 'net', 'dev')]) { const r = parseNetDev(read(f)); if (r) return r; }
    return null;
  }
  // for the history: CPU since its own last call, memory now, network bytes per second since its own last call
  function sampler() {
    let cpu0 = null, net0 = null;
    return () => {
      const t = cpuTimes(), n = net(), at = now();
      let cpu = null, rxBps = null, txBps = null;
      if (t && cpu0 && t.total > cpu0.total) cpu = Math.max(0, Math.min(100, 100 * (1 - (t.idle - cpu0.idle) / (t.total - cpu0.total))));
      if (n && net0 && at > net0.at) { const dt = (at - net0.at) / 1000; if (n.rx >= net0.rx && n.tx >= net0.tx) { rxBps = (n.rx - net0.rx) / dt; txBps = (n.tx - net0.tx) / dt; } }
      if (t) cpu0 = t; if (n) net0 = { ...n, at };
      const mi = read(path.join(proc, 'meminfo')) || '';
      const kb = k => { const m = new RegExp('^' + k + ':\\s+(\\d+)', 'm').exec(mi); return m ? Number(m[1]) : null; };
      const total = kb('MemTotal'), avail = kb('MemAvailable');
      return { cpu, mem: total && avail !== null ? 100 * (total - avail) / total : null, rxBps, txBps };
    };
  }
  return { stats, volumes: vols, drives, backups: backupInfo, net, sampler, now };
}

// "volume1=/data,volume2=/host/volume2" -> [{ name, path }]
export function parsePairs(text) {
  return String(text || '').split(',').map(s => s.trim()).filter(Boolean).map(s => { const i = s.indexOf('='); return i > 0 ? { name: s.slice(0, i).trim(), path: s.slice(i + 1).trim() } : null; }).filter(x => x && x.name && x.path);
}
// "keys=/backups/keys:8,photos=/backups/photos" -> [{ kind, path, days }]
export function parseBackups(text, dflt = 8) {
  return parsePairs(text).map(p => { const m = /^(.*):(\d{1,3})$/.exec(p.path); return { kind: p.name, path: m ? m[1] : p.path, days: m ? Number(m[2]) : dflt }; });
}
