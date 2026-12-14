import { EventEmitter } from 'node:events';
import { accessSync, constants, lstatSync, mkdirSync, chmodSync } from 'node:fs';
import { isAbsolute, join, resolve } from 'node:path';
import whatsapp from 'whatsapp-web.js';

const { Client, LocalAuth, MessageMedia } = whatsapp;

export function resolveLinuxChromiumExecutable() {
  if (process.platform !== 'linux') return undefined;
  const configured = process.env.YASIN_WORKSHOP_LOCAL_CHROMIUM_EXECUTABLE_PATH;
  if (configured === undefined) return undefined;
  const invalidPath = new Error('Configured Chromium path is invalid.');
  if (!isAbsolute(configured)) throw invalidPath;

  const executable = resolve(configured);
  try {
    let entry = '/';
    for (const segment of executable.split('/')) {
      entry = join(entry, segment);
      const info = lstatSync(entry);
      const expectedType = entry === executable ? info.isFile() : info.isDirectory();
      if (!expectedType || info.uid !== 0 || (info.mode & 0o022) !== 0) throw invalidPath;
    }
    accessSync(executable, constants.R_OK | constants.X_OK);
  } catch {
    throw invalidPath;
  }
  return executable;
}

export function resolveBrowserCacheDirectory(directory) {
  if (process.platform !== 'win32') {
    if (process.platform !== 'linux') throw new Error('Browser cache directory is unavailable.');
    const configured = process.env.YASIN_WORKSHOP_LOCAL_BROWSER_CACHE_DIRECTORY;
    if (!configured || !isAbsolute(configured)) throw new Error('Browser cache directory is unavailable.');

    const cacheDirectory = resolve(configured);
    const dataDirectory = resolve(directory);
    if (cacheDirectory === dataDirectory || cacheDirectory.startsWith(dataDirectory + '/')) {
      throw new Error('Browser cache directory is unavailable.');
    }
    mkdirSync(cacheDirectory, { recursive: true, mode: 0o700 });
    chmodSync(cacheDirectory, 0o700);
    if (lstatSync(cacheDirectory).isSymbolicLink()) throw new Error('Browser cache directory is unavailable.');
    return cacheDirectory;
  }
  return join(directory, 'web-cache');
}

export function validateLinuxBrowserRuntime() {
  if (process.platform !== 'linux') return;
  const uid = process.geteuid?.();
  if (typeof uid === 'number' && uid === 0) throw new Error('Gateway must not run as root on Linux.');
}

export class WebDriver extends EventEmitter {
  constructor(directory) {
    super();
    validateLinuxBrowserRuntime();
    const cacheDirectory = resolveBrowserCacheDirectory(directory);
    const executablePath = resolveLinuxChromiumExecutable();
    this.stopped = false;
    this.confirmationTimeoutMs = 15000;
    this.pendingConfirmations = [];
    this.recentOfficialMessageCreates = [];
    this.knownProviderIds = new Map();
    this.pendingCustomerMessageId = null;
    this._boundClient = null;
    this.lastSendDiagnostics = {
      SEND_MESSAGE_RETURNED: 'NO',
      RETURN_OBJECT_TYPE: 'null',
      MESSAGE_ID_PRESENT: 'NO',
      MESSAGE_ID_SERIALIZED_PRESENT: 'NO',
      MESSAGE_ID_ID_PRESENT: 'NO',
      EXTRACTED_PROVIDER_ID_PRESENT: 'NO',
      SEND_EXCEPTION_TYPE: null,
    };
    this.lastAckDiagnostics = {
      ACK_RECEIVED: 'NO',
      ACK_LEVEL: null,
      TRUSTED_PROVIDER_ID_PRESENT: 'NO',
    };
    this.client = new Client({
      authStrategy: new LocalAuth({ clientId: 'yasin-workshop', dataPath: join(directory, 'auth') }),
      webVersionCache: { type: 'local', path: cacheDirectory },
      puppeteer: {
        headless: true,
        timeout: 30000,
        ...(executablePath ? { executablePath } : {}),
      },
      authTimeoutMs: 60000,
      qrMaxRetries: 4,
      deviceName: 'YASIN_WORKSHOP Local Gateway',
      browserName: 'Chrome',
    });
    this.ensureClientBindings();
    this.client.on('qr', value => { if (!this.stopped) this.emit('qr', value); });
    this.client.on('ready', () => {
      if (this.stopped) return;
      clearTimeout(this.timer);
      const identity = this.client.info?.wid;
      this.emit('ready', identity?.server === 'c.us' ? identity.user : null);
    });
    this.client.on('auth_failure', () => { if (!this.stopped) this.emit('failure'); });
    this.client.on('disconnected', reason => { if (!this.stopped) this.emit('disconnected', reason === 'LOGOUT'); });
  }

