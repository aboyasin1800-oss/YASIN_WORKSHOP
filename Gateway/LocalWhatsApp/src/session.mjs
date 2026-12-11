import { createHash } from 'node:crypto';

export class GatewayError extends Error {
  constructor(code, status = 409) {
    super(code);
    this.code = code;
    this.status = status;
  }
}

export function normalizeCustomerMessageId(value) {
  if (value == null) return null;
  if (typeof value === 'string' && /^[1-9][0-9]{0,15}$/.test(value)) {
    const numeric = Number(value);
    if (Number.isSafeInteger(numeric) && numeric > 0) return String(numeric);
  }
  if (typeof value === 'number'
    && Number.isSafeInteger(value)
    && value > 0
    && value <= 999999999999999) return String(value);
  throw new GatewayError('INVALID_MESSAGE', 400);
}

function sendFingerprint({ recipient, text, media }, imageUrl) {
  return createHash('sha256').update(JSON.stringify([
    recipient, text, media ? [media.mimeType, media.base64, media.filename] : null, imageUrl,
  ])).digest('hex');
}

function sentResult(providerMessageId) {
  return { outcome: 'Sent', providerMessageId, retryable: false };
}

function utcNow() {
  return new Date().toISOString();
}

function logSendReplay() {
  console.error(JSON.stringify({
    marker: 'LOCAL_WA_SAFE_OBSERVABILITY', stage: 'session-send-replay', outcome: 'no-provider-call',
  }));
}

export class SessionManager {
  constructor(driverFactory, store, { pairingLifetimeMs = 45000 } = {}) {
    this.driverFactory = driverFactory;
    this.store = store;
    this.pairingLifetimeMs = pairingLifetimeMs;
    this.state = 'NotLinked';
    this.currentNumber = null;
    this.lastError = null;
    this.pairing = null;
    this.driver = null;
    this.busy = false;
    this.activeSend = new Map();
    this.saved = store.read();
    this.ackByProviderId = new Map(Object.entries(this.saved.ackByProviderId ?? {}));
    this.providerIdsByCustomerMessageId = new Map(Object.entries(this.saved.providerIdsByCustomerMessageId ?? {}));
    if (this.saved.linked) this.state = 'Disconnected';
    if (this.saved.loggedOut) this.state = 'LoggedOut';
  }

  status() {
    const realConnectionErrors = new Set([
      'CURRENT_NUMBER_UNCONFIRMED',
      'SESSION_CONNECTION_FAILED',
      'CONNECTION_LOST',
      'SESSION_LOGGED_OUT',
      'SESSION_STORAGE_ERROR',
      'NOT_CONNECTED',
    ]);
    const readyToSend = this.state === 'Connected'
      && this.saved.linked
      && !!this.currentNumber
      && !!this.driver
      && !realConnectionErrors.has(this.lastError);
    const gatewayAvailable = this.state !== 'Unavailable' && this.state !== 'Error' && this.state !== 'NotLinked';
    const ownerActionRequired = this.state === 'NotLinked' || this.state === 'LoggedOut' || this.state === 'Error' || (this.state === 'Disconnected' && !this.saved.linked);
    const warning = readyToSend ? null
      : this.state === 'Reconnecting' ? 'قناة واتساب المحلية تعيد الاتصال حاليًا. النظام يعمل بصورة طبيعية، وإرسال واتساب المحلي متوقف مؤقتًا.'
      : ownerActionRequired ? 'قناة واتساب المحلية تحتاج إلى إعادة ربط الحساب.'
      : this.state === 'Disconnected' ? 'واتساب المحلي غير متصل حاليًا.'
      : null;
    return {
      state: this.state,
      currentNumber: this.currentNumber,
      lastError: this.lastError,
      linked: this.saved.linked,
      operationalActivation: false,
      readyToSend,
      gatewayAvailable,
      ownerActionRequired,
      warning,
    };
  }

  linkMaterial() {
    if (!this.pairing || Date.now() >= this.pairing.expiresAt) return { kind: null, value: null, expiresAt: null };
    return { kind: 'qr', value: this.pairing.value, expiresAt: new Date(this.pairing.expiresAt).toISOString() };
  }

