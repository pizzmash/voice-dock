import {once} from 'node:events';
import {connectDiscordPipe} from './rpc.mjs';

try {
  const socket = await connectDiscordPipe();
  const closed = once(socket, 'close');
  socket.destroy();
  await closed;
  console.log(JSON.stringify({transport:'Windows local Discord IPC',connected:true,applicationBytesSent:0,authenticated:false}));
} catch {
  console.log(JSON.stringify({transport:'Windows local Discord IPC',connected:false,authenticated:false}));
  process.exitCode=1;
}