  initialize() {
    this.timer = setTimeout(() => {
      if (!this.stopped) this.emit('failure');
      void this.destroy().catch(() => this.emit('failure'));
    }, 180000);
    this.timer.unref();
    this.initializing = this.client.initialize().then(async () => {
      if (this.stopped) await this.compatibleClient().destroy();
    }).catch(() => { if (!this.stopped) this.emit('failure'); });
  }

  async destroy() {
    this.stopped = true;
    clearTimeout(this.timer);
    await this.compatibleClient().destroy();
    await this.initializing;
    await this.compatibleClient().destroy();
  }

  compatibleClient() {
    const browser = this.client.pupBrowser;
    if (browser && typeof browser.isConnected !== 'function') {
      browser.isConnected = () => browser.connected;
    }
    return this.client;
  }

  async logout() {
    await this.compatibleClient().logout();
  }

  ensureClientBindings() {
    if (!this.client || typeof this.client.on !== 'function') return;
    if (this._boundClient === this.client) return;
    this.client.on('message_create', message => this.handleOutgoingMessageCreate(message));
    this.client.on('message_ack', (message, ack) => this.handleOutgoingMessageAck(message, ack));
    this._boundClient = this.client;
  }

  getAckStatus(providerMessageId) {
    if (!providerMessageId || !isSafeProviderValue(providerMessageId)) return null;
    const current = this.knownProviderIds.get(providerMessageId);
    if (!current) return null;
    return {
      providerMessageId,
      ackLevel: current.ackLevel,
      status: current.ackLevel >= 2 ? 'Delivered' : current.ackLevel === 1 ? 'Sent' : current.status,
      occurredAtUtc: new Date(current.seenAt).toISOString(),
    };
  }

  trackKnownProviderId(providerMessageId) {
    if (!providerMessageId || !isSafeProviderValue(providerMessageId)) return;
    const current = this.knownProviderIds.get(providerMessageId) ?? { status: 'Sent', ackLevel: null, seenAt: Date.now() };
    this.knownProviderIds.set(providerMessageId, current);
    return current;
  }

  recordAck(providerMessageId, ackValue) {
    if (!providerMessageId || !isSafeProviderValue(providerMessageId)) return null;
    const current = this.knownProviderIds.get(providerMessageId);
    if (!current) {
      return null;
    }
    if (Number.isFinite(ackValue) && current.ackLevel === ackValue) {
      return current;
    }
    const normalizedAck = Number.isFinite(ackValue) ? ackValue : null;
    if (normalizedAck === null) return current;
    if (normalizedAck > (current.ackLevel ?? -1)) {
      current.ackLevel = normalizedAck;
      current.status = normalizedAck >= 3 ? 'Delivered' : normalizedAck >= 1 ? 'Sent' : current.status;
      current.seenAt = Date.now();
    }
    this.knownProviderIds.set(providerMessageId, current);
    return current;
  }

