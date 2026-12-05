// A stand-in for the Docker Engine API on a socket (a named pipe on Windows, a unix socket elsewhere) - never a real Docker.
// It keeps made-up containers and images in memory, answers the calls the agent makes, really does start / stop / rename / create /
// remove / tag / pull in that memory, and records every call (method + path) so the tests can check what the agent sent.
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import crypto from 'node:crypto';

let n = 0;
const rid = () => crypto.randomBytes(32).toString('hex');

export async function fakeDocker() {
  const state = { containers: new Map(), images: new Map(), tags: new Map(), registry: new Map(), seen: [], logs: new Map(), failStart: new Set(), failPull: false, use: new Map(), counters: new Map() };
  // 1.1: each log line has a made-up time: 2026-12-01T10:00:00Z + its line number in seconds (for since= and timestamps=1)
  const LOG_BASE = Date.UTC(2026, 11, 1, 10, 0, 0);
  const stamp = i => new Date(LOG_BASE + i * 1000).toISOString().replace('Z', '000000Z');
  const img = ref => { const r = ref.includes(':') || ref.startsWith('sha256') ? ref : ref + ':latest'; const id = state.tags.get(r) || (state.images.has(ref) ? ref : null) || [...state.images.keys()].find(k => k === ref || k.startsWith('sha256:' + ref)); return id ? state.images.get(id) : null; };
  const cont = idOrName => [...state.containers.values()].find(c => c.Id === idOrName || c.Id.startsWith(idOrName) || c.Name === '/' + idOrName);

  // helpers for the tests
  const api = {
    state,
    addImage({ ref, digest = null, config = {} }) {
      const id = 'sha256:' + rid();
      const [repo] = ref.split(':');
      state.images.set(id, { Id: id, RepoTags: [ref], RepoDigests: digest ? [`${repo}@${digest}`] : [], Config: { Env: ['PATH=/usr/bin'], Cmd: ['run'], Labels: { 'image.label': 'x' }, ...config } });
      state.tags.set(ref, id);
      return id;
    },
    addContainer({ name, image, state: st = 'running', health = null, exitCode = 0, oom = false, labels = {}, env = [], tty = false, networks = { bridge: {} } }) {
      const im = img(image);
      const id = rid();
      const c = {
        Id: id, Name: '/' + name, Image: im ? im.Id : 'sha256:' + rid(),
        Config: { Hostname: id.slice(0, 12), Image: image, Env: ['PATH=/usr/bin', ...env], Cmd: ['run'], Labels: { 'image.label': 'x', ...labels }, Tty: tty },
        HostConfig: { RestartPolicy: { Name: 'unless-stopped' }, Binds: ['/volume1/docker/' + name + '/data:/data'] },
        NetworkSettings: { Networks: networks },
        State: { Status: st, Running: st === 'running', ExitCode: exitCode, OOMKilled: oom, StartedAt: '2026-11-20T10:00:00.000Z', ...(health ? { Health: { Status: health } } : {}) },
      };
      state.containers.set(id, c);
      return c;
    },
    setRegistry(ref, digest) { state.registry.set(ref, digest); },
    writes: () => state.seen.filter(s => s.method !== 'GET'),
    // 1.1: a container's made-up use - CPU (percent of the whole NAS) and memory - for its stats answers; a new log line
    setUse(name, { cpu = 0, memBytes = 0 } = {}) { state.use.set(name, { cpu, memBytes }); },
    appendLog(name, line) { state.logs.set(name, (state.logs.get(name) || '') + line + '\n'); },
  };

  const send = (res, code, obj) => { const b = obj === undefined ? '' : typeof obj === 'string' ? obj : JSON.stringify(obj); res.writeHead(code, { 'Content-Type': 'application/json' }); res.end(b); };
  const server = http.createServer((req, res) => {
    const chunks = [];
    req.on('data', c => chunks.push(c));
    req.on('end', () => {
      const u = new URL(req.url, 'http://docker'); const p = u.pathname; const body = chunks.length ? JSON.parse(Buffer.concat(chunks).toString('utf8')) : null;
      state.seen.push({ method: req.method, path: req.url });
      let m;
      if (req.method === 'GET' && p === '/containers/json') {
        return send(res, 200, [...state.containers.values()].map(c => ({ Id: c.Id, Names: [c.Name], Image: c.Config.Image, ImageID: c.Image, State: c.State.Status, Labels: c.Config.Labels,
          Status: c.State.Running ? 'Up 11 days' + (c.State.Health ? ` (${c.State.Health.Status})` : '') : `Exited (${c.State.ExitCode}) 2 hours ago` })));
      }
      if ((m = /^\/containers\/([^/]+)\/stats$/.exec(p)) && req.method === 'GET') {
        const c = cont(decodeURIComponent(m[1])); if (!c) return send(res, 404, { message: 'No such container' });
        const use = state.use.get(c.Name.slice(1)) || { cpu: 1, memBytes: 50 * 1024 * 1024 };
        const k = state.counters.get(c.Id) || { total: 0, system: 0 };
        k.system += 4e9; k.total += 4e9 * use.cpu / 100; state.counters.set(c.Id, k);
        return send(res, 200, { read: '2026-12-01T10:00:00Z', cpu_stats: { cpu_usage: { total_usage: k.total }, system_cpu_usage: k.system, online_cpus: 4 }, precpu_stats: {},
          memory_stats: { usage: use.memBytes + 4096, limit: 8e9, stats: { inactive_file: 4096 } } });
      }
      if ((m = /^\/containers\/([^/]+)\/(json|logs|start|stop|restart|rename)$/.exec(p))) {
        const c = cont(decodeURIComponent(m[1])); if (!c) return send(res, 404, { message: 'No such container' });
        if (m[2] === 'json' && req.method === 'GET') return send(res, 200, c);
        if (m[2] === 'logs') {
          const text = state.logs.get(c.Name.slice(1)) || '';
          const tail = Number(u.searchParams.get('tail')) || 100;
          const since = u.searchParams.get('since'), stamps = u.searchParams.get('timestamps') === '1';
          let all = text.split('\n').filter(Boolean).map((l, i) => ({ l, i }));
          if (since) all = all.filter(x => (LOG_BASE + x.i * 1000) / 1000 > Number(since));
          const lines = all.slice(-tail).map(x => (stamps ? stamp(x.i) + ' ' : '') + x.l + '\n');
          if (c.Config.Tty) { res.writeHead(200); return res.end(lines.join('')); }
          const frames = lines.map((l, i) => { const b = Buffer.from(l); const h = Buffer.alloc(8); h[0] = i % 3 === 2 ? 2 : 1; h.writeUInt32BE(b.length, 4); return Buffer.concat([h, b]); });
          res.writeHead(200, { 'Content-Type': 'application/vnd.docker.multiplexed-stream' }); return res.end(Buffer.concat(frames));
        }
        if (req.method !== 'POST') return send(res, 405, { message: 'method' });
        if (m[2] === 'start') { if (state.failStart.has(c.Name.slice(1)) && c.State.Status === 'created') return send(res, 500, { message: 'made-up start failure' }); c.State = { ...c.State, Status: 'running', Running: true, ExitCode: 0 }; return send(res, 204); }
        if (m[2] === 'stop') { c.State = { ...c.State, Status: 'exited', Running: false, ExitCode: 0 }; return send(res, 204); }
        if (m[2] === 'restart') { c.State = { ...c.State, Status: 'running', Running: true }; return send(res, 204); }
        if (m[2] === 'rename') { const nn = '/' + u.searchParams.get('name'); if (cont(nn.slice(1))) return send(res, 409, { message: 'name in use' }); c.Name = nn; return send(res, 204); }
      }
      if ((m = /^\/containers\/([^/]+)$/.exec(p)) && req.method === 'DELETE') {
        const c = cont(decodeURIComponent(m[1])); if (!c) return send(res, 404, { message: 'No such container' });
        if (c.State.Running && u.searchParams.get('force') !== '1') return send(res, 409, { message: 'running' });
        state.containers.delete(c.Id); return send(res, 204);
      }
      if (p === '/containers/create' && req.method === 'POST') {
        const name = u.searchParams.get('name'); if (cont(name)) return send(res, 409, { message: 'Conflict. The container name is already in use' });
        const im = img(body.Image); if (!im) return send(res, 404, { message: 'No such image' });
        const { HostConfig, NetworkingConfig, ...cfg } = body;
        const id = rid();
        state.containers.set(id, { Id: id, Name: '/' + name, Image: im.Id, Config: { ...im.Config, ...cfg, Labels: { ...(im.Config.Labels || {}), ...(cfg.Labels || {}) }, Env: [...new Set([...(im.Config.Env || []), ...(cfg.Env || [])])] }, HostConfig, NetworkSettings: { Networks: { ...(NetworkingConfig?.EndpointsConfig || {}) } }, State: { Status: 'created', Running: false, ExitCode: 0, StartedAt: '0001-01-01T00:00:00Z' }, created: body });
        return send(res, 201, { Id: id, Warnings: [] });
      }
      if ((m = /^\/networks\/([^/]+)\/connect$/.exec(p)) && req.method === 'POST') { const c = cont(body.Container); if (c) c.NetworkSettings.Networks[decodeURIComponent(m[1])] = body.EndpointConfig || {}; return send(res, 200, ''); }
      if ((m = /^\/images\/(.+)\/json$/.exec(p)) && req.method === 'GET') { const i = img(decodeURIComponent(m[1])); return i ? send(res, 200, i) : send(res, 404, { message: 'No such image' }); }
      if ((m = /^\/images\/(.+)\/tag$/.exec(p)) && req.method === 'POST') {
        const i = img(decodeURIComponent(m[1])); if (!i) return send(res, 404, { message: 'No such image' });
        state.tags.set(u.searchParams.get('repo') + ':' + u.searchParams.get('tag'), i.Id); return send(res, 201, '');
      }
      if ((m = /^\/distribution\/(.+)\/json$/.exec(p)) && req.method === 'GET') {
        const ref = decodeURIComponent(m[1]); const r = ref.includes(':') ? ref : ref + ':latest';
        const d = state.registry.get(r); return d ? send(res, 200, { Descriptor: { mediaType: 'application/vnd.oci.image.index.v1+json', digest: d, size: 1234 } }) : send(res, 401, { message: 'pull access denied' });
      }
      if (p === '/images/create' && req.method === 'POST') {
        const repo = u.searchParams.get('fromImage'), tag = u.searchParams.get('tag'), ref = repo + ':' + tag;
        if (state.failPull) { res.writeHead(200); return res.end('{"status":"Pulling"}\n{"error":"made-up registry failure"}\n'); }
        const d = state.registry.get(ref); if (!d) return send(res, 404, { message: 'not found' });
        const cur = img(ref);
        if (!cur || !cur.RepoDigests.some(x => x.endsWith(d))) {
          const id = 'sha256:' + rid();
          state.images.set(id, { Id: id, RepoTags: [ref], RepoDigests: [`${repo}@${d}`], Config: { Env: ['PATH=/usr/bin', 'NEW_IMAGE=1'], Cmd: ['run', '--new'], Labels: { 'image.label': 'y' } } });
          state.tags.set(ref, id);
        }
        res.writeHead(200); return res.end('{"status":"Pulling from ' + repo + '"}\n{"status":"Digest: ' + d + '"}\n');
      }
      send(res, 404, { message: 'page not found: ' + req.method + ' ' + p });
    });
  });
  const socketPath = process.platform === 'win32' ? `\\\\.\\pipe\\hallow-fake-docker-${process.pid}-${++n}` : path.join(os.tmpdir(), `hallow-fake-docker-${process.pid}-${++n}.sock`);
  await new Promise(r => server.listen(socketPath, r));
  api.socketPath = socketPath;
  api.close = () => new Promise(r => server.close(() => r()));
  return api;
}
