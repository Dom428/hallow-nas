// The NAS from a made-up /proc and /sys: uptime, CPU, memory, temperature, drives (model, temperature, health from smartctl JSON),
// volumes (statfs), backup folders (newest write and size, metadata only), and the settings parsers.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { createHost, parsePairs, parseBackups } from '../lib/host.js';
import { fakeHost, cpuLater, tmp, write, cleanup } from './helpers.mjs';

test.after(cleanup);

test('host stats: uptime, CPU (load first, then /proc/stat between two looks), memory, the hottest sensible sensor', () => {
  const d = tmp('hna-host-'); const h = fakeHost(d);
  const host = createHost({ proc: h.proc, sys: h.sys });
  const s = host.stats();
  assert.equal(s.uptime, 1123200); assert.equal(s.cpus, 4); assert.equal(s.cpu, 25, 'load 1.00 on 4 cores the first time');
  assert.equal(s.mem, 25); assert.equal(s.memTotalBytes, 8000000 * 1024);
  assert.equal(s.temp, 51.5, '200 degrees is ignored');
  cpuLater(h.proc);
  assert.equal(host.stats().cpu, 50, 'then from /proc/stat');
});

test('a host without the mounts: nulls, no crash', () => {
  const s = createHost({ proc: '/nope/proc', sys: '/nope/sys' }).stats();
  assert.deepEqual([s.uptime, s.cpu, s.mem, s.temp], [null, null, null, null]);
  assert.deepEqual(createHost({ sys: '/nope' }).drives(), []);
});

test('drives: sd* and nvme from /sys/block with model and temperature; health only from a smartctl JSON file, else unknown', () => {
  const d = tmp('hna-drv-'); const h = fakeHost(d, { badDrive: true });
  const drives = createHost({ sys: h.sys, smartDir: h.smart }).drives();
  assert.deepEqual(drives.map(x => x.name), ['nvme0n1', 'sda', 'sdb'], 'loop devices are not drives');
  const [nv, a, b] = drives;
  assert.deepEqual(a, { name: 'sda', model: 'Made Up HDD 8TB', temp: 36, health: 'ok' });
  assert.equal(b.health, 'warning', '24 reallocated sectors');
  assert.equal(nv.temp, 41); assert.equal(nv.health, 'unknown', 'no smartctl file for it');
  const f = fakeHost(tmp('hna-drv2-'), { failingDrive: true });
  assert.equal(createHost({ sys: f.sys, smartDir: f.smart }).drives().find(x => x.name === 'sdb').health, 'failing');
  assert.ok(createHost({ sys: h.sys, smartDir: '' }).drives().every(x => x.health === 'unknown'), 'no smart folder: unknown (UGOS doesn\'t let a container run smartctl)');
  write(path.join(h.smart, 'nvme0n1.json'), JSON.stringify({ smart_status: { passed: true }, nvme_smart_health_information_log: { percentage_used: 93, media_errors: 0 } }));
  assert.equal(createHost({ sys: h.sys, smartDir: h.smart }).drives()[0].health, 'warning', 'NVMe 93% worn');
});

test('volumes: used and total bytes from statfs on a folder of that volume', () => {
  const v = createHost({ volumes: [{ name: 'volume1', path: tmp('hna-vol-') }, { name: 'gone', path: '/no/such/folder' }] }).volumes();
  assert.equal(v[0].name, 'volume1'); assert.ok(v[0].totalBytes > 0 && v[0].usedBytes >= 0 && v[0].usedBytes <= v[0].totalBytes);
  assert.deepEqual(v[1], { name: 'gone', usedBytes: null, totalBytes: null });
});

test('backups: newest write time and total size of each folder, nothing opened; a missing folder says so', () => {
  const d = tmp('hna-bk-');
  write(path.join(d, 'keys/a.bin'), 'x'.repeat(1000)); write(path.join(d, 'keys/sub/b.bin'), 'y'.repeat(3000));
  const newest = new Date('2026-11-30T03:12:00Z'); fs.utimesSync(path.join(d, 'keys/sub/b.bin'), newest, newest); fs.utimesSync(path.join(d, 'keys/a.bin'), new Date('2026-11-01'), new Date('2026-11-01'));
  const b = createHost({ backups: [{ kind: 'keys', path: path.join(d, 'keys'), days: 8 }, { kind: 'vault', path: path.join(d, 'nope'), days: 8 }] }).backups();
  assert.deepEqual(b[0], { kind: 'keys', lastWrite: newest.toISOString(), sizeBytes: 4000, files: 2, found: true, staleDays: 8 });
  assert.equal(b[1].found, false); assert.equal(b[1].lastWrite, null);
});

test('settings: VOLUMES and BACKUPS lists', () => {
  assert.deepEqual(parsePairs('volume1=/data, volume2=/host/volume2,bad,=x'), [{ name: 'volume1', path: '/data' }, { name: 'volume2', path: '/host/volume2' }]);
  assert.deepEqual(parseBackups('keys=/backups/keys:3,photos=/backups/photos', 8), [{ kind: 'keys', path: '/backups/keys', days: 3 }, { kind: 'photos', path: '/backups/photos', days: 8 }]);
  assert.deepEqual(parseBackups(''), []);
});
