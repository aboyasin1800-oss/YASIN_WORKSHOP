import { mkdirSync, readFileSync, writeFileSync, renameSync, lstatSync, existsSync, chmodSync, openSync, closeSync, unlinkSync } from 'node:fs';
import { join, resolve, isAbsolute } from 'node:path';
import { randomBytes } from 'node:crypto';
import { execFileSync } from 'node:child_process';

export function dataDirectory() {
  if (process.platform === 'win32') {
    if (!process.env.LOCALAPPDATA) throw new Error('WINDOWS_STORAGE_REQUIRED');
    return join(process.env.LOCALAPPDATA, 'YASIN_WORKSHOP', 'LocalWhatsAppGateway');
  }

  if (process.platform !== 'linux') throw new Error('UNSUPPORTED_STORAGE_PLATFORM');
  const directory = process.env.YASIN_WORKSHOP_LOCAL_WHATSAPP_DATA_DIRECTORY;
  if (!directory || !isAbsolute(directory)) throw new Error('LINUX_STORAGE_DIRECTORY_REQUIRED');
  const uid = process.geteuid?.();
  if (typeof uid === 'number' && uid === 0) throw new Error('LINUX_GATEWAY_ROOT_FORBIDDEN');

  const resolved = resolve(directory);
  const gatewayRoot = resolve(process.cwd());
  if (resolved === gatewayRoot || resolved.startsWith(gatewayRoot + '/')) {
    throw new Error('LINUX_STORAGE_DIRECTORY_UNSAFE');
  }
  return resolved;
}

export function validateLinuxStorageDirectory(directory, expectedUid = process.getuid?.()) {
  if (process.platform !== 'linux') return;
  if (!isAbsolute(directory)) throw new Error('LINUX_STORAGE_DIRECTORY_REQUIRED');

  const uid = process.geteuid?.();
  if (typeof uid === 'number' && uid === 0) throw new Error('LINUX_GATEWAY_ROOT_FORBIDDEN');

  let info;
  try {
    info = lstatSync(directory);
  } catch (error) {
    if (error?.code === 'ENOENT') throw new Error('LINUX_STORAGE_DIRECTORY_REQUIRED');
    throw error;
  }
  if (info.isSymbolicLink()) throw new Error('UNSAFE_STORAGE_PATH');
  if (!info.isDirectory()) throw new Error('LINUX_STORAGE_DIRECTORY_UNSAFE');
  if (typeof expectedUid !== 'number' || typeof info.uid !== 'number') {
    throw new TypeError('LINUX_STORAGE_OWNERSHIP_UNAVAILABLE');
  }
  if (info.uid !== expectedUid) throw new Error('LINUX_STORAGE_OWNERSHIP_INVALID');

  const mode = info.mode & 0o777;
  if ((mode & 0o077) !== 0 || (mode & 0o700) !== 0o700) {
    throw new Error('LINUX_STORAGE_PERMISSIONS_UNSAFE');
  }
}

function lstatIfExists(path) {
  try {
    return lstatSync(path);
  } catch (error) {
    if (error?.code === 'ENOENT') return null;
    throw error;
  }
}

function validateLinuxSensitiveDirectory(path) {
  const info = lstatIfExists(path);
  if (!info) return;
  if (info.isSymbolicLink() || !info.isDirectory()) throw new Error('UNSAFE_SESSION_STORAGE_PATH');
  if (info.uid !== process.getuid?.()) throw new Error('LINUX_STORAGE_OWNERSHIP_INVALID');
  if ((info.mode & 0o777) !== 0o700) throw new Error('LINUX_STORAGE_PERMISSIONS_UNSAFE');
}

function validateLinuxSensitiveFile(path) {
  const info = lstatIfExists(path);
  if (!info) return;
  if (info.isSymbolicLink() || !info.isFile()) throw new Error('UNSAFE_SESSION_STORAGE_PATH');
  if (info.uid !== process.getuid?.()) throw new Error('LINUX_STORAGE_OWNERSHIP_INVALID');
  if ((info.mode & 0o777) !== 0o600) throw new Error('LINUX_STORAGE_PERMISSIONS_UNSAFE');
}

