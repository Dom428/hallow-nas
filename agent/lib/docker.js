// The Docker Engine API over the Docker socket (Node's http with socketPath - no docker CLI, no packages).
// Read-only unless the agent's .env says ALLOW_ACTIONS=true: then, and only then, this client sends anything but GET. (Mounting the
// socket ":ro" alone does NOT stop Docker API calls that change things - this check is what does, so it lives in one place.)
import http from 'node:http';

export class DockerError extends Error { constructor(status, message) { super(message); this.status = status; } }

export function createDocker({ socketPath = '/var/run/docker.sock', allowWrites = false, timeoutMs = 30000 } = {}) {
  function call(method, p, { body, raw = false, timeout = timeoutMs } = {}) {
    if (method !== 'GET' && !allowWrites) return Promise.reject(new DockerError(403, 'read-only'));
    return new Promise((resolve, reject) => {
      const data = body === undefined ? null : Buffer.from(JSON.stringify(body));
      const req = http.request({ socketPath, method, path: p, headers: { Host: 'docker', ...(data ? { 'Content-Type': 'application/json', 'Content-Length': data.length } : {}) } }, res => {
        const chunks = []; let size = 0;
        res.on('data', c => { size += c.length; if (size <= 32 * 1024 * 1024) chunks.push(c); });
        res.on('end', () => {
          const buf = Buffer.concat(chunks);
          if (res.statusCode >= 400) {
            let msg = buf.toString('utf8'); try { msg = JSON.parse(msg).message || msg; } catch { }
            return reject(new DockerError(res.statusCode, String(msg).trim().slice(0, 300) || 'Docker said ' + res.statusCode));
          }
          if (raw) return resolve({ status: res.statusCode, body: buf, headers: res.headers });
          const t = buf.toString('utf8');
          try { resolve(t.length ? JSON.parse(t) : null); } catch { resolve(t); }
        });
        res.on('error', reject);
      });
      req.setTimeout(timeout, () => req.destroy(new DockerError(504, 'Docker did not answer in time')));
      req.on('error', e => reject(e instanceof DockerError ? e : new DockerError(502, 'Docker isn\'t reachable: ' + (e.code || e.message))));
      if (data) req.write(data);
      req.end();
    });
  }
  const enc = encodeURIComponent;
  const refPath = ref => String(ref).replace(/[^A-Za-z0-9._:@/-]/g, ch => encodeURIComponent(ch));   // image references keep : / @
  return {
    allowWrites,
    call,
    list: () => call('GET', '/containers/json?all=1'),
    inspect: id => call('GET', `/containers/${enc(id)}/json`),
    image: ref => call('GET', `/images/${refPath(ref)}/json`),
    // the registry's manifest digest for an image reference (no pull)
    distribution: ref => call('GET', `/distribution/${refPath(ref)}/json`, { timeout: 20000 }),
    // 1.1: since (unix seconds, fractional) and timestamps for the live tail
    async logs(id, tail, tty, { since = null, timestamps = false } = {}) {
      const r = await call('GET', `/containers/${enc(id)}/logs?stdout=1&stderr=1&timestamps=${timestamps ? 1 : 0}&tail=${tail}${since ? '&since=' + since : ''}`, { raw: true });
      return tty ? r.body.toString('utf8') : demux(r.body);
    },
    // 1.1: one stats answer, without waiting for a second sample (the history keeps the previous one itself)
    stats: id => call('GET', `/containers/${enc(id)}/stats?stream=false&one-shot=true`, { timeout: 10000 }),
    start: id => call('POST', `/containers/${enc(id)}/start`),
    stop: id => call('POST', `/containers/${enc(id)}/stop?t=15`, { timeout: 60000 }),
    restart: id => call('POST', `/containers/${enc(id)}/restart?t=15`, { timeout: 60000 }),
    rename: (id, name) => call('POST', `/containers/${enc(id)}/rename?name=${enc(name)}`),
    remove: (id, force = false) => call('DELETE', `/containers/${enc(id)}?force=${force ? 1 : 0}`),
    create: (name, body) => call('POST', `/containers/create?name=${enc(name)}`, { body }),
    connect: (net, body) => call('POST', `/networks/${enc(net)}/connect`, { body }),
    tag: (image, repo, tag) => call('POST', `/images/${refPath(image)}/tag?repo=${enc(repo)}&tag=${enc(tag)}`),
    async pull(repo, tag) {
      const r = await call('POST', `/images/create?fromImage=${enc(repo)}&tag=${enc(tag)}`, { raw: true, timeout: 15 * 60000 });
      // a stream of JSON lines; an {"error": ...} line means the pull failed even with HTTP 200
      for (const line of r.body.toString('utf8').split('\n')) {
        if (!line.trim()) continue;
        let o; try { o = JSON.parse(line); } catch { continue; }
        if (o.error) throw new DockerError(502, String(o.error).slice(0, 300));
      }
    },
  };
}