  persist(patch) {
    const saved = { ...this.saved, ...patch };
    this.store.write(saved);
    this.saved = saved;
  }

  async exclusive(action) {
    if (this.busy) {
      console.error(JSON.stringify({ marker: 'LOCAL_WA_SAFE_OBSERVABILITY', stage: 'session-exclusive', outcome: 'busy', activeSendCount: this.activeSend.size }));
      throw new GatewayError('BUSY');
    }
    this.busy = true;
    console.error(JSON.stringify({ marker: 'LOCAL_WA_SAFE_OBSERVABILITY', stage: 'session-exclusive', outcome: 'acquired', activeSendCount: this.activeSend.size }));
    try { return await action(); }
    finally {
      this.busy = false;
      console.error(JSON.stringify({ marker: 'LOCAL_WA_SAFE_OBSERVABILITY', stage: 'session-exclusive', outcome: 'released', activeSendCount: this.activeSend.size }));
    }
  }

  async restore() {
    if (this.saved.linked && this.saved.connect) await this.command('reconnect');
  }

  async command(action) {
    return this.exclusive(async () => {
      if (action === 'disconnect') {
        this.persist({ connect: false });
        await this.closeDriver();
        this.state = this.saved.linked ? 'Disconnected' : 'NotLinked';
      } else if (action === 'logout' || action === 'replace') {
        if (this.saved.linked && this.state !== 'Connected') throw new GatewayError('RECONNECT_REQUIRED');
        if (this.saved.linked) {
          await this.driver.logout();
        }
        await this.closeDriver();
        this.persist({ linked: false, connect: false, loggedOut: true });
        this.state = 'LoggedOut';
        if (action === 'replace') await this.start(false);
      } else if (action === 'link') {
        if (this.saved.linked) throw new GatewayError('ALREADY_LINKED');
        if (this.driver) throw new GatewayError('BUSY');
        await this.start(false);
      } else if (action === 'reconnect') {
        if (!this.saved.linked) throw new GatewayError('NOT_LINKED');
        if (this.state === 'Connected') return this.status();
        await this.closeDriver();
        await this.start(true);
      } else {
        throw new GatewayError('INVALID_ACTION', 400);
      }
      return this.status();
    });
  }

  async start(recovery) {
    this.state = recovery ? 'Reconnecting' : 'Linking';
    this.lastError = null;
    this.currentNumber = null;
    this.persist({ connect: true, loggedOut: false });
    const driver = this.driverFactory();
    this.driver = driver;
    const safely = (action) => (...args) => {
      if (this.driver !== driver) return;
      try { action(...args); }
      catch { this.state = 'Error'; this.lastError = 'SESSION_STORAGE_ERROR'; this.pairing = null; }
    };
    driver.on('qr', safely(value => {
      this.state = 'Linking';
      this.currentNumber = null;
      this.pairing = { value, expiresAt: Date.now() + this.pairingLifetimeMs };
    }));
    driver.on('ready', safely(number => {
      if (!/^[1-9][0-9]{7,14}$/.test(number ?? '')) {
        this.state = 'Error';
        this.lastError = 'CURRENT_NUMBER_UNCONFIRMED';
        this.pairing = null;
        return;
      }
      this.persist({ linked: true, connect: true, loggedOut: false });
      this.state = 'Connected';
      this.currentNumber = number;
      this.pairing = null;
      this.lastError = null;
    }));
    driver.on('disconnected', safely(loggedOut => {
      this.state = loggedOut ? 'LoggedOut' : 'Disconnected';
      this.currentNumber = null;
      this.pairing = null;
      this.lastError = loggedOut ? 'SESSION_LOGGED_OUT' : 'CONNECTION_LOST';
      if (loggedOut) this.persist({ linked: false, connect: false, loggedOut: true });
    }));
    driver.on('provider-id', safely((providerMessageId, customerMessageId) => {
      if (typeof providerMessageId !== 'string' || !providerMessageId.trim() || customerMessageId == null) return;
      const key = String(customerMessageId);
      if (!Object.hasOwn(this.saved.sendFingerprintsByCustomerMessageId ?? {}, key)) return;
      const existing = this.providerIdsByCustomerMessageId.get(key);
      if (existing && existing !== providerMessageId) return;
      this.providerIdsByCustomerMessageId.set(key, providerMessageId);
      const confirmations = { ...(this.saved.providerIdConfirmedAtUtcByCustomerMessageId ?? {}) };
      confirmations[key] = utcNow();
      this.persist({
        providerIdsByCustomerMessageId: Object.fromEntries(this.providerIdsByCustomerMessageId),
        providerIdConfirmedAtUtcByCustomerMessageId: confirmations,
      });
      console.error(JSON.stringify({ marker: 'LOCAL_WA_SAFE_OBSERVABILITY', stage: 'session-provider-id-mapping', outcome: 'saved', providerIdPresent: true, customerMessageIdPresent: true }));
    }));
    driver.on('ack', safely((providerMessageId, ack) => {
      if (!providerMessageId || !ack) return;
      this.ackByProviderId.set(String(providerMessageId), ack);
      this.persist({ ackByProviderId: Object.fromEntries(this.ackByProviderId) });
    }));
    driver.on('failure', safely(() => {
      this.state = 'Error';
      this.currentNumber = null;
      this.pairing = null;
      this.lastError = 'SESSION_CONNECTION_FAILED';
    }));
    driver.initialize();
  }

