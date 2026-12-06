import net from 'node:net';
import { execFileSync } from 'node:child_process';
import { once } from 'node:events';

function field(text, max) {
  const data = Buffer.from(text, 'utf8');
  if (data.length > max) throw new Error('名簿の文字列が入力上限を超えました');
  const size = Buffer.alloc(2);
  size.writeUInt16LE(data.length);
  return [size, data];
}

export function metadataPacket(rows) {
  if (!Array.isArray(rows) || rows.length > 64) throw new Error('名簿がアダプターの上限を超えました');
  const header = Buffer.alloc(6);
  header.write('VDM1');
  header.writeUInt16LE(rows.length, 4);
  const parts = [header], ids = new Set();
  for (const { id, name, avatar, speaking } of rows) {
    if (!/^[1-9]\d{0,19}$/.test(id) || BigInt(id) > 0xffffffffffffffffn || ids.has(id))
      throw new Error('名簿のIDを検証できません');
    ids.add(id);
    parts.push(...field(id, 24), ...field(name, 256), ...field(avatar, 1024), Buffer.from([speaking ? 1 : 0]));
  }
  return Buffer.concat(parts);
}

// A short heartbeat renews the adapter's 500 ms roster lease even during silence.
// Back pressure retains only the newest snapshot. No audio bytes are synthesized.
export function publishMetadata(socket) {
  let latest;
  function send() {
    if (latest && !socket.destroyed && socket.writable && !socket.writableNeedDrain) socket.write(latest);
  }
  const timer = setInterval(send, 150);
  socket.once('close', () => clearInterval(timer));
  return {
    update(rows) { latest = metadataPacket(rows); send(); },
    close() { clearInterval(timer); socket.destroy(); }
  };
}

export async function connectAdapter() {
  if (process.platform !== 'win32') throw new Error('Windows版Node.jsで実行してください');
  const session = execFileSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command',
    '[System.Diagnostics.Process]::GetCurrentProcess().SessionId'], { encoding: 'utf8', windowsHide: true,
    timeout: 5000, env: { SystemRoot: process.env.SystemRoot, PATH: process.env.PATH } }).trim();
  if (!/^\d+$/.test(session)) throw new Error('Windowsセッションを識別できません');
  const socket = net.createConnection('\\\\.\\pipe\\VoiceDock.Pcm.v1.' + session);
  try { await once(socket, 'connect', {signal: AbortSignal.timeout(5000)}); }
  catch { socket.destroy(); throw new Error('VoiceDockを --pcm-bridge で起動してください'); }
  return socket;
}
