// The agent over real HTTP on 127.0.0.1, with the stand-in Docker socket, a made-up /proc and /sys, a stand-in fetch for the
// Hallow services' health pages and GitHub, and a test clock. Pairing, signed requests (replays, clock, tampering, revoked phones),
// the status shape the phone app reads, logs (masked), the alerts long-poll, actions (refused while read-only, the agent itself
// and the protected list always), image check / update / rollback, the admin API, rate limits.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { createAgent, VERSION } from '../server.js';
import { currentAlerts, createAlertLog } from '../lib/alerts.js';
import { fakeDocker } from './fake-docker.mjs';
import { fakeHost, phone, adminHeaders, fakeFetch, tmp, write, cleanup } from './helpers.mjs';

const TOKEN = 'made-up-admin-token-0123456789abcdef0123456789';
let now = Date.UTC(2026, 11, 1, 10, 0);
let fd, ro, rw, roBase, rwBase, fetchState, said = [];

const COMPOSE = (dir, project) => ({ 'com.docker.compose.project': project, 'com.docker.compose.project.working_dir': dir, 'com.docker.compose.project.config_files': dir + '/docker-compose.yml', 'com.docker.compose.service': project });
async function call(base, method, p, { headers = {}, body } = {}) {
  const r = await fetch(base + p, { method, headers: { ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}), ...headers }, body });
  const text = await r.text(); let json = null; try { json = JSON.parse(text); } catch { }
  return { status: r.status, json, text };
}
const signed = (base, dev, method, p, body = '') => (now += 10, call)(base, method, p, { headers: dev.headers(method, p, now, body), body: body || undefined });
const admin = (base, method, p, body = '') => (now += 10, call)(base, method, p, { headers: adminHeaders(TOKEN, method, p, now, body), body: body || undefined });

function makeAgent(name, extra = {}) {
  const data = tmp(`hna-${name}-`), conf = tmp(`hna-${name}-cfg-`), h = fakeHost(tmp(`hna-${name}-host-`), { badDrive: true });
  write(path.join(conf, 'admin-token'), TOKEN + '\n');
  return createAgent({
    dataDir: data, configDir: conf, dockerSocket: fd.socketPath, proc: h.proc, sys: h.sys, smartDir: h.smart,
    volumes: [{ name: 'volume1', path: data }], backups: [{ kind: 'keys', path: bk, days: 8 }],
    services: [{ name: 'places', path: 'http://nas.test:8091' }, { name: 'assist', path: 'http://nas.test:8090' }],
    githubApi: 'https://github.test', fetch: fakeFetch(fetchState), now: () => now, say: (...a) => said.push(a.join(' ')), log: true,
    timers: false, longPollMs: 400, hostname: '', ...extra,
  });
}
let bk;