  async closeDriver() {
    const driver = this.driver;
    this.driver = null;
    this.pairing = null;
    this.currentNumber = null;
    if (driver) await driver.destroy();
  }

  async stop() {
    await this.exclusive(() => this.closeDriver());
  }

  providerIdStatus(customerMessageId) {
    const normalizedCustomerMessageId = String(customerMessageId);
    const providerMessageId = this.providerIdsByCustomerMessageId.get(normalizedCustomerMessageId);
    if (!providerMessageId) return null;
    const ack = this.ackStatus(providerMessageId);
    if (ack && (ack.status === 'Sent' || ack.status === 'Delivered')
      && this.lastError === 'SEND_UNCONFIRMED') {
      this.lastError = null;
    }
    return ack ?? { providerMessageId, ackLevel: null, status: null, occurredAtUtc: null };
  }

  ackStatus(providerMessageId) {
    if (this.driver && typeof this.driver.getAckStatus === 'function') {
      const live = this.driver.getAckStatus(providerMessageId);
      if (live) return live;
    }
    return this.ackByProviderId.get(String(providerMessageId)) ?? null;
  }

  async send(message, { imageUrl = null, loadMedia } = {}) {
    console.error(JSON.stringify({ marker: 'LOCAL_WA_SAFE_OBSERVABILITY', stage: 'session-send-entry', outcome: 'received', customerMessageIdPresent: message?.customerMessageId != null, customerMessageIdType: message?.customerMessageId == null ? null : typeof message.customerMessageId, busy: this.busy, activeSendCount: this.activeSend.size }));
    if (loadMedia) message = { ...message, media: await loadMedia() };

    const customerMessageId = message?.customerMessageId == null
      ? null
      : normalizeCustomerMessageId(message.customerMessageId);

    if (customerMessageId === null) {
      return this.exclusive(async () => this.sendOnce(message, imageUrl));
    }

    const fingerprint = sendFingerprint({
      recipient: message.recipient,
      text: typeof message.text === 'string' ? message.text : '',
      media: message.media,
    }, imageUrl);

    const fingerprints = { ...(this.saved.sendFingerprintsByCustomerMessageId ?? {}) };
    const providerIds = { ...(this.saved.providerIdsByCustomerMessageId ?? {}) };

    const active = this.activeSend.get(customerMessageId);
    if (active) {
      if (active.fingerprint !== fingerprint) {
        throw new GatewayError('IDEMPOTENCY_CONFLICT', 409);
      }
      return active.promise;
    }

    if (Object.hasOwn(fingerprints, customerMessageId)) {
      if (fingerprints[customerMessageId] !== fingerprint) {
        throw new GatewayError('IDEMPOTENCY_CONFLICT', 409);
      }
      if (providerIds[customerMessageId]) {
        logSendReplay();
        this.lastError = null;
        return sentResult(providerIds[customerMessageId]);
      }
      this.lastError = 'SEND_UNCONFIRMED';
      throw new GatewayError('SEND_UNCONFIRMED', 502);
    }

    if (providerIds[customerMessageId]) {
      throw new GatewayError('IDEMPOTENCY_CONFLICT', 409);
    }

    fingerprints[customerMessageId] = fingerprint;
    const fingerprintCreatedAt = { ...(this.saved.sendFingerprintCreatedAtUtcByCustomerMessageId ?? {}) };
    fingerprintCreatedAt[customerMessageId] = utcNow();
    this.persist({
      sendFingerprintsByCustomerMessageId: fingerprints,
      sendFingerprintCreatedAtUtcByCustomerMessageId: fingerprintCreatedAt,
    });

    const promise = this.exclusive(async () => {
      const result = await this.sendOnce(message, imageUrl);
      const providerMessageId = result.providerMessageId;
      if (typeof providerMessageId !== 'string' || !providerMessageId.trim()) {
        this.lastError = 'SEND_UNCONFIRMED';
        throw new GatewayError('SEND_UNCONFIRMED', 502);
      }
      const updatedProviderIds = { ...(this.saved.providerIdsByCustomerMessageId ?? {}) };
      updatedProviderIds[customerMessageId] = providerMessageId;
      this.providerIdsByCustomerMessageId.set(customerMessageId, providerMessageId);
      const confirmations = { ...(this.saved.providerIdConfirmedAtUtcByCustomerMessageId ?? {}) };
      confirmations[customerMessageId] = utcNow();
      this.persist({
        providerIdsByCustomerMessageId: updatedProviderIds,
        providerIdConfirmedAtUtcByCustomerMessageId: confirmations,
      });
      return result;
    });

    this.activeSend.set(customerMessageId, { fingerprint, promise });
    console.error(JSON.stringify({ marker: 'LOCAL_WA_SAFE_OBSERVABILITY', stage: 'session-active-send', outcome: 'set', activeSendCount: this.activeSend.size }));
    try {
      return await promise;
    } finally {
      if (this.activeSend.get(customerMessageId)?.promise === promise) {
        this.activeSend.delete(customerMessageId);
        console.error(JSON.stringify({ marker: 'LOCAL_WA_SAFE_OBSERVABILITY', stage: 'session-active-send', outcome: 'released', activeSendCount: this.activeSend.size }));
      }
    }
  }

