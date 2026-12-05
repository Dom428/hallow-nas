// Hallow NAS agent: a small Node server (standard library only - no npm packages) in Docker on the NAS. It tells Hallow NAS for
// Android (and the Hallow NAS PC app) how the NAS is doing - storage, drives, CPU / memory / temperature, every Docker container,
// the Hallow services, the backups - raises alerts the phone long-polls, and, only when its .env says ALLOW_ACTIONS=true, starts /
// stops / restarts containers and updates or rolls back the image of compose-managed ones.
//   - no passwords: a phone pairs once with a one-time 8-digit code and signs every request with its own ECDSA P-256 key
//     (lib/auth.js); the PC app signs with an HMAC of the admin token it holds
//   - Docker through the Engine API on the socket (lib/docker.js); read-only unless ALLOW_ACTIONS=true
//   - the agent itself and the containers in its protected list are never stopped, restarted or updated from here
//   - container logs are masked for secrets before they leave (lib/redact.js); every action is logged (<data>/actions.log)
// 1.1: history for the graphs (CPU, memory, network, each container's CPU / memory - 24 h and 7 days, lib/history.js), storage over
// time with a growth trend, "full around ..." and a warning threshold shared by the PC app and the phones (lib/storage.js), the alerts
// centre (a history of alerts, acknowledge and mute - lib/alerts.js), and container logs since a time for the live tail.
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { WINDOW_MS, canonical, createLimiter, createDevices, createPairing, createReplayCache, parsePublicKey, verifySig, readAdminToken, checkAdmin } from './lib/auth.js';
import { createDocker, parseRef, recreate } from './lib/docker.js';
import { createHost, parsePairs, parseBackups } from './lib/host.js';
import { currentAlerts, createAlertLog } from './lib/alerts.js';
import { createHistory, containerUse } from './lib/history.js';
import { createStorage, folderSize } from './lib/storage.js';
import { redact } from './lib/redact.js';

export const VERSION = '1.1';
export const FEATURES = ['history', 'storage', 'alerts-centre', 'logs-since'];   // 1.1: what this agent can do beyond 1.0
export const APP = 'Hallow NAS agent';
const HERE = path.dirname(fileURLToPath(import.meta.url));
const NAME_RE = /^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$/;
const FROM_TUNNEL = ip => /^(127\.|::1$|172\.(1[6-9]|2\d|3[01])\.)/.test(ip);
const on = v => /^(1|true|on|yes)$/i.test(String(v ?? '').trim());
const list = v => String(v ?? '').split(',').map(s => s.trim()).filter(Boolean);
const HALLOW_SERVICES = { places: { name: 'Hallow Places', repo: 'Dom428/hallow-places', container: 'hallow-places' }, assist: { name: 'Hallow Assist relay', repo: 'Dom428/hallow-assist', container: 'hallow-assist' } };

export function config(env = process.env) {
  const num = (v, d) => { const n = Number(v); return Number.isFinite(n) && n >= 0 && String(v ?? '').trim() !== '' ? n : d; };
  return {
    port: num(env.PORT, 8095),
    host: env.HOST || '0.0.0.0',
    dataDir: env.DATA_DIR || path.join(HERE, 'data'),
    configDir: env.CONFIG_DIR || path.join(HERE, 'config'),
    adminToken: env.ADMIN_TOKEN || '',
    dockerSocket: env.DOCKER_SOCKET || '/var/run/docker.sock',
    allowActions: on(env.ALLOW_ACTIONS),
    protected: list(env.PROTECTED ?? 'cloudflared'),
    selfName: env.AGENT_CONTAINER || 'hallow-nas-agent',
    composeDirs: list(env.COMPOSE_DIRS ?? '/volume1/docker'),
    proc: env.HOST_PROC || '/host/proc',
    sys: env.HOST_SYS || '/host/sys',
    volumes: parsePairs(env.VOLUMES ?? 'volume1=/data'),
    smartDir: env.SMART_DIR ?? '/host/smart',
    backups: parseBackups(env.BACKUPS || '', num(env.BACKUP_DAYS, 8)),
    services: parsePairs(env.SERVICES ?? 'places=http://host.docker.internal:8091,assist=http://host.docker.internal:8090').filter(s => HALLOW_SERVICES[s.name]),
    githubCheck: env.GITHUB_CHECK === undefined ? true : on(env.GITHUB_CHECK),
    githubApi: env.GITHUB_API || 'https://api.github.com',
    updateCheckHours: num(env.UPDATE_CHECK_HOURS, 12),
    pollSeconds: Math.max(10, num(env.POLL_SECONDS, 60)),
    fullPercent: num(env.FULL_PERCENT, 90),
    soonDays: num(env.SOON_DAYS, 30),                       // 1.1: "will be full in N days" alerts
    folders: parsePairs(env.FOLDERS ?? ''),                  // 1.1: shared folders measured for Storage (name=/folders/<x>, mounted read-only)
    folderHours: Math.max(1, num(env.FOLDER_HOURS, 6)),
    trustProxy: String(env.TRUST_PROXY || 'cloudflare').toLowerCase(),
    log: env.LOG !== 'off',
    hostname: env.HOSTNAME || '',
  };
}

