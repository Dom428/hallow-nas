// Pairing and signed requests. No passwords anywhere:
//   - a one-time 8-digit pairing code (10 minutes), shown in the container log at start and to the Hallow NAS PC app;
//   - the phone sends it to /api/pair with its name and a random ECDSA P-256 public key and gets a device id;
//   - every later request carries X-Device, X-Time (unix ms, +-60 s) and X-Sig = ECDSA-P256-SHA256 over
//     "METHOD\nPATH\nX-Time\nsha256hex(body)", and the same request is never accepted twice (replay cache);
//   - the PC app signs its admin requests the same way with an HMAC-SHA256 of its admin token (the token itself is never sent).
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';

export const WINDOW_MS = 60000;   // X-Time may be this far from the agent's clock either way
export const CODE_TTL_MS = 10 * 60000;
export const sha256hex = b => crypto.createHash('sha256').update(b ?? '').digest('hex');
export const canonical = (method, p, time, body) => `${String(method).toUpperCase()}\n${p}\n${time}\n${sha256hex(body)}`;

// at most `max` hits per key in `windowMs`
export function createLimiter({ max = 10, windowMs = 10 * 60000, now = () => Date.now() } = {}) {
  const hits = new Map();
  const list = k => { const t = now(), l = (hits.get(k) || []).filter(x => t - x < windowMs); if (l.length) hits.set(k, l); else hits.delete(k); return l; };
  return {
    blocked: k => list(k).length >= max,
    hit: k => { const l = list(k); l.push(now()); hits.set(k, l); return l.length; },
    clear: k => hits.delete(k),
  };
}

// a phone's public key in any of the usual shapes -> a Node KeyObject (P-256 only), or null
export function parsePublicKey(k) {
  try {
    let key;
    if (k && typeof k === 'object' && k.kty) key = crypto.createPublicKey({ key: k, format: 'jwk' });
    else {
      const s = String(k || '').trim();
      if (!s || s.length > 4096) return null;
      if (s.startsWith('-----BEGIN')) key = crypto.createPublicKey(s);
      else {
        const der = Buffer.from(s.replace(/-/g, '+').replace(/_/g, '/'), 'base64');
        if (der.length === 65 && der[0] === 4) {   // a raw uncompressed point (0x04 | X | Y): wrap it as SubjectPublicKeyInfo
          const head = Buffer.from('3059301306072a8648ce3d020106082a8648ce3d030107034200', 'hex');
          key = crypto.createPublicKey({ key: Buffer.concat([head, der]), format: 'der', type: 'spki' });
        } else key = crypto.createPublicKey({ key: der, format: 'der', type: 'spki' });
      }
    }
    if (key.asymmetricKeyType !== 'ec' || key.asymmetricKeyDetails?.namedCurve !== 'prime256v1') return null;
    return key;
  } catch { return null; }
}
export const spki = key => key.export({ format: 'der', type: 'spki' }).toString('base64');

// X-Sig: base64 or base64url, DER (what Android's SHA256withECDSA gives) or the 64-byte r|s form (WebCrypto)
export function verifySig(key, message, sigText) {
  const s = String(sigText || '').trim();
  if (!s || s.length > 200) return false;
  const sig = Buffer.from(s.replace(/-/g, '+').replace(/_/g, '/'), 'base64');
  const tries = sig.length === 64 ? ['ieee-p1363', 'der'] : ['der', 'ieee-p1363'];
  for (const dsaEncoding of tries) {
    try { if (crypto.verify('sha256', Buffer.from(message), { key, dsaEncoding }, sig)) return true; } catch { }
  }
  return false;
}

export function adminSig(token, message) { return crypto.createHmac('sha256', String(token)).update(message).digest('hex'); }
function sameHex(a, b) {
  const x = Buffer.from(String(a || ''), 'utf8'), y = Buffer.from(String(b || ''), 'utf8');
  return x.length === y.length && crypto.timingSafeEqual(x, y);
}

