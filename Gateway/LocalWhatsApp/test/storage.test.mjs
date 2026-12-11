import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, rmSync, readdirSync, readFileSync, statSync, lstatSync, readlinkSync, mkdirSync, chmodSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { acquireInstanceLock, dataDirectory, protectDirectory, validateLinuxStorageDirectory, SessionStore, gatewayToken } from '../src/storage.mjs';

test('protectDirectory accepts an existing directory and creates a missing directory', context => {
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-protect-test-'));
  context.after(() => rmSync(directory, { recursive: true, force: true }));

  const existing = join(directory, 'existing');
  mkdirSync(existing, { mode: 0o700 });
  protectDirectory(existing);
  assert.equal(lstatSync(existing).isDirectory(), true);

  const missing = join(directory, 'missing');
  assert.throws(() => lstatSync(missing), { code: 'ENOENT' });
  protectDirectory(missing);
  assert.equal(lstatSync(missing).isDirectory(), true);
  if (process.platform === 'linux') assert.equal(statSync(missing).mode & 0o777, 0o700);
});

test('protectDirectory rejects an existing directory link without changing the target', context => {
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-protect-test-'));
  context.after(() => rmSync(directory, { recursive: true, force: true }));

  const target = join(directory, 'target');
  mkdirSync(target, { mode: 0o700 });
  const marker = join(target, 'marker');
  writeFileSync(marker, 'unchanged');
  const link = join(directory, 'link');
  symlinkSync(target, link, process.platform === 'win32' ? 'junction' : 'dir');
  const linkTarget = readlinkSync(link);

  assert.throws(() => protectDirectory(link), { message: 'UNSAFE_STORAGE_PATH' });
  assert.equal(readlinkSync(link), linkTarget);
  assert.equal(readFileSync(marker, 'utf8'), 'unchanged');
});

test('protectDirectory rejects a dangling directory link without creating its target', context => {
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-protect-test-'));
  context.after(() => rmSync(directory, { recursive: true, force: true }));

  const target = join(directory, 'missing');
  const link = join(directory, 'link');
  symlinkSync(target, link, process.platform === 'win32' ? 'junction' : 'dir');
  const linkTarget = readlinkSync(link);

  assert.throws(() => protectDirectory(link), { message: 'UNSAFE_STORAGE_PATH' });
  assert.equal(readlinkSync(link), linkTarget);
  assert.throws(() => lstatSync(target), { code: 'ENOENT' });
});

const tokenEnvironment = 'YASIN_WORKSHOP_LOCAL_WHATSAPP_GATEWAY_TOKEN';
const fixtureToken = 'a7'.repeat(32);

function setTokenEnvironment(context, value) {
  const previousToken = process.env[tokenEnvironment];
  context.after(() => {
    if (previousToken === undefined) delete process.env[tokenEnvironment];
    else process.env[tokenEnvironment] = previousToken;
  });
  if (value === undefined) delete process.env[tokenEnvironment];
  else process.env[tokenEnvironment] = value;
}

function linuxTokenDirectory(context, value) {
  const platform = Object.getOwnPropertyDescriptor(process, 'platform');
  Object.defineProperty(process, 'platform', { value: 'linux' });
  context.after(() => Object.defineProperty(process, 'platform', platform));
  setTokenEnvironment(context, value);
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-token-test-'));
  context.after(() => rmSync(directory, { recursive: true, force: true }));
  return directory;
}

test('Windows Gateway Token stays file-backed and ignores the Linux Environment value', { skip: process.platform !== 'win32' }, context => {
  setTokenEnvironment(context, fixtureToken);
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-storage-test-'));
  context.after(() => rmSync(directory, { recursive: true }));
  protectDirectory(directory);
  const store = new SessionStore(directory);
  assert.deepEqual(store.read(), { linked: false, connect: false, loggedOut: false });
  store.write({ linked: true, connect: true, loggedOut: false });
  assert.deepEqual(new SessionStore(directory).read(), { linked: true, connect: true, loggedOut: false });
  assert.throws(() => gatewayToken(directory), { code: 'ENOENT' });
  const token = gatewayToken(directory, true);
  assert.equal(/^[a-f0-9]{64}$/.test(token), true);
  assert.equal(token !== fixtureToken, true);
  assert.equal(readFileSync(join(directory, 'gateway-token'), 'utf8').trim() === token, true);
  assert.equal(gatewayToken(directory) === token, true);
  assert.equal(readFileSync(join(directory, 'state.json'), 'utf8').includes(token), false);
  store.write({ linked: true, connect: false, loggedOut: false });
  assert.equal(new SessionStore(directory).read().connect, false);
  protectDirectory(directory);
  assert.equal(gatewayToken(directory) === token, true);
  assert.equal(new SessionStore(directory).read().connect, false);
});

test('Linux Gateway Token uses Environment as-is and writes no files even with create enabled', context => {
  const directory = linuxTokenDirectory(context, fixtureToken);
  assert.equal(gatewayToken(directory, true) === fixtureToken, true);
  assert.equal(gatewayToken(directory) === fixtureToken, true);
  assert.deepEqual(readdirSync(directory), []);
});

