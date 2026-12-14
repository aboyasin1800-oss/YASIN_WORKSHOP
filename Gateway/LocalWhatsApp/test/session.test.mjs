import test from 'node:test';
import assert from 'node:assert/strict';
import { EventEmitter } from 'node:events';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { SessionManager } from '../src/session.mjs';
import { SessionStore } from '../src/storage.mjs';
import { WebDriver } from '../src/web-driver.mjs';

function fixture(saved = { linked: false, connect: false }, persistedStore) {
  const drivers = [];
  const store = persistedStore ?? { read: () => ({ ...saved }), write: value => { saved = { ...value }; } };
  const factory = () => {
    const driver = new EventEmitter();
    driver.initialize = () => {};
    driver.destroy = async () => { driver.destroyed = true; };
    driver.logout = async () => { driver.loggedOut = true; };
    driver.send = async message => { driver.message = message; return 'real-transport-id'; };
    drivers.push(driver);
    return driver;
  };
  return { manager: new SessionManager(factory, store), drivers, store, factory };
}

test('link exposes temporary QR only through material, never status', async () => {
  const { manager, drivers } = fixture();
  assert.equal(manager.status().state, 'NotLinked');
  await manager.command('link');
  drivers[0].emit('qr', 'sensitive-temporary-qr');
  assert.equal(manager.linkMaterial().kind, 'qr');
  assert.equal(JSON.stringify(manager.status()).includes('sensitive'), false);
  manager.pairing.expiresAt = Date.now() - 1;
  assert.equal(manager.linkMaterial().value, null);
  drivers[0].emit('ready', '967777123456');
  assert.equal(manager.status().state, 'Connected');
  assert.equal(manager.status().currentNumber, '967777123456');
  assert.equal(manager.status().operationalActivation, false);
  assert.equal(manager.linkMaterial().value, null);
});

test('SEND_UNCONFIRMED does not block transport readiness for an otherwise connected session', () => {
  const { manager, drivers } = fixture({ linked: true, connect: true });
  manager.state = 'Connected';
  manager.currentNumber = '967777123456';
  manager.driver = drivers[0] ?? { send: async () => 'wamid.ready' };

  manager.lastError = 'SEND_UNCONFIRMED';
  assert.equal(manager.status().readyToSend, true);
  assert.equal(manager.status().linked, true);

  manager.lastError = 'CONNECTION_LOST';
  assert.equal(manager.status().readyToSend, false);
});

test('disconnect retains persisted session and reconnect uses it', async () => {
  const { manager, drivers } = fixture();
  await manager.command('link');
  drivers[0].emit('ready', '967777123456');
  await manager.command('disconnect');
  assert.equal(manager.status().linked, true);
  assert.equal(manager.status().state, 'Disconnected');
  assert.equal(manager.status().currentNumber, null);
  assert.equal(drivers[0].destroyed, true);
  await manager.command('reconnect');
  assert.equal(manager.status().state, 'Reconnecting');
  drivers[0].emit('ready', '967777999999');
  assert.equal(manager.status().currentNumber, null);
  drivers[1].emit('ready', '967777123456');
  assert.equal(manager.status().currentNumber, '967777123456');
});

test('restart restores intent without sending; intentional disconnect stays disconnected', async () => {
  const { manager, drivers, factory, store } = fixture();
  await manager.command('link');
  drivers[0].emit('ready', '967777123456');
  await manager.stop();
  const restored = new SessionManager(factory, store);
  await restored.restore();
  assert.equal(restored.status().state, 'Reconnecting');
  assert.equal(drivers.every(driver => !driver.message), true);
  await restored.command('disconnect');
  const paused = new SessionManager(factory, store);
  await paused.restore();
  assert.equal(paused.status().state, 'Disconnected');
  assert.equal(drivers.length, 2);
});

test('replace logs out old account, clears number and accepts only newly proven number', async () => {
  const { manager, drivers } = fixture();
  await manager.command('link');
  drivers[0].emit('ready', '967777123456');
  await manager.command('replace');
  assert.equal(drivers[0].loggedOut, true);
  assert.equal(manager.status().state, 'Linking');
  assert.equal(manager.status().currentNumber, null);
  drivers[1].emit('ready', '967777654321');
  assert.equal(manager.status().currentNumber, '967777654321');
  await manager.command('logout');
  assert.equal(manager.status().state, 'LoggedOut');
  assert.equal(manager.status().linked, false);
});