  handleOutgoingMessageCreate(message) {
    if (!message || typeof message !== 'object') return;
    if (deriveOutgoingFromMe(message) !== true) {
      console.error(JSON.stringify({
        marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
        stage: 'message-create-filtered',
        outcome: 'rejected',
        reason: 'fromMe=false',
      }));
      return;
    }
    console.error(JSON.stringify({
      marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
      stage: 'whatsapp-confirmation-event',
      eventType: 'message_create',
      seenAtUtc: utcDiagnosticNow(),
      providerReferencePresent: null,
      correlationIdPresent: this.pendingCustomerMessageId != null,
    }));
    const providerMessageId = extractProviderMessageId(message);
    if (!providerMessageId) {
      console.error(JSON.stringify({
        marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
        stage: 'message-create-filtered',
        outcome: 'rejected',
        reason: 'missing-trusted-id',
      }));
      return;
    }

    const hasMedia = hasOutgoingMedia(message);
    const textCandidates = getEventTextCandidates(message);
    const messageKey = {
      recipient: getEventRecipient(message),
      text: textCandidates[0] ?? '',
      mediaSignature: hasMedia ? 'media-event' : null,
      hasMedia,
    };
    const eventCustomerMessageId = this.pendingCustomerMessageId == null
      ? null
      : String(this.pendingCustomerMessageId);

    console.error(JSON.stringify({
      marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
      stage: 'whatsapp-confirmation-event',
      eventType: 'message_create',
      seenAtUtc: utcDiagnosticNow(),
      providerReferencePresent: true,
      correlationIdPresent: eventCustomerMessageId !== null,
    }));

    this.recentOfficialMessageCreates = this.recentOfficialMessageCreates.filter(item => Date.now() - item.createdAt < this.confirmationTimeoutMs);
    this.recentOfficialMessageCreates.push({
      ...messageKey,
      customerMessageId: eventCustomerMessageId,
      providerMessageId,
      createdAt: Date.now(),
    });

    this.trackKnownProviderId(providerMessageId);
    let request = null;
    if (eventCustomerMessageId !== null) {
      request = this.pendingConfirmations.find(item => {
        if (item.resolved || item.customerMessageId !== eventCustomerMessageId) return false;
        if (messageKey.recipient && item.recipient !== messageKey.recipient) return false;
        return item.eligible(message);
      });
    }
    if (!request) {
      const fallbackRequests = this.pendingConfirmations.filter(item =>
        !item.resolved && item.eligible(message));
      if (fallbackRequests.length === 1) request = fallbackRequests[0];
    }
    if (!request) {
      console.error(JSON.stringify({
        marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
        stage: 'confirmation-correlation',
        outcome: 'replayed-early',
        reason: 'no-matching-pending-request-at-event-time',
        trustedProviderIdPresent: true,
      }));
      return;
    }

    request.resolved = true;
    clearTimeout(request.timer);
    this.pendingConfirmations = this.pendingConfirmations.filter(item => item !== request);
    this.recentOfficialMessageCreates = this.recentOfficialMessageCreates.filter(item =>
      item.providerMessageId !== providerMessageId
      || item.recipient !== messageKey.recipient
      || item.text !== messageKey.text);
    if (request.customerMessageId !== null) {
      this.emit('provider-id', providerMessageId, request.customerMessageId);
    }
    request.resolve(providerMessageId);
    console.error(JSON.stringify({
      marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
      stage: 'confirmation-correlation',
      outcome: 'matched',
      reason: eventCustomerMessageId !== null ? 'customer-message-id-first' : 'safe-recipient-text-media-fallback',
      trustedProviderIdPresent: true,
    }));
  }

  handleOutgoingMessageAck(message, ack) {
    const providerMessageId = extractProviderMessageId(message);
    console.error(JSON.stringify({
      marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
      stage: 'whatsapp-confirmation-event',
      eventType: 'message_ack',
      seenAtUtc: utcDiagnosticNow(),
      providerReferencePresent: Boolean(providerMessageId),
      correlationIdPresent: this.pendingCustomerMessageId != null,
    }));
    const ackValue = typeof ack === 'number' ? ack : Number(ack);
    this.lastAckDiagnostics = {
      ACK_RECEIVED: providerMessageId ? 'YES' : 'NO',
      ACK_LEVEL: Number.isFinite(ackValue) ? ackValue : null,
      TRUSTED_PROVIDER_ID_PRESENT: providerMessageId ? 'YES' : 'NO',
    };
    if (deriveOutgoingFromMe(message) !== true || !providerMessageId || !isSafeProviderValue(providerMessageId)) {
      console.error(JSON.stringify({
        marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
        stage: 'message-ack',
        outcome: 'ignored',
        reason: 'untrusted-or-missing-provider-id',
        ackLevel: Number.isFinite(ackValue) ? ackValue : null,
      }));
      return;
    }

    const known = this.trackKnownProviderId(providerMessageId);
    const eventCustomerMessageId = this.pendingCustomerMessageId == null
      ? null
      : String(this.pendingCustomerMessageId);
    let request = null;
    if (eventCustomerMessageId !== null) {
      const eventRecipient = getEventRecipient(message);
      request = this.pendingConfirmations.find(item =>
        !item.resolved
        && item.customerMessageId === eventCustomerMessageId
        && (!eventRecipient || item.recipient === eventRecipient));
    }
    if (!request) {
      const eventRecipient = getEventRecipient(message);
      const fallbackRequests = this.pendingConfirmations.filter(item =>
        !item.resolved
        && (eventRecipient === null || item.recipient === eventRecipient)
        && item.eligible(message)
      );
      if (fallbackRequests.length === 1) request = fallbackRequests[0];
    }

    if (request) {
      request.resolved = true;
      clearTimeout(request.timer);
      this.pendingConfirmations = this.pendingConfirmations.filter(item => item !== request);
      const customerMessageId = request.customerMessageId;
      if (customerMessageId !== null) {
        this.emit('provider-id', providerMessageId, customerMessageId);
      }
      request.resolve(providerMessageId);
    }

    const recorded = this.recordAck(providerMessageId, ackValue);
    if (!recorded) return;
    this.emit('ack', providerMessageId, {
      providerMessageId,
      ackLevel: recorded.ackLevel,
      status: recorded.status,
      occurredAtUtc: new Date(recorded.seenAt).toISOString(),
    });
    console.error(JSON.stringify({
      marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
      stage: 'message-ack',
      outcome: request ? 'confirmation-resolved' : recorded.status === 'Delivered' ? 'delivered' : 'accepted',
      ackLevel: recorded.ackLevel,
      trustedProviderIdPresent: true,
      duplicate: Number.isFinite(ackValue) && recorded.ackLevel === ackValue,
    }));
  }

