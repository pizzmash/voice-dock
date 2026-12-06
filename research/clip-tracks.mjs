import { spawnSync } from 'node:child_process';
import { statSync } from 'node:fs';
import { resolve } from 'node:path';
import { inspectStems } from './stem-check.mjs';

const rate = 48000;
const usage = 'node research/clip-tracks.mjs <saved-test-clip.mp4> [--consented-tones-at <seconds>]';
// Restrict reads to self-contained local MP4/MOV. Disable external track references.
const inputFlags = ['-v', 'error', '-protocol_whitelist', 'file', '-f', 'mov', '-enable_drefs', '0'];

function run(tool, args) {
  const result = spawnSync(tool, args, { timeout: 20000, maxBuffer: 1024 * 1024, windowsHide: true });
  if (result.error?.code === 'ENOENT') throw new Error(`Install ${tool} or add it to PATH.`);
  if (result.status !== 0 || result.error) throw new Error(`${tool} could not process the selected test clip.`);
  return result.stdout;
}

function measure(path, index, seconds) {
  // Use the same clip timeline for every stream; an incomplete window cannot pass.
  const filter = [
    `atrim=start=${seconds}:end=${seconds + 1}`,
    `asetpts=PTS-${seconds}/TB`,
    'aresample=48000:async=1:first_pts=0',
    'atrim=end_sample=48000',
  ].join(',');
  const data = run('ffmpeg', ['-nostdin', ...inputFlags, '-copyts', '-start_at_zero', '-i', path,
    '-map', `0:${index}`, '-af', filter, '-ac', '1', '-ar', String(rate), '-f', 'f32le', 'pipe:1']);
  if (data.length !== rate * 4) return { completeWindow: false };
  const samples = Float32Array.from({ length: rate }, (_, i) => data.readFloatLE(i * 4));
  const [a, b] = inspectStems(samples, samples);
  return { completeWindow: true, frames600Hz: a.passing, frames1500Hz: b.passing };
}

function inspect(args) {
  if (![1, 3].includes(args.length) || (args.length === 3 && args[1] !== '--consented-tones-at')) {
    throw new Error(usage);
  }
  const path = resolve(args[0]);
  if (!statSync(path, { throwIfNoEntry: false })?.isFile()) throw new Error('Select one existing, local test clip file.');
  const seconds = args.length === 3 ? Number(args[2]) : undefined;
  if (seconds !== undefined && (!/^\d+(?:\.\d{1,3})?$/.test(args[2]) || !Number.isSafeInteger(Math.round(seconds * rate)))) {
    throw new Error('Specify a nonnegative time in seconds with at most three decimal places.');
  }
  const metadata = run('ffprobe', [...inputFlags, '-select_streams', 'a', '-show_entries',
    'stream=index,codec_name,channels', '-of', 'json', '-i', path]);
  const streams = JSON.parse(metadata).streams.map(({ index, codec_name, channels }) => ({ index, codec: codec_name, channels }));
  if (seconds !== undefined) {
    if (streams.length > 32) throw new Error('Signal measurement is limited to 32 audio streams per test clip.');
    for (const stream of streams) Object.assign(stream, measure(path, stream.index, seconds));
  }
  const separateTones = seconds === undefined ? null : streams.some(a => a.frames600Hz === 50 &&
    streams.some(b => b.index !== a.index && b.frames1500Hz === 50));
  return { audioStreamCount: streams.length, streams, separateTones, discordUserIdMapping: 'unverified' };
}

try {
  console.log(JSON.stringify(inspect(process.argv.slice(2)), null, 2));
} catch (error) {
  console.error(error.message);
  process.exitCode = 1;
}