test('offline logout cannot pretend to revoke the account', async () => {
  const { manager } = fixture({ linked: true, connect: false });
  await assert.rejects(manager.command('logout'), { code: 'RECONNECT_REQUIRED' });
  await assert.rejects(manager.command('replace'), { code: 'RECONNECT_REQUIRED' });
});

test('errors never expose raw library data, and unknown send is not retried', async () => {
  const { manager, drivers } = fixture();
  await assert.rejects(manager.send({ text: 'final' }), { code: 'NOT_CONNECTED' });
  await manager.command('link');
  drivers[0].emit('failure', new Error('secret credentials'));
  assert.equal(manager.status().lastError, 'SESSION_CONNECTION_FAILED');
  drivers[0].emit('ready', '967777123456');
  drivers[0].send = async () => { throw new Error('secret phone'); };
  await assert.rejects(manager.send({ text: 'final' }), { code: 'SEND_UNCONFIRMED' });
  assert.equal(manager.status().lastError, 'SEND_UNCONFIRMED');
  assert.equal(manager.busy, false);
  assert.equal(manager.activeSend.size, 0);
});

test('concurrent commands are rejected while sending, not queued', async () => {
  const { manager, drivers } = fixture();
  await manager.command('link');
  drivers[0].emit('ready', '967777123456');
  let complete;
  drivers[0].send = () => new Promise(resolve => { complete = resolve; });
  const sending = manager.send({ text: 'final' });
  await assert.rejects(manager.command('replace'), { code: 'BUSY' });
  await assert.rejects(manager.send({ text: 'other' }), { code: 'BUSY' });
  complete('provider-id');
  assert.deepEqual(await sending, { outcome: 'Sent', providerMessageId: 'provider-id', retryable: false });
  assert.equal(manager.busy, false);
  assert.equal(manager.activeSend.size, 0);
});

test('idempotency replays the saved provider result and rejects changed payloads', async () => {
  const { manager, drivers } = fixture();
  await manager.command('link');
  const [driver] = drivers;
  driver.emit('ready', '967777123456');
  let providerCalls = 0;
  driver.send = async () => { providerCalls += 1; return 'wamid.first'; };
  const message = { customerMessageId: 401, recipient: 'fixture-recipient', text: 'fixture message' };
  const sent = await manager.send(message);
  assert.deepEqual(sent, { outcome: 'Sent', providerMessageId: 'wamid.first', retryable: false });
  assert.deepEqual(await manager.send({ ...message, customerMessageId: 401 }), sent);
  await assert.rejects(manager.send({ ...message, text: 'different message' }), { code: 'IDEMPOTENCY_CONFLICT', status: 409 });
  assert.equal(providerCalls, 1);
  assert.equal(manager.providerIdStatus(401).providerMessageId, sent.providerMessageId);
});

test('idempotency coalesces simultaneous sends with the same key before calling the provider again', async () => {
  const { manager, drivers } = fixture();
  await manager.command('link');
  const [driver] = drivers;
  driver.emit('ready', '967777123456');
  let providerCalls = 0;
  const confirmation = Promise.withResolvers();
  driver.send = () => { providerCalls += 1; return confirmation.promise; };
  const message = { customerMessageId: 402, recipient: 'fixture-recipient', text: 'fixture message' };

  const first = manager.send(message);
  const replay = manager.send({ ...message });
  await assert.rejects(manager.send({ ...message, recipient: 'different-recipient' }), { code: 'IDEMPOTENCY_CONFLICT' });
  assert.equal(providerCalls, 1);
  confirmation.resolve('wamid.concurrent');
  const [sent, reused] = await Promise.all([first, replay]);
  assert.deepEqual(reused, sent);
  assert.equal(sent.providerMessageId, 'wamid.concurrent');
  assert.equal(providerCalls, 1);
});