test.before(async () => {
  fd = await fakeDocker();
  fetchState = {};
  bk = tmp('hna-backup-'); write(path.join(bk, 'k.bin'), 'x'); const old = new Date(now - 20 * 86400000); fs.utimesSync(path.join(bk, 'k.bin'), old, old);
  fd.addImage({ ref: 'hallow-nas-agent:local' }); fd.addImage({ ref: 'hallow-places:local' }); fd.addImage({ ref: 'hallow-assist-relay:local' });
  fd.addImage({ ref: 'cloudflare/cloudflared:latest', digest: 'sha256:cf1' }); fd.setRegistry('cloudflare/cloudflared:latest', 'sha256:cf1');
  fd.addImage({ ref: 'example/media:10.9', digest: 'sha256:old' }); fd.setRegistry('example/media:10.9', 'sha256:new');
  fd.addImage({ ref: 'example/dns:2026.11', digest: 'sha256:dns' }); fd.setRegistry('example/dns:2026.11', 'sha256:dns');
  fd.addImage({ ref: 'example/job:1', digest: 'sha256:job' }); fd.addImage({ ref: 'example/other:1', digest: 'sha256:oth' }); fd.setRegistry('example/other:1', 'sha256:oth2');
  fd.addContainer({ name: 'hallow-nas-agent', image: 'hallow-nas-agent:local', health: 'healthy', labels: COMPOSE('/volume1/docker/hallow-nas-agent', 'hallow-nas-agent') });
  fd.addContainer({ name: 'hallow-places', image: 'hallow-places:local', health: 'healthy', labels: COMPOSE('/volume1/docker/hallow-places', 'hallow-places') });
  fd.addContainer({ name: 'hallow-assist', image: 'hallow-assist-relay:local', labels: COMPOSE('/volume1/docker/hallow-assist', 'hallow-assist') });
  fd.addContainer({ name: 'cloudflared', image: 'cloudflare/cloudflared:latest', labels: COMPOSE('/volume1/docker/cloudflared', 'cloudflared') });
  fd.addContainer({ name: 'media', image: 'example/media:10.9', env: ['TZ=Made/Up'], labels: COMPOSE('/volume1/docker/media', 'media') });
  fd.addContainer({ name: 'dns', image: 'example/dns:2026.11', health: 'unhealthy', labels: COMPOSE('/volume1/docker/dns', 'dns') });
  fd.addContainer({ name: 'crashed', image: 'example/job:1', state: 'exited', exitCode: 1 });
  fd.addContainer({ name: 'stopped', image: 'example/job:1', state: 'exited', exitCode: 0 });
  fd.addContainer({ name: 'elsewhere', image: 'example/other:1', labels: COMPOSE('/volume1/other/elsewhere', 'elsewhere') });
  fd.state.logs.set('media', 'starting media server\nDB_PASSWORD=made-up-secret-1\nAuthorization: Bearer madeuptokenvalue123\nready on port 8096\n');
  ro = makeAgent('ro'); rw = makeAgent('rw', { allowActions: true });
  roBase = `http://127.0.0.1:${await ro.listen(0, '127.0.0.1')}`;
  rwBase = `http://127.0.0.1:${await rw.listen(0, '127.0.0.1')}`;
});
test.after(async () => { await ro.close(); await rw.close(); await fd.close(); cleanup(); });

const p1 = phone('Made-up Pixel'), p2 = phone('Made-up Tablet', { encoding: 'ieee-p1363' }), p3 = phone('Made-up Spare');

async function pair(base, agent, p) {
  const c = agent.newCode();
  const r = await call(base, 'POST', '/api/pair', { body: JSON.stringify({ code: c.code, name: p.name, publicKey: p.publicKey }) });
  assert.equal(r.status, 200, r.text);
  p.id = r.json.deviceId; return r;
}

test('health is public and small; everything else under /api needs a signature', async () => {
  const h = await call(roBase, 'GET', '/healthz');
  assert.deepEqual(h.json, { ok: true, app: 'Hallow NAS agent', version: VERSION });
  assert.equal((await call(roBase, 'GET', '/api/status')).status, 401);
  assert.equal((await call(roBase, 'GET', '/api/status')).json.error, 'unsigned');
  assert.equal((await call(roBase, 'GET', '/nothing')).status, 404);
});

