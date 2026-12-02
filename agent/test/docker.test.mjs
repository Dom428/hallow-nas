// The Docker client against the stand-in socket: read-only really sends nothing but GET; logs are de-multiplexed; image references;
// recreating keeps the container's own settings and lets the new image's defaults apply; a failed start puts the old one back.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createDocker, demux, parseRef, recreateBody, recreate } from '../lib/docker.js';
import { fakeDocker } from './fake-docker.mjs';

let fd;
test.before(async () => { fd = await fakeDocker(); });
test.after(async () => { await fd.close(); });

test('read-only (the default): every call that would change something is refused before it is sent', async () => {
  const d = createDocker({ socketPath: fd.socketPath });
  fd.addImage({ ref: 'example/web:1', digest: 'sha256:aaa' });
  const c = fd.addContainer({ name: 'ro-web', image: 'example/web:1' });
  assert.equal((await d.list()).length >= 1, true);
  for (const f of [() => d.stop(c.Id), () => d.start(c.Id), () => d.restart(c.Id), () => d.remove(c.Id), () => d.pull('example/web', '1'), () => d.tag(c.Image, 'x', 'y'), () => d.create('x', {}), () => d.rename(c.Id, 'z')])
    await assert.rejects(f(), e => e.status === 403);
  assert.equal(fd.writes().length, 0, 'the socket saw only GETs');
});

test('logs: 8-byte frames are joined into text (stdout and stderr), a TTY container as is', async () => {
  const h = (t, s) => { const b = Buffer.from(s); const x = Buffer.alloc(8); x[0] = t; x.writeUInt32BE(b.length, 4); return Buffer.concat([x, b]); };
  assert.equal(demux(Buffer.concat([h(1, 'one\n'), h(2, 'two\n'), h(1, 'three\n')])), 'one\ntwo\nthree\n');
  assert.equal(demux(Buffer.from('plain text, not framed\n')), 'plain text, not framed\n');
  const d = createDocker({ socketPath: fd.socketPath });
  fd.addImage({ ref: 'example/log:1' });
  const c = fd.addContainer({ name: 'logger', image: 'example/log:1' });
  fd.state.logs.set('logger', 'a\nb\nc\nd\n');
  assert.equal(await d.logs(c.Id, 3, false), 'b\nc\nd\n');
});

test('image references', () => {
  assert.deepEqual(parseRef('nginx'), { repo: 'nginx', tag: 'latest', pinned: false });
  assert.deepEqual(parseRef('ghcr.io/me/app:2.1'), { repo: 'ghcr.io/me/app', tag: '2.1', pinned: false });
  assert.deepEqual(parseRef('registry.local:5000/app'), { repo: 'registry.local:5000/app', tag: 'latest', pinned: false });
  assert.equal(parseRef('nginx@sha256:abc').pinned, true);
});

test('the new container\'s settings: its own env, labels, binds and networks are kept; what only the old image set is left out', () => {
  const c = { Id: 'abcdef123456789', Config: { Hostname: 'abcdef123456', Image: 'example/web:1', Env: ['PATH=/usr/bin', 'TZ=Europe/Somewhere'], Cmd: ['run'], Labels: { 'image.label': 'x', 'com.docker.compose.project': 'web' } },
    HostConfig: { Binds: ['/volume1/docker/web/data:/data'] }, NetworkSettings: { Networks: { web_default: { Aliases: ['web', 'abcdef123456'] }, other: {} } } };
  const { body, more } = recreateBody(c, 'example/web:1', { Env: ['PATH=/usr/bin'], Cmd: ['run'], Labels: { 'image.label': 'x' } });
  assert.deepEqual(body.Env, ['TZ=Europe/Somewhere']); assert.equal(body.Cmd, undefined); assert.deepEqual(body.Labels, { 'com.docker.compose.project': 'web' });
  assert.equal(body.Hostname, undefined, 'Docker\'s default hostname (the old id) isn\'t copied');
  assert.deepEqual(body.HostConfig.Binds, ['/volume1/docker/web/data:/data']);
  assert.deepEqual(body.NetworkingConfig.EndpointsConfig.web_default.Aliases, ['web']);
  assert.deepEqual(more.map(m => m.name), ['other']);
});

test('recreate: same name and settings with the new image; when the new one won\'t start, the old one is back and running', async () => {
  const d = createDocker({ socketPath: fd.socketPath, allowWrites: true });
  fd.addImage({ ref: 'example/app:1', digest: 'sha256:111' });
  let c = fd.addContainer({ name: 'app', image: 'example/app:1', env: ['TZ=X'], networks: { app_default: {}, shared: {} } });
  const ins = await d.inspect(c.Id);
  const made = await recreate(d, ins, 'example/app:1', { Env: ['PATH=/usr/bin'], Cmd: ['run'], Labels: { 'image.label': 'x' } }, '20261201');
  const n = await d.inspect(made);
  assert.equal(n.Name, '/app'); assert.ok(n.State.Running); assert.ok(n.Config.Env.includes('TZ=X'));
  assert.deepEqual(Object.keys(n.NetworkSettings.Networks).sort(), ['app_default', 'shared']);
  assert.ok(!fd.state.containers.has(c.Id), 'the old container is removed (its volumes stay)');
  fd.state.failStart.add('app');
  c = fd.state.containers.get(made);
  await assert.rejects(recreate(d, await d.inspect(made), 'example/app:1', {}, '20261202'));
  const back = [...fd.state.containers.values()].filter(x => x.Name === '/app');
  assert.equal(back.length, 1); assert.equal(back[0].Id, made); assert.ok(back[0].State.Running, 'the old one runs again under its own name');
  assert.ok(![...fd.state.containers.values()].some(x => x.Name.includes('hallow-old')), 'nothing left aside');
  fd.state.failStart.delete('app');
});