test('idempotency survives reconstruction and preserves the confirmed id and its ACK', async context => {
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-idempotency-test-'));
  context.after(() => rmSync(directory, { recursive: true, force: true }));
  const store = new SessionStore(directory);
  const { manager, drivers } = fixture(undefined, store);
  await manager.command('link');
  const [driver] = drivers;
  driver.emit('ready', '967777123456');
  let providerCalls = 0;
  const message = { customerMessageId: 403, recipient: 'fixture-recipient', text: 'fixture message' };
  driver.send = async () => {
    providerCalls += 1;
    assert.match(store.read().sendFingerprintsByCustomerMessageId['403'], /^[a-f0-9]{64}$/);
    driver.emit('provider-id', 'wamid.provisional', 403);
    return 'wamid.persisted';
  };

  const sent = await manager.send(message);
  const ack = { providerMessageId: sent.providerMessageId, ackLevel: 3, status: 'Delivered', occurredAtUtc: '2026-01-01T00:00:00.000Z' };
  driver.emit('provider-id', 'wamid.unrelated', 403);
  driver.emit('ack', ack.providerMessageId, ack);
  assert.deepEqual(manager.providerIdStatus(403), ack);
  assert.equal(readFileSync(store.path, 'utf8').includes(message.text), false);

  const restored = new SessionManager(() => assert.fail('Replay must not initialize a driver'), new SessionStore(directory));
  assert.equal(restored.status().state, 'Disconnected');
  assert.deepEqual(await restored.send(message), sent);
  assert.deepEqual(restored.providerIdStatus(403), ack);
  assert.deepEqual(restored.ackStatus(ack.providerMessageId), ack);
  assert.equal(providerCalls, 1);
});

test('new send fingerprints and trusted provider ids persist UTC timestamps', async context => {
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-timestamp-test-'));
  context.after(() => rmSync(directory, { recursive: true, force: true }));
  const store = new SessionStore(directory);
  const { manager, drivers } = fixture(undefined, store);
  await manager.command('link');
  const [driver] = drivers;
  driver.emit('ready', '967777123456');
  driver.send = async () => {
    driver.emit('provider-id', 'wamid.timestamp.407', 407);
    return 'wamid.timestamp.407';
  };

  await manager.send({ customerMessageId: 407, recipient: '967777123456', text: 'timestamp fixture' });
  const persisted = store.read();
  assert.match(persisted.sendFingerprintCreatedAtUtcByCustomerMessageId['407'], /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/);
  assert.match(persisted.providerIdConfirmedAtUtcByCustomerMessageId['407'], /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/);
  assert.equal(persisted.providerIdsByCustomerMessageId['407'], 'wamid.timestamp.407');
});

test('idempotency never reissues a reserved request whose provider result is unknown after reconstruction', async context => {
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-idempotency-test-'));
  context.after(() => rmSync(directory, { recursive: true, force: true }));
  const { manager, drivers } = fixture(undefined, new SessionStore(directory));
  await manager.command('link');
  const [driver] = drivers;
  driver.emit('ready', '967777123456');
  let providerCalls = 0;
  driver.send = async () => { providerCalls += 1; throw new Error('fixture outcome unknown'); };
  const message = { customerMessageId: 404, recipient: 'fixture-recipient', text: 'fixture message' };

  await assert.rejects(manager.send(message), { code: 'SEND_UNCONFIRMED', status: 502 });
  const restored = new SessionManager(() => assert.fail('Replay must not initialize a driver'), new SessionStore(directory));
  await assert.rejects(restored.send(message), { code: 'SEND_UNCONFIRMED', status: 502 });
  await assert.rejects(restored.send({ ...message, text: 'changed' }), { code: 'IDEMPOTENCY_CONFLICT' });
  assert.equal(providerCalls, 1);
});

test('idempotency never calls the provider if the reservation cannot be saved', async () => {
  let canWrite = false;
  const store = {
    read: () => ({ linked: true, connect: false, loggedOut: false }),
    write: () => { if (!canWrite) throw new Error('test state write failed'); },
  };
  const manager = new SessionManager(() => assert.fail('Unexpected driver creation'), store);
  manager.state = 'Connected';
  let providerCalls = 0;
  manager.driver = { send: async () => { providerCalls += 1; return 'wamid.reserved'; } };
  const message = { customerMessageId: 406, recipient: 'fixture-recipient', text: 'fixture message' };
  await assert.rejects(manager.send(message), { message: 'test state write failed' });
  assert.equal(providerCalls, 0);
  canWrite = true;
  assert.equal((await manager.send(message)).providerMessageId, 'wamid.reserved');
  assert.equal(providerCalls, 1);
});

test('idempotency rejects a legacy provider mapping with no verifiable fingerprint', async () => {
  const { manager } = fixture({ linked: true, connect: false, providerIdsByCustomerMessageId: { 405: 'wamid.legacy' } });
  await assert.rejects(manager.send({ customerMessageId: 405, text: 'fixture message' }), { code: 'IDEMPOTENCY_CONFLICT' });
  assert.equal(manager.providerIdStatus(405).providerMessageId, 'wamid.legacy');
});

