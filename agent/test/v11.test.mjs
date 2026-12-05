// Agent 1.1: the history ring buffers (24 h / 7 days), the network counters and a container's CPU / memory from Docker's stats, storage
// over time with its growth trend and "full around", the warning threshold, the alerts centre (history, acknowledge, mute) and the
// live tail's logs since a time - unit tests, then the real server over HTTP on 127.0.0.1 with the stand-in Docker and a test clock.
// Made-up data only; nothing real is read.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { createAgent, VERSION, FEATURES } from '../server.js';
import { createHistory, parseNetDev, containerUse, RANGES } from '../lib/history.js';
import { createStorage, trend, slope, folderSize } from '../lib/storage.js';
import { createAlertLog, currentAlerts, newer } from '../lib/alerts.js';
import { fakeDocker } from './fake-docker.mjs';
import { fakeHost, phone, adminHeaders, fakeFetch, tmp, write, cleanup } from './helpers.mjs';

const H = 3600000, D = 86400000;
test.after(() => cleanup());

test('history: 5-minute averages for 24 h and hourly ones for 7 days, aligned, nulls where nothing was seen, kept across a restart', () => {
  let t = Date.UTC(2026, 11, 1, 10, 0, 30);
  const dir = tmp('hna-hist-');
  const h = createHistory(dir, { now: () => t });
  h.sample({ cpu: 10, mem: 40, rxBps: 1000, txBps: 500, containers: [{ name: 'media', cpu: 2, memBytes: 100 }, { name: 'bad name!', cpu: 1 }] });
  t += 60000; h.sample({ cpu: 30, mem: 42, rxBps: 3000, txBps: null, containers: [{ name: 'media', cpu: 4, memBytes: 300 }] });
  t += 5 * 60000; h.sample({ cpu: 50, mem: 44, containers: [{ name: 'dns', cpu: 1, memBytes: 10 }] });   // the next bucket: the first one is saved
  const d = h.get('24h');
  assert.equal(d.range, '24h'); assert.equal(d.stepSeconds, 300); assert.equal(d.times.length, 288);
  assert.equal(d.times.at(-1), Math.floor(t / 300000) * 300000);
  assert.equal(d.host.cpu.at(-2), 20, 'the average of two looks'); assert.equal(d.host.mem.at(-2), 41); assert.equal(d.host.rxBps.at(-2), 2000); assert.equal(d.host.txBps.at(-2), 500);
  assert.equal(d.host.cpu.at(-1), 50); assert.equal(d.host.cpu[0], null, 'nothing seen there');
  assert.deepEqual(d.containers.map(c => c.name), ['dns', 'media'], 'sorted; a bad name is never kept');
  const media = d.containers.find(c => c.name === 'media');
  assert.equal(media.cpu.at(-2), 3); assert.equal(media.memBytes.at(-2), 200); assert.equal(media.cpu.at(-1), null);
  const w = h.get('7d');
  assert.equal(w.stepSeconds, 3600); assert.equal(w.times.length, 168); assert.equal(w.host.cpu.at(-1), 30, 'all three in one hour');
  assert.equal(h.get('nonsense').range, '24h');
  // a restart: what was saved comes back
  h.flush();
  const again = createHistory(dir, { now: () => t });
  assert.equal(again.get('24h').host.cpu.at(-2), 20);
  // a day later the 24-hour window has moved on; the 7-day one still has it
  t += 25 * H;
  again.sample({ cpu: 5 });
  assert.equal(again.get('24h').host.cpu.filter(v => v !== null).length, 1);
  assert.equal(again.get('7d').host.cpu.filter(v => v !== null).length, 2);
  // the files stay small: never more buckets than the window
  for (let i = 0; i < 400; i++) { t += 5 * 60000; again.sample({ cpu: i % 100 }); }
  again.flush();
  const saved = JSON.parse(fs.readFileSync(path.join(dir, 'history.json'), 'utf8'));
  assert.ok(saved['24h'].length <= RANGES['24h'].count && saved['7d'].length <= RANGES['7d'].count);
});