  async send({ recipient, text, media, customerMessageId }) {
    this.ensureClientBindings();
    const normalizedCustomerMessageId = customerMessageId == null
      ? null
      : String(customerMessageId).trim() || null;
    this.pendingCustomerMessageId = normalizedCustomerMessageId;
    const chatId = `${recipient}@c.us`;
    const mediaFileName = media?.filename || 'yasin-workshop-image';
    const mediaPayload = media ? new MessageMedia(media.mimeType, media.base64, mediaFileName) : null;
    const sendOptions = media ? { caption: text, sendSeen: false, waitUntilMsgSent: true } : undefined;
    const confirmationWait = this.waitForOfficialSendConfirmation({
      recipient,
      text,
      media,
      customerMessageId: normalizedCustomerMessageId,
    });

    this.lastSendCallState = 'pending';
    this.lastSendDiagnostics = {
      SEND_MESSAGE_RETURNED: 'NO',
      RETURN_OBJECT_TYPE: 'null',
      MESSAGE_ID_PRESENT: 'NO',
      MESSAGE_ID_SERIALIZED_PRESENT: 'NO',
      MESSAGE_ID_DOLLAR1_PRESENT: 'NO',
      MESSAGE_ID_ID_PRESENT: 'NO',
      EXTRACTED_PROVIDER_ID_PRESENT: 'NO',
      SEND_EXCEPTION_TYPE: null,
    };

    console.error(JSON.stringify({
      marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
      stage: 'whatsapp-media-send',
      hasMedia: Boolean(media),
      mimeType: media?.mimeType ?? null,
      dataBytes: media ? Buffer.byteLength(media.base64, 'base64') : 0,
      filename: mediaFileName,
      callShape: media ? 'client.sendMessage(chatId, media, { caption: text, sendSeen: false, waitUntilMsgSent: true })' : 'client.sendMessage(chatId, text)',
    }));

    const content = media ? mediaPayload : text;
    const sendEnteredAtUtc = utcDiagnosticNow();
    console.error(JSON.stringify({
      marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
      stage: 'whatsapp-send-call-diagnostic',
      outcome: 'entered',
      enteredAtUtc: sendEnteredAtUtc,
      customerMessageIdPresent: normalizedCustomerMessageId !== null,
    }));

    const sendCallPromise = (async () => {
      try {
        const message = await this.client.sendMessage(chatId, content, sendOptions);
        this.lastSendCallState = 'returned';
        const resultId = describeResultId(message);
        this.lastSendDiagnostics.SEND_MESSAGE_RETURNED = message === undefined ? 'NO' : 'YES';
        this.lastSendDiagnostics.RETURN_OBJECT_TYPE = message === null ? 'null' : message === undefined ? 'undefined' : Array.isArray(message) ? 'array' : typeof message;

        const providerMessageId = extractProviderMessageId(message);
        this.lastSendDiagnostics.MESSAGE_ID_PRESENT = resultId.idKeyNames.includes('id') ? 'YES' : 'NO';
        this.lastSendDiagnostics.MESSAGE_ID_SERIALIZED_PRESENT = resultId.idFieldPresence._serialized ? 'YES' : 'NO';
        this.lastSendDiagnostics.MESSAGE_ID_DOLLAR1_PRESENT = resultId.idFieldPresence.$1 ? 'YES' : 'NO';
        this.lastSendDiagnostics.MESSAGE_ID_ID_PRESENT = resultId.idFieldPresence.id ? 'YES' : 'NO';
        this.lastSendDiagnostics.EXTRACTED_PROVIDER_ID_PRESENT = providerMessageId ? 'YES' : 'NO';
        this.lastSendDiagnostics.SEND_EXCEPTION_TYPE = null;

        console.error(JSON.stringify({
          marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
          stage: 'whatsapp-send-call-diagnostic',
          outcome: 'returned',
          returnedAtUtc: utcDiagnosticNow(),
          returnKind: message === null ? 'null' : message === undefined ? 'undefined' : Array.isArray(message) ? 'array' : typeof message,
          idKeyNames: resultId.idKeyNames,
          idFieldPresence: resultId.idFieldPresence,
          providerReferencePresent: Boolean(providerMessageId),
        }));

        if (providerMessageId) {
          this.trackKnownProviderId(providerMessageId);
          let request = null;
          if (normalizedCustomerMessageId !== null) {
            request = this.pendingConfirmations.find(item =>
              !item.resolved
              && item.customerMessageId === normalizedCustomerMessageId);
          }
          if (!request) {
            request = this.pendingConfirmations.find(item =>
              !item.resolved
              && item.recipient === normalizeChatRecipient(recipient)
              && item.text === String(text ?? '').trim()
              && item.mediaSignature === (media ? `${media.mimeType}:${media.filename}:${Buffer.byteLength(media.base64, 'base64')}` : null));
          }
          if (request) {
            request.resolved = true;
            clearTimeout(request.timer);
            this.pendingConfirmations = this.pendingConfirmations.filter(item => item !== request);
            request.resolve(providerMessageId);
          }
          if (normalizedCustomerMessageId !== null) {
            this.emit('provider-id', providerMessageId, normalizedCustomerMessageId);
          }
        }

        return { kind: 'returned', providerMessageId };
      } catch (error) {
        this.lastSendCallState = 'exception';
        this.lastSendDiagnostics.SEND_MESSAGE_RETURNED = 'NO';
        this.lastSendDiagnostics.RETURN_OBJECT_TYPE = 'null';
        this.lastSendDiagnostics.MESSAGE_ID_PRESENT = 'NO';
        this.lastSendDiagnostics.MESSAGE_ID_SERIALIZED_PRESENT = 'NO';
        this.lastSendDiagnostics.MESSAGE_ID_DOLLAR1_PRESENT = 'NO';
        this.lastSendDiagnostics.MESSAGE_ID_ID_PRESENT = 'NO';
        this.lastSendDiagnostics.EXTRACTED_PROVIDER_ID_PRESENT = 'NO';
        this.lastSendDiagnostics.SEND_EXCEPTION_TYPE = error && typeof error === 'object' && 'name' in error && typeof error.name === 'string' ? error.name : (error instanceof Error ? 'Error' : String(error));
        console.error(JSON.stringify({
          marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
          stage: 'whatsapp-send-call-diagnostic',
          outcome: 'exception',
          exceptionAtUtc: utcDiagnosticNow(),
          exceptionType: this.lastSendDiagnostics.SEND_EXCEPTION_TYPE,
        }));
        return { kind: 'exception', providerMessageId: null };
      }
    })();

    const raced = await Promise.race([
      sendCallPromise,
      confirmationWait.then(providerMessageId => ({ kind: 'confirmation', providerMessageId })),
    ]);

    if (raced.kind === 'confirmation') {
      if (raced.providerMessageId) {
        this.trackKnownProviderId(raced.providerMessageId);
        if (normalizedCustomerMessageId !== null) {
          this.emit('provider-id', raced.providerMessageId, normalizedCustomerMessageId);
        }
        this.lastSendDiagnostics.EXTRACTED_PROVIDER_ID_PRESENT = 'YES';
      }
      console.error(JSON.stringify({
        marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
        stage: 'official-confirmation-result',
        outcome: raced.providerMessageId ? 'sent' : 'unconfirmed',
        trustedProviderIdPresent: Boolean(raced.providerMessageId),
        confirmationAtUtc: raced.providerMessageId ? utcDiagnosticNow() : null,
        timeoutAtUtc: raced.providerMessageId ? null : utcDiagnosticNow(),
        sendCallStateAtResult: this.lastSendCallState,
      }));
      if (!raced.providerMessageId && this.lastSendCallState === 'pending') {
        console.error(JSON.stringify({
          marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
          stage: 'whatsapp-send-call-diagnostic',
          outcome: 'timeout-before-return',
          timeoutAtUtc: utcDiagnosticNow(),
        }));
      }
      this.pendingCustomerMessageId = null;
      return raced.providerMessageId;
    }

    if (raced.providerMessageId) {
      this.lastSendDiagnostics.EXTRACTED_PROVIDER_ID_PRESENT = 'YES';
      console.error(JSON.stringify({
        marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
        stage: 'whatsapp-send-result',
        outcome: 'accepted',
        providerReferencePresent: true,
        hasMedia: Boolean(media),
        returnedAtUtc: utcDiagnosticNow(),
      }));
      this.pendingCustomerMessageId = null;
      return raced.providerMessageId;
    }

    const confirmedId = await confirmationWait;
    if (confirmedId) {
      this.trackKnownProviderId(confirmedId);
      if (normalizedCustomerMessageId !== null) {
        this.emit('provider-id', confirmedId, normalizedCustomerMessageId);
      }
    }
    this.lastSendDiagnostics.EXTRACTED_PROVIDER_ID_PRESENT = confirmedId ? 'YES' : 'NO';
    console.error(JSON.stringify({
      marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
      stage: 'official-confirmation-result',
      outcome: confirmedId ? 'sent' : 'unconfirmed',
      trustedProviderIdPresent: Boolean(confirmedId),
      confirmationAtUtc: confirmedId ? utcDiagnosticNow() : null,
      timeoutAtUtc: confirmedId ? null : utcDiagnosticNow(),
      sendCallStateAtResult: this.lastSendCallState,
    }));
    this.pendingCustomerMessageId = null;
    return confirmedId;
  }