test('direct send result accepts only result.id._serialized', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 20;
  driver.client = { sendMessage: async () => ({
    id: { _serialized: 'wamid.direct.offical' },
    message: { id: { _serialized: 'wamid.wrapped.ignored' } },
  }) };

  assert.equal(await driver.send({ recipient: '967777123456', text: 'direct' }), 'wamid.direct.offical');

  driver.client = { sendMessage: async () => ({
    message: { id: { _serialized: 'wamid.wrapped.official' } },
  }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'wrapped' }), 'wamid.wrapped.official');

  driver.client = { sendMessage: async () => ({ id: { _serialized: '   ' } }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'empty' }), null);

  driver.client = { sendMessage: async () => ({ id: { _serialized: 'customer-id-33' } }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'correlation-id-not-provider-id' }), null);

  driver.client = { sendMessage: async () => ({ id: { id: 'not-serialized-provider-id' } }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'id-only' }), null);

  driver.client = { sendMessage: async () => ({
    id: {
      fromMe: true,
      remote: { _serialized: '967777123456@c.us' },
      id: '3EB0actual123',
      _serialized: 'true_967777123456@c.us_3EB0actual123',
    },
  }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'installed-package-shape' }), 'true_967777123456@c.us_3EB0actual123');

  driver.client = { sendMessage: async () => ({
    id: {
      fromMe: true,
      remote: { _serialized: '967777123456@c.us' },
      id: '3EB0dollar1',
      $1: 'wamid.dollar1.official',
    },
  }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'dollar1-package-shape' }), 'wamid.dollar1.official');
});

test('message_create rejects fromMe=false, wrong recipient, and wrong text', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 20;
  const client = new EventEmitter();
  client.sendMessage = async () => ({ id: { fromMe: true } });
  driver.client = client;

  const sendPromise = driver.send({
    recipient: '967777123456',
    text: 'official-only',
    customerMessageId: 33,
  });
  client.emit('message_create', {
    fromMe: false,
    body: 'official-only',
    to: { _serialized: '967777123456@c.us' },
    id: { _serialized: 'wamid.from-incoming' },
  });
  client.emit('message_create', {
    fromMe: true,
    body: 'official-only',
    to: { _serialized: '967777111111@c.us' },
    id: { _serialized: 'wamid.wrong-recipient' },
  });
  client.emit('message_create', {
    fromMe: true,
    body: 'different-text',
    to: { _serialized: '967777123456@c.us' },
    id: { _serialized: 'wamid.wrong-text' },
  });

  assert.equal(await sendPromise, null);
});

test('correlation and customer message ids are not provider ids', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 20;
  driver.client = { sendMessage: async () => ({ id: { id: 'customer-id-33' } }) };

  const result = await driver.send({
    recipient: '967777123456',
    text: 'correlation-only',
    customerMessageId: 33,
  });

  assert.equal(result, null);
});

test('web driver waits for the official message_create event when the direct send result has no trusted provider id', async () => {
  const driver = new WebDriver('test-data');
  const client = new EventEmitter();
  client.sendMessage = async () => ({ id: { fromMe: true }, body: 'hello' });
  driver.client = client;

  const sendPromise = driver.send({ recipient: '967777123456', text: 'hello' });
  client.emit('message_create', {
    fromMe: true,
    body: 'hello',
    to: { _serialized: '967777123456@c.us' },
    id: { fromMe: true, remote: { _serialized: '967777123456@c.us' }, id: 'confirmed-remote-id', _serialized: 'wamid.event.confirmed' },
  });

  assert.equal(await sendPromise, 'wamid.event.confirmed');
});

