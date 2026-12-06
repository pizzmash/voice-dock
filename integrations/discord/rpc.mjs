import net from 'node:net';
import {randomUUID} from 'node:crypto';
import {EventEmitter} from 'node:events';

const HANDSHAKE = 0, FRAME = 1, CLOSE = 2, PING = 3, PONG = 4;
const MAX_PAYLOAD = 1024 * 1024;
const utf8 = new TextDecoder('utf-8', {fatal: true});

function failure(label, code) {
  const error = new Error(label);
  if (Number.isInteger(code)) error.code = code;
  return error;
}

function rejection(data) {
  const e = failure('Discord RPC command rejected', data?.code);
  // OAuth diagnostics are untrusted. Export only fixed labels, never raw messages, tokens or IDs.
  const text = JSON.stringify(data ?? {}).toLowerCase();
  const categories = [
    ['redirect-forbidden-in-rpc', /redirect.{0,24}cannot be used in (the )?rpc/],
    ['redirect-missing-in-request', /missing.{0,5}redirect[_ .-]?uri.{0,5}in request/],
    ['redirect-none-registered', /no redirect (uri|url)s? (are )?(registered|configured)|at least one redirect/],
    ['redirect-invalid-or-mismatch', /invalid.{0,20}redirect[_ .-]?(uri|url)|redirect.{0,30}(mismatch|does not match|invalid)/],
    ['redirect-config', /redirect[_ .-]?(uri|url)|redirect.{0,24}(invalid|mismatch)/],
    ['approval-or-testers', /allowlist|whitelist|approv|tester|rpc proxy/],
    ['unsupported-scope', /invalid.scope|scope.{0,32}(invalid|unsupported|restricted|not allowed)/],
    ['client-config', /invalid.client|unknown application|client.{0,24}(unknown|invalid)/],
    ['consent-needed', /consent.required|interaction.required|login.required/],
    ['access-denied', /access.denied|permission|authorization denied/],
    ['bad-request', /invalid.request|invalid.form/],
    ['server-error', /server.error|temporarily.unavailable|internal.server/],
  ];
  e.reason = categories.find(([, match])=>match.test(text))?.[0] ?? 'unspecified';
  return e;
}

function wire(op, payload) {
  if (payload.length > MAX_PAYLOAD) throw failure('Discord RPC payload too large');
  const packet = Buffer.allocUnsafe(8 + payload.length);
  packet.writeUInt32LE(op, 0);
  packet.writeUInt32LE(payload.length, 4);
  payload.copy(packet, 8);
  return packet;
}

function dial(path, ms) {
  return new Promise((resolve, reject) => {
    const socket = net.createConnection(path);
    const timer = setTimeout(() => socket.destroy(failure('Discord IPC connect timeout')), ms);
    socket.once('error', () => {
      clearTimeout(timer);
      reject(failure('Discord IPC unavailable'));
    });
    socket.once('connect', () => {
      clearTimeout(timer);
      resolve(socket);
    });
  });
}

// Only documented local Windows pipe names. No search of account/profile data.
export async function connectDiscordPipe() {
  if (process.platform !== 'win32') throw failure('Discord desktop IPC requires Windows');
  for (let index = 0; index < 10; index++) {
    try { return await dial('\\\\.\\pipe\\discord-ipc-' + index, 400); }
    catch { /* Try the next documented local instance. */ }
  }
  throw failure('No Discord desktop IPC endpoint accepted a connection');
}

function validId(id) {
  return typeof id === 'string' && /^[1-9][0-9]{16,19}$/.test(id) && BigInt(id) <= 18446744073709551615n;
}