// the paired devices (data/devices.json: id, name, the public key (SPKI base64), when paired, last seen)
export function createDevices(dataDir, { now = () => Date.now(), max = 20 } = {}) {
  const file = path.join(dataDir, 'devices.json');
  let list = [];
  try { list = JSON.parse(fs.readFileSync(file, 'utf8')).devices || []; } catch { list = []; }
  const keys = new Map();
  const keyOf = d => { if (!keys.has(d.id)) keys.set(d.id, parsePublicKey(d.publicKey)); return keys.get(d.id); };
  let dirty = false, timer = null;
  const save = () => {
    dirty = false;
    try { fs.mkdirSync(dataDir, { recursive: true }); const tmp = file + '.tmp'; fs.writeFileSync(tmp, JSON.stringify({ devices: list }, null, 1)); fs.renameSync(tmp, file); } catch { }
  };
  const soon = () => { dirty = true; if (!timer) { timer = setTimeout(() => { timer = null; if (dirty) save(); }, 2000); timer.unref?.(); } };
  return {
    list: () => list.map(d => ({ id: d.id, name: d.name, pairedAt: new Date(d.pairedAt).toISOString(), lastSeen: d.lastSeen ? new Date(d.lastSeen).toISOString() : null })),
    get: id => list.find(d => d.id === id) || null,
    key: d => keyOf(d),
    count: () => list.length,
    add(name, key) {
      if (list.length >= max) return null;
      const id = 'd' + crypto.randomBytes(12).toString('hex');
      list.push({ id, name: String(name || 'Phone').replace(/[\u0000-\u001f]/g, '').trim().slice(0, 60) || 'Phone', publicKey: spki(key), pairedAt: now(), lastSeen: null });
      save();
      return id;
    },
    remove(id) { const n = list.length; list = list.filter(d => d.id !== id); keys.delete(id); if (list.length !== n) { save(); return true; } return false; },
    seen(d) { if (!d.lastSeen || now() - d.lastSeen > 60000) { d.lastSeen = now(); soon(); } },
    flush: () => { if (timer) { clearTimeout(timer); timer = null; } if (dirty) save(); },
  };
}

// the one-time pairing code: 8 digits, 10 minutes, one use, cancelled after too many wrong guesses
export function createPairing({ now = () => Date.now(), ttlMs = CODE_TTL_MS, maxWrong = 20 } = {}) {
  let cur = null, wrong = 0;
  return {
    make() { cur = { code: String(crypto.randomInt(10000000, 100000000)), expires: now() + ttlMs }; wrong = 0; return { code: cur.code, expiresAt: new Date(cur.expires).toISOString(), ttlSeconds: Math.round(ttlMs / 1000) }; },
    active: () => !!cur && cur.expires > now(),
    // 'ok' | 'wrong' | 'expired' | 'none' | 'cancelled'
    use(code) {
      if (!cur) return 'none';
      if (cur.expires <= now()) { cur = null; return 'expired'; }
      const c = String(code ?? '').replace(/\D/g, '');
      if (c.length === 8 && sameHex(c, cur.code)) { cur = null; return 'ok'; }
      if (++wrong >= maxWrong) { cur = null; return 'cancelled'; }
      return 'wrong';
    },
  };
}

// requests seen in the last two windows (a replayed request is refused)
export function createReplayCache({ now = () => Date.now(), keepMs = 2 * WINDOW_MS + 5000 } = {}) {
  const seen = new Map();
  let last = 0;
  return {
    check(key) {
      const t = now();
      if (t - last > 10000) { for (const [k, v] of seen) if (t - v > keepMs) seen.delete(k); last = t; }
      const h = sha256hex(key);
      if (seen.has(h) && t - seen.get(h) <= keepMs) return false;
      seen.set(h, t); return true;
    },
    size: () => seen.size,
  };
}

// the admin token (the PC app holds it): <config>/admin-token, or ADMIN_TOKEN. Read each time (the PC app can replace the file).
export function readAdminToken(configDir, envToken) {
  if (envToken && String(envToken).trim().length >= 32) return String(envToken).trim();
  try { const t = fs.readFileSync(path.join(configDir, 'admin-token'), 'utf8').trim(); return t.length >= 32 ? t : null; } catch { return null; }
}
export const checkAdmin = (token, message, sig) => !!token && sameHex(adminSig(token, message), String(sig || '').toLowerCase());
