// 1.1 - storage over time: how full each volume (and each shared folder named in FOLDERS) was, one point every 3 hours for 60 days in
// <data>/storage.json, and from the last 30 days a straight-line growth trend: bytes per day, and the day it would be full ("full
// around ...") or reach the warning threshold. Numbers only - no file inside a folder is ever opened (folders are measured with stat).
//   record([{ name, kind: 'volume' | 'folder', usedBytes, totalBytes, partial }])
//   trend(points, usedBytes, totalBytes, fullPercent)   { growthBytesPerDay, fullAt, warnAt } (null when it isn't growing, or too little history)
//   list(fullPercent)   [{ name, kind, usedBytes, totalBytes, percent, growthBytesPerDay, fullAt, warnAt, partial, measuredAt, points: [[ms, used]...] }]
import fs from 'node:fs';
import path from 'node:path';

const STEP = 3 * 3600000, KEEP = 60 * 86400000, TREND = 30 * 86400000, DAY = 86400000;
const MIN_SPAN = 2 * DAY, MIN_POINTS = 4, MIN_GROWTH = 16 * 1024 * 1024, HORIZON = 5 * 365 * DAY;   // under 16 MB a day = "not filling up"
const NAME_RE = /^[a-zA-Z0-9][a-zA-Z0-9 _.-]{0,63}$/;
const fin = v => typeof v === 'number' && Number.isFinite(v);

// least squares over [t, used] points: bytes per ms
export function slope(points) {
  const n = points.length; if (n < 2) return null;
  let sx = 0, sy = 0; for (const [x, y] of points) { sx += x; sy += y; }
  const mx = sx / n, my = sy / n; let num = 0, den = 0;
  for (const [x, y] of points) { num += (x - mx) * (y - my); den += (x - mx) ** 2; }
  return den > 0 ? num / den : null;
}

export function trend(points, usedBytes, totalBytes, fullPercent = 90, now = Date.now()) {
  const recent = (points || []).filter(p => p[0] >= now - TREND && fin(p[1]));
  const none = { growthBytesPerDay: null, fullAt: null, warnAt: null };
  if (recent.length < MIN_POINTS || recent.at(-1)[0] - recent[0][0] < MIN_SPAN || !fin(usedBytes) || !(totalBytes > 0)) return none;
  const s = slope(recent); if (s === null) return none;
  const perDay = Math.round(s * DAY);
  if (perDay < MIN_GROWTH) return { ...none, growthBytesPerDay: perDay };
  const at = target => { if (usedBytes >= target) return new Date(now).toISOString(); const ms = (target - usedBytes) / s; return ms <= HORIZON ? new Date(now + ms).toISOString() : null; };
  return { growthBytesPerDay: perDay, fullAt: at(totalBytes), warnAt: at(totalBytes * fullPercent / 100) };
}

export function createStorage(dataDir, { now = () => Date.now() } = {}) {
  const file = path.join(dataDir, 'storage.json');
  let st = { items: {} };   // "volume:volume1" -> { name, kind, usedBytes, totalBytes, partial, at, points: [[t, used]] }
  try { const j = JSON.parse(fs.readFileSync(file, 'utf8')); if (j && j.items && typeof j.items === 'object') st = { items: j.items }; } catch { }
  const save = () => { try { fs.mkdirSync(dataDir, { recursive: true }); const t = file + '.tmp'; fs.writeFileSync(t, JSON.stringify(st)); fs.renameSync(t, file); } catch { } };
  return {
    record(list) {
      const t = now(); let changed = false;
      for (const x of list || []) {
        if (!x || !NAME_RE.test(String(x.name || '')) || !fin(x.usedBytes)) continue;
        const kind = x.kind === 'folder' ? 'folder' : 'volume', key = kind + ':' + x.name;
        const it = st.items[key] || (st.items[key] = { name: x.name, kind, points: [] });
        Object.assign(it, { usedBytes: x.usedBytes, totalBytes: fin(x.totalBytes) ? x.totalBytes : null, partial: !!x.partial, at: t });
        const last = it.points.at(-1), slot = Math.floor(t / STEP);
        if (last && Math.floor(last[0] / STEP) === slot) last[1] = x.usedBytes;   // the newest number for this 3-hour slot
        else { it.points.push([t, x.usedBytes]); changed = true; }
        it.points = it.points.filter(p => p[0] >= t - KEEP);
      }
      if (changed) save();
    },
    list(fullPercent = 90, names = null) {
      const t = now();
      return Object.values(st.items)
        .filter(it => !names || names.has(it.kind + ':' + it.name))
        .sort((a, b) => (a.kind === b.kind ? 0 : a.kind === 'volume' ? -1 : 1) || a.name.localeCompare(b.name))
        .map(it => ({
          name: it.name, kind: it.kind, usedBytes: it.usedBytes, totalBytes: it.totalBytes,
          percent: it.totalBytes > 0 ? Math.round(1000 * it.usedBytes / it.totalBytes) / 10 : null,
          ...trend(it.points, it.usedBytes, it.totalBytes, fullPercent, t),
          partial: !!it.partial, measuredAt: it.at ? new Date(it.at).toISOString() : null,
          points: it.points.filter(p => p[0] >= t - TREND),
        }));
    },
    flush: save,
  };
}

// the size of a folder: stat only, at most `max` entries and `ms` milliseconds (then partial: true); asynchronous, so the agent keeps
// answering while a big folder is measured
export async function folderSize(dir, { max = 500000, ms = 60000, clock = () => Date.now() } = {}) {
  const start = clock(); let size = 0, n = 0, partial = false;
  try { if (!(await fs.promises.stat(dir)).isDirectory()) return null; } catch { return null; }
  const stack = [dir];
  while (stack.length) {
    const d = stack.pop(); let ents;
    try { ents = await fs.promises.readdir(d, { withFileTypes: true }); } catch { continue; }
    for (const e of ents) {
      if (++n > max || clock() - start > ms) { partial = true; stack.length = 0; break; }
      const p = path.join(d, e.name);
      if (e.isDirectory()) { stack.push(p); continue; }
      if (!e.isFile()) continue;
      try { size += (await fs.promises.stat(p)).size; } catch { }
    }
  }
  return { usedBytes: size, partial };
}