export function protectDirectory(directory) {
  if (!isAbsolute(directory)) throw new Error('UNSAFE_STORAGE_PATH');
  if (process.platform === 'linux') {
    const uid = process.geteuid?.();
    if (typeof uid === 'number' && uid === 0) throw new Error('LINUX_GATEWAY_ROOT_FORBIDDEN');
  }
  if (lstatIfExists(directory)?.isSymbolicLink()) throw new Error('UNSAFE_STORAGE_PATH');
  mkdirSync(directory, { recursive: true, mode: 0o700 });
  if (lstatSync(directory).isSymbolicLink()) throw new Error('UNSAFE_STORAGE_PATH');

  if (process.platform !== 'win32') {
    if (process.platform !== 'linux') throw new Error('UNSUPPORTED_STORAGE_PLATFORM');
    validateLinuxStorageDirectory(directory);
    chmodSync(directory, 0o700);

    validateLinuxSensitiveDirectory(join(directory, 'auth'));
    validateLinuxSensitiveDirectory(join(directory, 'web-cache'));
    validateLinuxSensitiveFile(join(directory, 'state.json'));
    return;
  }

  const script = `$ErrorActionPreference='Stop'; $path=$env:YASIN_WORKSHOP_ACL_TARGET; `
    + `$identity=[System.Security.Principal.WindowsIdentity]::GetCurrent().User; `
    + `$acl=New-Object System.Security.AccessControl.DirectorySecurity; `
    + `$acl.SetAccessRuleProtection($true,$false); $acl.SetOwner($identity); `
    + `foreach($sid in @($identity,(New-Object System.Security.Principal.SecurityIdentifier 'S-1-5-18'))) { `
    + `$rule=New-Object System.Security.AccessControl.FileSystemAccessRule($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow'); $acl.AddAccessRule($rule) }; `
    + `[System.IO.Directory]::SetAccessControl($path,$acl); `
    + `$actual=Get-Acl -LiteralPath $path; if(-not $actual.AreAccessRulesProtected){throw 'ACL_NOT_PROTECTED'}; `
    + `$rules=$actual.GetAccessRules($true,$true,[System.Security.Principal.SecurityIdentifier]); `
    + `foreach($rule in $rules){if($rule.IdentityReference.Value -notin @($identity.Value,'S-1-5-18')){throw 'UNEXPECTED_ACCESS'}}; Write-Output 'ACL_VERIFIED'`;
  const result = execFileSync(join(process.env.SystemRoot, 'System32/WindowsPowerShell/v1.0/powershell.exe'),
    ['-NoProfile', '-NonInteractive', '-Command', script],
    { encoding: 'utf8', env: { ...process.env, YASIN_WORKSHOP_ACL_TARGET: resolve(directory) }, windowsHide: true, timeout: 15000 });
  if (!result.includes('ACL_VERIFIED')) throw new Error('ACL_NOT_VERIFIED');
}

const confirmedRetentionMs = 10 * 24 * 60 * 60 * 1000;

function utcTimestampMs(value) {
  if (typeof value !== 'string') return null;
  const parsed = Date.parse(value);
  if (!Number.isFinite(parsed)) return null;
  return parsed;
}

function isConfirmedAck(ack) {
  if (!ack || typeof ack !== 'object' || Array.isArray(ack)) return false;
  if (typeof ack.status === 'string' && ['Delivered', 'Read'].includes(ack.status)) return true;
  if (typeof ack.status === 'string' && ack.status === 'Sent') {
    return ack.ackLevel == null || (Number.isFinite(ack.ackLevel) && ack.ackLevel >= 1);
  }
  return Number.isFinite(ack.ackLevel) && ack.ackLevel >= 1;
}