test('network counters from /proc/1/net/dev (only the NAS\'s own interfaces) and a container\'s use from two stats answers', () => {
  const dev = 'Inter-|   Receive                                                |  Transmit\n face |bytes    packets errs drop fifo frame compressed multicast|bytes    packets errs drop fifo colls carrier compressed\n' +
    '    lo: 9999 1 0 0 0 0 0 0 9999 1 0 0 0 0 0 0\n  eth0: 1000 10 0 0 0 0 0 0 2000 20 0 0 0 0 0 0\n  eth1: 500 1 0 0 0 0 0 0 100 1 0 0 0 0 0 0\n' +
    'docker0: 7777 1 0 0 0 0 0 0 7777 1 0 0 0 0 0 0\nveth12ab: 5 1 0 0 0 0 0 0 5 1 0 0 0 0 0 0\nbr-3f1c: 5 1 0 0 0 0 0 0 5 1 0 0 0 0 0 0\n';
  assert.deepEqual(parseNetDev(dev), { rx: 1500, tx: 2100 });
  assert.equal(parseNetDev('nothing here'), null);
  const a = { cpu_stats: { cpu_usage: { total_usage: 1e9 }, system_cpu_usage: 100e9 }, memory_stats: { usage: 5000, stats: { inactive_file: 1000 } } };
  const b = { cpu_stats: { cpu_usage: { total_usage: 3e9 }, system_cpu_usage: 140e9 }, memory_stats: { usage: 6000, stats: { total_inactive_file: 500 } } };
  assert.deepEqual(containerUse(null, a), { cpu: null, memBytes: 4000 }, 'the first look has no CPU yet');
  assert.deepEqual(containerUse(a, b), { cpu: 5, memBytes: 5500 }, '2 s of 40 s = 5% of the whole NAS');
  assert.deepEqual(containerUse(a, {}), { cpu: null, memBytes: null });
});

test('storage trend: bytes per day from 30 days of points; full around / warning at; not growing; too little history', () => {
  const now = Date.UTC(2026, 11, 1);
  const T = 1e12;   // 1 TB volume
  const pts = []; for (let i = 0; i <= 20; i++) pts.push([now - (20 - i) * D, 500e9 + i * 5e9]);   // 5 GB a day, 600 GB used now
  assert.ok(Math.abs(slope(pts) * D - 5e9) < 1);
  const t = trend(pts, 600e9, T, 90, now);
  assert.equal(t.growthBytesPerDay, 5e9);
  assert.equal(t.fullAt, new Date(now + 80 * D).toISOString(), '400 GB free at 5 GB a day');
  assert.equal(t.warnAt, new Date(now + 60 * D).toISOString(), '90% = 900 GB');
  assert.deepEqual(trend(pts.map(([x]) => [x, 600e9]), 600e9, T, 90, now), { growthBytesPerDay: 0, fullAt: null, warnAt: null }, 'flat: not filling up');
  assert.equal(trend(pts.slice(-2), 600e9, T, 90, now).fullAt, null, 'two points: too little');
  assert.equal(trend(pts.map(([x, y]) => [now - (now - x) / 20, y]), 600e9, T, 90, now).fullAt, null, 'a day of points: too short');
  assert.equal(trend(pts, 950e9, T, 90, now).warnAt, new Date(now).toISOString(), 'already over the threshold: now');
  const slow = pts.map(([x], i) => [x, 1e9 + i * 1e6]);   // 1 MB a day
  assert.equal(trend(slow, 1.02e9, T, 90, now).fullAt, null);
  const decades = pts.map(([x], i) => [x, 1e9 + i * 20e6]);   // 20 MB a day on 1 TB: more than 5 years
  assert.equal(trend(decades, 1.4e9, T, 90, now).fullAt, null);
});

