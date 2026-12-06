import { openRpc } from './rpc.mjs';
import { authorize, voiceDockId, defaultRedirect } from './auth.mjs';
import { probePeerMute } from './mute.mjs';
import { watchCall } from './call.mjs';
import { connectAdapter, publishMetadata } from './metadata.mjs';
import { setTimeout as delay } from 'node:timers/promises';

const flags = new Set(process.argv.slice(2));
const checking = flags.has('--check'), muting = flags.has('--consented-mute-test');
if (((checking && muting) || (muting && flags.has('--idle-only'))) || [...flags].some(flag => !['--check','--silent','--consented-mute-test','--idle-only'].includes(flag))) {
  console.error('node integrations/discord/connect.mjs [--check | --consented-mute-test] [--silent] [--idle-only]');
  process.exit(2);
}

const controller = new AbortController();
let session, socket, publisher, expiration, restoring = false, interrupted = false, stage = 'Discord IPC';
function quit() {
  interrupted=true;
  controller.abort();
  // An active mute test performs its explicit read-back and restore before closing.
  if (!restoring) session?.close();
}
process.on('SIGINT', quit);
process.on('SIGTERM', quit);

async function observe(selfId) {
  if (flags.has('--idle-only')) {
    session.on('dispatch', message => {
      if (message.evt==='VOICE_CHANNEL_SELECT' && message.data?.channel_id) session.close();
    });
    if (await session.request('GET_SELECTED_VOICE_CHANNEL')) throw new Error('通話中のため空名簿検証を中断しました');
  }
  if (!checking) {
    stage='VoiceDock 入力アダプター';
    socket=await connectAdapter();
    const lost = () => controller.abort();
    socket.on('error', lost);
    socket.once('close', lost);
    publisher=publishMetadata(socket);
  }
  stage='参加者・発話購読';
  controller.signal.throwIfAborted();
  let count=0;
  const detach=await watchCall(session, rows => {
    if (flags.has('--idle-only') && rows.length) throw new Error('通話状態が変わりました');
    count=rows.length;
    publisher?.update(rows);
  }, selfId);
  try {
    if (checking) {
      console.log('参加者スナップショット完了（自分を除く ' + count + ' 人）');
    } else {
      console.log('参加者と発話状態を転送中。PCMは未接続です。終了は Ctrl+C');
      if (!controller.signal.aborted)
        await new Promise(resolve => controller.signal.addEventListener('abort', resolve, {once:true}));
      if (!interrupted) throw new Error('接続が終了しました。DiscordとVoiceDockの起動状態を確認し再実行してください');
    }
  } finally { await detach(); }
}

try {
  const clientId=process.env.VOICEDOCK_DISCORD_CLIENT_ID || voiceDockId;
  session=await openRpc(clientId);
  console.log('Discord デスクトップ IPC READY');
  session.once('disconnect', () => controller.abort());
  controller.signal.throwIfAborted();
  stage='OAuth / AUTHENTICATE';
  const scopes=['rpc','rpc.voice.read'];
  if (muting) scopes.push('rpc.voice.write');
  const {selfId,expires}=await authorize(session, {
    clientId, redirectUri:process.env.VOICEDOCK_DISCORD_REDIRECT_URI || defaultRedirect,
    scopes, getCode:flags.has('--silent') ? args=>session.request('AUTHORIZE',{...args,prompt:'none'}) : undefined
  });
  console.log('VoiceDock 用 RPC 認証を確認しました');
  expiration=setInterval(() => {
    if (Date.now()>=expires) { controller.abort(); if (!restoring) session.close(); }
  },1000);
  controller.signal.throwIfAborted();
  if (muting) {
    stage='個別ミュート・復元';
    restoring=true;
    try { await probePeerMute(session,selfId,()=>delay(1000,undefined,{signal:controller.signal})); }
    finally { restoring=false; }
    console.log('相手1名の個別ミュートと復元をDiscordから読戻し確認しました');
  } else {
    await observe(selfId);
  }
} catch (error) {
  const code=Number.isInteger(error.code)?' / RPC '+error.code:'';
  const reason=error.reason && /^[a-z-]{1,40}$/.test(error.reason)?' / '+error.reason:'';
  console.error(stage + ': ' + error.message + code + reason);
  process.exitCode=1;
} finally {
  clearInterval(expiration);
  publisher?.close();
  socket?.destroy();
  session?.close();
  process.off('SIGINT',quit);
  process.off('SIGTERM',quit);
}