export function cleanupConfirmedMessages(state, now = Date.now()) {
  const fingerprints = state.sendFingerprintsByCustomerMessageId;
  const providerIds = state.providerIdsByCustomerMessageId;
  const confirmations = state.providerIdConfirmedAtUtcByCustomerMessageId;
  const ackByProviderId = state.ackByProviderId;
  if (!fingerprints || typeof fingerprints !== 'object' || Array.isArray(fingerprints)
    || !providerIds || typeof providerIds !== 'object' || Array.isArray(providerIds)
    || !confirmations || typeof confirmations !== 'object' || Array.isArray(confirmations)
    || !ackByProviderId || typeof ackByProviderId !== 'object' || Array.isArray(ackByProviderId)) {
    return { state, deleted: false };
  }

  const nowMs = typeof now === 'number' ? now : Date.parse(now);
  if (!Number.isFinite(nowMs)) return { state, deleted: false };

  const cleaned = { ...state };
  cleaned.sendFingerprintsByCustomerMessageId = { ...fingerprints };
  cleaned.providerIdsByCustomerMessageId = { ...providerIds };
  cleaned.providerIdConfirmedAtUtcByCustomerMessageId = { ...confirmations };
  cleaned.ackByProviderId = { ...ackByProviderId };

  const fingerprintCreatedAt = state.sendFingerprintCreatedAtUtcByCustomerMessageId;
  if (fingerprintCreatedAt && typeof fingerprintCreatedAt === 'object' && !Array.isArray(fingerprintCreatedAt)) {
    cleaned.sendFingerprintCreatedAtUtcByCustomerMessageId = { ...fingerprintCreatedAt };
  }

  let deleted = false;
  const deletedProviderIds = new Set();
  for (const customerMessageId of Object.keys(cleaned.sendFingerprintsByCustomerMessageId)) {
    const providerMessageId = cleaned.providerIdsByCustomerMessageId[customerMessageId];
    if (typeof providerMessageId !== 'string' || !providerMessageId) continue;

    const confirmedAtMs = utcTimestampMs(cleaned.providerIdConfirmedAtUtcByCustomerMessageId[customerMessageId]);
    if (confirmedAtMs === null) continue;
    if (nowMs - confirmedAtMs <= confirmedRetentionMs) continue;
    if (!isConfirmedAck(cleaned.ackByProviderId[providerMessageId])) continue;

    delete cleaned.sendFingerprintsByCustomerMessageId[customerMessageId];
    delete cleaned.providerIdsByCustomerMessageId[customerMessageId];
    delete cleaned.providerIdConfirmedAtUtcByCustomerMessageId[customerMessageId];
    deletedProviderIds.add(providerMessageId);
    if (cleaned.sendFingerprintCreatedAtUtcByCustomerMessageId
      && typeof cleaned.sendFingerprintCreatedAtUtcByCustomerMessageId === 'object') {
      delete cleaned.sendFingerprintCreatedAtUtcByCustomerMessageId[customerMessageId];
    }
    deleted = true;
  }

  for (const providerMessageId of deletedProviderIds) {
    if (!Object.values(cleaned.providerIdsByCustomerMessageId).includes(providerMessageId)) {
      delete cleaned.ackByProviderId[providerMessageId];
    }
  }

  if (!deleted) return { state, deleted: false };

  for (const [key, value] of Object.entries(cleaned)) {
    if (['sendFingerprintsByCustomerMessageId', 'providerIdsByCustomerMessageId',
      'providerIdConfirmedAtUtcByCustomerMessageId', 'sendFingerprintCreatedAtUtcByCustomerMessageId',
      'ackByProviderId'].includes(key)
      && value && typeof value === 'object' && !Array.isArray(value)
      && Object.keys(value).length === 0) {
      delete cleaned[key];
    }
  }
  return { state: cleaned, deleted: true };
}

export class SessionStore {
  constructor(directory) {
    this.directory = directory;
    this.path = join(directory, 'state.json');
  }

