// Windows .NET Framework compiler, no NuGet or package install required.
import { mkdtempSync, rmSync, rmdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawnSync } from 'node:child_process';

const mode = process.argv[2] ?? 'inspect';
if (process.platform !== 'win32' || process.argv.length > 3 ||
    !['inspect', 'owned-test', 'probe-discord'].includes(mode)) {
  console.error('Windows: node integrations/discord/render-session.mjs [inspect|owned-test|probe-discord]');
  process.exitCode = 2;
} else {
  const dir = mkdtempSync(join(tmpdir(), 'VoiceDock-render-'));
  const exe = join(dir, 'VoiceDock.RenderProbe.exe');
  try {
    const compiler = join(process.env.WINDIR, 'Microsoft.NET', 'Framework64', 'v4.0.30319', 'csc.exe');
    const interop = fileURLToPath(new URL('../../research/RenderSessions.cs', import.meta.url));
    const source = fileURLToPath(new URL('render-session.cs', import.meta.url));
    const run = (file, args) => {
      const result = spawnSync(file, args, { stdio:'inherit', windowsHide:true, shell:false });
      if (result.error) console.error('Render probe could not start its Windows executable.');
      return result.status ?? 1;
    };
    const compiled = run(compiler, ['/nologo', '/optimize+', '/platform:x64', '/target:exe', '/out:' + exe, interop, source]);
    process.exitCode = compiled || run(exe, [mode]);
  } finally {
    rmSync(exe, { force:true });
    rmdirSync(dir);
  }
}
