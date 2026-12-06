import net from 'node:net';
import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { once } from 'node:events';
import { createInterface } from 'node:readline';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { openRpc } from './rpc.mjs';
import { authorize, voiceDockId, defaultRedirect } from './auth.mjs';
import { watchCall } from './call.mjs';
import { publishMetadata } from './metadata.mjs';

const mode = process.argv[2];
if (!['--idle','--consented-call','--fixture'].includes(mode) || process.platform !== 'win32') {
  console.error('Windows: node integrations/discord/verify.mjs --idle | --consented-call | --fixture');
  process.exit(2);
}
const runId = randomUUID().replaceAll('-', '');
const host = spawn(fileURLToPath(new URL('../../dist/VoiceDock.Tests.exe', import.meta.url)),
  ['--observe', runId], {windowsHide:true, stdio:['pipe','pipe','inherit']});
const lines = createInterface({input:host.stdout});
const hostExit = once(host, 'close');
hostExit.catch(()=>{});
let socket, publisher, session, detach, summary, leftIdle = false;
lines.on('line', line => { if (line.startsWith('STUDIO ')) { summary = line; console.log(line); } });
try {
  const line = await Promise.race([once(lines,'line',{signal:AbortSignal.timeout(10000)}),
    hostExit.then(()=>{ throw new Error('先に build.cmd test を実行してください'); })]);
  if (line[0] !== 'READY') throw new Error('Studioの初期化に失敗しました');
  for (let attempt=0; attempt<50; attempt++) {
    socket = net.createConnection('\\\\.\\pipe\\VoiceDock-Observe-' + runId);
    try { await once(socket,'connect'); break; } catch { socket.destroy(); await delay(50); }
  }
  if (socket.destroyed) throw new Error('入力パイプに接続できません');
  socket.on('error', error=>console.error('Adapter pipe error:',error.code));
  socket.on('close', ()=>{ if (!host.stdin.writableEnded) console.error('Adapter pipe closed during observation'); });
  if (mode === '--fixture') {
    publisher = publishMetadata(socket);
    const row = {id:'1234567', name:'Fixture', avatar:'', speaking:false};
    publisher.update([row]); await delay(220);
    publisher.update([{...row,speaking:true}]); await delay(220);
    publisher.update([row]); await delay(220);
  } else {
    const clientId = process.env.VOICEDOCK_DISCORD_CLIENT_ID || voiceDockId;
    session = await openRpc(clientId);
    const {selfId} = await authorize(session, {clientId, scopes:['rpc','rpc.voice.read'],
      redirectUri:process.env.VOICEDOCK_DISCORD_REDIRECT_URI || defaultRedirect,
      getCode:args=>session.request('AUTHORIZE',{...args,prompt:'none'})});
    console.log('Authenticated Discord desktop RPC');
    if (mode === '--idle') {
      if (await session.request('GET_SELECTED_VOICE_CHANNEL')) throw new Error('通話中のため空名簿検証を中断しました');
      session.on('dispatch', message => {
        if (message.evt === 'VOICE_CHANNEL_SELECT' && message.data?.channel_id) { leftIdle=true; session.close(); }
      });
    }
    let firstUpdate=false;
    detach = await watchCall(session, rows=>{
      if (mode === '--idle' && (leftIdle || rows.length)) throw new Error('通話状態が変わりました');
      if (!firstUpdate) { firstUpdate=true; publisher=publishMetadata(socket); }
      publisher.update(rows);
    }, selfId);
    await Promise.race([delay(mode==='--idle'?1200:30000, undefined,{ref:false}),
      once(session,'disconnect').then(()=>{ throw new Error('検証中にDiscordから切断されました'); })]);
    if (!firstUpdate || leftIdle) throw new Error('有効な名簿を受け取れませんでした');
  }
  host.stdin.end('\n');
  if ((await hostExit)[0] !== 0 || !summary?.startsWith('STUDIO metadata')) throw new Error('Studio側で未受信です');
  if (mode === '--fixture' && !summary.endsWith('membersMax=1 speaking=True speakingStop=True'))
    throw new Error('テスト用の発話遷移が届きませんでした');
  console.log(mode + ' 完了');
} catch (e) {
  console.error(e.message, e.code ?? '', e.reason ?? '');
  process.exitCode=1;
} finally {
  await detach?.();
  session?.close();
  publisher?.close(); socket?.destroy();
  if (!host.stdin.destroyed && !host.stdin.writableEnded) host.stdin.end('\n');
  if (host.exitCode === null && host.pid && !host.killed) host.kill();
  lines.close();
}