test('pairing: the code from the log, one use; wrong codes are limited per address; then signed requests work', async () => {
  const c = ro.newCode();
  assert.ok(said.some(l => l.includes(`pairing code ${c.code}`)), 'the code is in the container log');
  assert.equal((await call(roBase, 'POST', '/api/pair', { body: JSON.stringify({ code: c.code, name: 'x', publicKey: 'not a key' }) })).status, 400, 'a bad key is refused (and doesn\'t use up the code)');
  for (let i = 0; i < 5; i++) {
    const r = await call(roBase, 'POST', '/api/pair', { body: JSON.stringify({ code: '0000000' + i, name: 'guess', publicKey: p3.publicKey }), headers: { 'CF-Connecting-IP': '203.0.113.9' } });
    assert.equal(r.status, 403); assert.equal(r.json.error, 'wrong-code');
  }
  assert.equal((await call(roBase, 'POST', '/api/pair', { body: JSON.stringify({ code: c.code, name: 'guess', publicKey: p3.publicKey }), headers: { 'CF-Connecting-IP': '203.0.113.9' } })).status, 429, 'the 6th try from that visitor waits, even with the right code');
  const r = await call(roBase, 'POST', '/api/pair', { body: JSON.stringify({ code: c.code, name: p1.name, publicKey: p1.publicKey }) });
  assert.equal(r.status, 200); assert.match(r.json.deviceId, /^d[0-9a-f]{24}$/); assert.equal(r.json.id, r.json.deviceId); assert.equal(r.json.name, 'Made-up Pixel');
  p1.id = r.json.deviceId;
  assert.equal((await call(roBase, 'POST', '/api/pair', { body: JSON.stringify({ code: c.code, name: 'again', publicKey: p3.publicKey }) })).json.error, 'no-code', 'the code works once');
  const c2 = ro.newCode(); now += 10 * 60000 + 1000;
  assert.equal((await call(roBase, 'POST', '/api/pair', { body: JSON.stringify({ code: c2.code, name: 'late', publicKey: p3.publicKey }) })).json.error, 'no-code', 'after 10 minutes it\'s gone');
  await pair(roBase, ro, p2);
  assert.equal((await signed(roBase, p1, 'GET', '/api/status')).status, 200);
  assert.equal((await signed(roBase, p2, 'GET', '/api/status')).status, 200, 'r|s signatures too');
});

test('signatures: replays, a clock more than 60 s off, another path / body / key, unknown phones are refused', async () => {
  const h = p1.headers('GET', '/api/status', now);
  assert.equal((await call(roBase, 'GET', '/api/status', { headers: h })).status, 200);
  const again = await call(roBase, 'GET', '/api/status', { headers: h });
  assert.equal(again.status, 401); assert.equal(again.json.error, 'replay');
  const late = await call(roBase, 'GET', '/api/status', { headers: p1.headers('GET', '/api/status', now - 61000) });
  assert.equal(late.json.error, 'clock'); assert.equal(late.json.serverTime, now);
  assert.equal((await call(roBase, 'GET', '/api/status', { headers: p1.headers('GET', '/api/statuz', now) })).json.error, 'bad-signature');
  assert.equal((await call(roBase, 'GET', '/api/status', { headers: { ...p1.headers('GET', '/api/status', now), 'X-Sig': p2.sign('GET', '/api/status', now) } })).json.error, 'bad-signature');
  assert.equal((await call(roBase, 'GET', '/api/status', { headers: { ...p1.headers('GET', '/api/status', now + 1), 'X-Device': 'dnope' } })).json.error, 'unknown-device');
  const body = '{}';
  const hb = p1.headers('POST', '/api/containers/media/check-update', now + 2, body);
  assert.equal((await call(roBase, 'POST', '/api/containers/media/check-update', { headers: hb, body: '{"x":1}' })).json.error, 'bad-signature', 'another body');
  // the query is part of the signed path (path-only signatures are accepted too)
  assert.equal((await signed(roBase, p1, 'GET', '/api/containers/media/logs?tail=2')).status, 200);
  const pathOnly = { ...p1.headers('GET', '/api/containers/media/logs', now + 3) };
  assert.equal((await call(roBase, 'GET', '/api/containers/media/logs?tail=1', { headers: pathOnly })).status, 200);
});

