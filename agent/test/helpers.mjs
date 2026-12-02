// Test helpers: a made-up NAS's /proc and /sys in a temp folder, a made-up phone with its own P-256 key that signs like the phone
// app, the PC app's admin signature, and a stand-in fetch for the Hallow services' health pages and GitHub. Nothing real is read.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import crypto from 'node:crypto';
import { canonical, adminSig } from '../lib/auth.js';

const made = [];
export function tmp(prefix) { const d = fs.mkdtempSync(path.join(os.tmpdir(), prefix)); made.push(d); return d; }
export function cleanup() { for (const d of made.splice(0)) fs.rmSync(d, { recursive: true, force: true }); }   // only the folders made above
export function write(f, text) { fs.mkdirSync(path.dirname(f), { recursive: true }); fs.writeFileSync(f, text); }

// a made-up NAS: 4 cores, 8 GB, two SATA drives and an NVMe, a few sensors
export function fakeHost(dir, { badDrive = false, failingDrive = false } = {}) {
  const proc = path.join(dir, 'proc'), sys = path.join(dir, 'sys'), smart = path.join(dir, 'smart');
  write(path.join(proc, 'uptime'), '1123200.42 4300211.10\n');
  write(path.join(proc, 'loadavg'), '1.00 0.62 0.55 2/611 31337\n');
  write(path.join(proc, 'stat'), 'cpu  1000 0 1000 8000 0 0 0 0 0 0\ncpu0 250 0 250 2000 0 0 0 0 0 0\ncpu1 250 0 250 2000 0 0 0 0 0 0\ncpu2 250 0 250 2000 0 0 0 0 0 0\ncpu3 250 0 250 2000 0 0 0 0 0 0\nintr 1\n');
  write(path.join(proc, 'meminfo'), 'MemTotal:        8000000 kB\nMemFree:         1000000 kB\nMemAvailable:    6000000 kB\n');
  write(path.join(sys, 'class/thermal/thermal_zone0/temp'), '46000\n');
  write(path.join(sys, 'class/hwmon/hwmon0/temp1_input'), '51500\n');
  write(path.join(sys, 'class/hwmon/hwmon1/temp1_input'), '200000\n');   // nonsense sensor, ignored
  write(path.join(sys, 'block/sda/device/model'), 'Made Up HDD 8TB   \n');
  write(path.join(sys, 'block/sda/device/hwmon/hwmon3/temp1_input'), '36000\n');
  write(path.join(sys, 'block/sdb/device/model'), 'Made Up HDD 4TB\n');
  write(path.join(sys, 'block/nvme0n1/device/model'), 'Made Up NVMe 1TB\n');
  write(path.join(sys, 'block/nvme0n1/device/hwmon2/temp1_input'), '41000\n');
  write(path.join(sys, 'block/loop0/device/model'), 'loop\n');   // not a drive
  write(path.join(smart, 'sda.json'), JSON.stringify({ smart_status: { passed: true }, ata_smart_attributes: { table: [{ id: 5, raw: { value: 0 } }, { id: 197, raw: { value: 0 } }] } }));
  write(path.join(smart, 'sdb.json'), JSON.stringify({ smart_status: { passed: !failingDrive }, ata_smart_attributes: { table: [{ id: 5, raw: { value: badDrive ? 24 : 0 } }] } }));
  return { proc, sys, smart };
}
export function cpuLater(proc) {   // 50% busy since the first sample
  write(path.join(proc, 'stat'), 'cpu  2000 0 2000 10000 0 0 0 0 0 0\ncpu0 1 0 0 0\ncpu1 1 0 0 0\ncpu2 1 0 0 0\ncpu3 1 0 0 0\n');
}

// a phone: its own P-256 key pair; signs "METHOD\nPATH\nX-Time\nsha256(body)" like Hallow NAS for Android
export function phone(name = 'Test phone', { encoding = 'der' } = {}) {
  const { publicKey, privateKey } = crypto.generateKeyPairSync('ec', { namedCurve: 'P-256' });
  const p = {
    name, publicKey: publicKey.export({ format: 'der', type: 'spki' }).toString('base64'), privateKey, id: null,
    raw: Buffer.from(publicKey.export({ format: 'jwk' }).x, 'base64url'),
    jwk: publicKey.export({ format: 'jwk' }),
    sign(method, pth, time, body = '') { return crypto.sign('sha256', Buffer.from(canonical(method, pth, time, body)), { key: privateKey, dsaEncoding: encoding }).toString('base64'); },
    headers(method, pth, time, body = '') { return { 'X-Device': p.id, 'X-Time': String(time), 'X-Sig': p.sign(method, pth, time, body) }; },
  };
  return p;
}
export function adminHeaders(token, method, pth, time, body = '') { return { 'X-Time': String(time), 'X-Admin-Sig': adminSig(token, canonical(method, pth, time, body)) }; }

// the services' health pages and GitHub, in-process
export function fakeFetch(state = {}) {
  const calls = [];
  const fn = async (url) => {
    calls.push(String(url));
    const u = String(url);
    const j = (o, status = 200) => new Response(JSON.stringify(o), { status, headers: { 'Content-Type': 'application/json' } });
    if (u.endsWith(':8091/healthz')) return state.placesDown ? j({ ok: false }, 503) : j({ ok: true, app: 'Hallow Places', version: '1.2' });
    if (u.endsWith(':8090/healthz')) { if (state.assistGone) throw new Error('ECONNREFUSED'); return j({ ok: true, app: 'Hallow Assist relay', version: '1.3' }); }
    if (u.includes('/repos/Dom428/hallow-places/releases/latest')) return j({ tag_name: 'v1.3' });
    if (u.includes('/repos/Dom428/hallow-places/contents/server/package.json')) return new Response('{"version":"1.3.0"}', { status: 200 });
    if (u.includes('/repos/Dom428/hallow-assist/releases/latest')) return j({ tag_name: 'v1.15.1' });
    if (u.includes('/repos/Dom428/hallow-assist/contents/server/package.json')) return new Response('{"version":"1.3.0"}', { status: 200 });
    return j({ message: 'not found' }, 404);
  };
  fn.calls = calls;
  return fn;
}
