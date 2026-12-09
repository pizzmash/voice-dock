import { Client, Events, GatewayIntentBits, ChannelType } from 'discord.js';
import { joinVoiceChannel, entersState, VoiceConnectionStatus } from '@discordjs/voice';
import OpusScript from 'opusscript';
import { VoiceMeters } from './meter.js';

async function run() {
  const token = process.env.VOICEDOCK_BOT_TOKEN;
  const channelId = process.env.VOICEDOCK_CHANNEL_ID;
  if (!token || !/^\d{17,20}$/.test(channelId ?? '')) {
    console.error('検証用 Bot の環境変数と音声チャンネル ID が必要です。research/bot-probe/README.md を参照してください。');
    process.exitCode = 2;
    return;
  }
  const client = new Client({ intents: [GatewayIntentBits.Guilds, GatewayIntentBits.GuildVoiceStates] });
  const meters = new VoiceMeters();
  const captures = new Map();
  let connection;
  let timer;
  let closed = false;
  function stop(failed = false) {
    if (failed) process.exitCode = 1;
    if (closed) return;
    closed = true;
    clearInterval(timer);
    for (const stream of captures.values()) stream.destroy();
    if (connection && connection.state.status !== VoiceConnectionStatus.Destroyed) connection.destroy();
    client.destroy();
  }
  process.once('SIGINT', () => stop());
  process.once('SIGTERM', () => stop());
  const fail = () => { console.error('Discord 接続または音声デコードが終了しました。'); stop(true); };
  client.on(Events.Error, fail);
  try {
    const ready = new Promise(resolve => client.once(Events.ClientReady, resolve));
    await client.login(token);
    await ready;
    const channel = await client.channels.fetch(channelId);
    if (channel?.type !== ChannelType.GuildVoice) throw new Error('channel');
    function join(member) {
      if (member && member.id !== client.user.id) {
        meters.join(member.id, { name: member.displayName, avatar: member.displayAvatarURL() });
      }
    }
    for (const member of channel.members.values()) join(member);
    client.on(Events.VoiceStateUpdate, (before, after) => {
      if (before.channelId === channelId && after.channelId !== channelId) {
        meters.members.delete(after.id);
        captures.get(after.id)?.destroy();
        if (after.id === client.user.id) stop();
      }
      if (after.channelId === channelId) join(after.member);
    });
    connection = joinVoiceChannel({ channelId, guildId: channel.guildId,
      adapterCreator: channel.guild.voiceAdapterCreator, selfMute: true, selfDeaf: false });
    connection.on('error', fail);
    connection.on(VoiceConnectionStatus.Disconnected, fail);
    const receiver = connection.receiver;
    receiver.speaking.on('end', id => meters.speaking(id, false));
    receiver.speaking.on('start', id => {
      if (!meters.members.has(id) || closed) return;
      meters.speaking(id, true);
      if (captures.has(id)) return;
      const stream = receiver.subscribe(id);
      captures.set(id, stream);
      const decoder = new OpusScript(48000, 2, OpusScript.Application.AUDIO);
      stream.on('data', packet => {
        try { meters.receive(id, decoder.decode(packet)); }
        catch { fail(); }
      });
      stream.on('error', fail);
      stream.once('close', () => {
        decoder.delete();
        if (captures.get(id) === stream) captures.delete(id);
      });
    });
    await entersState(connection, VoiceConnectionStatus.Ready, 20000);
    timer = setInterval(() => console.log(JSON.stringify(meters.summary())), 1000);
  } catch { fail(); }
}
await run();