test('status: everything the phone app reads, in the contract\'s shape', async () => {
  const s = (await signed(roBase, p1, 'GET', '/api/status')).json;
  assert.equal(s.agent, 'Hallow NAS agent'); assert.equal(s.version, VERSION); assert.equal(s.actions, false);
  assert.deepEqual(Object.keys(s.host).slice(0, 4), ['uptime', 'cpu', 'mem', 'temp']);
  assert.equal(s.host.uptime, 1123200); assert.equal(s.host.mem, 25); assert.equal(s.host.temp, 51.5);
  assert.equal(s.volumes[0].name, 'volume1'); assert.ok(s.volumes[0].totalBytes > 0 && typeof s.volumes[0].usedBytes === 'number');
  assert.deepEqual(s.drives.map(d => [d.name, d.health]), [['nvme0n1', 'unknown'], ['sda', 'ok'], ['sdb', 'warning']]);
  for (const d of s.drives) assert.deepEqual(Object.keys(d), ['name', 'model', 'temp', 'health']);
  const names = s.containers.map(c => c.name);
  assert.deepEqual(names.slice(0, 3), ['hallow-assist', 'hallow-nas-agent', 'hallow-places'], 'the Hallow ones first');
  for (const c of s.containers) for (const k of ['name', 'image', 'state', 'health', 'startedAt', 'hallow', 'updateAvailable']) assert.ok(k in c, k);
  const media = s.containers.find(c => c.name === 'media');
  assert.equal(media.state, 'running'); assert.equal(media.startedAt, '2026-11-20T10:00:00.000Z'); assert.equal(media.hallow, false); assert.equal(media.updateAvailable, null, 'not checked yet');
  assert.equal(s.containers.find(c => c.name === 'dns').health, 'unhealthy');
  assert.ok(s.containers.find(c => c.name === 'hallow-nas-agent').protected && s.containers.find(c => c.name === 'cloudflared').protected);
  assert.deepEqual(s.services, [{ id: 'places', name: 'Hallow Places', version: '1.2', latest: '1.3', healthy: true }, { id: 'assist', name: 'Hallow Assist relay', version: '1.3', latest: '1.3', healthy: true }]);
  assert.equal(s.backups[0].kind, 'keys'); assert.equal(s.backups[0].sizeBytes, 1); assert.ok(s.backups[0].lastWrite);
  const ids = s.alerts.map(a => a.id);
  assert.ok(ids.includes('drive:sdb:warning') && ids.includes('container:dns:unhealthy') && ids.includes('container:crashed:exited') && ids.includes('backup:keys:stale'), ids.join(', '));
  assert.ok(!ids.includes('container:stopped:exited'), 'stopped with exit code 0 isn\'t unexpected');
  for (const a of s.alerts) assert.deepEqual(Object.keys(a), ['id', 'level', 'kind', 'text', 'since', 'key', 'ack', 'muted'], '1.1 adds key, ack and muted');
});

test('logs: the last lines, with secrets masked; unknown containers and bad names', async () => {
  const r = await signed(roBase, p1, 'GET', '/api/containers/media/logs?tail=3');
  assert.equal(r.status, 200);
  assert.ok(!r.text.includes('made-up-secret-1') && !r.text.includes('madeuptokenvalue123') && r.text.includes('[hidden]') && r.text.includes('ready on port 8096') && !r.text.includes('starting media'), r.text);
  assert.equal((await signed(roBase, p1, 'GET', '/api/containers/nope/logs')).status, 404);
  assert.equal((await signed(roBase, p1, 'GET', '/api/containers/..%2Fetc/logs')).status, 400);
});

test('events: what was raised since an id; a long-poll answers when something new happens, or empty after a while', async () => {
  const all = (await signed(roBase, p1, 'GET', '/api/events?since=0')).json;
  assert.ok(all.events.length >= 4 && all.events.every(e => e.type === 'raised') && all.last === all.events.at(-1).id);
  const t0 = Date.now();
  const empty = (await signed(roBase, p1, 'GET', `/api/events?since=${all.last}`)).json;
  assert.equal(empty.events.length, 0); assert.ok(Date.now() - t0 >= 300, 'it waited');
  const waiting = signed(roBase, p1, 'GET', `/api/events?since=${all.last}`);
  await new Promise(r => setTimeout(r, 50));
  fetchState.placesDown = true; await ro.poll();
  const got = (await waiting).json;
  assert.deepEqual(got.events.map(e => [e.type, e.alert.id]), [['raised', 'service:places:down']]);
  assert.equal(got.events[0].alert.level, 'critical');
  fetchState.placesDown = false; await ro.poll();
  const cleared = (await signed(roBase, p1, 'GET', `/api/events?since=${got.last}`)).json;
  assert.deepEqual(cleared.events.map(e => [e.type, e.alert.id]), [['cleared', 'service:places:down']]);
  assert.ok(!cleared.open.some(a => a.id === 'service:places:down'));
  const ahead = (await signed(roBase, p1, 'GET', '/api/events?since=999999')).json;
  assert.equal(ahead.reset, true); assert.equal(ahead.events.length, cleared.last, 'an id from before a reset: everything kept, at once');
});