test('storage history: one point per 3 hours, 60 days kept, volumes before folders, a restart keeps it', () => {
  let t = Date.UTC(2026, 10, 1);
  const dir = tmp('hna-stor-');
  const s = createStorage(dir, { now: () => t });
  for (let i = 0; i < 24 * 4; i++) { s.record([{ name: 'volume1', usedBytes: 100e9 + i * 1e9, totalBytes: 1e12 }, { name: 'Photos', kind: 'folder', usedBytes: 50e9 + i * 1e9, totalBytes: 1e12, partial: true }, { name: '../x', usedBytes: 1 }]); t += H; }
  const l = s.list(90);
  assert.deepEqual(l.map(i => [i.kind, i.name]), [['volume', 'volume1'], ['folder', 'Photos']]);
  assert.equal(l[0].points.length, 32, '4 days at one point per 3 hours');
  assert.equal(l[0].growthBytesPerDay, 24e9); assert.ok(l[0].fullAt && l[0].warnAt);
  assert.equal(l[0].percent, 19.5); assert.equal(l[1].partial, true);
  assert.equal(createStorage(dir, { now: () => t }).list(90)[0].points.length, 32);
  t += 70 * D; s.record([{ name: 'volume1', usedBytes: 1, totalBytes: 1e12 }]);
  assert.equal(s.list(90)[0].points.length, 1, 'older than 60 days: gone');
});

test('folder sizes: stat only, a cap makes it partial', async () => {
  const d = tmp('hna-folder-');
  write(path.join(d, 'a.bin'), 'x'.repeat(1000)); write(path.join(d, 'sub/b.bin'), 'y'.repeat(24)); write(path.join(d, 'sub/deeper/c.bin'), 'z');
  assert.deepEqual(await folderSize(d), { usedBytes: 1025, partial: false });
  assert.equal((await folderSize(d, { max: 2 })).partial, true);
  assert.equal(await folderSize(path.join(d, 'nope')), null);
});

test('alerts centre: occurrences in a history, cleared times, acknowledge one / an id / all, mute an id or a kind for a while', () => {
  let t = Date.UTC(2026, 11, 1, 10);
  const dir = tmp('hna-centre-');
  const log = createAlertLog(dir, { now: () => t });
  const A = { id: 'container:media:exited', level: 'warning', kind: 'container', text: 'media stopped unexpectedly (exit code 1).' };
  const B = { id: 'volume:volume1', level: 'warning', kind: 'volume', text: 'volume1 is 91% full.' };
  log.update([A, B]);
  let c = log.centre();
  assert.equal(c.open.length, 2); assert.ok(c.open.every(o => o.key > 0 && o.ack === null && o.muted === false));
  assert.equal(log.ack({ id: A.id }, 'Made-up Pixel'), 1);
  assert.equal(log.ack({ id: A.id }, 'again'), 0, 'already acknowledged');
  assert.deepEqual(log.open().find(o => o.id === A.id).ack, { at: new Date(t).toISOString(), by: 'Made-up Pixel' });
  t += H; log.update([B]);   // A cleared
  t += H; log.update([A, B]);   // ... and raised again: a new occurrence, not acknowledged
  c = log.centre();
  const occ = c.history.filter(h => h.id === A.id);
  assert.equal(occ.length, 2); assert.equal(occ[0].open, true); assert.equal(occ[0].ack, null); assert.ok(occ[1].cleared && occ[1].ack, 'the older one: cleared and acknowledged');
  assert.equal(log.ack({ all: true }, 'the PC app'), 2);
  // mutes
  assert.equal(log.mute('kind:nonsense', 1), null); assert.equal(log.mute('bad target!', 1), null); assert.equal(log.mute(A.id, 0), null); assert.equal(log.mute(A.id, 99999), null);
  assert.ok(log.mute('kind:volume', 24, 'Made-up Pixel'));
  assert.ok(log.mute(A.id, null, 'the PC app'));
  assert.ok(log.open().every(o => o.muted));
  const C = { id: 'volume:volume2', level: 'warning', kind: 'volume', text: 'volume2 is 95% full.' };
  log.update([A, B, C]);
  assert.equal(log.since(0).at(-1).alert.muted, true, 'raised while its kind is muted: the event says so');
  t += 25 * H;
  assert.deepEqual(log.mutes().map(m => m.target), [A.id], 'the 24-hour mute ended by itself');
  assert.equal(log.open().find(o => o.id === C.id).muted, false);
  assert.equal(log.unmute(A.id), true); assert.equal(log.unmute(A.id), false);
  // 30 days later the cleared ones are gone from the history; open ones stay
  log.update([B]); t += 31 * D; log.update([B]);
  assert.deepEqual(log.centre(30).history.map(h => h.id), [B.id]);
  // saved
  assert.equal(createAlertLog(dir, { now: () => t }).centre().history.length, 1);
});