// docker logs without a TTY: 8-byte frames (stream, 0, 0, 0, size as 4 bytes big-endian) - just the text, stdout and stderr in order
export function demux(buf) {
  const out = []; let i = 0;
  while (i + 8 <= buf.length) {
    const type = buf[i], size = buf.readUInt32BE(i + 4);
    if (type > 2 || buf[i + 1] || buf[i + 2] || buf[i + 3]) return buf.toString('utf8');   // not framed after all
    out.push(buf.subarray(i + 8, Math.min(buf.length, i + 8 + size)));
    i += 8 + size;
  }
  return Buffer.concat(out).toString('utf8');
}

// "nginx", "nginx:1.25", "ghcr.io/me/app:2", "registry:5000/app" -> { repo, tag, pinned }
export function parseRef(ref) {
  const s = String(ref || '');
  if (s.includes('@')) return { repo: s.split('@')[0], tag: null, pinned: true };
  const slash = s.lastIndexOf('/'), colon = s.lastIndexOf(':');
  if (colon > slash) return { repo: s.slice(0, colon), tag: s.slice(colon + 1), pinned: false };
  return { repo: s, tag: 'latest', pinned: false };
}

// what the old image itself set (Env, Cmd, Labels ...) is left out of the copied config, so the new image's own defaults apply -
// only what the container's own settings (compose file) added is kept
export function recreateBody(c, imageRef, oldImageConfig) {
  const ic = oldImageConfig || {};
  const cfg = { ...c.Config, Image: imageRef };
  if (cfg.Hostname && c.Id && c.Id.startsWith(cfg.Hostname)) delete cfg.Hostname;   // Docker's default hostname (the old id)
  if (Array.isArray(cfg.Env) && Array.isArray(ic.Env)) cfg.Env = cfg.Env.filter(e => !ic.Env.includes(e));
  if (cfg.Labels && ic.Labels) { const l = {}; for (const [k, v] of Object.entries(cfg.Labels)) if (ic.Labels[k] !== v) l[k] = v; cfg.Labels = l; }
  for (const k of ['Cmd', 'Entrypoint', 'WorkingDir', 'User', 'Healthcheck', 'ExposedPorts', 'Volumes', 'StopSignal']) {
    if (cfg[k] !== undefined && ic[k] !== undefined && JSON.stringify(cfg[k]) === JSON.stringify(ic[k])) delete cfg[k];
  }
  const nets = Object.entries(c.NetworkSettings?.Networks || {});
  const ep = n => { const e = n || {}; return { Aliases: (e.Aliases || []).filter(a => !c.Id || !c.Id.startsWith(a)), IPAMConfig: e.IPAMConfig || null, Links: e.Links || null, DriverOpts: e.DriverOpts || null }; };
  const first = nets[0];
  return {
    body: { ...cfg, HostConfig: c.HostConfig, NetworkingConfig: first ? { EndpointsConfig: { [first[0]]: ep(first[1]) } } : undefined },
    more: nets.slice(1).map(([name, e]) => ({ name, EndpointConfig: ep(e) })),
  };
}

// recreate a container with the same settings and another image: stop, rename the old one aside, create + start the new one;
// if that fails, the new one is removed and the old one comes back as it was
export async function recreate(docker, c, imageRef, oldImageConfig, stamp) {
  const name = c.Name.replace(/^\//, ''), wasRunning = !!c.State?.Running;
  const aside = `${name}-hallow-old-${stamp}`;
  const { body, more } = recreateBody(c, imageRef, oldImageConfig);
  if (wasRunning) await docker.stop(c.Id);
  await docker.rename(c.Id, aside);
  let made = null;
  try {
    made = (await docker.create(name, body)).Id;
    for (const n of more) await docker.connect(n.name, { Container: made, EndpointConfig: n.EndpointConfig });
    if (wasRunning) await docker.start(made);
  } catch (e) {
    if (made) await docker.remove(made, true).catch(() => {});
    await docker.rename(c.Id, name).catch(() => {});
    if (wasRunning) await docker.start(c.Id).catch(() => {});
    throw e;
  }
  await docker.remove(c.Id, false).catch(() => {});   // the old container (its volumes stay)
  return made;
}