test('web driver only accepts trusted provider ids for ack mapping and ignores duplicate or wrong ack ids', async () => {
  const driver = new WebDriver('test-data');
  const client = new EventEmitter();
  client.sendMessage = async () => ({
    id: { fromMe: true, remote: { _serialized: '967777123456@c.us' }, id: 'ack-target-id', _serialized: 'wamid.ack.target' },
    body: 'hello',
  });
  driver.client = client;

  const sendPromise = driver.send({ recipient: '967777123456', text: 'hello' });
  client.emit('message_create', {
    fromMe: true,
    body: 'hello',
    to: { _serialized: '967777123456@c.us' },
    id: { fromMe: true, remote: { _serialized: '967777123456@c.us' }, id: 'ack-target-id', _serialized: 'wamid.ack.target' },
  });

  const providerId = await sendPromise;
  assert.equal(providerId, 'wamid.ack.target');
  assert.equal(driver.knownProviderIds.has(providerId), true);

  client.emit('message_ack', { id: { fromMe: true, remote: { _serialized: '967777123456@c.us' }, id: 'wrong-id', _serialized: 'wamid.wrong' } }, 3);
  assert.equal(driver.knownProviderIds.get(providerId).ackLevel, null);

  client.emit('message_ack', { id: { fromMe: true, remote: { _serialized: '967777123456@c.us' }, id: 'ack-target-id', _serialized: 'wamid.ack.target' } }, 3);
  assert.equal(driver.knownProviderIds.get(providerId).ackLevel, 3);

  client.emit('message_ack', { id: { fromMe: true, remote: { _serialized: '967777123456@c.us' }, id: 'ack-target-id', _serialized: 'wamid.ack.target' } }, 3);
  assert.equal(driver.knownProviderIds.get(providerId).ackLevel, 3);
});

test('web driver resolves send from an early trusted message_ack without message_create', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 100;
  const client = new EventEmitter();
  client.sendMessage = async () => undefined;
  driver.client = client;

  const sendPromise = driver.send({
    recipient: '967777123456',
    text: 'ack-only confirmation',
    customerMessageId: 74,
  });
  client.emit('message_ack', {
    fromMe: true,
    body: 'ack-only confirmation',
    to: { _serialized: '967777123456@c.us' },
    _data: {
      id: {
        fromMe: true,
        remote: { _serialized: '967777123456@c.us' },
        id: 'ack-only-target-id',
        _serialized: 'wamid.ack.only',
      },
    },
  }, 1);

  assert.equal(await sendPromise, 'wamid.ack.only');
  assert.equal(driver.knownProviderIds.has('wamid.ack.only'), true);
});

test('web driver accepts an early outgoing message_create event when it arrives before the pending confirmation request is registered', async () => {
  const driver = new WebDriver('test-data');
  const client = new EventEmitter();
  client.sendMessage = async () => {
    client.emit('message_create', {
      fromMe: true,
      body: 'race',
      to: { _serialized: '967777123456@c.us' },
      id: { fromMe: true, remote: { _serialized: '967777123456@c.us' }, id: 'race-confirmed-id', _serialized: 'wamid.race.confirmed' },
    });
    return { id: { fromMe: true }, body: 'race' };
  };
  driver.client = client;

  assert.equal(await driver.send({ recipient: '967777123456', text: 'race' }), 'wamid.race.confirmed');
});

test('web driver supports the installed whatsapp-web.js message contract and blocks unconfirmed sends', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 20;
  driver.client = {
    sendMessage: async () => ({
      id: { _serialized: 'wamid.1', id: 'remote-id-valid' },
      body: 'ok',
    }),
  };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'hello' }), 'wamid.1');

  driver.client.sendMessage = async () => ({ id: { id: 'fallback-id' } });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'hello' }), null);

  driver.client.sendMessage = async () => ({ id: {} });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'hello' }), null);

  let mediaCall;
  driver.client.sendMessage = async (...args) => {
    mediaCall = args;
    return { id: { _serialized: 'wamid.media', id: 'media-id' }, body: 'ok' };
  };
  const mediaPayload = {
    mimeType: 'image/png',
    base64: Buffer.from([137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4]).toString('base64'),
    filename: 'valid.png',
  };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'hello-image', media: mediaPayload }), 'wamid.media');
  assert.equal(mediaCall[0], '967777123456@c.us');
  assert.equal(mediaCall[1].constructor.name, 'MessageMedia');
  assert.equal(mediaCall[1].filename, 'valid.png');
  assert.equal(mediaCall[2].caption, 'hello-image');
  assert.equal(mediaCall[2].sendSeen, false);
  assert.equal(mediaCall[2].waitUntilMsgSent, true);

  driver.client.sendMessage = async () => ({
    id: {
      fromMe: false,
      remote: { _serialized: '967777123456@c.us' },
      id: 'media-message-123',
    },
    body: 'ok',
  });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'hello-image', media: mediaPayload }), null);

  const manager = new SessionManager(() => ({
    initialize: async () => {},
    destroy: async () => {},
    logout: async () => {},
    send: async () => null,
    on: () => {},
  }), { read: () => ({ linked: true, connect: true, loggedOut: false }), write: () => {} });
  const session = manager;
  session.state = 'Connected';
  session.driver = { send: async () => null };
  await assert.rejects(session.send({ text: 'final' }), { code: 'SEND_UNCONFIRMED' });
  assert.equal(session.status().lastError, 'SEND_UNCONFIRMED');
  assert.equal(session.status().readyToSend, false);
  assert.equal(session.busy, false);
  assert.equal(session.activeSend.size, 0);

  session.driver = { send: async () => { throw new Error('secret post-send exception'); } };
  await assert.rejects(session.send({ text: 'final' }), { code: 'SEND_UNCONFIRMED' });
  assert.equal(session.status().lastError, 'SEND_UNCONFIRMED');
  assert.equal(JSON.stringify(session.status()).includes('secret'), false);
});