test('alerts centre: 1.0 data (open alerts without a key) becomes occurrences', () => {
  const dir = tmp('hna-old-');
  write(path.join(dir, 'events.json'), JSON.stringify({ next: 5, open: { 'volume:volume1': { id: 'volume:volume1', level: 'warning', kind: 'volume', text: 'x', since: '2026-12-01T09:00:00.000Z' } }, events: [] }));
  const log = createAlertLog(dir, { now: () => Date.UTC(2026, 11, 1, 10) });
  assert.equal(log.open()[0].key, 5); assert.equal(log.centre().history.length, 1); assert.equal(log.ack({ key: 5 }), 1);
});

test('new alert rules: full soon at the growth rate, a Hallow service update; versions compared as numbers', () => {
  const now = Date.UTC(2026, 11, 1);
  const a = currentAlerts({ now, volumes: [{ name: 'volume1', usedBytes: 500, totalBytes: 1000, fullAt: new Date(now + 12 * D).toISOString() }, { name: 'volume2', usedBytes: 10, totalBytes: 1000, fullAt: new Date(now + 90 * D).toISOString() }],
    services: [{ id: 'places', name: 'Hallow Places', version: '1.2', latest: '1.10', healthy: true }, { id: 'assist', name: 'Hallow Assist relay', version: '1.3', latest: '1.3', healthy: true }] }, { fullPercent: 90, soonDays: 30 });
  assert.deepEqual(a.map(x => [x.id, x.level, x.kind]), [['storage:volume1:soon', 'warning', 'storage'], ['update:service:places', 'info', 'update']]);
  assert.match(a[0].text, /in about 12 days/);
  assert.equal(newer('1.10', '1.9'), true); assert.equal(newer('v1.3', '1.3.0'), false);
  assert.equal(currentAlerts({ now, volumes: [{ name: 'volume1', usedBytes: 950, totalBytes: 1000, fullAt: new Date(now + D).toISOString() }] })[0].id, 'volume:volume1', 'over the threshold: that alert, not both');
});

// ---------------------------------------------------------------- over HTTP
const TOKEN = 'made-up-admin-token-v11-0123456789abcdef0123456789';
let now = Date.UTC(2026, 11, 1, 12, 0);
async function call(base, method, p, { headers = {}, body } = {}) {
  const r = await fetch(base + p, { method, headers: { ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}), ...headers }, body });
  const text = await r.text(); let json = null; try { json = JSON.parse(text); } catch { }
  return { status: r.status, json, text };
}
const signed = (base, dev, method, p, body = '') => (now += 10, call)(base, method, p, { headers: dev.headers(method, p, now, body), body: body || undefined });
const admin = (base, method, p, body = '') => (now += 10, call)(base, method, p, { headers: adminHeaders(TOKEN, method, p, now, body), body: body || undefined });