for (const [label, value] of [['missing', undefined], ['empty', ''], ['invalid', 'z'.repeat(64)], ['padded', ` ${fixtureToken} `]]) {
  test(`Linux Gateway Token fails closed for a ${label} Environment value without writing files`, context => {
    const directory = linuxTokenDirectory(context, value);
    let diagnostic;
    try { gatewayToken(directory, true); }
    catch (error) { diagnostic = error.message; }
    assert.equal(diagnostic === 'INVALID_GATEWAY_TOKEN', true);
    assert.deepEqual(readdirSync(directory), []);
  });
}

test('Linux storage directory and private files use POSIX permissions', { skip: process.platform !== 'linux' }, context => {
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-linux-storage-test-'));
  context.after(() => rmSync(directory, { recursive: true, force: true }));
  process.env.YASIN_WORKSHOP_LOCAL_WHATSAPP_DATA_DIRECTORY = directory;
  context.after(() => delete process.env.YASIN_WORKSHOP_LOCAL_WHATSAPP_DATA_DIRECTORY);

  assert.equal(dataDirectory(), directory);
  protectDirectory(directory);
  assert.equal(statSync(directory).mode & 0o777, 0o700);

  const store = new SessionStore(directory);
  store.write({ linked: true, connect: true, loggedOut: false });
  assert.equal(statSync(join(directory, 'state.json')).mode & 0o777, 0o600);

  const firstLock = acquireInstanceLock(directory);
  assert.throws(() => acquireInstanceLock(directory), /INSTANCE_LOCKED/);
  firstLock.close();
  const secondLock = acquireInstanceLock(directory);
  secondLock.close();
});

test('Linux storage rejects empty, relative and unsafe paths', { skip: process.platform !== 'linux' }, () => {
  delete process.env.YASIN_WORKSHOP_LOCAL_WHATSAPP_DATA_DIRECTORY;
  assert.throws(() => dataDirectory(), /LINUX_STORAGE_DIRECTORY_REQUIRED/);

  process.env.YASIN_WORKSHOP_LOCAL_WHATSAPP_DATA_DIRECTORY = 'relative/data';
  assert.throws(() => dataDirectory(), /LINUX_STORAGE_DIRECTORY_REQUIRED/);
  delete process.env.YASIN_WORKSHOP_LOCAL_WHATSAPP_DATA_DIRECTORY;
});

test('Linux storage rejects unsafe permissions, ownership, and symbolic links', { skip: process.platform !== 'linux' }, context => {
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-linux-security-test-'));
  context.after(() => rmSync(directory, { recursive: true, force: true }));

  chmodSync(directory, 0o777);
  assert.throws(() => validateLinuxStorageDirectory(directory), /LINUX_STORAGE_PERMISSIONS_UNSAFE/);

  chmodSync(directory, 0o700);
  if (typeof process.getuid === 'function') {
    assert.throws(() => validateLinuxStorageDirectory(directory, process.getuid() + 1000), /LINUX_STORAGE_OWNERSHIP_INVALID/);
  }

  const authDirectory = join(directory, 'auth');
  mkdirSync(authDirectory);
  chmodSync(authDirectory, 0o777);
  assert.throws(() => protectDirectory(directory), /LINUX_STORAGE_PERMISSIONS_UNSAFE/);

  chmodSync(authDirectory, 0o700);
  const state = join(directory, 'state.json');
  rmSync(state, { force: true });
  symlinkSync(join(directory, 'missing-state-target'), state);
  assert.throws(() => new SessionStore(directory).write({ linked: true, connect: true, loggedOut: false }), /UNSAFE_SESSION_STORAGE_PATH/);
});

function confirmedState(overrides = {}) {
  return {
    linked: true,
    connect: true,
    loggedOut: false,
    sendFingerprintsByCustomerMessageId: { '501': 'a'.repeat(64) },
    sendFingerprintCreatedAtUtcByCustomerMessageId: { '501': '2026-12-01T11:59:00.000Z' },
    providerIdsByCustomerMessageId: { '501': 'wamid.retention.501' },
    providerIdConfirmedAtUtcByCustomerMessageId: { '501': '2026-12-01T11:59:59.999Z' },
    ackByProviderId: {
      'wamid.retention.501': { providerMessageId: 'wamid.retention.501', ackLevel: 3, status: 'Delivered', occurredAtUtc: '2026-12-01T11:59:59.999Z' },
    },
    ...overrides,
  };
}

function retentionFixture(context) {
  const directory = mkdtempSync(join(tmpdir(), 'yasin-workshop-wa-retention-test-'));
  context.after(() => rmSync(directory, { recursive: true, force: true }));
  return { directory, store: new SessionStore(directory), now: Date.parse('2026-12-11T12:00:00.000Z') };
}