  waitForOfficialSendConfirmation({ recipient, text, media, customerMessageId }) {
    return new Promise(resolve => {
      const normalizedCustomerMessageId = customerMessageId == null
        ? null
        : String(customerMessageId);
      const request = {
        recipient: normalizeChatRecipient(recipient),
        text: normalizeConfirmationText(text),
        mediaSignature: media ? `${media.mimeType}:${media.filename}:${Buffer.byteLength(media.base64, 'base64')}` : null,
        customerMessageId: normalizedCustomerMessageId,
        resolved: false,
        eligible: (message) => {
          if (deriveOutgoingFromMe(message) !== true) return false;
          const eventChat = getEventRecipient(message);
          if (eventChat && eventChat !== request.recipient) return false;
          const eventTextCandidates = getEventTextCandidates(message);
          if (request.text && eventTextCandidates.length > 0
              && !eventTextCandidates.includes(request.text)) return false;
          const eventHasMedia = hasOutgoingMedia(message);
          if (media && !eventHasMedia) return false;
          if (!media && eventHasMedia) return false;
          return true;
        },
        resolve,
        timer: setTimeout(() => {
          console.error(JSON.stringify({
            marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
            stage: 'confirmation-timeout',
            outcome: 'expired',
            timeoutMs: this.confirmationTimeoutMs,
            timeoutAtUtc: utcDiagnosticNow(),
            sendCallStateAtTimeout: this.lastSendCallState,
          }));
          this.pendingConfirmations = this.pendingConfirmations.filter(item => item !== request);
          this.recentOfficialMessageCreates = this.recentOfficialMessageCreates.filter(item =>
            item.recipient !== request.recipient
            || item.text !== request.text
            || item.customerMessageId !== request.customerMessageId);
          if (!request.resolved) resolve(null);
        }, this.confirmationTimeoutMs),
      };

      const duplicate = this.pendingConfirmations.some(item => !item.resolved
        && item.recipient === request.recipient
        && item.text === request.text
        && item.mediaSignature === request.mediaSignature);
      if (duplicate) {
        console.error(JSON.stringify({
          marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
          stage: 'confirmation-correlation',
          outcome: 'rejected',
          reason: 'ambiguous-concurrent-send',
        }));
        resolve(null);
        return;
      }

      const replay = this.recentOfficialMessageCreates.find(item => {
        const keyMatches = item.recipient === request.recipient
          && (!request.text || !item.text || item.text === request.text)
          && (media
            ? item.hasMedia === true
            : item.mediaSignature === null);
        if (!keyMatches) return false;
        if (normalizedCustomerMessageId !== null) {
          return item.customerMessageId === normalizedCustomerMessageId;
        }
        return true;
      });
      if (replay) {
        this.recentOfficialMessageCreates = this.recentOfficialMessageCreates.filter(item => item !== replay);
        request.resolved = true;
        clearTimeout(request.timer);
        this.pendingConfirmations = this.pendingConfirmations.filter(item => item !== request);
        if (normalizedCustomerMessageId !== null) {
          this.emit('provider-id', replay.providerMessageId, normalizedCustomerMessageId);
        }
        resolve(replay.providerMessageId);
        console.error(JSON.stringify({
          marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
          stage: 'confirmation-correlation',
          outcome: 'replayed-early',
          reason: normalizedCustomerMessageId !== null
            ? 'customer-message-id-and-official-event'
            : 'recent-official-message-create-match',
          trustedProviderIdPresent: true,
        }));
        return;
      }

      this.pendingConfirmations.push(request);
      console.error(JSON.stringify({
        marker: 'LOCAL_WA_SAFE_OBSERVABILITY',
        stage: 'confirmation-wait',
        outcome: 'pending',
        timeoutMs: this.confirmationTimeoutMs,
      }));
    });
  }
}