test('over HTTP: status features, history, storage, the threshold, the alerts centre and logs since a time', async () => {
  const fd = await fakeDocker();
  fd.addImage({ ref: 'example/media:1', digest: 'sha256:m1' }); fd.addImage({ ref: 'example/dns:1', digest: 'sha256:d1' }); fd.addImage({ ref: 'hallow-nas-agent:local' });
  fd.addContainer({ name: 'hallow-nas-agent', image: 'hallow-nas-agent:local' });
  fd.addContainer({ name: 'media', image: 'example/media:1' }); fd.addContainer({ name: 'dns', image: 'example/dns:1' });
  fd.addContainer({ name: 'crashed', image: 'example/dns:1', state: 'exited', exitCode: 2 });
  fd.setUse('media', { cpu: 12, memBytes: 400 * 1024 * 1024 }); fd.setUse('dns', { cpu: 0.5, memBytes: 30 * 1024 * 1024 });
  fd.state.logs.set('media', 'line one\nline two\nDB_PASSWORD=made-up-secret-2\n');
  const data = tmp('hna-v11-'), conf = tmp('hna-v11-cfg-'), hroot = tmp('hna-v11-host-'), h = fakeHost(hroot);
  write(path.join(conf, 'admin-token'), TOKEN + '\n');
  write(path.join(h.proc, '1/net/dev'), 'face |\n  eth0: 1000000 1 0 0 0 0 0 0 400000 1 0 0 0 0 0 0\n    lo: 5 1 0 0 0 0 0 0 5 1 0 0 0 0 0 0\n');
  const photos = tmp('hna-v11-photos-'); write(path.join(photos, '2026/a.jpg'), 'x'.repeat(2048));
  const said = [];
  const agent = createAgent({
    dataDir: data, configDir: conf, dockerSocket: fd.socketPath, proc: h.proc, sys: h.sys, smartDir: h.smart,
    volumes: [{ name: 'volume1', path: data }], folders: [{ name: 'Photos', path: photos }], backups: [], services: [],
    fetch: fakeFetch(), githubCheck: false, now: () => now, say: (...a) => said.push(a.join(' ')), log: true, timers: false, longPollMs: 300, fullPercent: 90,
  });
  const base = `http://127.0.0.1:${await agent.listen(0, '127.0.0.1')}`;
  try {
    const p = phone('Made-up Pixel');
    const c = agent.newCode();
    p.id = (await call(base, 'POST', '/api/pair', { body: JSON.stringify({ code: c.code, name: p.name, publicKey: p.publicKey }) })).json.deviceId;

    // status: 1.1 says what it can do; volumes carry the trend; the threshold
    const st = (await signed(base, p, 'GET', '/api/status')).json;
    assert.equal(st.version, VERSION); assert.equal(VERSION, '1.1'); assert.deepEqual(st.features, FEATURES); assert.equal(st.fullPercent, 90);
    assert.ok('fullAt' in st.volumes[0] && 'growthBytesPerDay' in st.volumes[0]);

    // history: a few looks a minute apart
    for (let i = 0; i < 3; i++) {
      write(path.join(h.proc, '1/net/dev'), `face |\n  eth0: ${1000000 + i * 600000} 1 0 0 0 0 0 0 ${400000 + i * 60000} 1 0 0 0 0 0 0\n`);
      write(path.join(h.proc, 'stat'), `cpu  ${1000 + i * 250} 0 ${1000 + i * 250} ${8000 + i * 500} 0 0 0 0 0 0\ncpu0 1 0 0 0\n`);
      await agent.poll(); now += 60000;
    }
    const hi = (await signed(base, p, 'GET', '/api/history?range=24h')).json;
    assert.equal(hi.times.length, 288); assert.equal(hi.stepSeconds, 300);
    const last = i => hi.host[i].filter(v => v !== null).at(-1);
    assert.equal(last('cpu'), 50, 'half busy between looks'); assert.equal(last('mem'), 25);
    assert.equal(last('rxBps'), 10000, '600 KB a minute'); assert.equal(last('txBps'), 1000);
    assert.deepEqual(hi.containers.map(x => x.name), ['dns', 'hallow-nas-agent', 'media'], 'running containers only');
    const media = hi.containers.find(x => x.name === 'media');
    assert.equal(media.cpu.filter(v => v !== null).at(-1), 12); assert.equal(media.memBytes.filter(v => v !== null).at(-1), 400 * 1024 * 1024);
    assert.equal((await signed(base, p, 'GET', '/api/history?range=7d')).json.times.length, 168);
    assert.equal((await signed(base, p, 'GET', '/api/history?range=1y')).status, 400);
    assert.equal((await call(base, 'GET', '/api/history')).status, 401, 'signed, like everything else');

    // storage: the volume and the shared folder (measured in the background, stat only)
    await agent.measureFolders(true);
    let sg = (await signed(base, p, 'GET', '/api/storage')).json;
    assert.equal(sg.fullPercent, 90); assert.equal(sg.soonDays, 30); assert.ok(sg.foldersMeasuredAt);
    assert.deepEqual(sg.items.map(i => [i.kind, i.name]), [['volume', 'volume1'], ['folder', 'Photos']]);
    assert.equal(sg.items[1].usedBytes, 2048); assert.ok(sg.items[0].totalBytes > 0 && sg.items[0].points.length >= 1);
    assert.equal(sg.items[0].fullAt, null, 'a few minutes of history: no guess yet');

    // the threshold: a phone or the PC app; checked; the alerts follow it
    assert.equal((await signed(base, p, 'PUT', '/api/settings', JSON.stringify({ fullPercent: 20 }))).status, 400);
    assert.equal((await signed(base, p, 'PUT', '/api/settings', JSON.stringify({ fullPercent: 85.5 }))).status, 400);
    assert.equal((await signed(base, p, 'PUT', '/api/settings', JSON.stringify({ fullPercent: 80 }))).json.fullPercent, 80);
    assert.equal((await admin(base, 'GET', '/api/settings')).json.fullPercent, 80);
    assert.ok(said.some(l => /warning threshold set to 80% by Made-up Pixel/.test(l)));
    assert.equal(JSON.parse(fs.readFileSync(path.join(data, 'settings.json'), 'utf8')).fullPercent, 80, 'kept across a restart');
    assert.equal((await signed(base, p, 'GET', '/api/status')).json.fullPercent, 80);

    // the alerts centre: crashed is open; acknowledge, mute, unmute - phones and the PC app alike
    let al = (await signed(base, p, 'GET', '/api/alerts')).json;
    const crash = al.open.find(a => a.id === 'container:crashed:exited');
    assert.ok(crash && crash.key > 0 && crash.ack === null && crash.muted === false);
    assert.ok(al.history.some(x => x.key === crash.key && x.open));
    assert.equal((await signed(base, p, 'POST', '/api/alerts/ack', '{}')).status, 400);
    assert.equal((await signed(base, p, 'POST', '/api/alerts/ack', JSON.stringify({ key: crash.key }))).json.acked, 1);
    assert.equal((await signed(base, p, 'POST', '/api/alerts/mute', JSON.stringify({ target: 'kind:nope', hours: 1 }))).status, 400);
    assert.deepEqual((await admin(base, 'POST', '/api/alerts/mute', JSON.stringify({ target: 'kind:container', hours: 24 }))).json.mutes.map(m => [m.target, m.by]), [['kind:container', 'the PC app']]);
    al = (await signed(base, p, 'GET', '/api/alerts?days=30')).json;
    assert.deepEqual(al.open.find(a => a.id === crash.id).ack.by, 'Made-up Pixel');
    assert.equal(al.open.find(a => a.id === crash.id).muted, true);
    assert.equal((await signed(base, p, 'GET', '/api/status')).json.alerts.find(a => a.id === crash.id).muted, true, 'status says so too');
    assert.equal((await signed(base, p, 'POST', '/api/alerts/unmute', JSON.stringify({ target: 'kind:container' }))).json.mutes.length, 0);
    assert.equal((await signed(base, p, 'POST', '/api/alerts/unmute', JSON.stringify({ target: 'kind:container' }))).status, 404);

    // logs since a time, with timestamps (the live tail): only the newer lines, still masked
    const all = await signed(base, p, 'GET', '/api/containers/media/logs?tail=200&timestamps=1');
    assert.match(all.text, /^2026-12-01T10:00:00\.000000000Z line one\n/); assert.ok(all.text.includes('[hidden]') && !all.text.includes('made-up-secret-2'));
    fd.appendLog('media', 'line four, new');
    const since = (Date.UTC(2026, 11, 1, 10, 0, 2) / 1000).toFixed(9);   // after the third line
    const newer1 = await signed(base, p, 'GET', `/api/containers/media/logs?tail=200&timestamps=1&since=${since}`);
    assert.deepEqual(newer1.text.trim().split('\n').map(l => l.slice(31)), ['line four, new']);
    assert.equal((await signed(base, p, 'GET', '/api/containers/media/logs?since=yesterday')).status, 400);
  } finally { await agent.close(); await fd.close(); }
});