// socket is a connected duplex transport. Tests provide a controlled local peer.
export class RpcSession extends EventEmitter {
  #socket;
  #header = Buffer.alloc(8);
  #headerUsed = 0;
  #payload = null;
  #payloadUsed = 0;
  #op;
  #pending = new Map();
  #closed = false;
  #ready = false;
  #handshake;
  #requestDeadline;
  constructor(socket, options = {}) {
    super();
    this.#socket = socket;
    this.#requestDeadline = options.requestTimeoutMs ?? 10000;
    socket.on('data', chunk => {
      try { this.#consume(chunk); }
      catch { this.#end(failure('Invalid Discord RPC frame')); }
    });
    socket.on('error', () => this.#end(failure('Discord RPC transport error')));
    socket.on('end', () => this.#end(failure('Discord RPC disconnected')));
    socket.on('close', () => this.#end(failure('Discord RPC disconnected')));
  }

  #consume(chunk) {
    let offset = 0;
    while (offset < chunk.length && !this.#closed) {
      if (this.#payload === null) {
        const n = chunk.copy(this.#header, this.#headerUsed, offset, offset + 8 - this.#headerUsed);
        this.#headerUsed += n;
        offset += n;
        if (this.#headerUsed < 8) return;
        this.#op = this.#header.readUInt32LE(0);
        const length = this.#header.readUInt32LE(4);
        if (length > MAX_PAYLOAD || this.#op < FRAME || this.#op > PONG) throw failure('Invalid header');
        this.#payload = Buffer.allocUnsafe(length);
        this.#payloadUsed = 0;
      }
      const n = chunk.copy(this.#payload, this.#payloadUsed, offset, offset + this.#payload.length - this.#payloadUsed);
      this.#payloadUsed += n;
      offset += n;
      if (this.#payloadUsed === this.#payload.length) {
        const payload = this.#payload;
        this.#payload = null;
        this.#headerUsed = 0;
        this.#receive(this.#op, payload);
      }
    }
  }

  #write(op, payload) {
    if (this.#closed || this.#socket.writableLength > MAX_PAYLOAD * 2) throw failure('Discord RPC unavailable');
    this.#socket.write(wire(op,payload));
  }

  #receive(op, bytes) {
    if (op === PING) { this.#write(PONG, bytes); return; }
    if (op === PONG) return;
    const body = JSON.parse(utf8.decode(bytes));
    if (!body || typeof body !== 'object' || Array.isArray(body)) throw failure('Invalid message');
    if (op === CLOSE) { this.#end(failure('Discord closed the RPC session', body.code)); return; }
    if (!this.#ready) {
      if (!this.#handshake || body.cmd !== 'DISPATCH' || body.evt !== 'READY' || body.data?.v !== 1)
        throw failure('Unexpected Discord handshake response');
      this.#ready = true;
      this.#handshake.resolve();
      this.#handshake = undefined;
      return;
    }
    if (body.cmd === 'DISPATCH') {
      if (typeof body.evt === 'string') this.emit('dispatch', body);
      return;
    }
    const pending = this.#pending.get(body.nonce);
    if (!pending) return; // Stale or unsolicited replies cannot complete another command.
    if (body.cmd !== pending.cmd) throw failure('Discord RPC command mismatch');
    this.#pending.delete(body.nonce);
    clearTimeout(pending.timer);
    if (body.evt === 'ERROR') pending.reject(rejection(body.data));
    else pending.resolve(body.data);
  }

  async handshake(clientId, ms = 3500) {
    if (!validId(clientId) || this.#handshake || this.#ready || this.#closed) throw failure('Invalid Discord handshake');
    const response = new Promise((resolve,reject) => { this.#handshake = {resolve,reject}; });
    const timer = setTimeout(() => this.#end(failure('Discord RPC handshake timed out')), ms);
    try {
      try { this.#write(HANDSHAKE,Buffer.from(JSON.stringify({v:1,client_id:clientId}))); }
      catch { this.#end(failure('Discord RPC handshake write failed')); }
      await response;
    } finally { clearTimeout(timer); }
  }

  request(cmd, args = {}, evt) {
    if (!this.#ready || this.#closed || this.#pending.size >= 64) return Promise.reject(failure('Discord RPC not ready'));
    return new Promise((resolve,reject) => {
      const nonce = randomUUID();
      const timeout = cmd === 'AUTHORIZE' ? 120000 : this.#requestDeadline;
      const timer = setTimeout(() => {
        // A timed-out command may already have changed local settings; drop the
        // owning RPC session rather than silently retrying a write.
        this.#end(failure('Discord RPC command timed out'));
      }, timeout);
      this.#pending.set(nonce,{cmd,resolve,reject,timer});
      try { this.#write(FRAME,Buffer.from(JSON.stringify({cmd,args,evt,nonce}))); }
      catch { this.#end(failure('Discord RPC write failed')); }
    });
  }

  #end(error) {
    if (this.#closed) return;
    this.#closed = true;
    this.#handshake?.reject(error);
    this.#handshake = undefined;
    for (const pending of this.#pending.values()) {
      clearTimeout(pending.timer);
      pending.reject(error);
    }
    this.#pending.clear();
    this.#socket.destroy();
    this.emit('disconnect',error);
  }
  close() { this.#end(failure('Discord RPC session closed')); }
}

export async function openRpc(clientId) {
  if (!validId(clientId)) throw failure('A registered Discord application ID is required');
  const session = new RpcSession(await connectDiscordPipe());
  try { await session.handshake(clientId); return session; }
  catch (error) { session.close(); throw error; }
}