test('customer message id correlates early replay without cross-correlation', async () => {
  const driver = new WebDriver('test-data');
  const client = new EventEmitter();
  driver.client = client;

  client.sendMessage = async () => ({ id: { fromMe: true } });
  const first = driver.send({ recipient: '967777123456', text: 'same text', customerMessageId: 33 });
  client.emit('message_create', {
    fromMe: true,
    body: 'same text',
    to: { _serialized: '967777123456@c.us' },
    id: { fromMe: true, id: 'provider-33', _serialized: 'wamid.provider-33' },
  });
  assert.equal(await first, 'wamid.provider-33');
  assert.equal(driver.knownProviderIds.has('wamid.provider-33'), true);
  assert.equal(driver.recentOfficialMessageCreates.some(item => item.providerMessageId === 'wamid.provider-33'), false);
});

test('send exception is recovered only when an official message_create follows', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 20;
  const client = new EventEmitter();
  client.sendMessage = async () => { throw new TypeError('post-send exception'); };
  driver.client = client;

  const sendPromise = driver.send({
    recipient: '967777123456',
    text: 'post-send official',
    customerMessageId: 73,
  });
  client.emit('message_create', {
    fromMe: true,
    body: 'post-send official',
    to: { _serialized: '967777123456@c.us' },
    id: { _serialized: 'wamid.post-send.official' },
  });

  assert.equal(await sendPromise, 'wamid.post-send.official');
});

test('pending sendMessage call accepts a later official event and times out without proof', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 20;
  const client = new EventEmitter();
  let resolveSendCall;
  client.sendMessage = () => new Promise(resolve => { resolveSendCall = resolve; });
  driver.client = client;

  const confirmed = driver.send({
    recipient: '967777123456',
    text: 'event-wins-before-send-return',
    customerMessageId: 74,
  });
  client.emit('message_create', {
    fromMe: true,
    body: 'event-wins-before-send-return',
    to: { _serialized: '967777123456@c.us' },
    id: { fromMe: true, remote: { _serialized: '967777123456@c.us' }, id: 'pending-return-id', _serialized: 'wamid.pending.return' },
  });
  assert.equal(await confirmed, 'wamid.pending.return');
  assert.equal(typeof resolveSendCall, 'function');

  const unconfirmedDriver = new WebDriver('test-data');
  unconfirmedDriver.confirmationTimeoutMs = 20;
  unconfirmedDriver.client = {
    sendMessage: () => new Promise(() => {}),
  };
  assert.equal(await unconfirmedDriver.send({ recipient: '967777123456', text: 'no-proof-pending' }), null);
  assert.equal(unconfirmedDriver.lastSendCallState, 'pending');
});

test('concurrent same-text sends are not correlated across customer ids', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 20;
  const client = new EventEmitter();
  client.sendMessage = async () => ({ id: { fromMe: true } });
  driver.client = client;

  const first = driver.send({ recipient: '967777123456', text: 'same text', customerMessageId: 81 });
  const second = driver.send({ recipient: '967777123456', text: 'same text', customerMessageId: 82 });

  assert.equal(await second, null);
  client.emit('message_create', {
    fromMe: true,
    body: 'same text',
    to: { _serialized: '967777123456@c.us' },
    id: { _serialized: 'wamid.same-text.81' },
  });
  assert.equal(await first, 'wamid.same-text.81');
});

