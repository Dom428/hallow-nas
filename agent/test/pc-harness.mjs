// The Hallow NAS PC app's cross test (tests\AgentCrossTests.cs): the REAL agent (this folder's server.js) on 127.0.0.1 with the agent's
// own stand-ins - a made-up NAS's /proc and /sys in a temp folder, the fake Docker Engine on a named pipe / socket with made-up
// containers, a stand-in fetch - and the admin token given as argv[2] (what the PC app would have written to config/admin-token).
// Nothing real is read; no real Docker, no network. Prints {"port":...} once ready, then answers stdin lines with one JSON line each:
// "poll" (the agent looks again), "break" (a container stops unexpectedly, then a poll), "log <text>" (a new log line for media), "quit".
import path from 'node:path';
import readline from 'node:readline';
import { createAgent } from '../server.js';
import { tmp, fakeHost, fakeFetch, write, cleanup } from './helpers.mjs';
import { fakeDocker } from './fake-docker.mjs';

const token = process.argv[2] || '';
const root = tmp('hallow-nas-pc-x-');
const h = fakeHost(root);
write(path.join(h.proc, '1/net/dev'), 'face |\n  eth0: 1000000 1 0 0 0 0 0 0 400000 1 0 0 0 0 0 0\n');
write(path.join(root, 'config', 'admin-token'), token + '\n');
write(path.join(root, 'photos', '2026', 'a.jpg'), 'x'.repeat(4096));
const docker = await fakeDocker();
docker.addImage({ ref: 'hallow-places:local' });
docker.addImage({ ref: 'made-up/media:latest', digest: 'sha256:' + 'b'.repeat(64) });
docker.addImage({ ref: 'cloudflare/cloudflared:latest', digest: 'sha256:' + 'c'.repeat(64) });
docker.addContainer({ name: 'hallow-places', image: 'hallow-places:local', health: 'healthy' });
docker.addContainer({ name: 'media', image: 'made-up/media:latest' });
docker.addContainer({ name: 'cloudflared', image: 'cloudflare/cloudflared:latest' });
docker.setUse('media', { cpu: 12, memBytes: 400 * 1024 * 1024 });
docker.state.logs.set('media', 'started\nlistening on 8096\nAPI_KEY=made-up-key-0001\n');

const agent = createAgent({
  host: '127.0.0.1', dataDir: path.join(root, 'data'), configDir: path.join(root, 'config'), dockerSocket: docker.socketPath, allowActions: true,
  protected: ['cloudflared'], selfName: 'hallow-nas-agent', composeDirs: [root], proc: h.proc, sys: h.sys, smartDir: h.smart,
  volumes: [{ name: 'volume1', path: root }], folders: [{ name: 'Photos', path: path.join(root, 'photos') }], backups: [],
  services: [{ name: 'places', path: 'http://nas.invalid:8091' }],
  fetch: fakeFetch(), githubCheck: false, updateCheckHours: 0, log: false, timers: false, longPollMs: 1500, say: () => {},
});
const port = await agent.listen(0, '127.0.0.1');
await agent.poll(); await agent.measureFolders(true); await agent.poll();
console.log(JSON.stringify({ port }));

const rl = readline.createInterface({ input: process.stdin });
for await (const line of rl) {
  const c = line.trim();
  if (c === 'poll') { await agent.poll(); console.log('{"ok":true}'); }
  else if (c === 'break') {
    docker.addImage({ ref: 'made-up/broken:latest' });
    docker.addContainer({ name: 'broken-app', image: 'made-up/broken:latest', state: 'exited', exitCode: 1 });
    await agent.poll(); console.log('{"ok":true}');
  }
  else if (c.startsWith('log ')) { docker.appendLog('media', c.slice(4)); console.log('{"ok":true}'); }
  else if (c === 'quit') break;
}
await agent.close(); await docker.close(); cleanup();
process.exit(0);