test('startup cleanup removes confirmed messages older than 10 complete days', context => {
  const { directory, store, now } = retentionFixture(context);
  store.write(confirmedState());

  assert.deepEqual(store.read(now), { linked: true, connect: true, loggedOut: false });
  assert.deepEqual(JSON.parse(readFileSync(join(directory, 'state.json'), 'utf8')), {
    linked: true,
    connect: true,
    loggedOut: false,
  });
});

test('startup cleanup preserves confirmed messages at or below 10 days', context => {
  const { store, now } = retentionFixture(context);
  store.write(confirmedState({
    providerIdConfirmedAtUtcByCustomerMessageId: { '501': '2026-12-01T12:00:00.000Z' },
  }));

  const read = store.read(now);
  assert.equal(read.providerIdsByCustomerMessageId['501'], 'wamid.retention.501');
  assert.equal(read.ackByProviderId['wamid.retention.501'].status, 'Delivered');
  assert.equal(read.providerIdConfirmedAtUtcByCustomerMessageId['501'], '2026-12-01T12:00:00.000Z');
});

test('startup cleanup preserves unconfirmed messages regardless of timestamp', context => {
  const { store, now } = retentionFixture(context);
  store.write(confirmedState({
    ackByProviderId: {
      'wamid.retention.501': { providerMessageId: 'wamid.retention.501', ackLevel: 0, status: 'Sent', occurredAtUtc: '2026-01-01T00:00:00.000Z' },
    },
  }));

  const read = store.read(now);
  assert.equal(read.providerIdsByCustomerMessageId['501'], 'wamid.retention.501');
  assert.equal(read.sendFingerprintsByCustomerMessageId['501'], 'a'.repeat(64));
});

test('startup cleanup preserves legacy records without provider confirmation time', context => {
  const { store, now } = retentionFixture(context);
  store.write(confirmedState({ providerIdConfirmedAtUtcByCustomerMessageId: undefined }));

  const read = store.read(now);
  assert.equal(read.providerIdsByCustomerMessageId['501'], 'wamid.retention.501');
  assert.equal(read.ackByProviderId['wamid.retention.501'].status, 'Delivered');
});

test('cleanup deletes fingerprint, provider link, ACK, and technical timestamps together', context => {
  const { store, now } = retentionFixture(context);
  store.write(confirmedState());

  store.read(now);
  const persisted = JSON.parse(readFileSync(store.path, 'utf8'));
  assert.equal(Object.hasOwn(persisted, 'sendFingerprintsByCustomerMessageId'), false);
  assert.equal(Object.hasOwn(persisted, 'sendFingerprintCreatedAtUtcByCustomerMessageId'), false);
  assert.equal(Object.hasOwn(persisted, 'providerIdsByCustomerMessageId'), false);
  assert.equal(Object.hasOwn(persisted, 'providerIdConfirmedAtUtcByCustomerMessageId'), false);
  assert.equal(Object.hasOwn(persisted, 'ackByProviderId'), false);
});

test('startup cleanup does not rewrite state when no record is eligible', context => {
  const { store, now } = retentionFixture(context);
  store.write(confirmedState({
    providerIdConfirmedAtUtcByCustomerMessageId: { '501': '2026-12-01T12:00:00.000Z' },
  }));
  let writeCount = 0;
  const originalWrite = store.write.bind(store);
  store.write = value => {
    writeCount += 1;
    originalWrite(value);
  };

  store.read(now);
  assert.equal(writeCount, 0);
});

test('startup cleanup preserves WhatsApp session and provider link state after re-read', context => {
  const { store, now } = retentionFixture(context);
  store.write(confirmedState({
    sendFingerprintsByCustomerMessageId: {
      '501': 'a'.repeat(64),
      '502': 'b'.repeat(64),
    },
    sendFingerprintCreatedAtUtcByCustomerMessageId: {
      '501': '2026-12-01T11:59:00.000Z',
      '502': '2026-12-10T12:00:00.000Z',
    },
    providerIdsByCustomerMessageId: {
      '501': 'wamid.retention.501',
      '502': 'wamid.recent.502',
    },
    providerIdConfirmedAtUtcByCustomerMessageId: {
      '501': '2026-12-01T11:59:59.999Z',
      '502': '2026-12-10T12:00:00.000Z',
    },
    ackByProviderId: {
      'wamid.retention.501': { providerMessageId: 'wamid.retention.501', ackLevel: 3, status: 'Delivered', occurredAtUtc: '2026-12-01T11:59:59.999Z' },
      'wamid.recent.502': { providerMessageId: 'wamid.recent.502', ackLevel: 2, status: 'Delivered', occurredAtUtc: '2026-12-10T12:00:00.000Z' },
    },
  }));

  const read = store.read(now);
  assert.equal(read.linked, true);
  assert.equal(read.connect, true);
  assert.equal(read.loggedOut, false);
  assert.equal(read.providerIdsByCustomerMessageId['502'], 'wamid.recent.502');
  assert.equal(read.ackByProviderId['wamid.recent.502'].status, 'Delivered');
  assert.equal(Object.hasOwn(read.providerIdsByCustomerMessageId, '501'), false);
});