test('read-only (the default): every action is refused with a clear message and Docker sees no change; check-update only reads', async () => {
  const before = fd.writes().length;
  for (const a of ['restart', 'stop', 'start', 'update', 'rollback']) {
    const r = await signed(roBase, p1, 'POST', `/api/containers/media/${a}`);
    assert.equal(r.status, 403); assert.equal(r.json.error, 'read-only'); assert.match(r.json.message, /ALLOW_ACTIONS=true/);
  }
  assert.equal((await signed(roBase, p1, 'POST', '/api/containers/hallow-nas-agent/restart')).json.error, 'protected', 'the agent itself');
  assert.equal((await signed(roBase, p1, 'POST', '/api/containers/cloudflared/stop')).json.error, 'protected', 'the protected list');
  const cu = await signed(roBase, p1, 'POST', '/api/containers/media/check-update');
  assert.equal(cu.status, 200); assert.equal(cu.json.updateAvailable, true);
  assert.equal((await signed(roBase, p1, 'POST', '/api/containers/dns/check-update')).json.updateAvailable, false);
  const local = (await signed(roBase, p1, 'POST', '/api/containers/hallow-places/check-update')).json;
  assert.equal(local.updateAvailable, null); assert.match(local.reason, /built locally/);
  assert.equal(fd.writes().length, before, 'nothing but GETs reached Docker');
  const s = (await signed(roBase, p1, 'GET', '/api/status')).json;
  assert.equal(s.containers.find(c => c.name === 'media').updateAvailable, true);
  assert.ok(s.alerts.some(a => a.id === 'update:media' && a.level === 'info' && a.kind === 'update'));
  const log = (await admin(roBase, 'GET', '/api/actions')).json.actions;
  assert.ok(log.some(l => l.action === 'restart' && l.container === 'media' && l.who === 'Made-up Pixel' && /read-only/.test(l.result)), 'each action is logged');
  assert.ok(said.some(l => /action restart media by Made-up Pixel: refused \(read-only\)/.test(l)));
});

test('with ALLOW_ACTIONS: start / stop / restart; a stop from here is not "unexpected"; the protected list from the PC app', async () => {
  await pair(rwBase, rw, p3);
  let r = await signed(rwBase, p3, 'POST', '/api/containers/media/stop');
  assert.equal(r.status, 200); assert.equal([...fd.state.containers.values()].find(c => c.Name === '/media').State.Status, 'exited');
  let s = (await signed(rwBase, p3, 'GET', '/api/status')).json;
  assert.ok(!s.alerts.some(a => a.id === 'container:media:exited'));
  assert.equal((await signed(rwBase, p3, 'POST', '/api/containers/media/start')).status, 200);
  assert.equal((await signed(rwBase, p3, 'POST', '/api/containers/media/restart')).status, 200);
  assert.ok([...fd.state.containers.values()].find(c => c.Name === '/media').State.Running);
  assert.equal((await signed(rwBase, p3, 'POST', '/api/containers/hallow-nas-agent/stop')).json.error, 'protected');
  assert.equal((await signed(rwBase, p3, 'POST', '/api/containers/nope/restart')).status, 404);
  const put = await admin(rwBase, 'PUT', '/api/protected', JSON.stringify({ names: ['dns', 'bad name!'] }));
  assert.deepEqual(put.json.user, ['dns']); assert.ok(put.json.protected.includes('hallow-nas-agent') && put.json.protected.includes('cloudflared'));
  assert.equal((await signed(rwBase, p3, 'POST', '/api/containers/dns/restart')).json.error, 'protected');
  assert.equal((await signed(rwBase, p3, 'PUT', '/api/protected', JSON.stringify({ names: [] }))).status, 403, 'a phone can\'t change the list');
  assert.deepEqual((await signed(rwBase, p3, 'GET', '/api/protected')).json.user, ['dns']);
});