function normalizeConfirmationText(value) {
  if (typeof value !== 'string') return '';
  return value.normalize('NFKC')
    .replace(/[ -]/g, ' ')
    .replace(/[ -]/g, ' ')
    .replace(/[\u0610-\u061a\u064b-\u065f\u0670\u06d6-\u06ed\u200c-\u200f\u202a-\u202e\u2060-\u206f]/gu, '')
    .replace(/\u0640/g, '')
    .replace(/[\r\n\t ]+/g, ' ')
    .trim();
}

function hasOutgoingMedia(message) {
  return Boolean(message?.hasMedia
    || message?.type === 'image'
    || message?.type === 'video'
    || message?.type === 'document'
    || message?._data?.hasMedia
    || message?._data?.type === 'image'
    || message?._data?.type === 'video'
    || message?._data?.type === 'document');
}

function getEventTextCandidates(message) {
  const values = [
    message?.body,
    message?.caption,
    message?._data?.body,
    message?._data?.caption,
    message?.message?.body,
    message?.message?.caption,
    message?.data?.body,
    message?.data?.caption,
  ];
  return [...new Set(values
    .map(normalizeConfirmationText)
    .filter(Boolean))];
}

function getEventRecipient(message) {
  if (!message || typeof message !== 'object') return null;
  return normalizeChatRecipient(
    message?.to?._serialized ?? message?.to?.$1 ?? message?.to
    ?? message?.from?._serialized ?? message?.from?.$1 ?? message?.from
    ?? message?._data?.to?._serialized ?? message?._data?.to?.$1 ?? message?._data?.to
    ?? message?._data?.from?._serialized ?? message?._data?.from?.$1 ?? message?._data?.from
    ?? message?.message?.to?._serialized ?? message?.message?.to?.$1 ?? message?.message?.to
    ?? message?.message?.from?._serialized ?? message?.message?.from?.$1 ?? message?.message?.from
    ?? message?.data?.to?._serialized ?? message?.data?.to?.$1 ?? message?.data?.to
    ?? message?.data?.from?._serialized ?? message?.data?.from?.$1 ?? message?.data?.from
  );
}