test('provider id extraction supports official nested shapes and remote variants', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 20;

  driver.client = { sendMessage: async () => ({ id: { '$1': 'wamid.dollar' } }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'dollar' }), 'wamid.dollar');

  driver.client = { sendMessage: async () => ({ _data: { id: { _serialized: 'wamid.data.serialized' } } }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'data-serialized' }), 'wamid.data.serialized');

  driver.client = { sendMessage: async () => ({ data: { id: { _serialized: 'wamid.data.nested' } } }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'data-nested' }), 'wamid.data.nested');

  driver.client = { sendMessage: async () => ({ data: { id: 'wamid.data.string' } }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'data-string' }), 'wamid.data.string');

  driver.client = { sendMessage: async () => ({ id: { fromMe: true, remote: '967777123456@c.us', id: 'remote-string-id' } }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'remote-string' }), 'true_967777123456@c.us_remote-string-id');

  driver.client = { sendMessage: async () => ({ id: { fromMe: true, remote: { _serialized: '967777123456@c.us' }, id: 'remote-object-id' } }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'remote-object' }), 'true_967777123456@c.us_remote-object-id');

  driver.client = { sendMessage: async () => ({ id: { fromMe: true, remote: { toString: () => '967777123456@c.us' }, id: 'remote-wid-id' } }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'remote-wid' }), 'true_967777123456@c.us_remote-wid-id');
});

test('provider id extraction rejects fake and non-official id shapes', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 20;
  const client = new EventEmitter();
  client.sendMessage = async () => ({ id: { _serialized: 'test' } });
  driver.client = client;

  assert.equal(await driver.send({ recipient: '967777123456', text: 'fake-id' }), null);

  client.sendMessage = async () => ({ id: { _serialized: 'mock' } });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'mock-id' }), null);

  client.sendMessage = async () => ({ data: { id: { _serialized: 'wamid.data.safe' } } });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'data-id' }), 'wamid.data.safe');

  client.sendMessage = async () => ({ message: { id: { _serialized: 'wamid.message.safe' } } });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'message-id' }), 'wamid.message.safe');
});

test('successful recovery clears only SEND_UNCONFIRMED and preserves real session errors', () => {
  const { manager, drivers } = fixture();
  manager.state = 'Connected';
  manager.currentNumber = '967777123456';
  manager.saved.linked = true;
  manager.lastError = 'SEND_UNCONFIRMED';

  manager.providerIdsByCustomerMessageId.set('33', 'wamid.provider-33');
  manager.driver = {
    getAckStatus: () => ({ providerMessageId: 'wamid.provider-33', ackLevel: 2, status: 'Delivered', occurredAtUtc: '2026-11-22T00:00:00Z' }),
  };
  assert.equal(manager.providerIdStatus(33)?.status, 'Delivered');
  assert.equal(manager.status().lastError, null);

  manager.lastError = 'SESSION_CONNECTION_FAILED';
  assert.equal(manager.providerIdStatus(33)?.status, 'Delivered');
  assert.equal(manager.status().lastError, 'SESSION_CONNECTION_FAILED');
});

test('small text formatting differences and Arabic formatting do not reject an official event', async () => {
  const driver = new WebDriver('test-data');
  driver.confirmationTimeoutMs = 40;
  const client = new EventEmitter();
  client.sendMessage = async () => ({ id: { fromMe: true } });
  driver.client = client;

  const sendPromise = driver.send({ recipient: '967777123456', text: 'دفعـة\r\nالعميل  ', customerMessageId: 75 });
  client.emit('message_create', {
    fromMe: true,
    body: 'دفعة العميل',
    to: { _serialized: '967777123456@c.us' },
    id: { _serialized: 'wamid.formatting-safe' },
  });

  assert.equal(await sendPromise, 'wamid.formatting-safe');
});

test('provider-id mapping is saved only when the active fingerprint exists', async () => {
  const { manager, drivers } = fixture();
  await manager.command('link');
  drivers[0].emit('ready', '967777123456');

  drivers[0].emit('provider-id', 'wamid.orphan', 76);
  assert.equal(manager.providerIdStatus(76), null);

  let providerCalls = 0;
  drivers[0].send = async () => {
    providerCalls += 1;
    drivers[0].emit('provider-id', 'wamid.fingerprinted', 76);
    return 'wamid.fingerprinted';
  };
  assert.deepEqual(
    await manager.send({ customerMessageId: 76, recipient: '967777123456', text: 'fingerprint proof' }),
    { outcome: 'Sent', providerMessageId: 'wamid.fingerprinted', retryable: false }
  );
  assert.equal(providerCalls, 1);
  assert.equal(manager.providerIdStatus(76).providerMessageId, 'wamid.fingerprinted');
  assert.equal(manager.busy, false);
  assert.equal(manager.activeSend.size, 0);
});