  read(now = Date.now()) {
    let stateExists = existsSync(this.path);
    if (process.platform === 'linux') {
      validateLinuxSensitiveFile(this.path);
      stateExists = lstatIfExists(this.path) !== null;
    }
    if (!stateExists) return { linked: false, connect: false, loggedOut: false };
    const state = JSON.parse(readFileSync(this.path, 'utf8'));
    if (['linked', 'connect', 'loggedOut'].some(key => typeof state[key] !== 'boolean')) throw new Error('INVALID_SESSION_STATE');
    const cleanup = cleanupConfirmedMessages(state, now);
    const cleaned = cleanup.state;
    if (cleanup.deleted) this.write(cleaned);

    const providerIdsByCustomerMessageId = cleaned.providerIdsByCustomerMessageId && typeof cleaned.providerIdsByCustomerMessageId === 'object'
      ? cleaned.providerIdsByCustomerMessageId
      : {};
    const ackByProviderId = cleaned.ackByProviderId && typeof cleaned.ackByProviderId === 'object'
      ? cleaned.ackByProviderId
      : {};
    const result = { linked: cleaned.linked, connect: cleaned.connect, loggedOut: cleaned.loggedOut };
    if (Object.keys(providerIdsByCustomerMessageId).length > 0)
      result.providerIdsByCustomerMessageId = providerIdsByCustomerMessageId;
    if (Object.keys(ackByProviderId).length > 0)
      result.ackByProviderId = ackByProviderId;
    const fingerprints = cleaned.sendFingerprintsByCustomerMessageId;
    if (fingerprints !== undefined) {
      if (!fingerprints || typeof fingerprints !== 'object' || Array.isArray(fingerprints)
        || Object.values(fingerprints).some(value => typeof value !== 'string' || !/^[a-f0-9]{64}$/.test(value))) {
        throw new Error('INVALID_SESSION_STATE');
      }
      result.sendFingerprintsByCustomerMessageId = fingerprints;
    }
    for (const key of [
      'sendFingerprintCreatedAtUtcByCustomerMessageId',
      'providerIdConfirmedAtUtcByCustomerMessageId',
    ]) {
      const values = cleaned[key];
      if (values !== undefined) {
        if (!values || typeof values !== 'object' || Array.isArray(values)) throw new Error('INVALID_SESSION_STATE');
        result[key] = values;
      }
    }
    return result;
  }

  write(value) {
    if (process.platform === 'linux') validateLinuxSensitiveFile(this.path);
    const temporary = join(this.directory, `state-${randomBytes(8).toString('hex')}.tmp`);
    writeFileSync(temporary, JSON.stringify(value), { flag: 'wx', mode: 0o600 });
    if (process.platform === 'linux') chmodSync(temporary, 0o600);
    renameSync(temporary, this.path);
  }
}

function readLockOwner(path) {
  try {
    if (lstatSync(path).isSymbolicLink()) throw new Error('UNSAFE_INSTANCE_LOCK');
    return Number(readFileSync(path, 'utf8').trim());
  } catch (error) {
    if (error?.message === 'UNSAFE_INSTANCE_LOCK') throw error;
    return null;
  }
}

function processIsRunning(pid) {
  if (!Number.isInteger(pid) || pid <= 0) return false;
  try {
    process.kill(pid, 0);
    return true;
  } catch {
    return false;
  }
}

function removeStaleLock(path) {
  try { unlinkSync(path); } catch {}
}

export function acquireInstanceLock(directory) {
  if (process.platform !== 'linux') return { close() {} };

  const path = join(directory, '.gateway-instance.lock');
  try {
    const fd = openSync(path, 'wx', 0o600);
    writeFileSync(fd, `${process.pid}\n`, { encoding: 'utf8' });
    return {
      close() {
        closeSync(fd);
        if (readLockOwner(path) === process.pid) removeStaleLock(path);
      }
    };
  } catch (error) {
    if (error?.code !== 'EEXIST') throw error;
  }

  if (processIsRunning(readLockOwner(path))) throw new Error('INSTANCE_LOCKED');
  removeStaleLock(path);

  try {
    const fd = openSync(path, 'wx', 0o600);
    writeFileSync(fd, `${process.pid}\n`, { encoding: 'utf8' });
    return {
      close() {
        closeSync(fd);
        if (readLockOwner(path) === process.pid) removeStaleLock(path);
      }
    };
  } catch (error) {
    if (error?.code === 'EEXIST') throw new Error('INSTANCE_LOCKED');
    throw error;
  }
}

const gatewayTokenPattern = /^[a-f0-9]{64}$/;

export function gatewayToken(directory, create = false) {
  if (process.platform === 'linux') {
    const token = process.env.YASIN_WORKSHOP_LOCAL_WHATSAPP_GATEWAY_TOKEN;
    if (!gatewayTokenPattern.test(token)) throw new Error('INVALID_GATEWAY_TOKEN');
    return token;
  }

  const path = join(directory, 'gateway-token');
  if (!existsSync(path) && create) {
    writeFileSync(path, randomBytes(32).toString('hex'), { flag: 'wx', mode: 0o600 });
  }
  if (lstatSync(path).isSymbolicLink()) throw new Error('UNSAFE_TOKEN_PATH');
  const token = readFileSync(path, 'utf8').trim();
  if (!gatewayTokenPattern.test(token)) throw new Error('INVALID_GATEWAY_TOKEN');
  return token;
}