function deriveOutgoingFromMe(message) {
  if (!message || typeof message !== 'object') return null;
  if (message.fromMe === false || message._data?.fromMe === false) return false;
  if (message.fromMe === true) return true;
  const containers = [message.id, message._data?.id, message.data?.id, message.message?.id];
  for (const container of containers) {
    if (container && typeof container === 'object' && container.fromMe === false) return false;
  }
  for (const container of containers) {
    if (container && typeof container === 'object' && container.fromMe === true) return true;
  }
  return null;
}

function normalizeChatRecipient(value) {
  if (value && typeof value === 'object') {
    value = value._serialized
      ?? value.$1
      ?? value._id
      ?? (typeof value.toString === 'function' ? value.toString() : null)
      ?? (typeof value.user === 'string' && typeof value.server === 'string' ? `${value.user}@${value.server}` : null);
  }
  if (typeof value !== 'string') return null;
  const digits = value.replace(/\D+/g, '');
  if (!digits) return null;
  const normalized = digits.startsWith('00') ? digits.slice(2) : digits;
  if (normalized.startsWith('967')) {
    const local = normalized.slice(3);
    if (local.length === 9 && local.startsWith('7')) return `${normalized}@c.us`;
    return null;
  }
  if (normalized.length === 9 && normalized.startsWith('7')) return `967${normalized}@c.us`;
  return null;
}

function isSafeProviderValue(value) {
  if (typeof value !== 'string') return false;
  const normalized = value.trim();
  if (!normalized || normalized.length > 200) return false;
  const lower = normalized.toLowerCase();
  const blocked = [
    'undefined', 'null', 'placeholder', 'fake', 'mock', 'test', 'example', 'invalid',
    'n/a', 'na', 'temp', 'unknown', 'fallback-id', 'sample-id', 'placeholder-id',
  ];
  if (blocked.includes(lower)) return false;
  if (/^(?:undefined|null|placeholder|fake|mock|test|invalid|unknown)[-_.:\s]/.test(lower)) return false;
  if (lower.startsWith('fallback-id') || lower.startsWith('placeholder')) return false;
  if (lower.startsWith('tok_')) return false;
  return true;
}