test('image update: only compose-managed containers in COMPOSE_DIRS, never a Hallow service; pull, recreate with the same settings, Roll back', async () => {
  assert.equal((await signed(rwBase, p3, 'POST', '/api/containers/crashed/update')).json.error, 'not-compose');
  assert.equal((await signed(rwBase, p3, 'POST', '/api/containers/elsewhere/update')).json.error, 'not-compose', 'compose file outside COMPOSE_DIRS');
  assert.equal((await signed(rwBase, p3, 'POST', '/api/containers/hallow-places/update')).json.error, 'hallow');
  assert.equal((await signed(rwBase, p3, 'POST', '/api/containers/media/rollback')).json.error, 'no-rollback');
  const old = [...fd.state.containers.values()].find(c => c.Name === '/media'); const oldImage = old.Image;
  fd.state.failPull = true;
  const failed = await signed(rwBase, p3, 'POST', '/api/containers/media/update');
  assert.equal(failed.status, 502); assert.equal([...fd.state.containers.values()].find(c => c.Name === '/media').Id, old.Id, 'a failed pull changes nothing');
  fd.state.failPull = false;
  const r = await signed(rwBase, p3, 'POST', '/api/containers/media/update');
  assert.equal(r.status, 200, r.text); assert.equal(r.json.updated, true);
  const now1 = [...fd.state.containers.values()].find(c => c.Name === '/media');
  assert.notEqual(now1.Id, old.Id); assert.notEqual(now1.Image, oldImage); assert.ok(now1.State.Running);
  assert.ok(now1.Config.Env.includes('TZ=Made/Up') && now1.Config.Env.includes('NEW_IMAGE=1'), 'its own setting kept, the new image\'s defaults apply');
  assert.deepEqual(now1.Config.Cmd, ['run', '--new']); assert.equal(now1.Config.Labels['com.docker.compose.project'], 'media');
  assert.equal(fd.state.tags.get('example/media:hallow-prev-media'), oldImage, 'the old image is kept (tagged) for Roll back');
  assert.equal([...fd.state.containers.values()].filter(c => c.Name.startsWith('/media')).length, 1, 'no leftovers');
  const st = (await signed(rwBase, p3, 'GET', '/api/status')).json.containers.find(c => c.name === 'media');
  assert.equal(st.canRollback, true); assert.equal(st.updateAvailable, false);
  const again = await signed(rwBase, p3, 'POST', '/api/containers/media/update');
  assert.equal(again.json.updated, false, 'already the newest');
  const rb = await signed(rwBase, p3, 'POST', '/api/containers/media/rollback');
  assert.equal(rb.status, 200, rb.text);
  const back = [...fd.state.containers.values()].find(c => c.Name === '/media');
  assert.equal(back.Image, oldImage); assert.equal(fd.state.tags.get('example/media:10.9'), oldImage, 'the old image has its name back (so compose uses it too)');
  assert.ok(back.Config.Env.includes('TZ=Made/Up') && !back.Config.Env.includes('NEW_IMAGE=1'));
  assert.equal((await signed(rwBase, p3, 'POST', '/api/containers/media/rollback')).json.error, 'no-rollback', 'once');
  const log = (await admin(rwBase, 'GET', '/api/actions')).json.actions.map(a => a.action + ':' + a.result);
  assert.ok(log.includes('update:updated') && log.includes('rollback:rolled back') && log.some(l => l.startsWith('update:failed')));
});