  async sendOnce(message, imageUrl) {
    console.error(JSON.stringify({ marker: 'LOCAL_WA_SAFE_OBSERVABILITY', stage: 'session-web-driver-entry', outcome: 'calling-send', customerMessageIdPresent: message?.customerMessageId != null }));
    if (this.state !== 'Connected' || !this.driver) throw new GatewayError('NOT_CONNECTED', 503);
    try {
      const providerMessageId = await this.driver.send(message);
      if (typeof providerMessageId !== 'string' || !providerMessageId.trim()) {
        this.lastError = 'SEND_UNCONFIRMED';
        console.error(JSON.stringify({
          marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
          stage: 'session-send-failed',
          outcome: 'unconfirmed',
          errorCode: 'SEND_UNCONFIRMED',
        }));
        throw new GatewayError('SEND_UNCONFIRMED', 502);
      }
      this.lastError = null;
      return sentResult(providerMessageId);
    } catch (error) {
      if (error instanceof GatewayError && error.code === 'NOT_CONNECTED') {
        throw error;
      }
      if (error instanceof GatewayError && error.code === 'BUSY') {
        throw error;
      }
      if (error instanceof GatewayError && error.code === 'SEND_UNCONFIRMED') {
        throw error;
      }
      this.lastError = 'SEND_UNCONFIRMED';
      console.error(JSON.stringify({
        marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
        stage: 'session-send-failed',
        outcome: 'unconfirmed',
        errorCode: error instanceof GatewayError ? error.code : 'SEND_UNCONFIRMED',
      }));
      throw new GatewayError('SEND_UNCONFIRMED', 502);
    }
  }
}