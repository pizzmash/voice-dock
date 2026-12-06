import test from 'node:test';
import assert from 'node:assert/strict';
import { VoiceMeters } from './meter.js';
import OpusScript from 'opusscript';

test('two speakers use independent Opus states and decoded RMS meters', () => {
  const meters = new VoiceMeters();
  const sources = [0.04, 0.4].map((amplitude, i) => {
    meters.join(i, { name: 'test' });
    meters.speaking(i, true);
    const pcm = Buffer.alloc(960 * 4);
    for (let n = 0; n < 960; n++) {
      const sample = Math.round(32767 * amplitude * Math.sin(2 * Math.PI * (i + 1) * 250 * n / 48000));
      pcm.writeInt16LE(sample, n * 4);
      pcm.writeInt16LE(sample, n * 4 + 2);
    }
    return { pcm, codec: new OpusScript(48000, 2, OpusScript.Application.AUDIO) };
  });
  try {
    for (let tick = 0; tick < 100; tick++) {
      sources.forEach(({ pcm, codec }, id) => meters.receive(id, codec.decode(codec.encode(pcm, 960))));
    }
    const difference = 20 * Math.log10(meters.members.get(1).rms / meters.members.get(0).rms);
    assert.ok(Math.abs(difference - 20) < 2, String(difference));
    assert.equal(meters.frames, 200);
    assert.equal(meters.peakConcurrent, 2);
    meters.speaking(1, false);
    assert.equal(meters.summary().speaking, 1);
    meters.members.delete(0);
    meters.receive(0, sources[0].pcm);
    assert.equal(meters.frames, 200);
    meters.join(0, {});
    assert.equal(meters.members.get(0).frames, 0);
    console.log('decoded level difference (dB)', difference.toFixed(2));
  } finally { sources.forEach(({ codec }) => codec.delete()); }
});

test('silence, signed minimum and invalid frames', () => {
  const meters = new VoiceMeters();
  meters.join('test', {});
  meters.receive('test', Buffer.alloc(3840));
  assert.equal(meters.members.get('test').rms, 0);
  meters.receive('test', Buffer.from([0,128,0,128]));
  assert.equal(meters.members.get('test').rms, 1);
  meters.receive('test', Buffer.alloc(1));
  assert.equal(meters.frames, 2);
});
