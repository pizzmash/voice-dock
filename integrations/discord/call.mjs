// Shapes follow https://docs.discord.com/developers/topics/rpc (not Gateway events).
const select = 'VOICE_CHANNEL_SELECT';
const events = ['VOICE_STATE_CREATE', 'VOICE_STATE_UPDATE', 'VOICE_STATE_DELETE',
  'SPEAKING_START', 'SPEAKING_STOP'];

const isId = value => typeof value === 'string' && /^[1-9][0-9]{0,19}$/.test(value) &&
  BigInt(value) <= 0xffffffffffffffffn;

function member(entry, speaking) {
  const u = entry.user;
  const cdn = 'https://cdn.discordapp.com';
  const custom = typeof u.avatar === 'string' && /^(a_)?[a-f0-9]{32}$/i.test(u.avatar);
  const index = /^\d{4}$/.test(u.discriminator ?? '') && Number(u.discriminator) !== 0
    ? Number(u.discriminator) % 5 : Number((BigInt(u.id) >> 22n) % 6n);
  return { id: u.id, name: entry.nick || u.global_name || u.username || u.id,
    avatar: custom ? cdn + '/avatars/' + u.id + '/' + u.avatar + '.png?size=64' :
      cdn + '/embed/avatars/' + index + '.png', speaking };
}

// Owns event subscriptions on one already AUTHENTICATEd session. stop() detaches them.
// A channel change invalidates the old roster immediately, even during a pending request.
export async function watchCall(session, onRoster, selfId) {
  if (!isId(selfId)) throw new Error('Authenticated local user ID required');
  const members = new Map();
  const subscriptions = [];
  let epoch = 0, closed = false, globalSubscribed = false;
  let active = null, buffered = null, selectionKnown = false, selected = null;
  let work = Promise.resolve();

  function publish() { onRoster(Array.from(members.values(), row => ({ ...row }))); }
  function clear() {
    active = null;
    buffered = null;
    members.clear();
    publish();
  }
  function apply({evt, data}) {
    const id = data?.user?.id ?? data?.user_id;
    if (!isId(id) || id === selfId) return false;
    if (evt === 'VOICE_STATE_DELETE') return members.delete(id);
    if (evt === 'SPEAKING_START' || evt === 'SPEAKING_STOP') {
      const row = members.get(id);
      if (!row || row.speaking === (evt === 'SPEAKING_START')) return false;
      row.speaking = evt === 'SPEAKING_START';
    } else if (data.user) {
      members.set(id, member(data, members.get(id)?.speaking ?? false));
    } else return false;
    return true;
  }
  function disconnect() {
    if (closed) return;
    closed = true;
    epoch++;
    session.off('dispatch', dispatch);
    session.off('disconnect', disconnect);
    // The consumer may have already lost its downstream pipe.
    try { clear(); } catch { /* no further updates after disconnect */ }
  }
  async function unsubscribeChannel() {
    // Unlabelled speaking dispatches can only belong to one channel. Wait for
    // all old subscription acknowledgements before accepting events on the new one.
    while (subscriptions.length) {
      const {args, evt} = subscriptions.pop();
      await session.request('UNSUBSCRIBE', args, evt);
    }
  }
  async function synchronize(generation) {
    if (generation !== epoch || closed) return;
    await unsubscribeChannel();
    if (generation !== epoch || closed) return;
    if (selectionKnown && selected === null) return;
    let channelId = selected;
    if (!selectionKnown) {
      const initial = await session.request('GET_SELECTED_VOICE_CHANNEL');
      if (generation !== epoch || closed) return;
      channelId = initial?.id;
      if (!channelId) return;
    }
    if (!isId(channelId)) throw new Error('Unexpected RPC channel ID');
    active = channelId;
    buffered = [];
    const args = {channel_id:channelId};
    for (const evt of events) {
      await session.request('SUBSCRIBE', args, evt);
      subscriptions.push({args,evt});
      if (generation !== epoch || closed) return;
    }
    // Membership observed before issuing the snapshot may already be obsolete.
    // Preserve only speaking information, which voice_states does not contain.
    const recentSpeech = new Map();
    for (const event of buffered) {
      if (event.evt.startsWith('SPEAKING_')) recentSpeech.set(event.data?.user_id,event);
      if (event.evt === 'VOICE_STATE_DELETE') recentSpeech.delete(event.data?.user?.id ?? event.data?.user_id);
    }
    buffered = [];
    const snapshot = await session.request('GET_SELECTED_VOICE_CHANNEL');
    if (generation !== epoch || closed) return;
    if (snapshot?.id !== channelId) {
      switchTo(snapshot?.id ?? null);
      return;
    }
    if (!Array.isArray(snapshot.voice_states)) throw new Error('RPC voice roster unavailable');
    for (const data of snapshot.voice_states) apply({evt:'VOICE_STATE_CREATE', data});
    for (const event of recentSpeech.values()) apply(event);
    for (const event of buffered) apply(event);
    buffered = null;
    publish();
  }
  function switchTo(channelId) {
    selectionKnown = true;
    selected = channelId;
    clear();
    const generation = ++epoch;
    work = work.then(() => synchronize(generation));
    // Invalid remote state or a rejected permission invalidates this session.
    work.catch(() => { if (!closed) { disconnect(); session.close(); } });
  }
  function dispatch(message) {
    try { receive(message); }
    catch { disconnect(); session.close(); }
  }
  function receive(message) {
    if (closed || message?.cmd !== 'DISPATCH') return;
    if (message.evt === select) {
      switchTo(message.data?.channel_id ?? null);
      return;
    }
    if (!active || !events.includes(message.evt)) return;
    const label = message.data?.channel_id ?? message.data?.voice_state?.channel_id;
    if (label != null && label !== active) return;
    if (buffered) {
      if (buffered.length >= 4096) { disconnect(); session.close(); return; }
      buffered.push(message);
    } else if (apply(message)) publish();
  }
  session.on('dispatch', dispatch);
  session.on('disconnect', disconnect);
  try {
    // Reserve the work queue for setup before the first dispatch can arrive.
    work = Promise.resolve().then(async () => {
      await session.request('SUBSCRIBE', {}, select);
      globalSubscribed = true;
      if (!selectionKnown) await synchronize(0);
    });
    let current;
    do { current = work; await current; } while (current !== work);
    if (closed) throw new Error('RPC session closed');
    if (!active) publish();
  } catch (error) {
    disconnect();
    session.close();
    throw error;
  }
  return async function stop() {
    if (closed) return;
    disconnect();
    try {
      await work;
      await unsubscribeChannel();
      if (globalSubscribed) await session.request('UNSUBSCRIBE', {}, select);
    } catch { session.close(); }
  };
}
