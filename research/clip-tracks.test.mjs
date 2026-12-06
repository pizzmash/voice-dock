import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, rmdirSync, unlinkSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';

const command = fileURLToPath(new URL('./clip-tracks.mjs', import.meta.url));
const tone = hz => `sine=frequency=${hz}:sample_rate=48000:duration=3`;
function run(bin, args) {
  const result = spawnSync(bin, args, { encoding: 'utf8' });
  assert.equal(result.status, 0, result.stderr || String(result.error));
  return result.stdout;
}

test('check individual, duplicated mixed, and non-overlapping streams in saved files', t => {
  const dir = mkdtempSync(join(tmpdir(), 'voicedock-test-clip-'));
  const files = [];
  t.after(() => {
    for (const path of files) unlinkSync(path);
    rmdirSync(dir);
  });
  function fixture(name, otherArgs) {
    const path = join(dir, name + '.mp4');
    run('ffmpeg', ['-nostdin', '-v', 'error', '-f', 'lavfi', '-i', tone(600),
      ...otherArgs, '-c:a', 'aac', path]);
    files.push(path);
    return path;
  }
  const inspect = (path, ...args) => JSON.parse(run(process.execPath, [command, path, ...args]));
  const inputB = ['-f', 'lavfi', '-i', tone(1500)];
  const mapBoth = ['-map', '0:a', '-map', '1:a'];
  const isolated = fixture('isolated', [...inputB, ...mapBoth]);
  const metadata = inspect(isolated);
  assert.equal(metadata.audioStreamCount, 2);
  assert.equal(metadata.separateTones, null);
  const verified = inspect(isolated, '--consented-tones-at', '1');
  assert.equal(verified.separateTones, true);
  assert.equal(verified.discordUserIdMapping, 'unverified');
  assert.equal(inspect(isolated, '--consented-tones-at', '4').separateTones, false);
  const repeated = fixture('duplicated-mix', [...inputB, '-filter_complex',
    '[0:a][1:a]amix=inputs=2,asplit=2[left][right]', '-map', '[left]', '-map', '[right]']);
  assert.equal(inspect(repeated, '--consented-tones-at', '1').separateTones, false);
  // Track two starts after the inspected interval on the common clip timeline.
  const delayed = fixture('delayed', ['-itsoffset', '2', ...inputB, ...mapBoth]);
  assert.equal(inspect(delayed, '--consented-tones-at', '0.5').separateTones, false);
});