test('admin (the PC app): pairing codes, the paired phones, removing one; only on the home network, only with the right token', async () => {
  const c = await admin(roBase, 'POST', '/api/pair-code');
  assert.equal(c.status, 200); assert.match(c.json.code, /^\d{8}$/); assert.equal(c.json.ttlSeconds, 600);
  assert.ok(said.some(l => l.includes(c.json.code)), 'also in the log');
  const list = (await admin(roBase, 'GET', '/api/devices')).json.devices;
  assert.deepEqual(list.map(d => d.name).sort(), ['Made-up Pixel', 'Made-up Tablet']);
  assert.ok(list.every(d => !('publicKey' in d)) && list[0].lastSeen);
  assert.equal((await signed(roBase, p1, 'GET', '/api/devices')).status, 403, 'a phone can\'t list them');
  assert.equal((await signed(roBase, p1, 'POST', '/api/pair-code')).status, 403);
  assert.equal((await call(roBase, 'GET', '/api/devices', { headers: { ...adminHeaders(TOKEN, 'GET', '/api/devices', now + 5), 'CF-Connecting-IP': '203.0.113.5' } })).json.error, 'admin-home-only');
  assert.equal((await call(roBase, 'GET', '/api/devices', { headers: adminHeaders('wrong-token-0123456789abcdef0123456789', 'GET', '/api/devices', now + 6) })).json.error, 'bad-signature');
  const h = adminHeaders(TOKEN, 'GET', '/api/devices', now + 7);
  assert.equal((await call(roBase, 'GET', '/api/devices', { headers: h })).status, 200);
  assert.equal((await call(roBase, 'GET', '/api/devices', { headers: h })).json.error, 'replay', 'admin requests can\'t be replayed either');
  assert.equal((await admin(roBase, 'DELETE', `/api/devices/${p2.id}`)).status, 200);
  assert.equal((await signed(roBase, p2, 'GET', '/api/status')).json.error, 'unknown-device', 'a removed phone is refused at once');
  assert.equal((await signed(roBase, p1, 'DELETE', `/api/devices/${p3.id}`)).status, 403, 'a phone can\'t remove another');
  const p4 = phone('Made-up Old'); await pair(roBase, ro, p4);
  assert.equal((await signed(roBase, p4, 'POST', `/api/devices/${p4.id}/revoke`)).status, 200, 'a phone can remove itself');
  fs.rmSync(path.join(ro.cfg.configDir, 'admin-token'));
  assert.equal((await admin(roBase, 'GET', '/api/devices')).json.error, 'admin-off', 'no admin token file = no admin');
  write(path.join(ro.cfg.configDir, 'admin-token'), TOKEN);
  assert.equal((await admin(roBase, 'GET', '/api/devices')).status, 200, 'the token file is read again (the PC app can replace it)');
});

test('rate limits: per phone, per phone for actions, and wrongly signed requests per address', async () => {
  const a = makeAgent('lim', { deviceLimit: 5, actionLimit: 2 });
  const base = `http://127.0.0.1:${await a.listen(0, '127.0.0.1')}`;
  const p = phone('Made-up Limits'); await pair(base, a, p);
  const codes = [];
  for (let i = 0; i < 6; i++) { now += 1; codes.push((await signed(base, p, 'GET', '/healthz'.replace('/healthz', '/api/protected'))).status); }
  assert.deepEqual(codes, [200, 200, 200, 200, 200, 429]);
  const b = makeAgent('lim2', { actionLimit: 2 });
  const base2 = `http://127.0.0.1:${await b.listen(0, '127.0.0.1')}`;
  const q = phone('Made-up Actions'); await pair(base2, b, q);
  const acts = [];
  for (let i = 0; i < 3; i++) { now += 1; acts.push((await signed(base2, q, 'POST', '/api/containers/dns/check-update')).status); }
  assert.deepEqual(acts, [200, 200, 429]);
  const bad = [];
  for (let i = 0; i < 31; i++) bad.push((await call(base2, 'GET', '/api/status', { headers: { 'X-Device': 'dx', 'X-Time': String(now), 'X-Sig': 'AAAA' } })).status);
  assert.equal(bad[29], 401); assert.equal(bad[30], 429);
  await a.close(); await b.close();
});

