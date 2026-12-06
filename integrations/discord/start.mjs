import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { once } from 'node:events';

if (process.platform !== 'win32' || process.argv.length !== 2) {
  console.error('Windows: node integrations/discord/start.mjs');
  process.exit(2);
}
const desktop = spawn(fileURLToPath(new URL('../../dist/VoiceDock.exe',import.meta.url)),
  ['--pcm-bridge'], {stdio:'ignore',detached:true});
try {
  await once(desktop,'spawn');
  desktop.unref();
  await import('./connect.mjs');
} catch {
  console.error('今回の dist/VoiceDock.exe を起動できません。先に build.cmd を実行してください');
  process.exitCode=1;
}