function reconstructSerializedMessageId(idObject) {
  if (!idObject || typeof idObject !== 'object') return null;
  if (idObject.fromMe !== true || typeof idObject.id !== 'string') return null;

  const remote = normalizeChatRecipient(idObject.remote);
  if (!remote) return null;
  const localId = idObject.id.trim();
  if (!isSafeProviderValue(localId)) return null;
  if (/(?:undefined|null)/i.test(remote) || /(?:undefined|null)/i.test(localId)) return null;

  const reconstructed = `true_${remote}_${localId}`;
  return isSafeProviderValue(reconstructed) ? reconstructed : null;
}

function isOfficialProviderIdCandidate(value) {
  if (!isSafeProviderValue(value)) return false;
  const normalized = value.trim();
  return normalized.toLowerCase().startsWith('wamid.')
    || /^true_[^_]+_[^_]+$/.test(normalized);
}

function utcDiagnosticNow() {
  return new Date().toISOString();
}

function describeResultId(message) {
  if (!message || typeof message !== 'object') {
    return { idKeyNames: [], idFieldPresence: { _serialized: false, $1: false, id: false, remote: false, fromMe: false } };
  }
  const directId = message.id && typeof message.id === 'object' ? message.id : null;
  const nestedId = message._data?.id && typeof message._data.id === 'object'
    ? message._data.id
    : message.data?.id && typeof message.data.id === 'object'
      ? message.data.id
      : message.message?.id && typeof message.message.id === 'object'
        ? message.message.id
        : null;
  const idObject = directId ?? nestedId;
  if (!idObject) {
    return { idKeyNames: [], idFieldPresence: { _serialized: false, $1: false, id: false, remote: false, fromMe: false } };
  }
  const remote = idObject.remote;
  return {
    idKeyNames: Object.keys(idObject),
    idFieldPresence: {
      _serialized: typeof idObject._serialized === 'string',
      $1: typeof idObject.$1 === 'string',
      id: typeof idObject.id === 'string',
      remote: typeof remote === 'string' || (remote !== null && typeof remote === 'object'),
      fromMe: typeof idObject.fromMe === 'boolean',
    },
  };
}

function extractProviderMessageId(message) {
  if (!message || typeof message !== 'object') return null;
  if (message.fromMe === false || message._data?.fromMe === false) return null;

  const idContainer = message.id && typeof message.id === 'object' ? message.id : null;
  if (idContainer?.fromMe === false) return null;

  const officialCandidates = [
    idContainer?._serialized,
    typeof message._serialized === 'string' ? message._serialized : null,
    idContainer?.['$1'],
    typeof message.id === 'string' ? message.id : null,
  ];

  for (const value of officialCandidates) {
    if (typeof value !== 'string') continue;
    const normalized = value.trim();
    if (isOfficialProviderIdCandidate(normalized) && isSafeProviderValue(normalized)) return normalized;
  }

  const nestedCandidates = [
    message.message?.id?._serialized,
    message.message?.id?.$1,
    message.message?._serialized,
    message.data?.message?.id?._serialized,
    message.data?.message?.id?.$1,
    message.data?.id?._serialized,
    message.data?.id?.$1,
    typeof message.data?.id === 'string' ? message.data.id : null,
    message._data?.id?._serialized,
    message._data?.id?.$1,
    typeof message._data?.id === 'string' ? message._data.id : null,
    message._data?.message?.id?._serialized,
    message._data?.message?.id?.$1,
  ];
  for (const value of nestedCandidates) {
    if (typeof value !== 'string') continue;
    const normalized = value.trim();
    if (isOfficialProviderIdCandidate(normalized) && isSafeProviderValue(normalized)) return normalized;
  }

  const idContainers = [
    idContainer,
    message.message?.id,
    message.data?.message?.id,
    message.data?.id,
    message._data?.id,
    message._data?.message?.id,
  ];
  for (const container of idContainers) {
    if (container && typeof container === 'object' && container.fromMe === false) continue;
    const reconstructed = reconstructSerializedMessageId(container);
    if (reconstructed) return reconstructed;
  }

  const directIdContainers = [
    idContainer,
    message.message?.id,
    message.data?.id,
    message._data?.id,
  ];
  for (const container of directIdContainers) {
    if (!container || typeof container !== 'object') continue;
    if (container.fromMe === false) continue;
    if (typeof container.id === 'string' && isOfficialProviderIdCandidate(container.id)) {
      return container.id.trim();
    }
  }

  return null;
}