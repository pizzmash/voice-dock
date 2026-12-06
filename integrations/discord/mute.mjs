import { setTimeout as delay } from 'node:timers/promises';

// The caller owns the connection and closes it after the bounded test or on failure.
export async function probePeerMute(session, selfId, pause = () => delay(1000)) {
  const get = () => session.request('GET_SELECTED_VOICE_CHANNEL');
  const channel = await get();
  const peers = channel?.voice_states?.filter(s => s.user?.id && s.user.id !== selfId);
  if (!channel?.id || peers?.length !== 1 || peers[0].mute !== false)
    throw new Error('同意済みの相手1名が参加し、個別ミュートを解除した通話で実行してください');
  const id = peers[0].user.id;
  const set = mute => session.request('SET_USER_VOICE_SETTINGS', { user_id:id, mute });
  async function currentMute() {
    const current = await get();
    if (current?.id !== channel.id) return undefined;
    return current.voice_states?.find(s => s.user?.id === id)?.mute;
  }
  let acknowledged=false;
  try {
    await set(true);
    acknowledged=true;
    if (await currentMute() !== true) throw new Error('個別ミュートを読戻し確認できません');
    await pause();
  } finally {
    try {
      // A lost reply may follow a successful mutation. If the server rejected the
      // write and the original state is intact, avoid another settings write.
      if (acknowledged || await currentMute() !== false) {
        await set(false);
        if (await currentMute() !== false) throw new Error('Restore readback failed');
      }
    } catch { throw new Error('復元を読戻し確認できません。通話で相手の個別ミュート状態を確認してください'); }
  }
}
