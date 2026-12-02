// Pairing codes, phone keys in every usual shape, signatures (DER and r|s), the replay cache, rate limits, the admin HMAC.
import test from 'node:test';
import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import fs from 'node:fs';
import { canonical, sha256hex, parsePublicKey, verifySig, createPairing, createReplayCache, createLimiter, createDevices, adminSig, checkAdmin, readAdminToken } from '../lib/auth.js';
import { phone, tmp, write, cleanup } from './helpers.mjs';

test.after(cleanup);

test('the signed text is METHOD\\nPATH\\nX-Time\\nsha256(body)', () => {
  assert.equal(canonical('get', '/api/status', '1764597600000', ''), 'GET\n/api/status\n1764597600000\n' + sha256hex(''));
  assert.equal(sha256hex(''), 'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855');
  assert.equal(canonical('POST', '/api/containers/x/restart', '1', '{"a":1}').split('\n')[3], crypto.createHash('sha256').update('{"a":1}').digest('hex'));
});

test('phone public keys: SPKI base64 / base64url, PEM, JWK and a raw 65-byte point are read; other curves and junk are refused', () => {
  const p = phone();
  assert.ok(parsePublicKey(p.publicKey));
  assert.ok(parsePublicKey(p.publicKey.replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')));
  assert.ok(parsePublicKey(crypto.createPublicKey({ key: Buffer.from(p.publicKey, 'base64'), format: 'der', type: 'spki' }).export({ format: 'pem', type: 'spki' })));
  assert.ok(parsePublicKey(p.jwk));
  const jwk = p.jwk; const raw = Buffer.concat([Buffer.from([4]), Buffer.from(jwk.x, 'base64url'), Buffer.from(jwk.y, 'base64url')]);
  assert.equal(parsePublicKey(raw.toString('base64')).export({ format: 'der', type: 'spki' }).toString('base64'), p.publicKey, 'a raw point is the same key');
  const p384 = crypto.generateKeyPairSync('ec', { namedCurve: 'P-384' }).publicKey.export({ format: 'der', type: 'spki' }).toString('base64');
  const rsa = crypto.generateKeyPairSync('rsa', { modulusLength: 1024 }).publicKey.export({ format: 'der', type: 'spki' }).toString('base64');
  assert.equal(parsePublicKey(p384), null); assert.equal(parsePublicKey(rsa), null);
  assert.equal(parsePublicKey('hello'), null); assert.equal(parsePublicKey(''), null); assert.equal(parsePublicKey(null), null);
});

test('signatures: DER (Android) and r|s (WebCrypto) both verify; another key, another text or a broken signature do not', () => {
  const der = phone('a'), p1363 = phone('b', { encoding: 'ieee-p1363' });
  const msg = canonical('GET', '/api/status', '1764597600000', '');
  assert.ok(verifySig(parsePublicKey(der.publicKey), msg, der.sign('GET', '/api/status', '1764597600000')));
  const sig2 = p1363.sign('GET', '/api/status', '1764597600000');
  assert.equal(Buffer.from(sig2, 'base64').length, 64);
  assert.ok(verifySig(parsePublicKey(p1363.publicKey), msg, sig2));
  assert.ok(verifySig(parsePublicKey(p1363.publicKey), msg, sig2.replace(/\+/g, '-').replace(/\//g, '_')), 'base64url too');
  assert.ok(!verifySig(parsePublicKey(der.publicKey), msg, sig2), 'another phone\'s signature');
  assert.ok(!verifySig(parsePublicKey(der.publicKey), msg.replace('status', 'statuz'), der.sign('GET', '/api/status', '1764597600000')), 'another path');
  assert.ok(!verifySig(parsePublicKey(der.publicKey), msg, 'AAAA'));
  assert.ok(!verifySig(parsePublicKey(der.publicKey), msg, ''));
});

test('pairing code: 8 digits, one use, 10 minutes, cancelled after too many wrong guesses', () => {
  let t = 0; const p = createPairing({ now: () => t });
  assert.equal(p.use('12345678'), 'none');
  const c = p.make();
  assert.match(c.code, /^[1-9]\d{7}$/); assert.equal(c.ttlSeconds, 600);
  assert.equal(p.use('00000000'), 'wrong');
  assert.equal(p.use(c.code.slice(0, 4) + ' ' + c.code.slice(4)), 'ok', 'spaces are fine');
  assert.equal(p.use(c.code), 'none', 'used up');
  const c2 = p.make(); t += 10 * 60000 + 1;
  assert.equal(p.use(c2.code), 'expired');
  const c3 = p.make();
  for (let i = 0; i < 19; i++) assert.equal(p.use('1111111' + (i % 10)), c3.code === '1111111' + (i % 10) ? 'ok' : 'wrong');
  assert.equal(p.use('99999999' === c3.code ? '88888888' : '99999999'), 'cancelled');
  assert.equal(p.use(c3.code), 'none', 'the code is gone after 20 wrong guesses');
  const codes = new Set(); for (let i = 0; i < 30; i++) codes.add(p.make().code); assert.ok(codes.size > 25, 'codes are random');
});

test('replay cache: the same request twice is refused; it forgets after two windows', () => {
  let t = 0; const r = createReplayCache({ now: () => t });
  assert.ok(r.check('a')); assert.ok(!r.check('a')); assert.ok(r.check('b'));
  t += 60000; assert.ok(!r.check('a'), 'still remembered a minute later');
  t += 70000; assert.ok(r.check('a'), 'outside the time window anyway');
});

test('rate limiter: max hits per window', () => {
  let t = 0; const l = createLimiter({ max: 3, windowMs: 1000, now: () => t });
  l.hit('x'); l.hit('x'); assert.ok(!l.blocked('x')); l.hit('x'); assert.ok(l.blocked('x')); assert.ok(!l.blocked('y'));
  t += 1001; assert.ok(!l.blocked('x'));
});

test('devices: stored with their public key only (no secrets), removed for good', () => {
  const d = tmp('hna-dev-'); const devs = createDevices(d);
  const p = phone('Pixel'); const id = devs.add('Pixel\u0007 9', parsePublicKey(p.publicKey));
  assert.match(id, /^d[0-9a-f]{24}$/);
  assert.equal(devs.get(id).name, 'Pixel 9');
  const file = JSON.parse(fs.readFileSync(d + '/devices.json', 'utf8'));
  assert.deepEqual(Object.keys(file.devices[0]).sort(), ['id', 'lastSeen', 'name', 'pairedAt', 'publicKey']);
  assert.equal(createDevices(d).get(id).publicKey, p.publicKey, 'kept across restarts');
  assert.ok(devs.remove(id)); assert.equal(devs.get(id), null); assert.equal(createDevices(d).count(), 0);
});

test('admin: HMAC-SHA256 of the same text with the token the PC app holds (the same vector as the PC app\'s tests)', () => {
  const t = '0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef';
  assert.equal(adminSig(t, canonical('POST', '/api/pair-code', '1764597600000', '')), '0a0fa999efac8916700c62933e6d7735008974e1b33ac2a697cb59b9ce2b57e1');
  assert.equal(adminSig(t, canonical('PUT', '/api/protected', '1764597600000', '{"names":["media"]}')), '1f16605427a1574d9b6a0c562866d742af4fb89fb2881d4e122219d39432f107');
  assert.ok(checkAdmin(t, canonical('POST', '/api/pair-code', '1764597600000', ''), '0A0FA999EFAC8916700C62933E6D7735008974E1B33AC2A697CB59B9CE2B57E1'));
  assert.ok(!checkAdmin(t, canonical('POST', '/api/pair-code', '1764597600001', ''), '0a0fa999efac8916700c62933e6d7735008974e1b33ac2a697cb59b9ce2b57e1'));
  assert.ok(!checkAdmin(null, 'x', 'y'));
  const d = tmp('hna-cfg-');
  assert.equal(readAdminToken(d, ''), null, 'no token = admin off');
  write(d + '/admin-token', 'short\n'); assert.equal(readAdminToken(d, ''), null, 'too short is refused');
  write(d + '/admin-token', t + '\n'); assert.equal(readAdminToken(d, ''), t);
  assert.equal(readAdminToken(d, 'x'.repeat(40)), 'x'.repeat(40), 'ADMIN_TOKEN in .env works too');
});