test('alert rules: volumes over 90%, drives, containers, Hallow services, backups, image updates; raised once, cleared when resolved', () => {
  const t = Date.UTC(2026, 11, 1);
  const snap = {
    now: t,
    volumes: [{ name: 'volume1', usedBytes: 93, totalBytes: 100 }, { name: 'volume2', usedBytes: 98, totalBytes: 100 }, { name: 'volume3', usedBytes: 50, totalBytes: 100 }],
    drives: [{ name: 'sda', model: 'Made Up', health: 'failing' }, { name: 'sdb', health: 'warning' }, { name: 'sdc', health: 'unknown' }],
    containers: [{ name: 'a', state: 'exited', exitCode: 1 }, { name: 'b', state: 'exited', exitCode: 0 }, { name: 'c', state: 'exited', exitCode: 137, oomKilled: true }, { name: 'hallow-x', state: 'exited', exitCode: 0, hallow: true },
      { name: 'd', state: 'running', health: 'unhealthy' }, { name: 'e', state: 'restarting' }, { name: 'f', state: 'exited', exitCode: 2 }, { name: 'g', state: 'running', image: 'example/g:1', updateAvailable: true }],
    services: [{ id: 'places', name: 'Hallow Places', healthy: false }, { id: 'assist', healthy: true }],
    backups: [{ kind: 'keys', found: true, lastWrite: new Date(t - 9 * 86400000).toISOString(), staleDays: 8 }, { kind: 'photos', found: true, lastWrite: new Date(t - 86400000).toISOString(), staleDays: 8 }, { kind: 'vault', found: false }],
  };
  const a = currentAlerts(snap, { stoppedByAgent: new Set(['f']) });
  const by = Object.fromEntries(a.map(x => [x.id, x]));
  assert.equal(by['volume:volume1'].level, 'warning'); assert.equal(by['volume:volume2'].level, 'critical'); assert.ok(!by['volume:volume3']);
  assert.equal(by['drive:sda:failing'].level, 'critical'); assert.ok(by['drive:sdb:warning'] && !Object.keys(by).some(k => k.startsWith('drive:sdc')));
  assert.ok(by['container:a:exited'] && !by['container:b:exited'] && by['container:c:exited'].text.includes('out of memory') && by['container:hallow-x:exited'].level === 'critical');
  assert.ok(by['container:d:unhealthy'] && by['container:e:restarting'] && !by['container:f:exited'], 'stopped from here is not unexpected');
  assert.equal(by['service:places:down'].level, 'critical'); assert.ok(!by['service:assist:down']);
  assert.ok(by['backup:keys:stale'] && !by['backup:photos:stale'] && by['backup:vault:missing']);
  assert.equal(by['update:g'].level, 'info');
  let clock = t; const dir = tmp('hna-alerts-'); const log = createAlertLog(dir, { now: () => clock });
  log.update(a);
  const first = log.last(); assert.equal(first, a.length);
  log.update(a); assert.equal(log.last(), first, 'the same alerts again: no new events');
  clock += 60000; const open = log.update(a.filter(x => x.id !== 'volume:volume1'));
  assert.equal(log.since(first)[0].type, 'cleared'); assert.ok(!open.some(x => x.id === 'volume:volume1'));
  assert.ok(open.every(x => x.since === new Date(t).toISOString()), 'since = when it was first seen');
  const again = createAlertLog(dir, { now: () => clock });
  assert.equal(again.last(), first + 1, 'kept across restarts'); assert.equal(again.open().length, a.length - 1);
  clock += 8 * 86400000; again.update([]);
  assert.ok(again.since(0).every(e => Date.parse(e.at) >= clock - 7 * 86400000), 'events are kept 7 days');
});
