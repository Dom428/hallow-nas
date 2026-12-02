// Logs leave the NAS: secrets in them are masked (made-up values only).
import test from 'node:test';
import assert from 'node:assert/strict';
import { redact } from '../lib/redact.js';

const cases = [
  ['password=hunter2-made-up', 'hunter2'],
  ['DB_PASSWORD: "s3cr3t-made-up"', 's3cr3t'],
  ['{"api_key":"ak_made_up_1234567890"}', 'ak_made_up'],
  ['client_secret=abcdef123456 next', 'abcdef123456'],
  ['Authorization: Bearer eyMadeUpTokenValue1234567890', 'eyMadeUpToken'],
  ['GET /x?token=madeuptoken123&page=2', 'madeuptoken123'],
  ['connecting to postgres://app:madeuppass@db:5432/app', 'madeuppass'],
  ['jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJtYWRldXAifQ.c2lnbmF0dXJlbWFkZXVw', 'eyJzdWIiOiJtYWRldXAifQ'],
  ['using ghp_MadeUpMadeUpMadeUpMadeUpMadeUp123456', 'ghp_MadeUp'],
  ['slack xoxb-1234567890-madeup-token', 'xoxb-1234567890'],
  ['aws AKIAMADEUPMADEUP1234', 'AKIAMADEUPMADEUP1234'],
  ['openai sk-madeupmadeupmadeupmadeup12', 'sk-madeup'],
  ['https://discord.com/api/webhooks/123456/MadeUpWebhookSecret_value', 'MadeUpWebhookSecret'],
  ['-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASC\n-----END PRIVATE KEY-----', 'MIIEvQIBADAN'],
  ['session_id=0123456789abcdef', '0123456789abcdef'],
];

test('secrets in log lines are masked', () => {
  for (const [line, secret] of cases) {
    const r = redact(line);
    assert.ok(!r.includes(secret), `still visible in: ${r}`);
    assert.ok(r.includes('[hidden]'), `no mask in: ${r}`);
  }
});

test('ordinary log lines stay as they are', () => {
  const plain = '2026-12-01T10:00:00Z GET /healthz 200 3ms\nStarting server on port 8080\nConnected to db:5432 (pool size 10)\nUser mia opened the map';
  assert.equal(redact(plain), plain);
  assert.equal(redact(''), '');
});