test('gateway send logs are tagged and safe when the send is unconfirmed', async () => {
  const originalError = console.error;
  const messages = [];
  console.error = (...args) => { messages.push(args.join(' ')); };

  try {
    const manager = new SessionManager(() => ({
      initialize: async () => {},
      destroy: async () => {},
      logout: async () => {},
      send: async () => null,
      on: () => {},
    }), { read: () => ({ linked: true, connect: true, loggedOut: false }), write: () => {} });
    manager.state = 'Connected';
    manager.driver = { send: async () => null };

    await assert.rejects(manager.send({ text: 'final message' }), { code: 'SEND_UNCONFIRMED' });
    const combined = messages.join('\n');
    assert.match(combined, /LOCAL_WA_SAFE_OBSERVABILITY/);
    assert.doesNotMatch(combined, /final message|secret|token|password|967777123456/);
  } finally {
    console.error = originalError;
  }
});

test('web driver captures safe send diagnostics for all required send outcomes', async () => {
  const driver = new WebDriver('test-data');

  driver.client = { sendMessage: async () => ({
    id: { _serialized: 'wamid.1', id: 'remote-id-valid' },
    body: 'ok',
  }) };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'hello' }), 'wamid.1');
  assert.equal(driver.lastSendDiagnostics.SEND_MESSAGE_RETURNED, 'YES');
  assert.equal(driver.lastSendDiagnostics.RETURN_OBJECT_TYPE, 'object');
  assert.equal(driver.lastSendDiagnostics.MESSAGE_ID_PRESENT, 'YES');
  assert.equal(driver.lastSendDiagnostics.MESSAGE_ID_SERIALIZED_PRESENT, 'YES');
  assert.equal(driver.lastSendDiagnostics.MESSAGE_ID_ID_PRESENT, 'YES');
  assert.equal(driver.lastSendDiagnostics.EXTRACTED_PROVIDER_ID_PRESENT, 'YES');
  assert.equal(driver.lastSendDiagnostics.SEND_EXCEPTION_TYPE, null);

  driver.confirmationTimeoutMs = 20;
  driver.client.sendMessage = async () => { throw new TypeError('send failed'); };
  assert.equal(await driver.send({ recipient: '967777123456', text: 'boom' }), null);
  assert.equal(driver.lastSendDiagnostics.SEND_MESSAGE_RETURNED, 'NO');
  assert.equal(driver.lastSendDiagnostics.RETURN_OBJECT_TYPE, 'null');
  assert.equal(driver.lastSendDiagnostics.MESSAGE_ID_PRESENT, 'NO');
  assert.equal(driver.lastSendDiagnostics.SEND_EXCEPTION_TYPE, 'TypeError');

  driver.client.sendMessage = async () => ({ body: 'ok' });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'missing' }), null);
  assert.equal(driver.lastSendDiagnostics.MESSAGE_ID_PRESENT, 'NO');
  assert.equal(driver.lastSendDiagnostics.EXTRACTED_PROVIDER_ID_PRESENT, 'NO');

  driver.client.sendMessage = async () => ({ id: { _serialized: 'wamid.x' } });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'serialized' }), 'wamid.x');
  assert.equal(driver.lastSendDiagnostics.MESSAGE_ID_SERIALIZED_PRESENT, 'YES');

  driver.client.sendMessage = async () => ({ id: { id: 'wamid.valid-id' } });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'id-only' }), 'wamid.valid-id');
  assert.equal(driver.lastSendDiagnostics.MESSAGE_ID_ID_PRESENT, 'YES');
  assert.equal(driver.lastSendDiagnostics.EXTRACTED_PROVIDER_ID_PRESENT, 'YES');

  driver.client.sendMessage = async () => ({ id: { id: 'placeholder', _serialized: 'placeholder' } });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'placeholder' }), null);
  assert.equal(driver.lastSendDiagnostics.EXTRACTED_PROVIDER_ID_PRESENT, 'NO');

  driver.client.sendMessage = async () => ({ id: { fromMe: true, remote: { _serialized: '967777123456@c.us' }, id: 'safe-proof' } });
  assert.equal(await driver.send({ recipient: '967777123456', text: 'proof' }), 'true_967777123456@c.us_safe-proof');
  assert.equal(driver.lastSendDiagnostics.EXTRACTED_PROVIDER_ID_PRESENT, 'YES');

  const serialized = JSON.stringify(driver.lastSendDiagnostics);
  assert.equal(serialized.includes('967777123456'), false);
  assert.equal(serialized.includes('secret'), false);
  assert.equal(serialized.includes('text'), false);
  assert.equal(serialized.includes('token'), false);
});