export function createAgent(opts = {}) {
  const cfg = { ...config({}), ...opts };
  const now = opts.now || (() => Date.now());
  const say = opts.say || ((...a) => console.log(...a));   // the container log (pairing codes go here on purpose)
  const log = (...a) => { if (cfg.log) say(new Date(now()).toISOString(), ...a); };
  const fetchImpl = opts.fetch || globalThis.fetch;
  fs.mkdirSync(cfg.dataDir, { recursive: true });

  const docker = createDocker({ socketPath: cfg.dockerSocket, allowWrites: cfg.allowActions });
  const host = createHost({ proc: cfg.proc, sys: cfg.sys, volumes: cfg.volumes, smartDir: cfg.smartDir, backups: cfg.backups, now });
  const devices = createDevices(cfg.dataDir, { now });
  const pairing = createPairing({ now });
  const replay = createReplayCache({ now });
  const alerts = createAlertLog(cfg.dataDir, { now });
  const history = createHistory(cfg.dataDir, { now });
  const storage = createStorage(cfg.dataDir, { now });
  const hostSample = host.sampler();
  const lastStats = new Map();           // container id -> its previous Docker stats answer (for CPU between two looks)
  let folderSizes = new Map(), foldersAt = 0, foldersBusy = false;
  const pairFails = createLimiter({ max: 5, windowMs: 10 * 60000, now });     // wrong codes per address
  const authFails = createLimiter({ max: 30, windowMs: 10 * 60000, now });    // unsigned / bad signatures per address
  const perDevice = createLimiter({ max: opts.deviceLimit ?? 600, windowMs: 10 * 60000, now });   // any request per device
  const actionsPer = createLimiter({ max: opts.actionLimit ?? 30, windowMs: 10 * 60000, now });   // actions per device
  const busy = new Set();                // containers with an action running
  const stoppedByAgent = new Set();      // stopped on purpose from here: not "exited unexpectedly"
  const updates = new Map();             // container name -> { updateAvailable, reason, checkedAt }
  const releases = new Map();            // service id -> { latest, at }
  let backupsCache = { at: 0, list: [] };
  const knownVersions = new Map();       // service id -> the last version its /healthz gave

  // ---- small stores in <data>
  const jsonFile = (n, d) => { try { return JSON.parse(fs.readFileSync(path.join(cfg.dataDir, n), 'utf8')); } catch { return d; } };
  const saveJson = (n, v) => { try { const f = path.join(cfg.dataDir, n), t = f + '.tmp'; fs.writeFileSync(t, JSON.stringify(v, null, 1)); fs.renameSync(t, f); } catch { } };
  let userProtected = (jsonFile('protected.json', {}).names || []).filter(n => NAME_RE.test(n));
  // 1.1: the warning threshold (percent full), set from the PC app or a phone; the .env's FULL_PERCENT until then
  const okPercent = v => Number.isInteger(v) && v >= 50 && v <= 99;
  let settings = (() => { const j = jsonFile('settings.json', {}); return { fullPercent: okPercent(j.fullPercent) ? j.fullPercent : cfg.fullPercent }; })();
  const rollbacks = jsonFile('rollback.json', {});   // container -> { image (old image id), ref, at }
  const actionFile = path.join(cfg.dataDir, 'actions.log');
  function logAction(who, action, name, result) {
    const line = { at: new Date(now()).toISOString(), who, action, container: name, result };
    log(`action ${action} ${name} by ${who}: ${result}`);
    try {
      fs.appendFileSync(actionFile, JSON.stringify(line) + '\n');
      const st = fs.statSync(actionFile);
      if (st.size > 512 * 1024) { const keep = fs.readFileSync(actionFile, 'utf8').trim().split('\n').slice(-1000); fs.writeFileSync(actionFile, keep.join('\n') + '\n'); }
    } catch { }
  }
  function recentActions(n = 100) {
    try { return fs.readFileSync(actionFile, 'utf8').trim().split('\n').filter(Boolean).slice(-n).map(l => { try { return JSON.parse(l); } catch { return null; } }).filter(Boolean).reverse(); } catch { return []; }
  }

  const isSelf = c => (cfg.hostname && c.Id && c.Id.startsWith(cfg.hostname)) || nameOf(c) === cfg.selfName;
  const nameOf = c => String((c.Names && c.Names[0]) || c.Name || '').replace(/^\//, '');
  const protectedNames = () => [...new Set([cfg.selfName, ...cfg.protected, ...userProtected])];
  const isHallow = (name, image) => /^hallow/i.test(name || '') || /^hallow/i.test(image || '');

  // ---- what the NAS looks like now
  async function containers() {
    let raw;
    try { raw = await docker.list(); } catch (e) { return { list: [], error: e.message }; }
    const out = [];
    for (const c of raw || []) {
      const name = nameOf(c);
      let ins = null; try { ins = await docker.inspect(c.Id); } catch { }
      const st = ins?.State || {};
      const health = st.Health?.Status || (/\((healthy|unhealthy)\)/.exec(c.Status || '') || [])[1] || (/health: starting/.test(c.Status || '') ? 'starting' : null);
      const u = updates.get(name);
      out.push({
        name, image: c.Image, state: c.State || st.Status || 'unknown', health: health || null,
        startedAt: st.StartedAt && !st.StartedAt.startsWith('0001') ? st.StartedAt : null,
        hallow: isHallow(name, c.Image), updateAvailable: u ? u.updateAvailable : null,
        // more than the contract asks for (the PC app uses them)
        id: String(c.Id || '').slice(0, 12), status: c.Status || '', exitCode: st.ExitCode ?? null, oomKilled: !!st.OOMKilled,
        protected: isSelf(c) || protectedNames().includes(name), self: isSelf(c), canRollback: !!rollbacks[name],
        composeProject: c.Labels?.['com.docker.compose.project'] || null,
      });
    }
    out.sort((a, b) => (b.hallow - a.hallow) || a.name.localeCompare(b.name));
    return { list: out, error: null };
  }
  async function latestRelease(id) {
    const s = HALLOW_SERVICES[id], r = releases.get(id);
    if (!cfg.githubCheck || !fetchImpl) return null;
    if (r && now() - r.at < 6 * 3600000) return r.latest;
    let latest = r ? r.latest : null;
    try {
      const rel = await fetchImpl(`${cfg.githubApi}/repos/${s.repo}/releases/latest`, { headers: { Accept: 'application/vnd.github+json', 'User-Agent': 'HallowNASAgent' }, signal: AbortSignal.timeout(10000) });
      if (rel.ok) {
        const tag = (await rel.json()).tag_name;
        const pj = await fetchImpl(`${cfg.githubApi}/repos/${s.repo}/contents/server/package.json?ref=${encodeURIComponent(tag)}`, { headers: { Accept: 'application/vnd.github.raw', 'User-Agent': 'HallowNASAgent' }, signal: AbortSignal.timeout(10000) });
        let v = null; if (pj.ok) { try { v = JSON.parse(await pj.text()).version; } catch { } }
        latest = short(v || String(tag || '').replace(/^v/i, '')) || null;
      }
    } catch { }
    releases.set(id, { latest, at: now() });
    return latest;
  }
  const short = v => String(v || '').replace(/^(\d+\.\d+)\.0$/, '$1');
  async function services(conts) {
    const out = [];
    for (const s of cfg.services) {
      const def = HALLOW_SERVICES[s.name];
      let healthy = false, version = null;
      try {
        const r = await fetchImpl(s.path.replace(/\/+$/, '') + '/healthz', { signal: AbortSignal.timeout(4000) });
        if (r.ok) { const j = await r.json(); healthy = j.ok === true; version = j.version || null; }
      } catch { }
      const c = conts.find(x => x.name === def.container);
      if (!c && !healthy) continue;   // not on this NAS
      out.push({ id: s.name, name: def.name, version, latest: await latestRelease(s.name), healthy });
    }
    return out;
  }
  // 1.1: volumes (and shared folders) into the storage history; each volume with its growth and "full around"
  function volumesWithTrend() {
    const vols = host.volumes();
    storage.record(vols.filter(v => v.usedBytes !== null).map(v => ({ ...v, kind: 'volume' })));
    const tr = new Map(storage.list(settings.fullPercent).filter(i => i.kind === 'volume').map(i => [i.name, i]));
    return vols.map(v => { const t = tr.get(v.name); return { ...v, fullAt: t?.fullAt ?? null, growthBytesPerDay: t?.growthBytesPerDay ?? null }; });
  }
  async function measureFolders(force = false) {
    if (!cfg.folders.length || foldersBusy || (!force && now() - foldersAt < cfg.folderHours * 3600000)) return;
    foldersBusy = true;
    try {
      const out = new Map();
      for (const f of cfg.folders) {
        const r = await folderSize(f.path);
        let totalBytes = null; try { const s = fs.statfsSync(f.path); totalBytes = s.blocks * s.bsize; } catch { }
        if (r) out.set(f.name, { name: f.name, kind: 'folder', usedBytes: r.usedBytes, totalBytes, partial: r.partial });
      }
      folderSizes = out; foldersAt = now();
      storage.record([...out.values()]);
    } finally { foldersBusy = false; }
  }
  function storageNow() {
    const names = new Set([...cfg.volumes.map(v => 'volume:' + v.name), ...cfg.folders.map(f => 'folder:' + f.name)]);
    return { fullPercent: settings.fullPercent, soonDays: cfg.soonDays, foldersMeasuredAt: foldersAt ? new Date(foldersAt).toISOString() : null, items: storage.list(settings.fullPercent, names) };
  }
  // 1.1: one look for the graphs - the NAS's CPU / memory / network and each running container's CPU / memory
  async function sampleHistory() {
    const h = hostSample();
    const conts = [];
    let raw = []; try { raw = await docker.list(); } catch { }
    const running = (raw || []).filter(c => (c.State || '') === 'running').slice(0, 60);
    const seen = new Set();
    for (const c of running) {
      seen.add(c.Id);
      let st = null; try { st = await docker.stats(c.Id); } catch { continue; }
      const u = containerUse(lastStats.get(c.Id), st); lastStats.set(c.Id, st);
      conts.push({ name: nameOf(c), cpu: u.cpu, memBytes: u.memBytes });
    }
    for (const id of [...lastStats.keys()]) if (!seen.has(id)) lastStats.delete(id);
    history.sample({ ...h, containers: conts });
  }
  async function collect() {
    const { list: conts, error } = await containers();
    if (now() - backupsCache.at > 5 * 60000) backupsCache = { at: now(), list: host.backups() };
    const snap = {
      agent: APP, version: VERSION, features: FEATURES, time: new Date(now()).toISOString(), actions: cfg.allowActions, fullPercent: settings.fullPercent,
      host: host.stats(), volumes: volumesWithTrend(), drives: host.drives(), containers: conts, dockerError: error,
      services: await services(conts), backups: backupsCache.list.map(b => ({ kind: b.kind, lastWrite: b.lastWrite, sizeBytes: b.sizeBytes, files: b.files, found: b.found, staleDays: b.staleDays })),
    };
    // a service that is down keeps its last known version for the "update available" alert (no clear / raise again around an outage)
    for (const sv of snap.services) if (sv.version) knownVersions.set(sv.id, sv.version);
    const forAlerts = { ...snap, services: snap.services.map(sv => ({ ...sv, version: sv.version ?? knownVersions.get(sv.id) ?? null })) };
    snap.alerts = alerts.update(currentAlerts({ ...forAlerts, now: now() }, { fullPercent: settings.fullPercent, soonDays: cfg.soonDays, stoppedByAgent }));
    return snap;
  }

  // ---- image updates: the registry's digest against the image's own (no pull)
  async function checkUpdate(name, ins) {
    const ref = ins.Config?.Image || '';
    const r = parseRef(ref);
    let res;
    if (r.pinned) res = { updateAvailable: false, reason: 'pinned to a digest' };
    else {
      let local = null; try { local = await docker.image(ref); } catch { }
      const have = (local?.RepoDigests || []).map(d => d.split('@')[1]);
      if (!have.length) res = { updateAvailable: null, reason: 'built locally - no registry to compare with' };
      else {
        try {
          const remote = (await docker.distribution(ref))?.Descriptor?.digest;
          res = remote ? { updateAvailable: !have.includes(remote), reason: null } : { updateAvailable: null, reason: 'the registry gave no digest' };
        } catch (e) { res = { updateAvailable: null, reason: 'the registry didn\'t answer: ' + e.message }; }
      }
    }
    updates.set(name, { ...res, checkedAt: new Date(now()).toISOString() });
    return res;
  }
  async function checkAll() {
    let raw = []; try { raw = await docker.list(); } catch { return; }
    for (const c of raw) { try { await checkUpdate(nameOf(c), await docker.inspect(c.Id)); } catch { } }
  }

  // ---- actions (each logged); refused for the agent itself and the protected list, and all of them while read-only
  async function act(action, name, who) {
    if (!NAME_RE.test(name)) return [400, { error: 'bad-name', message: 'That isn\'t a container name.' }];
    let raw; try { raw = await docker.list(); } catch (e) { return [502, { error: 'docker', message: e.message }]; }
    const c = (raw || []).find(x => nameOf(x) === name);
    if (!c) return [404, { error: 'not-found', message: `There's no container called ${name}.` }];
    const ins = await docker.inspect(c.Id);
    if (action === 'check-update') {
      const r = await checkUpdate(name, ins);
      logAction(who, action, name, r.updateAvailable === true ? 'update available' : r.updateAvailable === false ? 'up to date' : r.reason);
      return [200, { ok: true, container: name, ...r }];
    }
    if (isSelf(c)) { logAction(who, action, name, 'refused (the agent itself)'); return [403, { error: 'protected', message: 'The agent never stops, restarts or updates itself.' }]; }
    if (protectedNames().includes(name)) { logAction(who, action, name, 'refused (protected)'); return [403, { error: 'protected', message: `${name} is in the agent's protected list.` }]; }
    if (!cfg.allowActions) { logAction(who, action, name, 'refused (read-only)'); return [403, { error: 'read-only', message: 'Container actions are off: the agent runs read-only. To allow them, set ALLOW_ACTIONS=true in the agent\'s .env, make its Docker socket line writable (drop ":ro") and recreate the agent - see the README.' }]; }
    if (busy.has(name)) return [409, { error: 'busy', message: `Something is already being done to ${name}.` }];
    busy.add(name);
    try {
      if (action === 'start' || action === 'stop' || action === 'restart') {
        await docker[action](c.Id);
        if (action === 'stop') stoppedByAgent.add(name); else stoppedByAgent.delete(name);
        logAction(who, action, name, 'ok');
        return [200, { ok: true, container: name, action }];
      }
      // update / rollback: compose-managed containers in the allowed folders only; the Hallow services update from the PC app
      if (isHallow(name, ins.Config?.Image)) { logAction(who, action, name, 'refused (Hallow service)'); return [403, { error: 'hallow', message: 'Hallow services are updated from the Hallow NAS PC app (its release flow keeps .env and checks the release).' }]; }
      const L = ins.Config?.Labels || {}, wd = L['com.docker.compose.project.working_dir'], files = L['com.docker.compose.project.config_files'];
      const inside = p => !!p && cfg.composeDirs.some(d => p === d || p.startsWith(d.replace(/\/+$/, '') + '/')) && !p.split('/').includes('..');
      if (!wd || !files || !inside(wd) || !String(files).split(',').every(f => inside(f.trim()))) {
        logAction(who, action, name, 'refused (not compose-managed in an allowed folder)');
        return [403, { error: 'not-compose', message: `${name} isn't compose-managed with a compose file in the folders the agent's .env allows (COMPOSE_DIRS).` }];
      }
      const ref = ins.Config?.Image || '', r = parseRef(ref), stamp = new Date(now()).toISOString().replace(/\D/g, '').slice(0, 14);
      if (action === 'update') {
        if (r.pinned) { logAction(who, action, name, 'refused (pinned)'); return [409, { error: 'pinned', message: `${name}'s image is pinned to a digest - change it in its compose file.` }]; }
        const old = ins.Image;
        let oldImg = null; try { oldImg = await docker.image(old); } catch { }
        if (!(oldImg?.RepoDigests || []).length) { logAction(who, action, name, 'refused (built locally)'); return [409, { error: 'local', message: `${name}'s image was built locally - there's nothing to pull.` }]; }
        await docker.pull(r.repo, r.tag);
        const fresh = await docker.image(ref);
        if (fresh.Id === old) { updates.set(name, { updateAvailable: false, reason: null, checkedAt: new Date(now()).toISOString() }); logAction(who, action, name, 'already the newest image'); return [200, { ok: true, container: name, updated: false, message: 'It already runs the newest image.' }]; }
        const keepTag = `hallow-prev-${name}`.toLowerCase().replace(/[^a-z0-9_.-]/g, '-').slice(0, 120);
        await docker.tag(old, r.repo, keepTag);   // the old image stays (and isn't pruned) for Roll back
        try { await recreate(docker, ins, ref, oldImg?.Config, stamp); }
        catch (e) { await docker.tag(old, r.repo, r.tag).catch(() => {}); logAction(who, action, name, 'failed: ' + e.message + ' (the old container is back)'); return [502, { error: 'update-failed', message: `The new ${name} didn't start (${e.message}). The old one is running again.` }]; }
        rollbacks[name] = { image: old, ref, keep: `${r.repo}:${keepTag}`, at: new Date(now()).toISOString() }; saveJson('rollback.json', rollbacks);
        updates.set(name, { updateAvailable: false, reason: null, checkedAt: new Date(now()).toISOString() });
        logAction(who, action, name, 'updated');
        return [200, { ok: true, container: name, updated: true, from: old.slice(7, 19), to: fresh.Id.slice(7, 19) }];
      }
      if (action === 'rollback') {
        const rb = rollbacks[name];
        if (!rb) { logAction(who, action, name, 'nothing to roll back'); return [409, { error: 'no-rollback', message: `There's no earlier image of ${name} kept by the agent.` }]; }
        const rr = parseRef(rb.ref);
        let newImg = null; try { newImg = await docker.image(ins.Image); } catch { }
        await docker.tag(rb.image, rr.repo, rr.tag);   // the old image gets its name back, so compose uses it too
        try { await recreate(docker, ins, rb.ref, newImg?.Config, stamp); }
        catch (e) { await docker.tag(ins.Image, rr.repo, rr.tag).catch(() => {}); logAction(who, action, name, 'failed: ' + e.message); return [502, { error: 'rollback-failed', message: `The earlier ${name} didn't start (${e.message}). The current one is running again.` }]; }
        delete rollbacks[name]; saveJson('rollback.json', rollbacks);
        updates.delete(name);
        logAction(who, action, name, 'rolled back');
        return [200, { ok: true, container: name, rolledBack: true }];
      }
      return [404, { error: 'unknown-action' }];
    } catch (e) {
      logAction(who, action, name, 'failed: ' + e.message);
      return [e.status === 403 ? 403 : 502, { error: 'docker', message: e.message }];
    } finally { busy.delete(name); }
  }

  // ---- requests
  const clientIp = req => {
    const sock = String(req.socket.remoteAddress || '').replace(/^::ffff:/, '');
    if (cfg.trustProxy === 'cloudflare' && FROM_TUNNEL(sock) && req.headers['cf-connecting-ip']) return String(req.headers['cf-connecting-ip']).trim().slice(0, 64);
    return sock;
  };
  const viaTunnel = req => !!(req.headers['cf-connecting-ip'] || req.headers['x-forwarded-for'] || req.headers['cf-ray']);
  const head = (type, extra = {}) => ({ 'Content-Type': type, 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff', ...extra });
  const json = (res, code, obj) => { res.writeHead(code, head('application/json; charset=utf-8')); res.end(JSON.stringify(obj)); };
  const readBody = (req, limit = 64 * 1024) => new Promise((resolve, reject) => {
    const chunks = []; let n = 0;
    req.on('data', c => { n += c.length; if (n > limit) { reject(Object.assign(new Error('too big'), { code: 413 })); req.destroy(); } else chunks.push(c); });
    req.on('end', () => resolve(Buffer.concat(chunks))); req.on('error', reject);
  });

  // who is asking: { admin: true } or { device } - or the answer is sent and null returned
  function auth(req, res, body, u) {
    const ip = clientIp(req);
    if (authFails.blocked(ip)) { json(res, 429, { error: 'rate-limited', message: 'Too many unsigned or wrongly signed requests - wait a few minutes.' }); return null; }
    const t = String(req.headers['x-time'] || ''), tn = Number(t);
    const bad = (code, error, message, extra = {}) => { authFails.hit(ip); json(res, code, { error, message, ...extra }); return null; };
    if (!/^\d{10,16}$/.test(t)) return bad(401, 'unsigned', 'This request isn\'t signed.');
    if (Math.abs(now() - tn) > WINDOW_MS) return bad(401, 'clock', 'The request\'s time is more than 60 seconds off - check the phone\'s clock.', { serverTime: now() });
    const full = canonical(req.method, u.pathname + u.search, t, body), bare = canonical(req.method, u.pathname, t, body);
    if (req.headers['x-admin-sig']) {
      if (viaTunnel(req)) return bad(403, 'admin-home-only', 'The admin key only works on the home network.');
      const token = readAdminToken(cfg.configDir, cfg.adminToken);
      if (!token) return bad(401, 'admin-off', 'The agent has no admin token (config/admin-token).');
      const sig = req.headers['x-admin-sig'];
      const msg = checkAdmin(token, full, sig) ? full : checkAdmin(token, bare, sig) ? bare : null;
      if (!msg) return bad(401, 'bad-signature', 'The admin signature doesn\'t match.');
      if (!replay.check('admin\n' + msg)) return bad(401, 'replay', 'This exact request was already used.');
      return { admin: true, who: 'the PC app' };
    }
    const d = devices.get(String(req.headers['x-device'] || ''));
    if (!d) return bad(401, 'unknown-device', 'This phone isn\'t paired with the agent (or was removed).');
    const key = devices.key(d), sig = req.headers['x-sig'];
    const msg = key && verifySig(key, full, sig) ? full : key && verifySig(key, bare, sig) ? bare : null;
    if (!msg) return bad(401, 'bad-signature', 'The signature doesn\'t match this phone\'s key.');
    if (!replay.check(d.id + '\n' + msg)) return bad(401, 'replay', 'This exact request was already used.');
    if (perDevice.blocked(d.id)) { json(res, 429, { error: 'rate-limited', message: 'Too many requests - wait a few minutes.' }); return null; }
    perDevice.hit(d.id); devices.seen(d);
    return { device: d, who: d.name };
  }

  const server = http.createServer(async (req, res) => {
    try {
      const u = new URL(req.url, 'http://agent');
      if (u.pathname === '/healthz') return json(res, 200, { ok: true, app: APP, version: VERSION });
      if (!u.pathname.startsWith('/api/')) return json(res, 404, { error: 'not-found' });
      let body; try { body = await readBody(req); } catch (e) { return json(res, e.code === 413 ? 413 : 400, { error: 'body' }); }

      // pairing: the one request without a signature (the code is the proof)
      if (u.pathname === '/api/pair') {
        if (req.method !== 'POST') return json(res, 405, { error: 'method' });
        const ip = clientIp(req);
        if (pairFails.blocked(ip)) return json(res, 429, { error: 'rate-limited', message: 'Too many wrong codes - wait 10 minutes.' });
        let b; try { b = JSON.parse(body.toString('utf8') || '{}'); } catch { return json(res, 400, { error: 'json' }); }
        const key = parsePublicKey(b.publicKey ?? b.key ?? b.pubkey);
        if (!key) return json(res, 400, { error: 'key', message: 'The public key must be an ECDSA P-256 key (SPKI base64, PEM, JWK or a raw 65-byte point).' });
        const r = pairing.use(b.code);
        if (r !== 'ok') {
          pairFails.hit(ip);
          if (r === 'cancelled') log('pairing: too many wrong codes - the code was cancelled (get a new one)');
          return json(res, 403, { error: r === 'wrong' ? 'wrong-code' : 'no-code', message: r === 'wrong' ? 'That code isn\'t right.' : 'There\'s no valid pairing code right now - get a new one from the Hallow NAS PC app (or restart the agent and read its log).' });
        }
        const id = devices.add(b.name ?? b.deviceName, key);
        if (!id) return json(res, 409, { error: 'too-many', message: 'Twenty phones are paired already - remove one first.' });
        pairFails.clear(ip);
        log(`pairing: ${devices.get(id).name} is paired`);
        return json(res, 200, { ok: true, deviceId: id, id, name: devices.get(id).name, agent: APP, version: VERSION });
      }

      const who = auth(req, res, body, u);
      if (!who) return;
      const m = /^\/api\/containers\/([^/]+)\/(logs|restart|stop|start|check-update|update|rollback)$/.exec(u.pathname);
      if (u.pathname === '/api/status' && req.method === 'GET') return json(res, 200, await collect());
      if (m && m[2] === 'logs' && req.method === 'GET') {
        const name = decodeURIComponent(m[1]);
        if (!NAME_RE.test(name)) return json(res, 400, { error: 'bad-name' });
        let raw; try { raw = await docker.list(); } catch (e) { return json(res, 502, { error: 'docker', message: e.message }); }
        const c = (raw || []).find(x => nameOf(x) === name);
        if (!c) return json(res, 404, { error: 'not-found', message: `There's no container called ${name}.` });
        const tail = Math.max(1, Math.min(1000, parseInt(u.searchParams.get('tail') || '200', 10) || 200));
        // 1.1: since=<unix seconds[.fraction]> (only newer lines - the live tail) and timestamps=1 (each line starts with its time)
        const since = u.searchParams.get('since'), stamps = on(u.searchParams.get('timestamps'));
        if (since !== null && !/^\d{1,12}(\.\d{1,9})?$/.test(since)) return json(res, 400, { error: 'since', message: 'since is a time in seconds since 1970.' });
        let text; try { const ins = await docker.inspect(c.Id); text = await docker.logs(c.Id, tail, !!ins.Config?.Tty, { since, timestamps: stamps }); } catch (e) { return json(res, 502, { error: 'docker', message: e.message }); }
        res.writeHead(200, head('text/plain; charset=utf-8'));
        return res.end(redact(text));
      }
      if (m && m[2] !== 'logs' && req.method === 'POST') {
        if (!who.admin && actionsPer.blocked(who.device.id)) return json(res, 429, { error: 'rate-limited', message: 'Too many actions - wait a few minutes.' });
        if (!who.admin) actionsPer.hit(who.device.id);
        const [code, out] = await act(m[2], decodeURIComponent(m[1]), who.who);
        if (m[2] !== 'check-update') collect().catch(() => {});   // alerts follow the new state
        return json(res, code, out);
      }
      if (u.pathname === '/api/events' && req.method === 'GET') {
        const since = Math.max(0, parseInt(u.searchParams.get('since') || '0', 10) || 0);
        if (since > alerts.last()) return json(res, 200, { events: alerts.since(0), last: alerts.last(), open: alerts.open(), reset: true });   // the agent's data was reset: start over
        if (!alerts.since(since).length) await alerts.wait(since, cfg.longPollMs ?? 25000);
        return json(res, 200, { events: alerts.since(since), last: alerts.last(), open: alerts.open() });
      }
      // 1.1: history for the graphs
      if (u.pathname === '/api/history' && req.method === 'GET') {
        const range = u.searchParams.get('range') || '24h';
        if (range !== '24h' && range !== '7d') return json(res, 400, { error: 'range', message: 'range is 24h or 7d.' });
        return json(res, 200, history.get(range));
      }
      // 1.1: storage over time, and the warning threshold
      if (u.pathname === '/api/storage' && req.method === 'GET') { volumesWithTrend(); return json(res, 200, storageNow()); }
      if (u.pathname === '/api/settings') {
        if (req.method === 'GET') return json(res, 200, { fullPercent: settings.fullPercent, soonDays: cfg.soonDays });
        if (req.method === 'PUT' || req.method === 'POST') {
          let b; try { b = JSON.parse(body.toString('utf8') || '{}'); } catch { return json(res, 400, { error: 'json' }); }
          if (b.fullPercent !== undefined && !okPercent(b.fullPercent)) return json(res, 400, { error: 'fullPercent', message: 'The warning threshold is a whole percent from 50 to 99.' });
          if (b.fullPercent !== undefined && b.fullPercent !== settings.fullPercent) {
            settings = { ...settings, fullPercent: b.fullPercent }; saveJson('settings.json', settings);
            log(`warning threshold set to ${settings.fullPercent}% by ${who.who}`);
            collect().catch(() => {});   // the alerts follow it
          }
          return json(res, 200, { fullPercent: settings.fullPercent, soonDays: cfg.soonDays });
        }
      }
      // 1.1: the alerts centre - shared by the PC app and every phone
      if (u.pathname === '/api/alerts' && req.method === 'GET') {
        const days = Math.max(1, Math.min(30, parseInt(u.searchParams.get('days') || '7', 10) || 7));
        return json(res, 200, alerts.centre(days));
      }
      const am = /^\/api\/alerts\/(ack|mute|unmute)$/.exec(u.pathname);
      if (am && req.method === 'POST') {
        let b; try { b = JSON.parse(body.toString('utf8') || '{}'); } catch { return json(res, 400, { error: 'json' }); }
        if (am[1] === 'ack') {
          if (b.key == null && !b.id && b.all !== true) return json(res, 400, { error: 'target', message: 'Say which alert: key, id or all.' });
          const n = alerts.ack({ key: b.key ?? null, id: b.id ? String(b.id) : null, all: b.all === true }, who.who);
          return json(res, 200, { ok: true, acked: n });
        }
        if (am[1] === 'mute') {
          const m = alerts.mute(b.target, b.hours ?? null, who.who);
          if (!m) return json(res, 400, { error: 'target', message: 'Mute an alert id or kind:<kind> for 1 to 8784 hours (or without hours until unmuted).' });
          log(`alerts: ${b.target} muted ${b.hours ? 'for ' + b.hours + ' h' : 'until unmuted'} by ${who.who}`);
          return json(res, 200, { ok: true, mutes: m });
        }
        const ok = alerts.unmute(b.target);
        return ok ? json(res, 200, { ok: true, mutes: alerts.mutes() }) : json(res, 404, { error: 'not-muted' });
      }
      if (u.pathname === '/api/protected') {
        if (req.method === 'GET') return json(res, 200, { protected: protectedNames(), fixed: [...new Set([cfg.selfName, ...cfg.protected])], user: userProtected });
        if ((req.method === 'PUT' || req.method === 'POST') && who.admin) {
          let b; try { b = JSON.parse(body.toString('utf8') || '{}'); } catch { return json(res, 400, { error: 'json' }); }
          const names = Array.isArray(b.names) ? b.names.map(String).map(s => s.trim()).filter(s => NAME_RE.test(s)).slice(0, 200) : null;
          if (!names) return json(res, 400, { error: 'names' });
          userProtected = [...new Set(names)]; saveJson('protected.json', { names: userProtected });
          log(`protected list changed by ${who.who}: ${userProtected.join(', ') || '(empty)'}`);
          return json(res, 200, { protected: protectedNames(), fixed: [...new Set([cfg.selfName, ...cfg.protected])], user: userProtected });
        }
        return json(res, 403, { error: 'admin-only' });
      }
      const dm = /^\/api\/devices(?:\/([A-Za-z0-9]{1,64})(\/revoke)?)?$/.exec(u.pathname);
      if (dm) {
        if (!dm[1] && req.method === 'GET') return who.admin ? json(res, 200, { devices: devices.list() }) : json(res, 403, { error: 'admin-only', message: 'Only the PC app lists the paired phones.' });
        if (dm[1] && (req.method === 'DELETE' || req.method === 'POST' && dm[2])) {
          if (!who.admin && who.device.id !== dm[1]) return json(res, 403, { error: 'admin-only', message: 'A phone can only remove itself.' });
          const d = devices.get(dm[1]);
          if (!d || !devices.remove(dm[1])) return json(res, 404, { error: 'not-found' });
          log(`pairing: ${d.name} was removed by ${who.who}`);
          return json(res, 200, { ok: true });
        }
      }
      if (u.pathname === '/api/pair-code' && req.method === 'POST') {
        if (!who.admin) return json(res, 403, { error: 'admin-only' });
        const c = pairing.make();
        say(`Hallow NAS agent: pairing code ${c.code} (valid 10 minutes, until ${c.expiresAt})`);
        return json(res, 200, c);
      }
      if (u.pathname === '/api/actions' && req.method === 'GET') return who.admin ? json(res, 200, { actions: recentActions() }) : json(res, 403, { error: 'admin-only' });
      return json(res, 404, { error: 'not-found' });
    } catch (e) {
      log('request error:', e.message);
      if (!res.headersSent) json(res, 500, { error: 'internal' });
    }
  });

  // ---- the background look (alerts -> events) and the image update checks
  let pollTimer = null, checkTimer = null;
  const poll = () => Promise.all([collect().catch(e => log('poll error:', e.message)), sampleHistory().catch(e => log('history error:', e.message))])
    .then(() => { measureFolders().catch(e => log('folder sizes:', e.message)); });
  function startTimers() {
    pollTimer = setInterval(poll, cfg.pollSeconds * 1000); pollTimer.unref?.();
    if (cfg.updateCheckHours > 0) { checkTimer = setInterval(() => checkAll().catch(() => {}), cfg.updateCheckHours * 3600000); checkTimer.unref?.(); }
  }
  server.on('close', () => { clearInterval(pollTimer); clearInterval(checkTimer); alerts.wake(); devices.flush(); history.flush(); });

  return {
    server, cfg, devices, pairing, alerts, history, storage, collect, poll, checkAll, act, sampleHistory, measureFolders, storageNow,
    newCode() { const c = pairing.make(); say(`Hallow NAS agent: pairing code ${c.code} (valid 10 minutes, until ${c.expiresAt}) - type it in Hallow NAS for Android.`); return c; },
    listen(port = cfg.port, h = cfg.host) { return new Promise(r => server.listen(port, h, () => { if (opts.timers !== false) startTimers(); r(server.address().port); })); },
    close: () => new Promise(r => { alerts.wake(); server.close(() => r()); server.closeAllConnections?.(); }),
  };
}

// node server.js
if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const cfg = config();
  const agent = createAgent(cfg);
  agent.listen().then(p => {
    console.log(`${APP} ${VERSION} on ${cfg.host}:${p} - container actions ${cfg.allowActions ? 'ON (ALLOW_ACTIONS=true)' : 'off (read-only)'}, ${agent.devices.count()} paired phone(s)`);
    agent.newCode();
    agent.poll();
    if (cfg.updateCheckHours > 0) setTimeout(() => agent.checkAll().catch(() => {}), 60000).unref?.();
  });
  const stop = () => agent.close().then(() => process.exit(0));
  process.on('SIGTERM', stop); process.on('SIGINT', stop);
}
