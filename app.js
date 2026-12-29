(() => {
  'use strict';

  const $ = (sel, root = document) => root.querySelector(sel);
  const $$ = (sel, root = document) => Array.from(root.querySelectorAll(sel));

  const CONFIG = {
    signalPrefix: 'PUL1:',
    rawPrefix: 'PUL0:',
    lanes: 4,
    chunkSize: 32 * 1024,
    headerSize: 12,
    // Throughput tuning. All lanes share one SCTP association, so speed comes from keeping that
    // pipe full (big per-lane buffers) and from batching disk reads and writes instead of doing
    // one small blob read / OPFS write per packet.
    readBlockChunks: 16,              // read 512KB from disk per lane, then carve packets from it
    highWater: 4 * 1024 * 1024,       // pause a lane while this much waits inside the browser
    lowWater: 2 * 1024 * 1024,        // bufferedamountlow threshold: resume sending here
    writeFlushBytes: 1024 * 1024,     // coalesce contiguous incoming chunks into 1MB writes
    maxRepairRounds: 6,               // how often the receiver may ask for lost chunks
    repairRetryMs: 1600,              // ask again if a repair round did not complete by then
    maxMissingRatio: 0.4,             // give up when more than this share of the file is missing
    maxMissingRanges: 2000,           // more separate gaps than this cannot be repaired usefully
    maxChunks: 4194304,               // 4M chunks = 128GB with 32KB chunks (keeps the chunk map small)
    turbo: true,                      // unordered, partially reliable lanes + receiver-driven repair
    iceTimeout: 2600,
    // The answerer waits while the user takes the fresh QR/code over to the other device
    // (scan or one-tap copy + paste). That must never kill a healthy session, so it is generous.
    connectTimeoutOfferer: 90000,
    connectTimeoutAnswerer: 10 * 60 * 1000,
    readyTimeout: 15000,
    ackTimeout: 180000,
    memoryLimit: 192 * 1024 * 1024,
    laneNames: ['fc-0', 'fc-1', 'fc-2', 'fc-3'],
  };

  const els = {
    homeView: $('#homeView'),
    stepsSection: $('#stepsSection'),
    sessionView: $('#sessionView'),
    brandLink: $('#brandLink'),
    installBtn: $('#installBtn'),
    helpBtn: $('#helpBtn'),
    startHostBtn: $('#startHostBtn'),
    startJoinBtn: $('#startJoinBtn'),
    leaveBtn: $('#leaveBtn'),
    disconnectBtn: $('#disconnectBtn'),
    sessionDot: $('#sessionDot'),
    sessionTitle: $('#sessionTitle'),
    sessionSubtitle: $('#sessionSubtitle'),
    pairingPanel: $('#pairingPanel'),
    pairKicker: $('#pairKicker'),
    pairTitle: $('#pairTitle'),
    pairText: $('#pairText'),
    pairSteps: $('#pairSteps'),
    pairActions: $('#pairActions'),
    pairHint: $('#pairHint'),
    qrTarget: $('#qrTarget'),
    qrLoading: $('#qrLoading'),
    qrCaption: $('#qrCaption'),
    verifyPanel: $('#verifyPanel'),
    sasCode: $('#sasCode'),
    verifyOkBtn: $('#verifyOkBtn'),
    verifyNoBtn: $('#verifyNoBtn'),
    verifyHint: $('#verifyHint'),
    workspace: $('#workspace'),
    peerName: $('#peerName'),
    routeInfo: $('#routeInfo'),
    speedValue: $('#speedValue'),
    tabSend: $('#tabSend'),
    tabReceive: $('#tabReceive'),
    panelSend: $('#panelSend'),
    panelReceive: $('#panelReceive'),
    sendTabCount: $('#sendTabCount'),
    receiveTabCount: $('#receiveTabCount'),
    dropzone: $('#dropzone'),
    fileInput: $('#fileInput'),
    outList: $('#outList'),
    outEmpty: $('#outEmpty'),
    outCount: $('#outCount'),
    inList: $('#inList'),
    inEmpty: $('#inEmpty'),
    inCount: $('#inCount'),
    saveAllBtn: $('#saveAllBtn'),
    scannerModal: $('#scannerModal'),
    scannerKicker: $('#scannerKicker'),
    scannerTitle: $('#scannerTitle'),
    scannerHelp: $('#scannerHelp'),
    scannerVideo: $('#scannerVideo'),
    scannerCanvas: $('#scannerCanvas'),
    scannerMessage: $('#scannerMessage'),
    scannerView: $('#scannerView'),
    scannerShow: $('#scannerShow'),
    scannerShowQr: $('#scannerShowQr'),
    scannerShowCopy: $('#scannerShowCopy'),
    scannerShowClose: $('#scannerShowClose'),
    scannerMineBtn: $('#scannerMineBtn'),
    scannerClose: $('#scannerClose'),
    manualCodeInput: $('#manualCodeInput'),
    manualPasteBtn: $('#manualPasteBtn'),
    manualSubmit: $('#manualSubmit'),
    helpModal: $('#helpModal'),
    helpClose: $('#helpClose'),
    helpInstallBtn: $('#helpInstallBtn'),
    helpDoneBtn: $('#helpDoneBtn'),
    toastRegion: $('#toastRegion'),
    liveRegion: $('#liveRegion'),
  };

  class PulError extends Error {
    constructor(code, message) {
      super(message || code);
      this.name = 'PulError';
      this.code = code;
    }
  }

  const ERROR_TEXT = {
    BAD_CODE: 'این کد معتبر نیست یا کامل کپی نشده است. کد را دوباره از دستگاه مقابل بگیر.',
    WRONG_TYPE: 'این کد به این مرحله مربوط نیست. کد نمایش‌داده‌شده روی دستگاه مقابل را اسکن کن.',
    NO_LOCAL_CANDIDATES: 'نشانی شبکهٔ محلی پیدا نشد. هر دو دستگاه را به یک وای‌فای یا هات‌اسپات وصل کن؛ اگر VPN روشن است، دسترسی شبکهٔ محلی را آزاد کن.',
    CAMERA_UNAVAILABLE: 'دوربین در دسترس نیست. کد را از دستگاه دیگر کپی کن و در کادر «کد را دستی وارد کن» بچسبان.',
    CONNECT_TIMEOUT: 'زمان اتصال تمام شد. هر دو دستگاه را روی یک شبکهٔ محلی بررسی کن و دوباره تلاش کن.',
    CONNECTION_FAILED: 'اتصال مستقیم برقرار نشد. VPN را روی هر دو دستگاه خاموش کن (یا پل را از VPN مستثنا کن) و هر دو را به یک وای‌فای یا هات‌اسپات وصل کن.',
    CONNECTION_LOST: 'ارتباط قطع شد. اگر فایلی نیمه‌کاره بود، دوباره وصل شو و از ابتدا بفرست.',
    STORAGE: 'حافظهٔ موقت مرورگر برای دریافت این فایل کافی نیست یا اجازهٔ نوشتن نداد.',
    STORAGE_FULL: 'فضای ذخیره‌سازی کافی نیست. چند فایل قدیمی‌تر را پاک کن یا فایل کوچک‌تری بفرست.',
    SEND_FAILED: 'ارسال کامل نشد. اتصال را بررسی کن و دوباره تلاش کن.',
    NOT_SUPPORTED: 'این مرورگر از انتقال مستقیم WebRTC پشتیبانی نمی‌کند. از Chrome یا Edge نسخهٔ جدید استفاده کن.',
    WEBRTC_MISSING: 'امکان ساخت اتصال مستقیم در این مرورگر وجود ندارد.',
  };

  function explainError(err) {
    if (err instanceof PulError) {
      return err.message && err.message !== err.code ? err.message : (ERROR_TEXT[err.code] || 'خطایی پیش آمد. دوباره تلاش کن.');
    }
    if (err && err.name === 'NotAllowedError') return ERROR_TEXT.CAMERA_UNAVAILABLE;
    if (err && err.name === 'QuotaExceededError') return ERROR_TEXT.STORAGE_FULL;
    return 'خطای پیش‌بینی‌نشده‌ای رخ داد. دوباره تلاش کن.';
  }

  const state = {
    phase: 'idle',
    role: null,
    pc: null,
    channels: { ctrl: null, lanes: [null, null, null, null] },
    openLabels: new Set(),
    channelsReadyPromise: null,
    resolveChannelsReady: null,
    channelsReadyFired: false,
    sas: null,
    localConfirmed: false,
    remoteConfirmed: false,
    verified: false,
    offerCode: null,
    answerCode: null,
    remoteName: 'دستگاه دوم',
    remoteTurbo: false,
    localName: 'این دستگاه',
    localAddrs: [],
    scanMode: null,
    workspaceTab: 'send',
    previewMode: false,
    scanner: { stream: null, timer: null, detector: null, processing: false, closed: true, showingQr: false, processingAction: false },
    waiters: new Map(),
    earlyAcks: new Map(),
    outgoing: [],
    outgoingCounter: 0,
    incoming: new Map(),
    received: [],
    pumping: false,
    sentWindow: 0,
    recvWindow: 0,
    speed: 0,
    lastTick: performance.now(),
    uiTimer: null,
    connectTimer: null,
    disconnectTimer: null,
    statsTimer: null,
    disconnecting: false,
    ended: false,
    deferredInstallPrompt: null,
    wakeLock: null,
  };

  const objectUrls = new Set();

  try {
    const stored = localStorage.getItem('pul-device-name');
    if (stored) state.localName = stored.slice(0, 40);
    else {
      state.localName = detectDeviceName();
      localStorage.setItem('pul-device-name', state.localName);
    }
  } catch {
    state.localName = detectDeviceName();
  }

  /* ============================================================
     Utilities
     ============================================================ */

  function detectDeviceName() {
    const ua = navigator.userAgent || '';
    const platform = (navigator.userAgentData && navigator.userAgentData.platform) || navigator.platform || '';
    const all = `${platform} ${ua}`;
    if (/Android/i.test(ua)) return 'گوشی اندروید';
    if (/Windows/i.test(all)) return 'رایانهٔ ویندوز';
    if (/iPad/i.test(ua)) return 'آیپد';
    if (/iPhone|iPod/i.test(ua)) return 'گوشی آیفون';
    if (/Mac/i.test(all)) return 'رایانهٔ مک';
    if (/Linux/i.test(all)) return 'رایانهٔ لینوکس';
    return 'این دستگاه';
  }

  // A phone/tablet has the camera that actually scans reliably, so it always takes the scanner
  // side of the pairing (it scans the other device's code first, then shows its own code).
  // A desktop/laptop shows the code first and only scans/pastes the reply.
  function isScannerDevice() {
    const ua = navigator.userAgent || '';
    const platform = (navigator.userAgentData && navigator.userAgentData.platform) || navigator.platform || '';
    return /Android|iPhone|iPad|iPod|Mobile/i.test(ua) || /Android|iOS/i.test(platform);
  }

  function faNum(value, digits = 1) {
    return new Intl.NumberFormat('fa-IR', {
      maximumFractionDigits: digits,
      minimumFractionDigits: 0,
    }).format(value);
  }

  function faDigits(input) {
    const map = ['۰', '۱', '۲', '۳', '۴', '۵', '۶', '۷', '۸', '۹'];
    return String(input).replace(/\d/g, (d) => map[Number(d)]);
  }

  function formatBytes(bytes, digits = 1) {
    const n = Number(bytes) || 0;
    if (n < 1024) return `${faNum(n, 0)} بایت`;
    const units = ['کیلوبایت', 'مگابایت', 'گیگابایت', 'ترابایت'];
    let value = n;
    let unit = -1;
    do {
      value /= 1024;
      unit += 1;
    } while (value >= 1024 && unit < units.length - 1);
    return `${faNum(value, digits)} ${units[unit]}`;
  }

  function speedMBps(bytesPerSecond) {
    return Math.max(0, (Number(bytesPerSecond) || 0) / (1024 * 1024));
  }

  function sanitizeFileName(name) {
    let out = String(name || 'file').replace(/[\u0000-\u001f\u007f]/g, '').replace(/[\\/]/g, '_').trim();
    out = out.replace(/^\.+/, '');
    if (!out) out = 'file';
    if (out.length > 180) {
      const dot = out.lastIndexOf('.');
      const ext = dot > 0 && out.length - dot <= 12 ? out.slice(dot) : '';
      out = out.slice(0, 180 - ext.length) + ext;
    }
    return out;
  }

  function extensionOf(name) {
    const base = String(name || '').split(/[\\/]/).pop();
    const dot = base.lastIndexOf('.');
    if (dot <= 0 || dot === base.length - 1) return 'FILE';
    return base.slice(dot + 1).slice(0, 5).toUpperCase();
  }

  function randomUint32() {
    const buf = new Uint32Array(1);
    crypto.getRandomValues(buf);
    return buf[0] >>> 0;
  }

  function newFileId() {
    let id = randomUint32();
    let guard = 0;
    while ((id === 0 || state.outgoing.some((item) => item.id === id)) && guard < 20) {
      id = randomUint32();
      guard += 1;
    }
    return id || 1;
  }

  function sleep(ms) {
    return new Promise((resolve) => setTimeout(resolve, ms));
  }

  function announce(message) {
    if (els.liveRegion) els.liveRegion.textContent = message;
  }

  function toast(message, kind = '', duration = 5200) {
    if (!els.toastRegion) return;
    const node = document.createElement('div');
    node.className = `toast${kind ? ` is-${kind}` : ''}`;
    node.textContent = message;
    els.toastRegion.appendChild(node);
    const remove = () => {
      node.classList.add('is-leaving');
      setTimeout(() => node.remove(), 240);
    };
    setTimeout(remove, duration);
    node.addEventListener('click', remove);
  }

  function setButtonBusy(btn, busy, busyText) {
    if (!btn) return;
    if (busy) {
      if (!btn.dataset.idleHtml) btn.dataset.idleHtml = btn.innerHTML;
      btn.disabled = true;
      btn.textContent = busyText || 'کمی صبر کن…';
    } else {
      btn.disabled = false;
      if (btn.dataset.idleHtml) {
        btn.innerHTML = btn.dataset.idleHtml;
        delete btn.dataset.idleHtml;
      }
    }
  }

  /* ---------- CRC32 ---------- */
  const CRC_TABLE = (() => {
    const table = new Uint32Array(256);
    for (let i = 0; i < 256; i += 1) {
      let c = i;
      for (let k = 0; k < 8; k += 1) c = (c & 1) ? (0xedb88320 ^ (c >>> 1)) : (c >>> 1);
      table[i] = c >>> 0;
    }
    return table;
  })();

  function crc32(view) {
    let c = 0xffffffff;
    for (let i = 0; i < view.length; i += 1) c = CRC_TABLE[(c ^ view[i]) & 0xff] ^ (c >>> 8);
    return (c ^ 0xffffffff) >>> 0;
  }

  /* ---------- Base64url / compression ---------- */
  function bytesToBase64Url(bytes) {
    let binary = '';
    const step = 0x8000;
    for (let i = 0; i < bytes.length; i += step) {
      binary += String.fromCharCode.apply(null, bytes.subarray(i, Math.min(i + step, bytes.length)));
    }
    return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '');
  }

  function base64UrlToBytes(text) {
    const clean = String(text).replace(/-/g, '+').replace(/_/g, '/');
    if (!/^[A-Za-z0-9+/]*={0,2}$/.test(clean)) throw new PulError('BAD_CODE');
    const padded = clean + '='.repeat((4 - (clean.length % 4)) % 4);
    let binary;
    try {
      binary = atob(padded);
    } catch {
      throw new PulError('BAD_CODE');
    }
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i += 1) bytes[i] = binary.charCodeAt(i);
    return bytes;
  }

  async function gzipBytes(bytes) {
    if (typeof CompressionStream === 'undefined') return null;
    try {
      const stream = new Blob([bytes]).stream().pipeThrough(new CompressionStream('gzip'));
      return new Uint8Array(await new Response(stream).arrayBuffer());
    } catch {
      return null;
    }
  }

  async function gunzipBytes(bytes) {
    try {
      const stream = new Blob([bytes]).stream().pipeThrough(new DecompressionStream('gzip'));
      return new Uint8Array(await new Response(stream).arrayBuffer());
    } catch {
      throw new PulError('BAD_CODE');
    }
  }

  async function encodeSignal(payload) {
    const raw = new TextEncoder().encode(JSON.stringify(payload));
    const gz = await gzipBytes(raw);
    if (gz && gz.length + 24 < raw.length) return CONFIG.signalPrefix + bytesToBase64Url(gz);
    return CONFIG.rawPrefix + bytesToBase64Url(raw);
  }

  async function decodeSignal(input) {
    const code = String(input || '').trim().replace(/\s+/g, '');
    let bytes;
    if (code.startsWith(CONFIG.signalPrefix)) {
      if (typeof DecompressionStream === 'undefined') throw new PulError('BAD_CODE');
      bytes = await gunzipBytes(base64UrlToBytes(code.slice(CONFIG.signalPrefix.length)));
    } else if (code.startsWith(CONFIG.rawPrefix)) {
      bytes = base64UrlToBytes(code.slice(CONFIG.rawPrefix.length));
    } else {
      throw new PulError('BAD_CODE');
    }
    let payload;
    try {
      payload = JSON.parse(new TextDecoder().decode(bytes));
    } catch {
      throw new PulError('BAD_CODE');
    }
    if (!payload || typeof payload.sdp !== 'string' || !['offer', 'answer'].includes(payload.t)) {
      throw new PulError('BAD_CODE');
    }
    return payload;
  }

  /* ============================================================
     Network scoping: only host candidates on local ranges
     ============================================================ */

  function isLanAddress(address, allowLoopback = false) {
    const addr = String(address || '').toLowerCase().trim();
    if (!addr) return false;
    if (addr.endsWith('.local')) return true;
    if (addr.includes(':')) {
      if (addr === '::1') return allowLoopback;
      // IPv6 link-local (fe80::/10) and unique local (fc00::/7)
      if (/^fe[89ab][0-9a-f]:/.test(addr)) return true;
      if (/^f[cd][0-9a-f]{2}:/.test(addr)) return true;
      return false;
    }
    const parts = addr.split('.').map(Number);
    if (parts.length !== 4 || parts.some((n) => !Number.isInteger(n) || n < 0 || n > 255)) return false;
    if (parts[0] === 127) return allowLoopback;
    if (parts[0] === 10) return true;
    if (parts[0] === 192 && parts[1] === 168) return true;
    if (parts[0] === 172 && parts[1] >= 16 && parts[1] <= 31) return true;
    if (parts[0] === 169 && parts[1] === 254) return true;
    // Global IPv4, CGNAT (100.64/10, often cellular or VPN overlays), and everything else are excluded.
    return false;
  }

  function parseCandidateLine(line) {
    const match = /^a=candidate:(\S+) (\d+) (\S+) (\d+) (\S+) (\d+) typ (\S+)(.*)$/.exec(line.trim());
    if (!match) return null;
    return {
      foundation: match[1],
      component: match[2],
      transport: match[3],
      priority: match[4],
      address: match[5],
      port: match[6],
      type: match[7],
      rest: match[8] || '',
    };
  }

  function filterSdp(sdp, { allowLoopback = false } = {}) {
    const kept = [];
    const addrs = [];
    let hostCount = 0;
    let lines = String(sdp || '').split(/\r?\n/);
    for (const line of lines) {
      if (line.startsWith('a=candidate:')) {
        const cand = parseCandidateLine(line);
        if (!cand) continue;
        if (cand.type !== 'host') continue;
        if (!isLanAddress(cand.address, allowLoopback)) continue;
        kept.push(line);
        hostCount += 1;
        if (!addrs.includes(cand.address)) addrs.push(cand.address);
      } else if (line.startsWith('a=remote-candidates:') || line.startsWith('a=end-of-candidates')) {
        continue;
      } else {
        kept.push(line);
      }
    }
    while (kept.length && kept[kept.length - 1] === '') kept.pop();
    return { sdp: `${kept.join('\r\n')}\r\n`, hostCount, addrs };
  }

  /* ============================================================
     Peer connection & signaling
     ============================================================ */

  function ensureWebRtc() {
    if (typeof RTCPeerConnection === 'undefined') throw new PulError('WEBRTC_MISSING');
  }

  // File lanes are unordered and partially reliable: a lost packet never head-of-line-blocks the
  // rest of the file, and whatever is still missing is detected by the receiver's chunk map and
  // requested again after the sender finishes. The control channel stays ordered and reliable.
  function laneChannelInit() {
    return CONFIG.turbo ? { ordered: false, maxRetransmits: 1 } : { ordered: true };
  }

  function resetChannelState() {
    state.channels = { ctrl: null, lanes: new Array(CONFIG.lanes).fill(null) };
    state.remoteTurbo = false;
    state.openLabels = new Set();
    state.channelsReadyFired = false;
    state.channelsReadyPromise = new Promise((resolve) => {
      state.resolveChannelsReady = resolve;
    });
  }

  function newPeerConnection() {
    ensureWebRtc();
    // No iceServers: no STUN, no TURN, no third-party server is ever contacted.
    const pc = new RTCPeerConnection({
      iceServers: [],
      iceTransportPolicy: 'all',
      bundlePolicy: 'max-bundle',
      rtcpMuxPolicy: 'require',
    });
    pc.addEventListener('connectionstatechange', () => {
      if (!state.pc || state.pc !== pc || state.disconnecting) return;
      const s = pc.connectionState;
      if (s === 'connected') {
        clearTimeout(state.disconnectTimer);
      } else if (s === 'disconnected') {
        clearTimeout(state.disconnectTimer);
        state.disconnectTimer = setTimeout(() => {
          if (state.pc === pc && !state.disconnecting && !['connected', 'closed'].includes(pc.connectionState)) {
            handleConnectionLost(new PulError('CONNECTION_LOST'));
          }
        }, 9000);
      } else if (s === 'failed') {
        handleConnectionLost(new PulError('CONNECTION_FAILED'));
      }
    });
    return pc;
  }

  function registerChannel(channel, label) {
    channel.binaryType = 'arraybuffer';
    if (label === 'fc-ctrl') {
      state.channels.ctrl = channel;
      channel.onmessage = (event) => {
        if (typeof event.data === 'string') onControlMessage(event.data);
      };
      channel.onclose = () => onChannelClosed(label);
    } else {
      const laneIndex = CONFIG.laneNames.indexOf(label);
      if (laneIndex < 0) {
        try { channel.close(); } catch { /* ignore */ }
        return;
      }
      state.channels.lanes[laneIndex] = channel;
      channel.bufferedAmountLowThreshold = CONFIG.lowWater;
      channel.onmessage = (event) => {
        if (event.data instanceof ArrayBuffer) onLanePacket(laneIndex, event.data);
      };
      channel.onclose = () => onChannelClosed(label);
    }
    channel.onopen = () => {
      if (!state.channels || state.channels.ctrl !== channel) {
        if (label !== 'fc-ctrl' && state.channels.lanes[CONFIG.laneNames.indexOf(label)] !== channel) return;
        if (label === 'fc-ctrl' && state.channels.ctrl !== channel) return;
      }
      state.openLabels.add(label);
      if (state.openLabels.size === CONFIG.lanes + 1 && !state.channelsReadyFired) {
        state.channelsReadyFired = true;
        if (state.resolveChannelsReady) state.resolveChannelsReady();
        onAllChannelsOpen().catch((err) => handleConnectionLost(err));
      }
    };
    channel.onerror = () => { /* close/connection handlers report the failure */ };
  }

  function onChannelClosed(label) {
    if (state.disconnecting || state.ended) return;
    if (state.phase === 'connecting' || state.phase === 'verify' || state.phase === 'connected' || state.phase === 'show-answer' || state.phase === 'show-offer') {
      // A channel closing before the session is verified is a normal part of a failed handshake.
      if (state.phase === 'connecting' || state.phase === 'verify' || state.phase === 'connected') {
        handleConnectionLost(new PulError('CONNECTION_LOST'));
      }
    }
  }

  function waitForIceGathering(pc, timeout = CONFIG.iceTimeout) {
    if (pc.iceGatheringState === 'complete') return Promise.resolve();
    return new Promise((resolve) => {
      let settled = false;
      const finish = () => {
        if (settled) return;
        settled = true;
        clearTimeout(timer);
        pc.removeEventListener('icegatheringstatechange', onChange);
        resolve();
      };
      const onChange = () => {
        if (pc.iceGatheringState === 'complete') finish();
      };
      const timer = setTimeout(finish, timeout);
      pc.addEventListener('icegatheringstatechange', onChange);
    });
  }

  function extractFingerprint(sdp) {
    const m = /^a=fingerprint:sha-256\s+([0-9A-Fa-f:]+)/m.exec(String(sdp || ''));
    return m ? m[1] : null;
  }

  async function computeSas(pc) {
    const localFp = extractFingerprint(pc.localDescription && pc.localDescription.sdp);
    const remoteFp = extractFingerprint(pc.remoteDescription && pc.remoteDescription.sdp);
    if (!localFp || !remoteFp) throw new PulError('CONNECTION_FAILED');
    const parts = [localFp.replace(/\s+/g, '').toLowerCase(), remoteFp.replace(/\s+/g, '').toLowerCase()].sort();
    const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(parts.join('|'))));
    const value = ((digest[0] << 16) | (digest[1] << 8) | digest[2]) % 1000000;
    return String(value).padStart(6, '0');
  }

  function clearConnectTimer() {
    clearTimeout(state.connectTimer);
    state.connectTimer = null;
  }

  function armConnectTimer(ms) {
    clearConnectTimer();
    const token = state.phase;
    state.connectTimer = setTimeout(() => {
      if (['connecting', 'show-answer', 'verify'].includes(state.phase) && state.phase === token) {
        handleConnectionLost(new PulError('CONNECT_TIMEOUT'));
      }
    }, ms);
  }

  async function onAllChannelsOpen() {
    if (state.ended) return;
    if (!['connecting', 'show-answer', 'verify'].includes(state.phase)) return;
    clearConnectTimer();
    state.phase = 'verify';
    state.localConfirmed = false;
    state.remoteConfirmed = false;
    sendControl({ t: 'hello', v: 1, name: state.localName, turbo: CONFIG.turbo ? 1 : 0 });
    let sas;
    try {
      sas = await computeSas(state.pc);
    } catch (err) {
      handleConnectionLost(err);
      return;
    }
    if (state.ended || !state.pc) return;
    state.sas = sas;
    renderVerify();
    announce('اتصال برقرار شد. کد شش‌رقمی را روی هر دو دستگاه مقایسه کنید.');
  }

  async function startOffer() {
    ensureWebRtc();
    resetSession(false);
    state.role = 'offerer';
    state.phase = 'show-offer';
    state.localName = state.localName || detectDeviceName();
    renderSessionShell('pairing');
    showPairingLoading('قدم ۱ از ۲ · دستگاه دریافت‌کننده', 'کد اتصال آماده می‌شود', 'در حال آماده‌سازی مسیر مستقیم روی شبکهٔ محلی…');

    try {
      resetChannelState();
      const pc = newPeerConnection();
      state.pc = pc;
      pc.ondatachannel = (event) => registerChannel(event.channel, event.channel.label);
      registerChannel(pc.createDataChannel('fc-ctrl', { ordered: true }), 'fc-ctrl');
      const laneInit = laneChannelInit();
      CONFIG.laneNames.forEach((name) => registerChannel(pc.createDataChannel(name, laneInit), name));

      const offer = await pc.createOffer();
      await pc.setLocalDescription(offer);
      await waitForIceGathering(pc);
      if (state.ended || state.pc !== pc) return;

      const filtered = filterSdp(pc.localDescription.sdp);
      if (filtered.hostCount === 0) throw new PulError('NO_LOCAL_CANDIDATES');
      state.localAddrs = filtered.addrs;
      const code = await encodeSignal({ t: 'offer', sdp: filtered.sdp });
      state.offerCode = code;
      renderOfferPairing(code);
    } catch (err) {
      failSession(err);
    }
  }

  async function joinWithOfferCode(rawCode) {
    ensureWebRtc();
    const payload = await decodeSignal(rawCode);
    if (payload.t !== 'offer') throw new PulError('WRONG_TYPE');

    resetSession(false);
    state.role = 'answerer';
    state.phase = 'connecting';
    state.localName = state.localName || detectDeviceName();
    renderSessionShell('pairing');
    showPairingLoading('قدم ۲ از ۲ · دستگاه فرستنده', 'در حال ساخت کد تازه…', 'لحظه‌ای صبر کن؛ کد اتصال آماده می‌شود.');

    let pc;
    try {
      resetChannelState();
      pc = newPeerConnection();
      state.pc = pc;
      pc.ondatachannel = (event) => registerChannel(event.channel, event.channel.label);
      await pc.setRemoteDescription({ type: 'offer', sdp: payload.sdp });
      const answer = await pc.createAnswer();
      await pc.setLocalDescription(answer);
      await waitForIceGathering(pc);
      if (state.ended || state.pc !== pc) return;

      const filtered = filterSdp(pc.localDescription.sdp);
      if (filtered.hostCount === 0) throw new PulError('NO_LOCAL_CANDIDATES');
      state.localAddrs = filtered.addrs;
      const code = await encodeSignal({ t: 'answer', sdp: filtered.sdp });
      state.answerCode = code;
      state.phase = 'show-answer';
      renderAnswerPairing(code);
      // If the scanner modal is open, swap the camera for the reply QR right away.
      showScannerAnswer(code);
      armConnectTimer(CONFIG.connectTimeoutAnswerer);
    } catch (err) {
      failSession(err);
    }
  }

  async function acceptAnswerCode(rawCode) {
    const payload = await decodeSignal(rawCode);
    if (payload.t !== 'answer') throw new PulError('WRONG_TYPE');
    if (!state.pc || state.role !== 'offerer') throw new PulError('WRONG_TYPE');
    if (!['show-offer', 'connecting'].includes(state.phase)) throw new PulError('WRONG_TYPE');

    state.phase = 'connecting';
    clearConnectTimer();
    setStatus('connecting', 'در حال وصل شدن…', 'کد پاسخ خوانده شد؛ مسیر مستقیم در حال برقراری است');
    setPairActions([]);
    setPairHint('اگر چند لحظه طول کشید، هر دو دستگاه را نزدیک هم و روی یک شبکه نگه دار. VPN روی هر دو دستگاه باید خاموش باشد.');
    armConnectTimer(CONFIG.connectTimeoutOfferer);

    try {
      await state.pc.setRemoteDescription({ type: 'answer', sdp: payload.sdp });
    } catch (err) {
      handleConnectionLost(err instanceof PulError ? err : new PulError('CONNECTION_FAILED'));
    }
  }

  /* ============================================================
     Rendering: home / pairing / verify
     ============================================================ */

  function setView(view) {
    els.homeView.hidden = view !== 'home';
    els.stepsSection.hidden = view !== 'home';
    els.sessionView.hidden = view !== 'session';
    window.scrollTo(0, 0);
  }

  function renderSessionShell(panel) {
    setView('session');
    els.pairingPanel.hidden = panel !== 'pairing';
    els.verifyPanel.hidden = panel !== 'verify';
    els.workspace.hidden = panel !== 'workspace';
    els.disconnectBtn.hidden = !['connecting', 'verify', 'connected', 'show-answer'].includes(state.phase);
  }

  function setStatus(kind, title, subtitle) {
    els.sessionDot.classList.toggle('connected', kind === 'connected');
    els.sessionTitle.textContent = title;
    els.sessionSubtitle.textContent = subtitle;
  }

  function clearPairUi() {
    els.qrTarget.innerHTML = '';
    els.qrLoading.hidden = true;
    els.pairSteps.innerHTML = '';
    els.pairActions.innerHTML = '';
    els.pairHint.textContent = '';
  }

  function showPairingLoading(kicker, title, text) {
    clearPairUi();
    els.pairKicker.textContent = kicker;
    els.pairTitle.textContent = title;
    els.pairText.textContent = text;
    els.qrLoading.hidden = false;
    els.qrLoading.innerHTML = '<span class="spinner" aria-hidden="true"></span><span>در حال ساختن کد…</span>';
    setStatus('waiting', 'در حال آماده‌سازی…', 'اتصال فقط از شبکهٔ محلی ساخته می‌شود');
    els.disconnectBtn.hidden = false;
  }

  function makeQrSvg(code, label) {
    if (typeof window.qrcode !== 'function') throw new PulError('NOT_SUPPORTED');
    // Low error correction keeps the code less dense, which matters for long signaling codes
    // and makes phone cameras lock on much faster. The wide margin is the quiet zone scanners need.
    const qr = window.qrcode(0, 'L');
    if (typeof qr.addData !== 'function') throw new PulError('NOT_SUPPORTED');
    qr.addData(code);
    qr.make();
    return qr.createSvgTag({ scalable: true, margin: 4, cellSize: 4, alt: label });
  }

  function putQr(code, label) {
    els.qrLoading.hidden = true;
    els.qrTarget.innerHTML = makeQrSvg(code, label);
  }

  function setPairActions(actions) {
    els.pairActions.innerHTML = '';
    for (const action of actions) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = `btn ${action.variant || 'btn-primary'}`;
      btn.textContent = action.label;
      if (action.id) btn.id = action.id;
      btn.addEventListener('click', action.onClick);
      els.pairActions.appendChild(btn);
      if (action.hidden) btn.hidden = true;
    }
  }

  function setMiniSteps(items) {
    els.pairSteps.innerHTML = '';
    items.forEach((item, index) => {
      const li = document.createElement('li');
      li.dataset.step = faDigits(index + 1);
      li.textContent = item.text;
      if (item.state) li.classList.add(item.state);
      els.pairSteps.appendChild(li);
    });
  }

  function setPairHint(text) {
    els.pairHint.textContent = text;
  }

  function renderOfferPairing(code) {
    renderSessionShell('pairing');
    clearPairUi();
    els.pairKicker.textContent = 'قدم ۱ از ۲';
    els.pairTitle.textContent = 'این کد را با گوشی اسکن کن';
    els.pairText.textContent = 'روی گوشی «ارسال فایل» یا «دریافت فایل» را بزن و دوربینش را روبه‌روی این کد بگیر.';
    setMiniSteps([
      { text: 'این کد را با گوشی اسکن کن.', state: 'current' },
      { text: 'گوشی همان لحظه کد تازه‌ای نشان می‌دهد؛ با «اسکن کد تازه» آن را بگیر.', state: '' },
      { text: 'کد ۶ رقمی را روی هر دو دستگاه یکی ببین و تأیید کن.', state: '' },
    ]);
    putQr(code, 'کد QR اتصال این دستگاه');
    setPairActions([
      { label: 'اسکن کد تازه', variant: 'btn-primary', onClick: () => openScanner('answer') },
      { label: 'کپی کد', variant: 'btn-outline', onClick: () => copyCode(code, 'کد اتصال کپی شد.') },
    ]);
    setPairHint('وقتی گوشی کد اسکن کرد، «اسکن کد تازه» را بزن و دوربین را روبه‌روی کد گوشی بگیر. اگر دوربین نبود، «کپی کد» گوشی را بزن و کد را همان‌جا بچسبان.');
    setStatus('waiting', 'در انتظار اسکن با گوشی', 'این کد را روی صفحه نگه دار');
    els.disconnectBtn.hidden = false;
  }

  function renderAnswerPairing(code) {
    renderSessionShell('pairing');
    clearPairUi();
    els.pairKicker.textContent = 'قدم ۲ از ۲';
    els.pairTitle.textContent = 'این کد را روی دستگاه دیگر اسکن کن';
    els.pairText.textContent = 'دوربین دستگاه دیگر را روبه‌روی این کد بگیر؛ اتصال خودکار برقرار می‌شود.';
    setMiniSteps([
      { text: 'کد دستگاه مقابل اسکن شد.', state: 'done' },
      { text: 'این کد را روی دستگاه دیگر اسکن کن.', state: 'current' },
      { text: 'کد ۶ رقمی را روی هر دو دستگاه یکی ببین و تأیید کن.', state: '' },
    ]);
    putQr(code, 'کد QR تازهٔ این دستگاه');
    setPairActions([
      { label: 'کپی کد', variant: 'btn-outline', onClick: () => copyCode(code, 'کد اتصال کپی شد.') },
    ]);
    setPairHint('دوربین آن دستگاه کار نکرد؟ «کپی کد» را بزن و کد را برایش بفرست تا در «کد را دستی وارد کن» بچسباند. تا آن موقع این صفحه را باز نگه دار؛ اتصال قطع نمی‌شود.');
    setStatus('waiting', 'در انتظار دستگاه دیگر', 'کد تازه را نشان بده تا اسکن شود');
    els.disconnectBtn.hidden = false;
  }

  async function copyCode(code, okMessage) {
    try {
      if (navigator.clipboard && window.isSecureContext) {
        await navigator.clipboard.writeText(code);
      } else {
        const ta = document.createElement('textarea');
        ta.value = code;
        ta.setAttribute('readonly', '');
        ta.style.position = 'fixed';
        ta.style.opacity = '0';
        document.body.appendChild(ta);
        ta.select();
        const ok = document.execCommand('copy');
        ta.remove();
        if (!ok) throw new Error('copy failed');
      }
      toast(okMessage, 'ok');
    } catch {
      toast('کپی خودکار ممکن نشد. کد را انتخاب کن و در بخش «کد را دستی وارد کن» در دستگاه مقابل بچسبان.', 'error', 6500);
    }
  }

  function renderVerify() {
    // The device that showed its reply QR no longer needs the scanner card; show the 6-digit code.
    closeScannerIfOpen();
    renderSessionShell('verify');
    els.sasCode.textContent = `${faDigits(state.sas.slice(0, 3))} ${faDigits(state.sas.slice(3))}`;
    els.verifyOkBtn.disabled = false;
    els.verifyOkBtn.textContent = 'یکی است، وصل کن';
    els.verifyHint.textContent = 'هر دو دستگاه باید همین کد را نشان دهند. فقط اگر یکی بود تأیید کن.';
    setStatus('waiting', 'تأیید امنیتی لازم است', 'کد ۶ رقمی را روی هر دو دستگاه مقایسه کن');
    els.disconnectBtn.hidden = false;
    announce(`کد تأیید اتصال: ${faDigits(state.sas.slice(0, 3))} ${faDigits(state.sas.slice(3))}`);
  }

  function updateVerifyUi() {
    if (state.phase !== 'verify') return;
    if (state.localConfirmed && state.remoteConfirmed) return;
    if (state.localConfirmed) {
      els.verifyOkBtn.disabled = true;
      els.verifyOkBtn.textContent = 'در انتظار تأیید دستگاه دیگر…';
      els.verifyHint.textContent = 'شما تأیید کردید. دستگاه دیگر هم باید کد را ببیند و تأیید کند.';
    } else if (state.remoteConfirmed) {
      els.verifyHint.textContent = 'دستگاه دیگر کد را تأیید کرد. اگر کد روی صفحهٔ او هم همین است، تو هم تأیید کن.';
    } else {
      els.verifyHint.textContent = 'هر دو دستگاه باید همین کد را نشان دهند. فقط اگر یکی بود تأیید کن.';
    }
  }

  function confirmVerification() {
    if (state.phase !== 'verify' || state.localConfirmed) return;
    state.localConfirmed = true;
    sendControl({ t: 'confirm' });
    updateVerifyUi();
    maybeFinishVerification();
  }

  function rejectVerification() {
    if (state.phase !== 'verify') return;
    toast('اتصال رد شد. اگر کدها یکی نبودند، هر دو دستگاه را بررسی کن و از اول وصل شو.', 'error', 6000);
    endSession('home');
  }

  function maybeFinishVerification() {
    if (state.phase !== 'verify' || !state.localConfirmed || !state.remoteConfirmed || state.verified) return;
    state.verified = true;
    state.phase = 'connected';
    renderWorkspace();
    startUiTicker();
    pumpOutgoingQueue();
    refreshRouteInfo();
    announce('اتصال تأیید شد. حالا می‌توانی فایل بفرستی.');
  }

  /* ============================================================
     Rendering: workspace & file items
     ============================================================ */

  function renderWorkspace() {
    renderSessionShell('workspace');
    setStatus('connected', 'متصل و امن', 'می‌توانی فایل بفرستی و دریافت کنی');
    els.disconnectBtn.hidden = false;
    els.peerName.textContent = state.remoteName || 'دستگاه دوم';
    els.routeInfo.textContent = 'اتصال مستقیم و امن';
    switchWorkspaceTab(state.workspaceTab === 'receive' ? 'receive' : 'send');
    updateCounts();
    updateSpeedReadout();
  }

  function switchWorkspaceTab(tab, { focus = false } = {}) {
    const next = tab === 'receive' ? 'receive' : 'send';
    state.workspaceTab = next;
    const sendActive = next === 'send';
    els.tabSend.classList.toggle('is-active', sendActive);
    els.tabReceive.classList.toggle('is-active', !sendActive);
    els.tabSend.setAttribute('aria-selected', String(sendActive));
    els.tabReceive.setAttribute('aria-selected', String(!sendActive));
    els.tabSend.tabIndex = sendActive ? 0 : -1;
    els.tabReceive.tabIndex = sendActive ? -1 : 0;
    els.panelSend.hidden = !sendActive;
    els.panelReceive.hidden = sendActive;
    if (!sendActive) els.tabReceive.classList.remove('has-new');
    if (focus) (sendActive ? els.tabSend : els.tabReceive).focus();
  }

  async function refreshRouteInfo() {
    if (!state.pc || state.phase !== 'connected') return;
    try {
      const stats = await state.pc.getStats();
      let selected = null;
      const byId = new Map();
      stats.forEach((report) => byId.set(report.id, report));
      stats.forEach((report) => {
        if (report.type === 'candidate-pair' && report.state === 'succeeded' && (report.nominated || report.selected) && !selected) {
          selected = report;
        }
      });
      if (!selected) return;
      const local = byId.get(selected.localCandidateId);
      const remote = byId.get(selected.remoteCandidateId);
      const protocol = String((local && local.protocol) || 'udp').toUpperCase();
      const localAddr = (local && local.address) || '';
      const isLocal = !localAddr || isLanAddress(localAddr, false) || localAddr.endsWith('.local');
      if (state.phase === 'connected') {
        els.routeInfo.textContent = isLocal
          ? `مسیر مستقیم محلی · ${protocol}${selected.currentRoundTripTime != null ? ` · ${faNum(Math.max(1, Math.round(selected.currentRoundTripTime * 1000)), 0)} میلی‌ثانیه` : ''}`
          : 'مسیر محلی · رمزنگاری DTLS';
      }
      if (remote && remote.candidateType && remote.candidateType !== 'host') {
        // Should never happen with host-only signaling, but keep the user informed if a browser ignores the filter.
        els.routeInfo.textContent = 'مسیر مستقیم · رمزنگاری DTLS';
      }
    } catch {
      /* stats are informative only */
    }
  }

  function setSpeed(bytesPerSecond) {
    state.speed = bytesPerSecond;
  }

  function updateSpeedReadout() {
    const mb = speedMBps(state.speed);
    els.speedValue.textContent = mb >= 0.05 ? faNum(mb, 1) : '۰';
  }

  function updateCounts() {
    const outCount = state.outgoing.length;
    const inCount = state.received.length;
    els.outCount.textContent = `${faNum(outCount, 0)} فایل`;
    els.inCount.textContent = `${faNum(inCount, 0)} فایل`;
    els.sendTabCount.textContent = faNum(outCount, 0);
    els.receiveTabCount.textContent = faNum(inCount, 0);
    els.outEmpty.hidden = outCount > 0;
    els.inEmpty.hidden = inCount > 0;
    els.saveAllBtn.hidden = !state.received.some((item) => item.file && !item.saved);
  }

  function statusLabelForOut(item) {
    if (item.status === 'queued') return 'در نوبت';
    if (item.status === 'preparing') return 'در حال آماده‌سازی';
    if (item.status === 'sending') return `${faNum(item.size ? (item.sent / item.size) * 100 : 100, 0)}٪`;
    if (item.status === 'done') return 'ارسال شد';
    if (item.status === 'error') return 'ناموفق';
    if (item.status === 'cancelled') return 'لغو شد';
    return '';
  }

  function createFileItemElement(item, kind) {
    const root = document.createElement('article');
    root.className = 'item';
    root.dataset.id = String(item.id);

    const badge = document.createElement('span');
    badge.className = 'file-badge';
    badge.setAttribute('aria-hidden', 'true');
    badge.textContent = extensionOf(item.name);

    const main = document.createElement('div');
    main.className = 'item-main';

    const top = document.createElement('div');
    top.className = 'item-top';
    const name = document.createElement('div');
    name.className = 'item-name';
    name.textContent = item.name;
    name.title = item.name;
    const status = document.createElement('span');
    status.className = 'item-status';
    top.append(name, status);

    const meta = document.createElement('div');
    meta.className = 'item-meta';
    const sizeEl = document.createElement('span');
    sizeEl.textContent = formatBytes(item.size);
    const detailEl = document.createElement('span');
    detailEl.className = 'item-detail';
    meta.append(sizeEl, detailEl);

    const track = document.createElement('div');
    track.className = 'progress-track';
    track.setAttribute('role', 'progressbar');
    track.setAttribute('aria-valuemin', '0');
    track.setAttribute('aria-valuemax', '100');
    track.setAttribute('aria-label', kind === 'out' ? `پیشرفت ارسال ${item.name}` : `پیشرفت دریافت ${item.name}`);
    const fill = document.createElement('div');
    fill.className = 'progress-fill';
    track.appendChild(fill);

    const actions = document.createElement('div');
    actions.className = 'item-actions';
    actions.hidden = true;

    main.append(top, meta, track, actions);
    root.append(badge, main);

    item.el = { root, badge, status, detail: detailEl, track, fill, actions, sizeEl };
    return root;
  }

  function paintOutItem(item) {
    if (!item.el) return;
    const { root, badge, status, detail, track, fill, actions } = item.el;
    root.classList.toggle('is-error', item.status === 'error');
    root.classList.toggle('is-done', item.status === 'done');
    badge.classList.toggle('is-done', item.status === 'done');
    status.textContent = statusLabelForOut(item);
    detail.classList.toggle('item-error', item.status === 'error');
    detail.textContent = item.status === 'error'
      ? (item.error || 'ارسال نشد')
      : (item.status === 'done' ? 'با موفقیت تحویل شد' : (item.status === 'sending' ? 'در حال ارسال موازی' : ''));
    const pct = item.size > 0 ? Math.min(100, (item.sent / item.size) * 100) : (['done'].includes(item.status) ? 100 : 0);
    fill.style.width = `${pct.toFixed(1)}%`;
    track.setAttribute('aria-valuenow', String(Math.round(pct)));
    actions.hidden = !['error', 'cancelled'].includes(item.status);
    actions.innerHTML = '';
    if (['error', 'cancelled'].includes(item.status)) {
      const retry = document.createElement('button');
      retry.type = 'button';
      retry.className = 'btn btn-outline';
      retry.textContent = 'تلاش دوباره';
      retry.addEventListener('click', () => {
        if (!state.verified) return;
        item.status = 'queued';
        item.sent = 0;
        item.error = '';
        item.id = newFileId();
        paintOutItem(item);
        pumpOutgoingQueue();
      });
      actions.appendChild(retry);
    }
  }

  function addOutgoingFiles(fileList) {
    const files = Array.from(fileList || []);
    if (!files.length) return;
    for (const file of files) {
      if (!(file instanceof File) && typeof file.size !== 'number') continue;
      const item = {
        id: newFileId(),
        file,
        name: sanitizeFileName(file.name),
        size: Number(file.size) || 0,
        type: file.type || 'application/octet-stream',
        status: 'queued',
        sent: 0,
        error: '',
        el: null,
      };
      state.outgoing.push(item);
      els.outList.appendChild(createFileItemElement(item, 'out'));
      paintOutItem(item);
    }
    if (state.phase === 'connected') switchWorkspaceTab('send');
    updateCounts();
    announce(`${faDigits(files.length)} فایل برای ارسال اضافه شد.`);
    if (state.verified && !state.previewMode) pumpOutgoingQueue();
  }

  function statusLabelForIn(item) {
    if (item.status === 'receiving') return `${faNum(item.size ? (item.received / item.size) * 100 : 100, 0)}٪`;
    if (item.status === 'finalizing') return 'در حال بررسی';
    if (item.status === 'ready') return item.saved ? 'ذخیره شد' : 'آمادهٔ ذخیره';
    if (item.status === 'error') return 'ناموفق';
    return '';
  }

  function paintInItem(item) {
    if (!item.el) return;
    const { root, badge, status, detail, track, fill, actions } = item.el;
    root.classList.toggle('is-error', item.status === 'error');
    root.classList.toggle('is-done', item.status === 'ready');
    badge.classList.toggle('is-done', item.status === 'ready');
    status.textContent = statusLabelForIn(item);
    detail.classList.toggle('item-error', item.status === 'error');
    if (item.status === 'error') detail.textContent = item.error || 'دریافت کامل نشد';
    else if (item.status === 'finalizing') detail.textContent = 'نوشتن روی حافظه و بررسی داده‌ها';
    else if (item.status === 'ready') detail.textContent = 'دریافت کامل و بررسی‌شده';
    else detail.textContent = 'در حال دریافت موازی';
    const pct = item.size > 0 ? Math.min(100, (item.received / item.size) * 100) : (item.status === 'ready' ? 100 : 0);
    fill.style.width = `${pct.toFixed(1)}%`;
    track.setAttribute('aria-valuenow', String(Math.round(pct)));
    actions.hidden = item.status !== 'ready' || !item.file;
    actions.innerHTML = '';
    if (item.status === 'ready' && item.file) {
      const save = document.createElement('button');
      save.type = 'button';
      save.className = 'btn btn-primary';
      save.textContent = item.saved ? 'ذخیرهٔ دوباره' : 'ذخیره در دستگاه';
      save.addEventListener('click', () => {
        downloadItem(item);
        paintInItem(item);
        updateCounts();
      });
      actions.appendChild(save);
    }
  }

  function addIncomingItem(rec) {
    const item = {
      id: rec.id,
      name: rec.name,
      size: rec.size,
      status: 'receiving',
      received: 0,
      file: null,
      saved: false,
      error: '',
      el: null,
    };
    rec.item = item;
    state.received.push(item);
    els.inList.appendChild(createFileItemElement(item, 'in'));
    paintInItem(item);
    if (state.workspaceTab !== 'receive') els.tabReceive.classList.add('has-new');
    updateCounts();
  }

  function downloadItem(item) {
    if (!item || !item.file) return;
    try {
      const url = URL.createObjectURL(item.file);
      objectUrls.add(url);
      const a = document.createElement('a');
      a.href = url;
      a.download = sanitizeFileName(item.name);
      a.rel = 'noopener';
      a.style.display = 'none';
      document.body.appendChild(a);
      a.click();
      a.remove();
      item.saved = true;
      updateCounts();
      paintInItem(item);
      toast(`ذخیرهٔ «${item.name}» شروع شد.`, 'ok', 3800);
      setTimeout(() => {
        URL.revokeObjectURL(url);
        objectUrls.delete(url);
      }, 120000);
    } catch {
      toast('ذخیرهٔ فایل در این مرورگر ممکن نشد. دوباره تلاش کن.', 'error');
    }
  }

  async function saveAllReceived() {
    const items = state.received.filter((item) => item.file && !item.saved);
    if (!items.length) return;
    els.saveAllBtn.disabled = true;
    for (const item of items) {
      downloadItem(item);
      await sleep(450);
    }
    els.saveAllBtn.disabled = false;
    updateCounts();
  }

  /* ============================================================
     Data channel: control protocol and file streaming
     ============================================================ */

  function sendControl(message) {
    const ch = state.channels.ctrl;
    if (!ch || ch.readyState !== 'open') return false;
    try {
      ch.send(JSON.stringify(message));
      return true;
    } catch {
      return false;
    }
  }

  function waitForControl(key, timeout) {
    return new Promise((resolve, reject) => {
      const existing = state.waiters.get(key);
      if (existing) {
        clearTimeout(existing.timer);
        existing.reject(new PulError('SEND_FAILED'));
      }
      const timer = setTimeout(() => {
        state.waiters.delete(key);
        reject(new PulError('SEND_FAILED'));
      }, timeout);
      state.waiters.set(key, { resolve, reject, timer });
    });
  }

  function resolveWaiter(key, value) {
    const waiter = state.waiters.get(key);
    if (!waiter) {
      // A negative file-ack can arrive while the sender is still pushing chunks. Keep it so the
      // sender fails fast instead of waiting for a final acknowledgement that will never come.
      if (key.startsWith('fa:') && value) {
        const id = Number(key.slice(3)) >>> 0;
        if (value.ok === false) {
          const item = state.outgoing.find((candidate) => candidate.id === id);
          if (item && item.signal) item.signal.earlyError = value.error || explainError(new PulError('SEND_FAILED'));
        }
        state.earlyAcks.set(id, value);
      }
      return;
    }
    clearTimeout(waiter.timer);
    state.waiters.delete(key);
    waiter.resolve(value);
  }

  function cancelWaiter(key) {
    const waiter = state.waiters.get(key);
    if (!waiter) return;
    clearTimeout(waiter.timer);
    state.waiters.delete(key);
    waiter.reject(new PulError('CANCELLED'));
  }

  function rejectAllWaiters() {
    for (const [, waiter] of state.waiters) {
      clearTimeout(waiter.timer);
      waiter.reject(new PulError('CONNECTION_LOST'));
    }
    state.waiters.clear();
    state.earlyAcks.clear();
  }

  function onControlMessage(raw) {
    let msg;
    try {
      msg = JSON.parse(raw);
    } catch {
      return;
    }
    if (!msg || typeof msg.t !== 'string') return;

    switch (msg.t) {
      case 'hello':
        if (typeof msg.name === 'string' && msg.name.trim()) {
          state.remoteName = msg.name.trim().slice(0, 40);
          if (state.phase === 'connected') els.peerName.textContent = state.remoteName;
        }
        // Peers before "turbo" existed use ordered reliable lanes and never lose a packet, so the
        // receiver simply does not ask them for repairs.
        state.remoteTurbo = Boolean(msg.turbo);
        break;
      case 'confirm':
        if (state.phase === 'verify') {
          state.remoteConfirmed = true;
          updateVerifyUi();
          maybeFinishVerification();
        }
        break;
      case 'fs':
        handleFileStart(msg).catch((err) => {
          sendControl({ t: 'fr', id: msg.id, ok: false, error: explainError(err) });
        });
        break;
      case 'fr':
        resolveWaiter(`fr:${msg.id}`, msg);
        break;
      case 'fe':
        handleFileEnd(msg);
        break;
      case 'fx':
        // The receiver finished reading the stream and lists the chunk ranges it is still missing.
        handleRepairRequest(msg).catch(() => { /* the receiver retries or reports the failure */ });
        break;
      case 'fa':
        resolveWaiter(`fa:${msg.id}`, msg);
        break;
      default:
        break;
    }
  }

  async function handleFileStart(msg) {
    const id = Number(msg.id) >>> 0;
    const size = Math.max(0, Number(msg.size) || 0);
    const chunks = Math.max(0, Number(msg.chunks) || 0);
    const name = sanitizeFileName(msg.name);
    const type = typeof msg.type === 'string' && msg.type ? msg.type.slice(0, 120) : 'application/octet-stream';

    if (!id || size > Number.MAX_SAFE_INTEGER || chunks > CONFIG.maxChunks) {
      sendControl({ t: 'fr', id, ok: false, error: 'اطلاعات فایل معتبر نیست.' });
      return;
    }
    if (state.incoming.has(id)) {
      sendControl({ t: 'fr', id, ok: false, error: 'این فایل از قبل در حال دریافت است.' });
      return;
    }

    let bitmap;
    try {
      bitmap = new Uint8Array(chunks);
    } catch {
      sendControl({ t: 'fr', id, ok: false, error: 'این فایل برای این دستگاه خیلی بزرگ است.' });
      return;
    }

    const rec = {
      id, name, size, type, chunks,
      bitmap,
      lanes: [],
      repairRounds: 0,
      repairTimer: null,
      receivedChunks: 0,
      receivedBytes: 0,
      writeChain: Promise.resolve(),
      writer: null,
      handle: null,
      tempName: '',
      dir: null,
      mode: '',
      buffer: null,
      endReceived: false,
      finalizing: false,
      aborted: false,
      item: null,
    };

    try {
      await prepareIncomingStorage(rec);
    } catch (err) {
      cleanupIncomingRecord(rec, true).catch(() => {});
      sendControl({ t: 'fr', id, ok: false, error: explainError(err) });
      return;
    }
    state.incoming.set(id, rec);
    addIncomingItem(rec);
    sendControl({ t: 'fr', id, ok: true });
  }

  async function prepareIncomingStorage(rec) {
    if (navigator.storage && navigator.storage.getDirectory) {
      try {
        const root = await navigator.storage.getDirectory();
        const dir = await root.getDirectoryHandle('pul-incoming', { create: true });
        rec.tempName = `rx-${rec.id}-${Date.now()}.part`;
        const handle = await dir.getFileHandle(rec.tempName, { create: true });
        const writer = await handle.createWritable();
        rec.mode = 'opfs';
        rec.dir = dir;
        rec.handle = handle;
        rec.writer = writer;
        return;
      } catch (err) {
        if (rec.size > CONFIG.memoryLimit) throw new PulError('STORAGE');
      }
    }
    if (rec.size > CONFIG.memoryLimit) throw new PulError('STORAGE');
    rec.mode = 'memory';
    rec.buffer = new Uint8Array(rec.size);
  }

  // Writes go onto the OPFS stream the moment a chunk group is complete; nothing waits for the
  // previous write, so storage keeps several large writes in flight instead of one per round trip.
  // The chain only tracks completion for finalizeIncoming() and surfaces the first error.
  function enqueueIncomingWrite(rec, position, data) {
    if (rec.mode === 'opfs') {
      const writer = rec.writer;
      if (!writer) return;
      let write;
      try {
        write = writer.write({ type: 'write', position, data });
      } catch (err) {
        if (!rec.aborted) failIncoming(rec, explainError(err));
        return;
      }
      write.catch(() => {}); // the chain below handles the error; avoid an unhandled rejection
      rec.writeChain = rec.writeChain.then(() => write).catch((err) => {
        if (!rec.aborted) failIncoming(rec, explainError(err));
      });
    } else if (rec.mode === 'memory') {
      rec.buffer.set(data, position);
    }
  }

  function flushLaneAccumulator(rec, lane) {
    if (lane.parts.length) {
      let data;
      if (lane.parts.length === 1) {
        data = lane.parts[0];
      } else {
        data = new Uint8Array(lane.bytes);
        let at = 0;
        for (const part of lane.parts) {
          data.set(part, at);
          at += part.length;
        }
      }
      enqueueIncomingWrite(rec, lane.startOffset, data);
    }
    lane.parts = [];
    lane.bytes = 0;
    lane.startOffset = -1;
    lane.nextOffset = -1;
  }

  function flushIncomingBuffers(rec) {
    for (const lane of rec.lanes) if (lane) flushLaneAccumulator(rec, lane);
  }

  // Lanes carry contiguous runs of chunks, so consecutive packets are merged in memory and written
  // to disk as one big block. A gap (reordering, a lost packet, or an older peer that stripes
  // chunks across lanes) just flushes the run and writes the packet at its own offset.
  function appendLanePayload(rec, laneIndex, offset, payload) {
    let lane = rec.lanes[laneIndex];
    if (!lane) lane = rec.lanes[laneIndex] = { parts: [], bytes: 0, startOffset: -1, nextOffset: -1 };
    if (lane.nextOffset === offset) {
      lane.parts.push(payload);
      lane.bytes += payload.length;
      lane.nextOffset += payload.length;
      if (lane.bytes >= CONFIG.writeFlushBytes) flushLaneAccumulator(rec, lane);
      return;
    }
    flushLaneAccumulator(rec, lane);
    enqueueIncomingWrite(rec, offset, payload);
    lane.startOffset = offset + payload.length;
    lane.nextOffset = offset + payload.length;
  }

  function onLanePacket(laneIndex, buffer) {
    if (state.phase !== 'connected' || !state.verified) return;
    if (!(buffer instanceof ArrayBuffer) || buffer.byteLength < CONFIG.headerSize) return;
    const view = new DataView(buffer);
    const id = view.getUint32(0);
    const index = view.getUint32(4);
    const expectedCrc = view.getUint32(8);
    const payload = new Uint8Array(buffer, CONFIG.headerSize);
    const rec = state.incoming.get(id);
    if (!rec || rec.aborted || rec.finalizing) return;

    const offset = index * CONFIG.chunkSize;
    if (index >= rec.chunks || offset + payload.length > rec.size) {
      failIncoming(rec, 'داده‌های فایل از محدودهٔ اعلام‌شده بیرون است.');
      return;
    }
    if (payload.length === 0 && rec.size > 0) {
      failIncoming(rec, 'بخش خالی غیرمنتظره در فایل رسید.');
      return;
    }
    if (crc32(payload) !== expectedCrc) {
      failIncoming(rec, 'بررسی سلامت یک بخش از فایل ناموفق بود.');
      return;
    }
    if (rec.bitmap[index]) return; // a second copy (e.g. a repair resend) — this chunk is already written
    rec.bitmap[index] = 1;
    rec.receivedChunks += 1;
    rec.receivedBytes += payload.length;
    state.recvWindow += payload.length;

    if (rec.mode === 'opfs') appendLanePayload(rec, laneIndex, offset, payload);
    else if (rec.mode === 'memory') rec.buffer.set(payload, offset);

    if (rec.item) {
      rec.item.received = rec.receivedBytes;
      scheduleProgressPaint(rec.item, 'in');
    }
    if (rec.endReceived && rec.receivedChunks === rec.chunks) {
      finalizeIncoming(rec).catch((err) => failIncoming(rec, explainError(err)));
    }
  }

  function missingChunkRanges(rec) {
    const ranges = [];
    let total = 0;
    let start = -1;
    for (let i = 0; i < rec.chunks; i += 1) {
      if (!rec.bitmap[i]) {
        if (start < 0) start = i;
        total += 1;
      } else if (start >= 0) {
        ranges.push([start, i]);
        start = -1;
      }
    }
    if (start >= 0) ranges.push([start, rec.chunks]);
    return { ranges, total };
  }

  function scheduleRepair(rec, delay) {
    clearTimeout(rec.repairTimer);
    rec.repairTimer = setTimeout(() => {
      rec.repairTimer = null;
      requestRepair(rec);
    }, delay);
  }

  function requestRepair(rec) {
    if (rec.aborted || rec.finalizing || !rec.endReceived) return;
    if (rec.receivedChunks === rec.chunks) {
      finalizeIncoming(rec).catch((err) => failIncoming(rec, explainError(err)));
      return;
    }
    if (!state.verified || state.phase !== 'connected' || !state.remoteTurbo) return;
    const missing = missingChunkRanges(rec);
    if (!missing.total) return;
    const tooMuch = missing.total > Math.max(8, rec.chunks * CONFIG.maxMissingRatio)
      || missing.ranges.length > CONFIG.maxMissingRanges;
    if (rec.repairRounds >= CONFIG.maxRepairRounds || tooMuch) {
      failIncoming(rec, 'ارتباط در میانهٔ انتقال ناپایدار شد و فایل کامل نرسید. دوباره بفرستش.');
      return;
    }
    rec.repairRounds += 1;
    if (!sendControl({ t: 'fx', id: rec.id, ranges: missing.ranges, round: rec.repairRounds })) {
      failIncoming(rec, explainError(new PulError('CONNECTION_LOST')));
      return;
    }
    // If the resent chunks do not complete the file, ask again for whatever is still missing.
    scheduleRepair(rec, CONFIG.repairRetryMs);
  }

  function handleFileEnd(msg) {
    const id = Number(msg.id) >>> 0;
    const rec = state.incoming.get(id);
    if (!rec || rec.aborted) return;
    rec.endReceived = true;
    if (rec.receivedChunks === rec.chunks) {
      finalizeIncoming(rec).catch((err) => failIncoming(rec, explainError(err)));
      return;
    }
    // Everything the sender queued has now arrived (or was dropped by the lossy lanes).
    if (state.remoteTurbo) scheduleRepair(rec, 0);
  }

  async function finalizeIncoming(rec) {
    if (rec.finalizing || rec.aborted || rec.item.status === 'finalizing') return;
    rec.finalizing = true;
    clearTimeout(rec.repairTimer);
    rec.repairTimer = null;
    rec.item.status = 'finalizing';
    paintInItem(rec.item);
    try {
      flushIncomingBuffers(rec);
      await rec.writeChain;
      if (rec.aborted) return;
      if (rec.receivedChunks !== rec.chunks || rec.receivedBytes !== rec.size) {
        throw new Error('incomplete');
      }
      let file;
      if (rec.mode === 'opfs') {
        await rec.writer.close();
        rec.writer = null;
        const diskFile = await rec.handle.getFile();
        if (diskFile.size !== rec.size) throw new Error('size mismatch');
        file = new File([diskFile], rec.name, { type: rec.type, lastModified: Date.now() });
        // Keep a direct reference to the disk file as well; File constructed from it is backed by the same blob.
      } else {
        file = new File([rec.buffer], rec.name, { type: rec.type, lastModified: Date.now() });
        rec.buffer = null;
      }
      state.incoming.delete(rec.id);
      rec.item.file = file;
      rec.item.status = 'ready';
      rec.item.received = rec.size;
      paintInItem(rec.item);
      updateCounts();
      sendControl({ t: 'fa', id: rec.id, ok: true });
      announce(`فایل ${rec.name} کامل دریافت شد.`);
      toast(`«${rec.name}» کامل دریافت شد؛ حالا می‌توانی ذخیره‌اش کنی.`, 'ok', 4200);
    } catch (err) {
      rec.finalizing = false;
      throw err;
    }
  }

  async function failIncoming(rec, message) {
    if (rec.aborted) return;
    rec.aborted = true;
    clearTimeout(rec.repairTimer);
    rec.repairTimer = null;
    state.incoming.delete(rec.id);
    if (rec.item) {
      rec.item.status = 'error';
      rec.item.error = message || 'دریافت کامل نشد';
      paintInItem(rec.item);
    }
    sendControl({ t: 'fa', id: rec.id, ok: false, error: message || 'دریافت کامل نشد' });
    await cleanupIncomingRecord(rec, true);
  }

  async function cleanupIncomingRecord(rec, removeEntry) {
    clearTimeout(rec.repairTimer);
    rec.repairTimer = null;
    rec.lanes = [];
    try {
      if (rec.writer) {
        await rec.writer.abort().catch(() => {});
        rec.writer = null;
      }
    } catch { /* ignore */ }
    if (removeEntry && rec.mode === 'opfs' && rec.dir && rec.tempName) {
      try { await rec.dir.removeEntry(rec.tempName); } catch { /* ignore */ }
    }
    rec.buffer = null;
  }

  async function cleanupAllIncoming() {
    const records = Array.from(state.incoming.values());
    state.incoming.clear();
    for (const rec of records) {
      rec.aborted = true;
      await cleanupIncomingRecord(rec, true);
    }
  }

  async function cleanupOldIncomingAtStartup() {
    try {
      if (!navigator.storage || !navigator.storage.getDirectory) return;
      const root = await navigator.storage.getDirectory();
      const dir = await root.getDirectoryHandle('pul-incoming', { create: true });
      if (typeof dir.keys !== 'function') return;
      const names = [];
      for await (const name of dir.keys()) names.push(name);
      for (const name of names) {
        try { await dir.removeEntry(name); } catch { /* ignore */ }
      }
    } catch { /* storage may be unavailable in private mode */ }
  }

  function waitForSendBuffer(channel, signal) {
    return new Promise((resolve, reject) => {
      if (!channel || channel.readyState !== 'open') {
        reject(new PulError('CONNECTION_LOST'));
        return;
      }
      if (channel.bufferedAmount <= CONFIG.highWater) {
        resolve();
        return;
      }
      let settled = false;
      const cleanup = () => {
        channel.removeEventListener('bufferedamountlow', onLow);
        clearInterval(poll);
        clearTimeout(timer);
      };
      const finish = (fn, arg) => {
        if (settled) return;
        settled = true;
        cleanup();
        fn(arg);
      };
      const onLow = () => finish(resolve);
      channel.addEventListener('bufferedamountlow', onLow);
      const poll = setInterval(() => {
        if (signal.cancelled || state.ended || state.phase !== 'connected') {
          finish(reject, signal.cancelled ? new PulError('CANCELLED') : new PulError('CONNECTION_LOST'));
        } else if (channel.readyState !== 'open') {
          finish(reject, new PulError('CONNECTION_LOST'));
        } else if (channel.bufferedAmount <= CONFIG.highWater) {
          finish(resolve);
        }
      }, 100);
      const timer = setTimeout(() => finish(resolve), 1500);
    });
  }

  function makePacket(item, index, source) {
    const packet = new Uint8Array(CONFIG.headerSize + source.byteLength);
    const view = new DataView(packet.buffer);
    view.setUint32(0, item.id);
    view.setUint32(4, index);
    view.setUint32(8, crc32(source));
    packet.set(source, CONFIG.headerSize);
    return packet.buffer;
  }

  async function waitForChunkRoom(channel, signal) {
    if (signal.earlyError) throw new PulError('SEND_FAILED', signal.earlyError);
    if (signal.cancelled || !state.verified || state.phase !== 'connected') throw new PulError('CANCELLED');
    while (channel.bufferedAmount > CONFIG.highWater) {
      await waitForSendBuffer(channel, signal);
      if (signal.earlyError) throw new PulError('SEND_FAILED', signal.earlyError);
      if (signal.cancelled) throw new PulError('CANCELLED');
    }
    if (channel.readyState !== 'open') throw new PulError('CONNECTION_LOST');
  }

  // Each lane owns a contiguous block of chunks [start, end). Contiguous data keeps a lane's disk
  // reads sequential and lets the receiver merge consecutive packets into one large write.
  function laneRange(laneIndex, totalChunks) {
    return [
      Math.floor((laneIndex * totalChunks) / CONFIG.lanes),
      Math.floor(((laneIndex + 1) * totalChunks) / CONFIG.lanes),
    ];
  }

  async function sendChunkRange(item, channel, rangeStart, rangeEnd, signal, { report = true } = {}) {
    const file = item.file;
    let index = rangeStart;
    while (index < rangeEnd) {
      const blockStart = index * CONFIG.chunkSize;
      const blockChunks = Math.min(rangeEnd - index, CONFIG.readBlockChunks);
      const blockEnd = Math.min(item.size, (index + blockChunks) * CONFIG.chunkSize);
      const data = new Uint8Array(await file.slice(blockStart, blockEnd).arrayBuffer());
      if (signal.cancelled) throw new PulError('CANCELLED');
      let offsetInBlock = 0;
      const blockLast = index + blockChunks;
      while (index < blockLast) {
        const payloadLen = Math.min(CONFIG.chunkSize, item.size - index * CONFIG.chunkSize);
        await waitForChunkRoom(channel, signal);
        channel.send(makePacket(item, index, data.subarray(offsetInBlock, offsetInBlock + payloadLen)));
        index += 1;
        offsetInBlock += payloadLen;
        if (report) {
          item.sent += payloadLen;
          state.sentWindow += payloadLen;
          scheduleProgressPaint(item, 'out');
        }
      }
      // Yield once per disk block so the UI and the receiving lanes stay responsive on phones.
      await sleep(0);
    }
  }

  async function sendLaneFile(item, laneIndex, totalChunks, signal) {
    const channel = state.channels.lanes[laneIndex];
    if (!channel) throw new PulError('CONNECTION_LOST');
    const [start, end] = laneRange(laneIndex, totalChunks);
    await sendChunkRange(item, channel, start, end, signal);
  }

  // Receiver-driven repair: the peer lists the chunk ranges it never got; resend exactly those on
  // the lanes. The receiver keeps asking until its chunk map is complete or it gives up.
  async function handleRepairRequest(msg) {
    const id = Number(msg.id) >>> 0;
    const item = state.outgoing.find((entry) => entry.id === id && entry.status === 'sending');
    if (!item || !item.signal || item.signal.cancelled) return;
    if (!state.verified || state.phase !== 'connected') return;
    // One repair batch at a time. A request that arrives meanwhile is dropped; the receiver's
    // retry timer asks again with whatever is still missing.
    if (item.repairing) return;
    const totalChunks = item.size === 0 ? 0 : Math.ceil(item.size / CONFIG.chunkSize);
    const ranges = Array.isArray(msg.ranges) ? msg.ranges : [];
    item.repairing = true;
    try {
      for (const range of ranges) {
        if (!Array.isArray(range) || range.length !== 2) continue;
        let cursor = Math.max(0, Math.floor(Number(range[0]) || 0));
        const end = Math.min(totalChunks, Math.floor(Number(range[1]) || 0));
        if (end <= cursor) continue;
        for (let lane = 0; cursor < end; lane += 1) {
          const channel = state.channels.lanes[lane % CONFIG.lanes];
          if (!channel) throw new PulError('CONNECTION_LOST');
          const stopsLeft = CONFIG.lanes - (lane % CONFIG.lanes);
          const take = Math.max(1, Math.ceil((end - cursor) / stopsLeft));
          const stop = Math.min(end, cursor + take);
          await sendChunkRange(item, channel, cursor, stop, item.signal, { report: false });
          cursor = stop;
        }
      }
    } finally {
      item.repairing = false;
    }
  }

  async function sendSingleFile(item) {
    if (!state.verified || state.phase !== 'connected') return;
    const signal = { cancelled: false };
    item.signal = signal;
    item.repairing = false;
    item.error = '';
    item.sent = 0;
    item.status = 'preparing';
    paintOutItem(item);

    const totalChunks = item.size === 0 ? 0 : Math.ceil(item.size / CONFIG.chunkSize);
    const readyKey = `fr:${item.id}`;
    const ackKey = `fa:${item.id}`;
    state.earlyAcks.delete(item.id);

    const ctrl = state.channels.ctrl;
    if (!ctrl || ctrl.readyState !== 'open') {
      item.status = 'error';
      item.error = ERROR_TEXT.CONNECTION_LOST;
      paintOutItem(item);
      return;
    }

    // Register the waiter before sending so a very fast receiver cannot race the response.
    const readyPromise = waitForControl(readyKey, CONFIG.readyTimeout);
    const ready = sendControl({
      t: 'fs',
      id: item.id,
      name: item.name,
      size: item.size,
      type: item.type,
      chunks: totalChunks,
    });
    if (!ready) {
      cancelWaiter(readyKey);
      readyPromise.catch(() => {});
      item.status = 'error';
      item.error = ERROR_TEXT.CONNECTION_LOST;
      paintOutItem(item);
      return;
    }

    try {
      const readyMsg = await readyPromise;
      if (!readyMsg.ok) throw new PulError('SEND_FAILED', readyMsg.error || explainError(new PulError('SEND_FAILED')));

      item.status = 'sending';
      paintOutItem(item);

      await Promise.all(CONFIG.laneNames.map((_, laneIndex) => sendLaneFile(item, laneIndex, totalChunks, signal)));
      if (!state.verified || state.phase !== 'connected') throw new PulError('CONNECTION_LOST');

      // The acknowledgement waiter starts only after every chunk has been queued, so huge files
      // that take minutes to transmit do not hit the finalization timeout.
      const early = state.earlyAcks.get(item.id);
      state.earlyAcks.delete(item.id);
      if (early && !early.ok) throw new PulError('SEND_FAILED', early.error || explainError(new PulError('SEND_FAILED')));

      const ackPromise = waitForControl(ackKey, CONFIG.ackTimeout);
      if (!sendControl({ t: 'fe', id: item.id })) {
        cancelWaiter(ackKey);
        ackPromise.catch(() => {});
        throw new PulError('CONNECTION_LOST');
      }
      const ack = await ackPromise;
      if (!ack.ok) throw new PulError('SEND_FAILED', ack.error || explainError(new PulError('SEND_FAILED')));
      item.status = 'done';
      item.sent = item.size;
      paintOutItem(item);
      announce(`فایل ${item.name} ارسال شد.`);
    } catch (err) {
      const waiter = state.waiters.get(ackKey);
      if (waiter) {
        clearTimeout(waiter.timer);
        state.waiters.delete(ackKey);
      }
      state.earlyAcks.delete(item.id);
      item.repairing = false;
      if (signal.cancelled || (err instanceof PulError && err.code === 'CANCELLED')) {
        signal.cancelled = true;
        item.status = 'cancelled';
      } else {
        item.status = 'error';
        item.error = explainError(err);
      }
      paintOutItem(item);
    }
  }

  async function pumpOutgoingQueue() {
    if (state.pumping || !state.verified || state.phase !== 'connected') return;
    state.pumping = true;
    try {
      while (state.verified && state.phase === 'connected') {
        const next = state.outgoing.find((item) => item.status === 'queued');
        if (!next) break;
        await sendSingleFile(next);
      }
    } finally {
      state.pumping = false;
    }
  }

  /* ---------- Progress throttling ---------- */
  const pendingPaints = new Set();

  function scheduleProgressPaint(item, kind) {
    pendingPaints.add({ item, kind });
  }

  function flushProgressPaints() {
    if (!pendingPaints.size) return;
    for (const entry of pendingPaints) {
      if (entry.kind === 'out') {
        if (entry.item.el) {
          entry.item.el.status.textContent = statusLabelForOut(entry.item);
          entry.item.el.fill.style.width = `${entry.item.size ? Math.min(100, (entry.item.sent / entry.item.size) * 100) : 0}%`;
        }
      } else if (entry.item.el) {
        entry.item.el.status.textContent = statusLabelForIn(entry.item);
        entry.item.el.fill.style.width = `${entry.item.size ? Math.min(100, (entry.item.received / entry.item.size) * 100) : 0}%`;
      }
    }
    pendingPaints.clear();
  }

  function startUiTicker() {
    stopUiTicker();
    state.lastTick = performance.now();
    state.sentWindow = 0;
    state.recvWindow = 0;
    state.uiTimer = setInterval(() => {
      const now = performance.now();
      const dt = Math.max(0.05, (now - state.lastTick) / 1000);
      const instant = (state.sentWindow + state.recvWindow) / dt;
      state.speed = state.speed * 0.55 + instant * 0.45;
      state.sentWindow = 0;
      state.recvWindow = 0;
      state.lastTick = now;
      flushProgressPaints();
      updateSpeedReadout();
    }, 260);
  }

  function stopUiTicker() {
    clearInterval(state.uiTimer);
    state.uiTimer = null;
    pendingPaints.clear();
  }

  /* ============================================================
     QR scanner
     ============================================================ */

  function setScannerMessage(text, isError = false) {
    if (!text) {
      els.scannerMessage.hidden = true;
      els.scannerMessage.textContent = '';
      els.scannerMessage.classList.remove('is-error');
      return;
    }
    els.scannerMessage.hidden = false;
    els.scannerMessage.textContent = text;
    els.scannerMessage.classList.toggle('is-error', Boolean(isError));
  }

  function showScannerPanel(which) {
    // 'camera' = scanning view, 'qr' = this device's answer QR, 'manual' = only the paste box.
    const showQr = which === 'qr';
    state.scanner.showingQr = showQr;
    els.scannerView.hidden = showQr;
    els.scannerShow.hidden = !showQr;
    els.scannerMineBtn.hidden = showQr || which === 'manual' || state.scanMode === 'answer';
    els.manualCodeInput.closest('details').hidden = showQr;
  }

  function openScanner(mode) {
    state.scanMode = mode;
    els.scannerModal.hidden = false;
    document.body.classList.add('modal-open');
    els.manualCodeInput.value = '';
    els.manualCodeInput.closest('details').open = false;
    els.scannerShowQr.innerHTML = '';
    setScannerMessage('');
    showScannerPanel('camera');
    els.scannerKicker.textContent = mode === 'answer' ? 'اسکن کد تازه' : 'اسکن با گوشی';
    els.scannerTitle.textContent = mode === 'answer' ? 'کد تازه را اسکن کن' : 'کد دستگاه مقابل را اسکن کن';
    els.scannerHelp.textContent = mode === 'answer'
      ? 'روی دستگاه دیگر «کپی کد» را بزن یا QR را نشان بده و این‌جا اسکن کن.'
      : 'دوربین را روبه‌روی کد QR دستگاه مقابل بگیر. بعد از اسکن، کد تازه همین‌جا نشان داده می‌شود.';
    setTimeout(() => els.scannerClose.focus(), 40);
    startScannerCamera();
  }

  // Turns the open scanner modal into a big "show this QR" card. Called right after the offer was
  // scanned, so the phone never has to go back to a long text code screen: the reply QR (and a
  // one-tap copy button for a camera-less PC) is already in front of the user.
  // Keep the phone screen on while the other device's camera is reading our QR code.
  async function keepScreenAwake(on) {
    try {
      if (on) {
        if (state.wakeLock || !('wakeLock' in navigator)) return;
        state.wakeLock = await navigator.wakeLock.request('screen');
        state.wakeLock.addEventListener('release', () => { state.wakeLock = null; });
      } else if (state.wakeLock) {
        const lock = state.wakeLock;
        state.wakeLock = null;
        lock.release().catch(() => {});
      }
    } catch {
      state.wakeLock = null;
    }
  }

  function showScannerAnswer(code) {
    if (els.scannerModal.hidden || state.phase !== 'show-answer') return;
    stopScannerCamera();
    showScannerPanel('qr');
    if (code) els.scannerShowQr.innerHTML = makeQrSvg(code, 'کد QR پاسخ برای دستگاه دیگر');
    setScannerMessage('');
    els.manualCodeInput.closest('details').open = false;
    els.scannerKicker.textContent = 'قدم ۲ از ۲';
    els.scannerTitle.textContent = 'این کد را روی دستگاه دیگر اسکن کن';
    els.scannerHelp.textContent = 'روی دستگاه دیگر «اسکن کد تازه» را بزن و دوربینش را روبه‌روی همین گوشی بگیر. اگر آن دستگاه دوربین ندارد، «کپی کد» را بزن و همان‌جا بچسبان.';
    keepScreenAwake(true);
  }

  async function startScannerCamera() {
    stopScannerCamera();
    state.scanner.closed = false;
    state.scanner.processing = false;
    const video = els.scannerVideo;

    if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
      setScannerMessage(ERROR_TEXT.CAMERA_UNAVAILABLE, true);
      els.manualCodeInput.closest('details').open = true;
      return;
    }

    try {
      const stream = await navigator.mediaDevices.getUserMedia({
        audio: false,
        video: {
          facingMode: { ideal: 'environment' },
          width: { ideal: 1280 },
          height: { ideal: 720 },
        },
      });
      if (state.scanner.closed) {
        stream.getTracks().forEach((track) => track.stop());
        return;
      }
      state.scanner.stream = stream;
      video.srcObject = stream;
      video.setAttribute('playsinline', '');
      video.muted = true;
      await video.play().catch(() => {});
      setScannerMessage('');

      if ('BarcodeDetector' in window) {
        try {
          const formats = await window.BarcodeDetector.getSupportedFormats();
          if (formats.includes('qr_code')) state.scanner.detector = new window.BarcodeDetector({ formats: ['qr_code'] });
        } catch {
          state.scanner.detector = null;
        }
      }
      scanFrameLoop();
    } catch (err) {
      setScannerMessage(ERROR_TEXT.CAMERA_UNAVAILABLE, true);
      els.manualCodeInput.closest('details').open = true;
    }
  }

  function stopScannerCamera() {
    state.scanner.closed = true;
    clearTimeout(state.scanner.timer);
    state.scanner.timer = null;
    if (state.scanner.stream) {
      state.scanner.stream.getTracks().forEach((track) => {
        try { track.stop(); } catch { /* ignore */ }
      });
      state.scanner.stream = null;
    }
    try {
      els.scannerVideo.pause();
      els.scannerVideo.srcObject = null;
    } catch { /* ignore */ }
    state.scanner.detector = null;
    state.scanner.processing = false;
  }

  function scanFrameLoop() {
    if (state.scanner.closed) return;
    state.scanner.timer = setTimeout(async () => {
      if (state.scanner.closed) return;
      if (!state.scanner.processing) {
        state.scanner.processing = true;
        try {
          const video = els.scannerVideo;
          if (video.readyState >= 2 && video.videoWidth > 0) {
            let text = '';
            if (state.scanner.detector) {
              try {
                const codes = await state.scanner.detector.detect(video);
                if (codes && codes.length) text = codes[0].rawValue || '';
              } catch {
                state.scanner.detector = null;
              }
            }
            if (!text && typeof window.jsQR === 'function' && els.scannerCanvas) {
              // Scan the centre of the frame at close to native resolution. A smaller downscaled
              // frame loses the fine modules of longer signaling codes and scanning silently fails.
              const vw = video.videoWidth;
              const vh = video.videoHeight;
              const side = Math.min(vw, vh);
              const crop = Math.max(64, Math.floor(side * 0.86));
              const sx = Math.floor((vw - crop) / 2);
              const sy = Math.floor((vh - crop) / 2);
              const size = Math.max(64, Math.min(960, crop));
              const canvas = els.scannerCanvas;
              canvas.width = size;
              canvas.height = size;
              const ctx = canvas.getContext('2d', { willReadFrequently: true });
              if (ctx) {
                ctx.drawImage(video, sx, sy, crop, crop, 0, 0, size, size);
                const image = ctx.getImageData(0, 0, size, size);
                const result = window.jsQR(image.data, image.width, image.height, { inversionAttempts: 'dontInvert' });
                if (result && result.data) text = result.data;
              }
            }
            if (text) {
              const candidate = text.trim();
              if (candidate.startsWith(CONFIG.signalPrefix) || candidate.startsWith(CONFIG.rawPrefix)) {
                await handleScannedCode(candidate);
              } else if (!state.scanner.nonPulShown) {
                state.scanner.nonPulShown = true;
                setScannerMessage('این کد QR مربوط به «پل» نیست. کد روی صفحهٔ دستگاه دیگر را اسکن کن.', true);
                setTimeout(() => {
                  state.scanner.nonPulShown = false;
                  if (!state.scanner.closed) setScannerMessage('');
                }, 2600);
              }
            }
          }
        } catch {
          /* keep scanning */
        } finally {
          state.scanner.processing = false;
        }
      }
      scanFrameLoop();
    }, 130);
  }

  async function handleScannedCode(code) {
    if (state.scanner.processingAction) return;
    state.scanner.processingAction = true;
    try {
      await consumeSignalCode(code);
    } catch (err) {
      setScannerMessage(explainError(err), true);
      await sleep(500);
    } finally {
      state.scanner.processingAction = false;
    }
  }

  // Any code (offer or answer) is accepted wherever it makes sense; the payload type decides what
  // happens, not which button opened the scanner. That way a device can scan either device's code.
  async function consumeSignalCode(code) {
    const payload = await decodeSignal(code);
    if (payload.t === 'answer') {
      if (!state.pc || state.role !== 'offerer') throw new PulError('WRONG_TYPE');
      if (!['show-offer', 'connecting'].includes(state.phase)) throw new PulError('WRONG_TYPE');
      closeScannerIfOpen();
      await acceptAnswerCode(code);
      return;
    }
    if (payload.t !== 'offer') throw new PulError('WRONG_TYPE');
    // Keep the scanner modal open: joinWithOfferCode turns it into the reply-QR card on success,
    // and on failure the error is shown right inside it so the user can simply try again.
    await joinWithOfferCode(code);
  }

  async function pasteManualCode() {
    try {
      if (!navigator.clipboard || !navigator.clipboard.readText || !window.isSecureContext) throw new Error('clipboard unavailable');
      const text = (await navigator.clipboard.readText()).trim();
      if (!text) {
        toast('کلیپ‌بورد خالی است. اول کد را در دستگاه مقابل کپی کن.', 'error', 4500);
        return;
      }
      els.manualCodeInput.value = text;
      els.manualCodeInput.focus();
      toast('کد از کلیپ‌بورد گذاشته شد. حالا «اتصال با این کد» را بزن.', 'ok', 3800);
    } catch {
      els.manualCodeInput.focus();
      toast('چسباندن خودکار ممکن نشد. در کادر کد را نگه دار و Paste را بزن.', 'error', 5200);
    }
  }

  async function submitManualCode() {
    const code = els.manualCodeInput.value.trim();
    if (!code) {
      toast('کد انتقال را وارد کن.', 'error');
      return;
    }
    setButtonBusy(els.manualSubmit, true, 'در حال بررسی…');
    try {
      await consumeSignalCode(code);
      els.manualCodeInput.value = '';
    } catch (err) {
      toast(explainError(err), 'error', 6000);
      els.manualCodeInput.focus();
    } finally {
      setButtonBusy(els.manualSubmit, false);
    }
  }

  function closeScanner() {
    stopScannerCamera();
    keepScreenAwake(false);
    state.scanMode = null;
    state.scanner.processingAction = false;
    state.scanner.showingQr = false;
    els.scannerShow.hidden = true;
    els.scannerView.hidden = false;
    els.scannerShowQr.innerHTML = '';
    els.manualCodeInput.closest('details').hidden = false;
    els.scannerModal.hidden = true;
    if (els.helpModal.hidden) document.body.classList.remove('modal-open');
  }

  /* ============================================================
     Session lifecycle
     ============================================================ */

  // Explains a failed connection with the local addresses this device advertised. Two private IPv4
  // addresses on one device almost always mean a VPN tunnel is active and hiding the LAN.
  function networkDiagnosis() {
    const v4 = (state.localAddrs || []).filter((a) => /^\d+\.\d+\.\d+\.\d+$/.test(a));
    if (!v4.length) return '';
    if (v4.length >= 2) {
      return `این دستگاه دو نشانی محلی دارد (${v4.join('، ')})؛ یعنی VPN روشن است. VPN را خاموش کن، وای‌فای را روی همان هات‌اسپات نگه دار و دوباره تلاش کن.`;
    }
    return `نشانی محلی این دستگاه ${v4[0]} است؛ باید با نشانی دستگاه دیگر در یک شبکه باشد.`;
  }

  function connectionFailureText(err) {
    const base = explainError(err);
    const code = err instanceof PulError ? err.code : '';
    if (!['CONNECTION_FAILED', 'CONNECT_TIMEOUT', 'NO_LOCAL_CANDIDATES'].includes(code)) return base;
    const extra = networkDiagnosis();
    return extra ? `${base} ${extra}` : base;
  }

  function failSession(err) {
    const message = connectionFailureText(err);
    toast(message, 'error', 9000);
    if (state.phase !== 'idle') {
      setStatus('waiting', 'اتصال برقرار نشد', 'می‌توانی دوباره از ابتدا شروع کنی');
      setPairHint(message);
    }
    // Return to the home view; queued files are kept only while a session is alive, so a clean restart is simplest.
    endSession('home');
  }

  function handleConnectionLost(err) {
    if (state.disconnecting || state.ended || state.phase === 'idle') return;
    const message = connectionFailureText(err);
    toast(message, 'error', 9000);
    endSession('home');
  }

  function disposePeer() {
    const channels = [state.channels.ctrl, ...state.channels.lanes].filter(Boolean);
    for (const channel of channels) {
      channel.onopen = null;
      channel.onclose = null;
      channel.onmessage = null;
      channel.onerror = null;
      try { channel.close(); } catch { /* ignore */ }
    }
    const pc = state.pc;
    if (pc) {
      pc.onconnectionstatechange = null;
      pc.ondatachannel = null;
      try { pc.close(); } catch { /* ignore */ }
    }
    state.pc = null;
    state.channels = { ctrl: null, lanes: [null, null, null, null] };
  }

  function endSession(next = 'home') {
    if (state.disconnecting) return;
    state.disconnecting = true;
    state.ended = true;
    clearConnectTimer();
    clearTimeout(state.disconnectTimer);
    stopUiTicker();
    stopScannerCamera();
    closeScannerIfOpen();
    for (const item of state.outgoing) {
      if (item.signal) item.signal.cancelled = true;
    }
    rejectAllWaiters();
    cleanupAllIncoming();
    disposePeer();
    state.openLabels = new Set();
    state.channelsReadyPromise = null;
    state.resolveChannelsReady = null;
    state.channelsReadyFired = false;
    state.sas = null;
    state.localConfirmed = false;
    state.remoteConfirmed = false;
    state.verified = false;
    state.offerCode = null;
    state.answerCode = null;
    state.localAddrs = [];
    state.remoteName = 'دستگاه دوم';
    state.remoteTurbo = false;
    state.outgoing = [];
    state.incoming.clear();
    state.received = [];
    state.pumping = false;
    state.sentWindow = 0;
    state.recvWindow = 0;
    state.speed = 0;
    state.phase = 'idle';
    state.role = null;
    state.scanMode = null;
    state.workspaceTab = 'send';
    els.tabReceive.classList.remove('has-new');
    els.outList.innerHTML = '';
    els.inList.innerHTML = '';
    updateCounts();
    updateSpeedReadout();
    setView(next);
    state.disconnecting = false;
    state.ended = false;
  }

  function resetSession(clearView = true) {
    // Used at the start of a new host/join action. Any previous session is closed silently first.
    if (state.pc || state.phase !== 'idle') {
      const previousDisconnecting = state.disconnecting;
      state.disconnecting = true;
      state.ended = true;
      clearConnectTimer();
      clearTimeout(state.disconnectTimer);
      stopUiTicker();
      rejectAllWaiters();
      cleanupAllIncoming();
      for (const item of state.outgoing) {
        if (item.signal) item.signal.cancelled = true;
      }
      disposePeer();
      state.disconnecting = previousDisconnecting;
      state.ended = false;
    }
    state.openLabels = new Set();
    state.channelsReadyPromise = null;
    state.resolveChannelsReady = null;
    state.channelsReadyFired = false;
    state.sas = null;
    state.localConfirmed = false;
    state.remoteConfirmed = false;
    state.verified = false;
    state.offerCode = null;
    state.answerCode = null;
    state.localAddrs = [];
    state.remoteName = 'دستگاه دوم';
    state.remoteTurbo = false;
    state.outgoing = [];
    state.incoming = new Map();
    state.received = [];
    state.pumping = false;
    state.sentWindow = 0;
    state.recvWindow = 0;
    state.speed = 0;
    state.phase = 'idle';
    state.role = null;
    state.workspaceTab = 'send';
    state.previewMode = false;
    els.tabReceive.classList.remove('has-new');
    state.ended = false;
    if (clearView) {
      els.outList.innerHTML = '';
      els.inList.innerHTML = '';
      updateCounts();
      updateSpeedReadout();
    }
  }

  function closeScannerIfOpen() {
    if (!els.scannerModal.hidden) {
      const prevDisconnecting = state.disconnecting;
      state.disconnecting = true;
      closeScanner();
      state.disconnecting = prevDisconnecting;
    }
  }

  /* ============================================================
     Modals, install, events
     ============================================================ */

  function openHelp() {
    els.helpModal.hidden = false;
    document.body.classList.add('modal-open');
    setTimeout(() => els.helpClose.focus(), 40);
  }

  function closeHelp() {
    els.helpModal.hidden = true;
    if (els.scannerModal.hidden) document.body.classList.remove('modal-open');
  }

  async function installApp() {
    if (state.deferredInstallPrompt) {
      const prompt = state.deferredInstallPrompt;
      state.deferredInstallPrompt = null;
      prompt.prompt();
      try {
        await prompt.userChoice;
      } catch { /* ignore */ }
      return;
    }
    closeHelp();
    openHelp();
    const first = els.helpModal.querySelector('.help-grid section');
    if (first) first.scrollIntoView({ behavior: 'smooth', block: 'start' });
    toast('اگر پنجرهٔ نصب نیامد، از منوی مرورگر گزینهٔ Install app را بزن.', '', 5200);
  }

  function isStandalone() {
    return window.matchMedia('(display-mode: standalone)').matches || window.navigator.standalone === true;
  }

  function updateInstallButton() {
    if (isStandalone()) {
      els.installBtn.hidden = true;
      els.helpInstallBtn.hidden = true;
    }
  }

  /* ============================================================
     Shared files received through the PWA share target
     ============================================================ */

  async function takeSharedFiles() {
    if (!('caches' in window)) return [];
    try {
      const cache = await caches.open('pul-share-inbox');
      const indexRes = await cache.match('/__share__/index');
      if (!indexRes) return [];
      let entries = [];
      try { entries = await indexRes.json(); } catch { entries = []; }
      const files = [];
      for (const entry of entries) {
        const res = await cache.match(entry.key);
        if (!res) continue;
        const blob = await res.blob();
        files.push(new File([blob], entry.name || 'file', { type: entry.type || blob.type || 'application/octet-stream', lastModified: entry.lastModified || Date.now() }));
        await cache.delete(entry.key);
      }
      await cache.delete('/__share__/index');
      return files;
    } catch {
      return [];
    }
  }

  async function handleSharedIncoming() {
    const shared = await takeSharedFiles();
    if (!shared.length) return false;
    if (state.verified && state.phase === 'connected') {
      addOutgoingFiles(shared);
      return true;
    }
    if (state.phase === 'show-offer') {
      addOutgoingFiles(shared);
      return true;
    }
    if (state.phase === 'idle') {
      await startOffer();
      if (state.phase === 'show-offer') {
        addOutgoingFiles(shared);
        toast(`${faDigits(shared.length)} فایل از منوی اشتراک آماده است. کد را اسکن کن تا ارسال شروع شود.`, 'ok', 6000);
        return true;
      }
    }
    return false;
  }

  /* ============================================================
     Service worker
     ============================================================ */

  function registerServiceWorker() {
    if (!('serviceWorker' in navigator)) return;
    const hadController = Boolean(navigator.serviceWorker.controller);
    let reloading = false;

    navigator.serviceWorker.addEventListener('controllerchange', () => {
      if (!hadController || reloading) return;
      // Never reload in the middle of a transfer. The new version is already cached and will be
      // used automatically the next time the installed app is opened.
      if (state.phase !== 'idle') {
        toast('نسخهٔ جدید آماده است. بعد از پایان انتقال، اپ را ببند و دوباره باز کن.', 'ok', 6500);
        return;
      }
      reloading = true;
      setTimeout(() => location.reload(), 250);
    });

    window.addEventListener('load', () => {
      navigator.serviceWorker.register('/sw.js', { updateViaCache: 'none' })
        .then((registration) => registration.update().catch(() => {}))
        .catch(() => {
          // Offline installability is unavailable in private contexts or sandboxed previews; the live app still works.
        });
    });
  }

  /* ============================================================
     Internal UI preview (/?ui=offer|answer|verify|workspace)
     Renders a labelled visual state for layout checks only. It never opens a peer connection,
     never transfers data and cannot be mistaken for a working session because of the ribbon.
     ============================================================ */

  async function runUiPreview(kind) {
    if (!['offer', 'answer', 'verify', 'workspace', 'scanqr'].includes(kind)) return;
    resetSession(false);
    document.documentElement.dataset.uiPreview = kind;
    const ribbon = document.createElement('div');
    ribbon.className = 'demo-ribbon';
    ribbon.textContent = 'پیش‌نمایش رابط · انتقال واقعی انجام نمی‌شود';
    document.body.appendChild(ribbon);

    const sampleSdp = [
      'v=0',
      'o=- 4611731400430051336 2 IN IP4 127.0.0.1',
      's=-',
      't=0 0',
      'a=group:BUNDLE 0',
      'a=fingerprint:sha-256 7B:8A:5C:11:9D:42:6E:03:AF:21:50:9C:8D:44:1F:72:33:AB:9E:61:0C:54:D7:BE:92:18:44:6F:20:CD:71',
      'a=setup:actpass',
      'a=ice-ufrag:demoDemoDemo',
      'a=ice-pwd:demoDemoDemoDemoDemoDemoDemo',
      'm=application 51234 UDP/DTLS/SCTP webrtc-datachannel',
      'a=mid:0',
      'a=sctp-port:5000',
      'a=candidate:1 1 udp 2122260223 192.168.1.24 51234 typ host generation 0',
    ].join('\r\n');

    if (kind === 'offer' || kind === 'answer') {
      state.phase = kind === 'offer' ? 'show-offer' : 'show-answer';
      state.role = kind === 'offer' ? 'offerer' : 'answerer';
      const code = await encodeSignal({ t: kind, sdp: sampleSdp });
      if (kind === 'offer') renderOfferPairing(code);
      else renderAnswerPairing(code);
      return;
    }

    if (kind === 'scanqr') {
      // The scanner modal right after the phone scanned the other device's code.
      state.phase = 'show-answer';
      state.role = 'answerer';
      state.scanMode = 'join';
      state.answerCode = await encodeSignal({ t: 'answer', sdp: sampleSdp });
      renderAnswerPairing(state.answerCode);
      els.scannerModal.hidden = false;
      document.body.classList.add('modal-open');
      showScannerAnswer(state.answerCode);
      return;
    }

    if (kind === 'verify') {
      state.phase = 'verify';
      state.role = 'offerer';
      state.sas = '482193';
      renderVerify();
      return;
    }

    // Workspace preview with realistic sample rows.
    state.phase = 'connected';
    state.role = 'offerer';
    state.verified = true;
    state.sas = '482193';
    state.remoteName = 'رایانهٔ ویندوز';
    state.previewMode = true;
    state.speed = 18.4 * 1024 * 1024;
    renderWorkspace();
    const f1 = new File([new Uint8Array(64)], 'گزارش نهایی پروژه.pdf', { type: 'application/pdf' });
    const f2 = new File([new Uint8Array(64)], 'عکس‌های سفر.zip', { type: 'application/zip' });
    const f3 = new File([new Uint8Array(64)], 'ویدیوی معرفی.mp4', { type: 'video/mp4' });
    addOutgoingFiles([f1, f2]);
    state.outgoing[0].size = 48 * 1024 * 1024;
    state.outgoing[0].sent = Math.round(state.outgoing[0].size * 0.62);
    state.outgoing[0].status = 'sending';
    state.outgoing[0].el.sizeEl.textContent = formatBytes(state.outgoing[0].size);
    paintOutItem(state.outgoing[0]);
    state.outgoing[1].size = 120 * 1024 * 1024;
    state.outgoing[1].status = 'queued';
    state.outgoing[1].el.sizeEl.textContent = formatBytes(state.outgoing[1].size);
    paintOutItem(state.outgoing[1]);

    const received = {
      id: 918273,
      name: 'آلبوم عکس‌های خانوادگی.zip',
      size: 312 * 1024 * 1024,
      status: 'ready',
      received: 312 * 1024 * 1024,
      file: f3,
      saved: false,
      error: '',
      el: null,
    };
    state.received.push(received);
    els.inList.appendChild(createFileItemElement(received, 'in'));
    paintInItem(received);
    updateCounts();
    updateSpeedReadout();
  }

  /* ============================================================
     Self-test (/?selftest=1) — exercises handshake, scoping, SAS and data path in one page
     ============================================================ */

  async function runSelfTest() {
    const out = document.createElement('pre');
    out.id = 'selftest-output';
    const wrap = document.createElement('section');
    wrap.className = 'selftest';
    wrap.innerHTML = '<h2>آزمون داخلی پل</h2>';
    wrap.appendChild(out);
    document.querySelector('main').prepend(wrap);
    const log = [];
    const note = (line) => { log.push(line); out.textContent = log.join('\n'); };
    try {
      note('dom wiring: start');
      if (!els.scannerCanvas) throw new Error('scanner canvas is missing');
      if (!els.scannerView || !els.scannerShow || !els.scannerShowQr || !els.scannerShowCopy || !els.scannerShowClose || !els.scannerMineBtn) throw new Error('scanner QR card is not wired');
      if (els.fileInput.hidden || els.dropzone.htmlFor !== 'fileInput') throw new Error('native file label is not wired');
      if (!els.tabSend || !els.tabReceive) throw new Error('send/receive tabs are missing');
      note('dom wiring: ok (scanner canvas, in-modal QR card, native file label, send/receive tabs)');

      note('encoding: start');
      const fakeOffer = { t: 'offer', sdp: 'v=0\r\no=- 1 2 IN IP4 127.0.0.1\r\ns=-\r\n' + 'a=candidate:1 1 udp 2122260223 192.168.1.20 50000 typ host\r\n'.repeat(20) };
      const encoded = await encodeSignal(fakeOffer);
      const decoded = await decodeSignal(encoded);
      if (decoded.t !== 'offer' || decoded.sdp !== fakeOffer.sdp) throw new Error('encode/decode mismatch');
      note(`encoding: ok (${encoded.length} chars)`);

      note('qr roundtrip: start');
      if (typeof window.qrcode !== 'function' || typeof window.jsQR !== 'function') throw new Error('QR libraries missing');
      const qrPayload = encoded.length >= 340 ? encoded : encoded + 'A'.repeat(340 - encoded.length);
      const qrTest = window.qrcode(0, 'L');
      qrTest.addData(qrPayload);
      qrTest.make();
      const qrModules = qrTest.getModuleCount();
      const qrScale = 5;
      const qrQuiet = 4;
      const qrDim = (qrModules + qrQuiet * 2) * qrScale;
      const qrCanvas = document.createElement('canvas');
      qrCanvas.width = qrDim;
      qrCanvas.height = qrDim;
      const qrCtx = qrCanvas.getContext('2d', { willReadFrequently: true });
      qrCtx.fillStyle = '#ffffff';
      qrCtx.fillRect(0, 0, qrDim, qrDim);
      qrCtx.fillStyle = '#000000';
      for (let r = 0; r < qrModules; r += 1) {
        for (let c = 0; c < qrModules; c += 1) {
          if (qrTest.isDark(r, c)) qrCtx.fillRect((c + qrQuiet) * qrScale, (r + qrQuiet) * qrScale, qrScale, qrScale);
        }
      }
      const qrImage = qrCtx.getImageData(0, 0, qrDim, qrDim);
      const qrResult = window.jsQR(qrImage.data, qrDim, qrDim, { inversionAttempts: 'dontInvert' });
      if (!qrResult || qrResult.data !== qrPayload) throw new Error('QR round-trip mismatch');
      note(`qr roundtrip: ok (${qrModules}x${qrModules} modules, ${qrPayload.length} chars, ${qrDim}px, jsQR decoded)`);

      note('candidate filter: start');
      const filterRes = filterSdp([
        'v=0',
        'a=candidate:1 1 udp 2122260223 192.168.1.20 50000 typ host',
        'a=candidate:2 1 udp 2122260223 10.0.0.5 50001 typ host',
        'a=candidate:3 1 udp 1686052607 8.8.8.8 50002 typ srflx raddr 192.168.1.20 rport 50000',
        'a=candidate:4 1 udp 2122260223 100.64.0.9 50003 typ host',
        'a=candidate:5 1 udp 2122260223 2a00:1450:4001::1 50004 typ host',
        'a=candidate:6 1 udp 2122260223 abc123.local 50005 typ host',
      ].join('\r\n'));
      const filterTest = filterRes.sdp;
      if (!filterTest.includes('192.168.1.20') || !filterTest.includes('10.0.0.5') || !filterTest.includes('abc123.local')) throw new Error('LAN host candidate was removed');
      if (filterTest.includes('8.8.8.8') || filterTest.includes('100.64.0.9') || filterTest.includes('2a00:')) throw new Error('non-LAN candidate leaked');
      if (filterRes.addrs.length !== 3 || !filterRes.addrs.includes('192.168.1.20') || !filterRes.addrs.includes('abc123.local')) throw new Error('LAN addresses are not reported for diagnostics');
      note('candidate filter: ok (addresses reported for VPN diagnostics)');

      note('framing/crc: start');
      const framedPayload = new Uint8Array(200 * 1024 + 77);
      for (let i = 0; i < framedPayload.length; i += 1) framedPayload[i] = (i * 31 + 7) & 0xff;
      const framedChunks = Math.ceil(framedPayload.length / CONFIG.chunkSize);
      const fakePackets = [];
      for (let idx = 0; idx < framedChunks; idx += 1) {
        const start = idx * CONFIG.chunkSize;
        const data = framedPayload.subarray(start, Math.min(start + CONFIG.chunkSize, framedPayload.length));
        const packet = new Uint8Array(CONFIG.headerSize + data.length);
        const pv = new DataView(packet.buffer);
        pv.setUint32(0, 777); pv.setUint32(4, idx); pv.setUint32(8, crc32(data));
        packet.set(data, CONFIG.headerSize);
        fakePackets.push(packet);
      }
      // Simulate four lanes delivering out of order; header + CRC must rebuild the exact bytes.
      const rebuiltFake = new Uint8Array(framedPayload.length);
      const shuffled = [];
      for (let lane = 0; lane < CONFIG.lanes; lane += 1) {
        const lanePackets = fakePackets.filter((_, idx) => idx % CONFIG.lanes === lane);
        shuffled.push(...lanePackets.reverse());
      }
      for (const packet of shuffled) {
        const pv = new DataView(packet.buffer, packet.byteOffset, packet.byteLength);
        const idx = pv.getUint32(4);
        const expected = pv.getUint32(8);
        const data = packet.subarray(CONFIG.headerSize);
        if (crc32(data) !== expected) throw new Error('CRC check failed in framing test');
        rebuiltFake.set(data, idx * CONFIG.chunkSize);
      }
      if (crc32(rebuiltFake) !== crc32(framedPayload)) throw new Error('framing reassembly mismatch');
      note(`framing/crc: ok (${framedChunks} chunks, out-of-order reassembly)`);

      note('fast lanes: start');
      // Lane ranges must tile 0..totalChunks with no gap or overlap.
      for (const total of [0, 1, 3, 5, 67, 1001]) {
        let expect = 0;
        for (let lane = 0; lane < CONFIG.lanes; lane += 1) {
          const [start, end] = laneRange(lane, total);
          if (start !== expect || end < start) throw new Error(`lane range gap for ${total}`);
          expect = end;
        }
        if (expect !== total) throw new Error(`lane ranges do not cover ${total}`);
      }
      // Contiguous payloads in a lane are merged; a gap flushes the run and the late chunk is
      // written at its own offset. Both must reproduce the source bytes exactly.
      const accTotal = 64 * 1024;
      const accRec = {
        mode: 'memory', buffer: new Uint8Array(accTotal), lanes: [], writer: null,
        writeChain: Promise.resolve(), aborted: false, writerClosed: false,
      };
      const accSource = new Uint8Array(accTotal);
      for (let i = 0; i < accTotal; i += 1) accSource[i] = (i * 13 + 5) & 0xff;
      appendLanePayload(accRec, 0, 0, accSource.subarray(0, 4096));
      appendLanePayload(accRec, 0, 4096, accSource.subarray(4096, 8192));
      appendLanePayload(accRec, 0, 12288, accSource.subarray(12288, 16384)); // gap at 8192..12288
      appendLanePayload(accRec, 0, 8192, accSource.subarray(8192, 12288)); // late (repaired) chunk
      flushIncomingBuffers(accRec);
      if (accRec.lanes.some((lane) => lane && lane.parts.length)) throw new Error('lane accumulator was not flushed');
      for (let i = 0; i < 16384; i += 1) if (accRec.buffer[i] !== accSource[i]) throw new Error(`lane coalescing mismatch at byte ${i}`);
      if (accRec.buffer[20000] !== 0) throw new Error('lane coalescing wrote outside its range');
      // Missing-chunk report is sent as compact ranges.
      const missRec = { chunks: 10, bitmap: Uint8Array.from([1, 1, 0, 0, 1, 1, 1, 0, 1, 1]) };
      const miss = missingChunkRanges(missRec);
      if (miss.total !== 3 || JSON.stringify(miss.ranges) !== '[[2,4],[7,8]]') throw new Error('missing range report mismatch');
      note('fast lanes: ok (contiguous lane ranges, coalesced writes, repair ranges)');

      note('turbo channels: start');
      const pcTurbo = new RTCPeerConnection({ iceServers: [] });
      try {
        const turboChannel = pcTurbo.createDataChannel('fc-turbo-test', laneChannelInit());
        if (turboChannel.ordered !== false || turboChannel.maxRetransmits !== 1) throw new Error('lane channel options were ignored');
      } finally {
        pcTurbo.close();
      }
      note('turbo channels: ok (unordered, maxRetransmits 1)');

      note('pairing patience: start');
      if (!(CONFIG.connectTimeoutAnswerer >= 10 * 60 * 1000 && CONFIG.connectTimeoutOfferer >= 60 * 1000 && CONFIG.ackTimeout >= 180 * 1000)) {
        throw new Error('pairing/transfer timeouts are too short for manual code handoff');
      }
      note('pairing patience: ok (10 min for the reply code, 90 s ICE, 3 min acks)');

      note('webrtc loopback: start');
      const pcA = new RTCPeerConnection({ iceServers: [] });
      const pcB = new RTCPeerConnection({ iceServers: [] });
      const channelsA = [];
      const channelsB = new Map();
      const openPromise = new Promise((resolve, reject) => {
        const timer = setTimeout(() => reject(new Error('channels did not open')), 12000);
        pcB.ondatachannel = (ev) => {
          const ch = ev.channel;
          ch.binaryType = 'arraybuffer';
          channelsB.set(ch.label, ch);
          if (channelsB.size === 5) {
            Promise.all(Array.from(channelsB.values()).map((c) => new Promise((res) => {
              if (c.readyState === 'open') res();
              else c.addEventListener('open', res, { once: true });
            }))).then(() => { clearTimeout(timer); resolve(); });
          }
        };
      });
      openPromise.catch(() => {});
      const ctrlA = pcA.createDataChannel('fc-ctrl', { ordered: true });
      const lanesA = CONFIG.laneNames.map((name) => pcA.createDataChannel(name, laneChannelInit()));
      channelsA.push(ctrlA, ...lanesA);
      const offer = await pcA.createOffer();
      await pcA.setLocalDescription(offer);
      await waitForIceGathering(pcA, 8000);
      const rawCandidateLines = (pcA.localDescription.sdp.match(/^a=candidate:.*$/gm) || []);
      note(`raw candidates: ${rawCandidateLines.length} (${pcA.iceGatheringState}) ${rawCandidateLines[0] ? rawCandidateLines[0].slice(0, 110) : 'none'}`);
      const offerFiltered = filterSdp(pcA.localDescription.sdp, { allowLoopback: true });
      if (offerFiltered.hostCount < 1) {
        pcA.close(); pcB.close();
        note('webrtc loopback: skipped (this headless preview exposes no LAN interface to WebRTC)');
        note('SELFTEST OK (protocol checks passed; WebRTC transport needs a real device on Wi-Fi/LAN)');
        document.documentElement.dataset.selftest = 'ok';
        return;
      }
      const offerCode = await encodeSignal({ t: 'offer', sdp: offerFiltered.sdp });
      note(`offer code: ok (${offerCode.length} chars, ${offerFiltered.hostCount} host candidates)`);

      const parsedOffer = await decodeSignal(offerCode);
      await pcB.setRemoteDescription({ type: 'offer', sdp: parsedOffer.sdp });
      const answer = await pcB.createAnswer();
      await pcB.setLocalDescription(answer);
      await waitForIceGathering(pcB);
      const answerFiltered = filterSdp(pcB.localDescription.sdp, { allowLoopback: true });
      const answerCode = await encodeSignal({ t: 'answer', sdp: answerFiltered.sdp });
      const parsedAnswer = await decodeSignal(answerCode);
      await pcA.setRemoteDescription({ type: 'answer', sdp: parsedAnswer.sdp });
      note(`answer code: ok (${answerCode.length} chars)`);
      await openPromise;
      note('channels: 5/5 open');

      // Exchange fingerprints and verify both sides derive the same SAS.
      const fpA = extractFingerprint(pcA.localDescription.sdp);
      const fpB = extractFingerprint(pcB.localDescription.sdp);
      const sasA = await (async () => {
        const parts = [fpA, fpB].map((x) => x.replace(/\s+/g, '').toLowerCase()).sort();
        const d = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(parts.join('|'))));
        return String((((d[0] << 16) | (d[1] << 8) | d[2]) % 1000000)).padStart(6, '0');
      })();
      const sasB = await (async () => {
        const parts = [fpB, fpA].map((x) => x.replace(/\s+/g, '').toLowerCase()).sort();
        const d = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(parts.join('|'))));
        return String((((d[0] << 16) | (d[1] << 8) | d[2]) % 1000000)).padStart(6, '0');
      })();
      if (sasA !== sasB || sasA.length !== 6) throw new Error('SAS mismatch');
      note(`SAS: ok (${sasA})`);

      // Send a real file-like payload across all four lanes and reassemble on B.
      const payload = new Uint8Array(200 * 1024 + 77);
      for (let i = 0; i < payload.length; i += 1) payload[i] = (i * 31 + 7) & 0xff;
      const fileId = 4242;
      const chunkSize = 32 * 1024;
      const totalChunks = Math.ceil(payload.length / chunkSize);
      const received = new Map();
      let resolveDone;
      const done = new Promise((res) => { resolveDone = res; });
      const ctrlB = channelsB.get('fc-ctrl');
      const lanesB = CONFIG.laneNames.map((n) => channelsB.get(n));
      ctrlB.onmessage = (ev) => {
        const m = JSON.parse(ev.data);
        if (m.t === 'fs') ctrlB.send(JSON.stringify({ t: 'fr', id: m.id, ok: true }));
      };
      lanesB.forEach((ch, laneIdx) => {
        ch.onmessage = (ev) => {
          const ab = ev.data;
          const v = new DataView(ab);
          const id = v.getUint32(0);
          const idx = v.getUint32(4);
          const crc = v.getUint32(8);
          const bytes = new Uint8Array(ab, 12);
          if (id !== fileId || crc32(bytes) !== crc) throw new Error(`lane ${laneIdx} packet invalid`);
          received.set(idx, bytes.slice());
          if (received.size === totalChunks) resolveDone();
        };
      });
      const ctrlBOpen = new Promise((res) => { if (ctrlB.readyState === 'open') res(); else ctrlB.addEventListener('open', res, { once: true }); });
      await ctrlBOpen;
      ctrlA.send(JSON.stringify({ t: 'fs', id: fileId, size: payload.length, chunks: totalChunks, name: 'selftest.bin', type: 'application/octet-stream' }));
      await Promise.all(lanesA.map(async (ch, laneIdx) => {
        await new Promise((res) => { if (ch.readyState === 'open') res(); else ch.addEventListener('open', res, { once: true }); });
        let index = laneIdx;
        while (index < totalChunks) {
          while (ch.bufferedAmount > CONFIG.highWater) await new Promise((res) => setTimeout(res, 8));
          const start = index * chunkSize;
          const data = payload.subarray(start, Math.min(start + chunkSize, payload.length));
          const packet = new Uint8Array(12 + data.length);
          const pv = new DataView(packet.buffer);
          pv.setUint32(0, fileId); pv.setUint32(4, index); pv.setUint32(8, crc32(data));
          packet.set(data, 12);
          ch.send(packet.buffer);
          index += 4;
        }
      }));
      await Promise.race([done, new Promise((_, rej) => setTimeout(() => rej(new Error('file transfer timeout')), 15000))]);
      const rebuilt = new Uint8Array(payload.length);
      for (let i = 0; i < totalChunks; i += 1) rebuilt.set(received.get(i), i * chunkSize);
      if (crc32(rebuilt) !== crc32(payload)) throw new Error('reassembled file CRC mismatch');
      note(`file lanes: ok (${totalChunks} chunks, ${payload.length} bytes, CRC matched)`);

      pcA.close(); pcB.close();
      note('SELFTEST OK');
      document.documentElement.dataset.selftest = 'ok';
    } catch (err) {
      note(`SELFTEST FAILED: ${err && err.message ? err.message : err}`);
      document.documentElement.dataset.selftest = 'failed';
    }
  }

  /* ============================================================
     Wiring
     ============================================================ */

  // The phone always scans first (its camera is the one that works reliably); a PC/laptop shows
  // the first code. On a given device both home buttons start the same first step, because after
  // pairing either side can send and receive.
  function beginPairing() {
    if (isScannerDevice()) openScanner('join');
    else startOffer().catch((err) => failSession(err));
  }

  function applyDeviceRoleTexts() {
    const scanner = isScannerDevice();
    const hint = scanner ? 'کد دستگاه مقابل را اسکن کن' : 'این دستگاه کد اتصال را نشان می‌دهد';
    const joinHint = els.startJoinBtn.querySelector('small');
    const hostHint = els.startHostBtn.querySelector('small');
    if (joinHint) joinHint.textContent = hint;
    if (hostHint) hostHint.textContent = hint;

    const steps = $$('#stepsSection .steps-list li p');
    if (steps.length === 3) {
      if (scanner) {
        steps[0].innerHTML = 'روی دستگاه دیگر <strong>«ارسال فایل»</strong> یا <strong>«دریافت فایل»</strong> را بزن تا کد اتصال را نشان دهد.';
        steps[1].innerHTML = 'روی گوشی <strong>«ارسال فایل»</strong> یا <strong>«دریافت فایل»</strong> را بزن و آن کد را اسکن کن.';
        steps[2].innerHTML = 'کد تازه‌ای که گوشی نشان می‌دهد را روی دستگاه دیگر اسکن کن؛ بعد کد ۶ رقمی را مقایسه و تأیید کن.';
      } else {
        steps[0].innerHTML = 'روی گوشی <strong>«ارسال فایل»</strong> یا <strong>«دریافت فایل»</strong> را بزن.';
        steps[1].innerHTML = 'روی این دستگاه <strong>«ارسال فایل»</strong> یا <strong>«دریافت فایل»</strong> را بزن تا کد اتصال را نشان دهد؛ گوشی آن را اسکن می‌کند.';
        steps[2].innerHTML = 'کدی را که گوشی نشان می‌دهد با <strong>«اسکن کد تازه»</strong> بگیر (یا کپی و بچسبان)؛ بعد کد ۶ رقمی را تأیید کن.';
      }
    }
  }

  function bindEvents() {
    applyDeviceRoleTexts();
    els.startHostBtn.addEventListener('click', beginPairing);
    els.startJoinBtn.addEventListener('click', beginPairing);
    els.brandLink.addEventListener('click', (event) => {
      event.preventDefault();
      if (state.phase !== 'idle') endSession('home');
      else setView('home');
    });
    els.leaveBtn.addEventListener('click', () => endSession('home'));
    els.disconnectBtn.addEventListener('click', () => endSession('home'));

    els.verifyOkBtn.addEventListener('click', confirmVerification);
    els.verifyNoBtn.addEventListener('click', rejectVerification);

    // The dropzone is a native <label for="fileInput">, so tapping it opens the phone's file picker
    // without relying on a programmatic click on a display:none input.
    els.fileInput.addEventListener('change', () => {
      addOutgoingFiles(els.fileInput.files);
      els.fileInput.value = '';
    });

    els.tabSend.addEventListener('click', () => switchWorkspaceTab('send'));
    els.tabReceive.addEventListener('click', () => switchWorkspaceTab('receive'));
    for (const tab of [els.tabSend, els.tabReceive]) {
      tab.addEventListener('keydown', (event) => {
        if (!['ArrowLeft', 'ArrowRight'].includes(event.key)) return;
        event.preventDefault();
        switchWorkspaceTab(state.workspaceTab === 'send' ? 'receive' : 'send', { focus: true });
      });
    }

    for (const target of [els.dropzone, els.workspace]) {
      target.addEventListener('dragover', (event) => {
        if (!event.dataTransfer) return;
        event.preventDefault();
        els.dropzone.classList.add('dragover');
      });
      target.addEventListener('dragleave', (event) => {
        if (event.target === els.dropzone || !target.contains(event.relatedTarget)) els.dropzone.classList.remove('dragover');
      });
      target.addEventListener('drop', (event) => {
        if (!event.dataTransfer) return;
        event.preventDefault();
        els.dropzone.classList.remove('dragover');
        if (!state.verified) return;
        if (event.dataTransfer.files && event.dataTransfer.files.length) addOutgoingFiles(event.dataTransfer.files);
      });
    }

    els.saveAllBtn.addEventListener('click', saveAllReceived);

    els.scannerClose.addEventListener('click', closeScanner);
    $$('[data-close-scanner]').forEach((node) => node.addEventListener('click', closeScanner));
    els.scannerShowClose.addEventListener('click', closeScanner);
    els.scannerShowCopy.addEventListener('click', () => {
      if (!state.answerCode) return;
      copyCode(state.answerCode, 'کد کپی شد. روی دستگاه دیگر «اسکن کد تازه» و بعد «چسباندن از کلیپ‌بورد» را بزن.');
    });
    els.scannerMineBtn.addEventListener('click', () => {
      // The other device is a phone too: show our own code instead of waiting to scan one.
      closeScanner();
      startOffer().catch((err) => failSession(err));
    });
    els.manualSubmit.addEventListener('click', submitManualCode);
    els.manualPasteBtn.addEventListener('click', pasteManualCode);
    els.manualCodeInput.addEventListener('keydown', (event) => {
      if ((event.ctrlKey || event.metaKey) && event.key === 'Enter') {
        event.preventDefault();
        submitManualCode();
      }
    });

    els.helpBtn.addEventListener('click', openHelp);
    els.helpClose.addEventListener('click', closeHelp);
    els.helpDoneBtn.addEventListener('click', closeHelp);
    $$('[data-close-help]').forEach((node) => node.addEventListener('click', closeHelp));
    els.helpInstallBtn.addEventListener('click', installApp);
    els.installBtn.addEventListener('click', installApp);

    window.addEventListener('keydown', (event) => {
      if (event.key !== 'Escape') return;
      if (!els.scannerModal.hidden) closeScanner();
      else if (!els.helpModal.hidden) closeHelp();
    });

    window.addEventListener('beforeinstallprompt', (event) => {
      event.preventDefault();
      state.deferredInstallPrompt = event;
    });
    window.addEventListener('appinstalled', () => {
      state.deferredInstallPrompt = null;
      toast('پل روی دستگاه نصب شد.', 'ok');
      updateInstallButton();
    });

    // Closing the tab should not leave the other side waiting forever for a dead peer.
    window.addEventListener('pagehide', () => {
      try {
        if (state.pc) state.pc.close();
        stopScannerCamera();
      } catch { /* ignore */ }
    });

    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState !== 'visible' || els.scannerModal.hidden) return;
      // Never restart the camera while the modal is showing our own QR code; just keep the screen on.
      if (state.scanner.showingQr) {
        keepScreenAwake(true);
        return;
      }
      if (!state.scanner.stream && state.scanMode) startScannerCamera();
    });
  }

  async function init() {
    if (new URLSearchParams(location.search).has('selftest')) {
      await runSelfTest();
      return;
    }
    bindEvents();
    updateInstallButton();
    updateCounts();
    updateSpeedReadout();

    const previewKind = new URLSearchParams(location.search).get('ui');
    if (previewKind) {
      await runUiPreview(previewKind);
      return;
    }

    registerServiceWorker();
    cleanupOldIncomingAtStartup();

    if (navigator.storage && navigator.storage.persist) {
      navigator.storage.persist().catch(() => {});
    }

    const sharedHandled = await handleSharedIncoming();
    if (sharedHandled && state.phase !== 'idle') {
      try { history.replaceState(null, '', '/'); } catch { /* ignore */ }
    }

    // A QR scanned by the system camera (e.g. https://host/?c=PUL1:...) can be opened directly.
    const params = new URLSearchParams(location.search);
    const joinCode = params.get('c');
    if (joinCode && state.phase === 'idle') {
      handleJoinCodeFromUrl(joinCode);
    } else if (params.get('action') === 'host' && state.phase === 'idle') {
      startOffer().catch((err) => failSession(err));
    }
  }

  async function handleJoinCodeFromUrl(code) {
    closeScannerIfOpen();
    try {
      await joinWithOfferCode(code);
    } catch (err) {
      toast(explainError(err), 'error', 6500);
      endSession('home');
    }
    try { history.replaceState(null, '', '/'); } catch { /* ignore */ }
  }

  init();
})();
