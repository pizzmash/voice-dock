// Diagnostic for a controlled two-tone call, after conversion to aligned 48 kHz mono f32.
const rate = 48000;
const frame = 960;
const tones = [600, 1500];
const projections = tones.map(hz => Array.from({length:frame}, (_, i) => {
  const phase = 2 * Math.PI * hz * i / rate;
  return [Math.cos(phase), Math.sin(phase)];
}));

function amplitude(samples, offset, basis) {
  let x = 0, y = 0;
  for (let i = 0; i < frame; i++) {
    x += samples[offset + i] * basis[i][0];
    y += samples[offset + i] * basis[i][1];
  }
  return 2 * Math.hypot(x, y) / frame;
}

// Inputs are already routed by the adapter using the two known participant IDs.
// Test a steady simultaneous interval only. Never log user IDs or sample data.
export function inspectStems(stemA, stemB) {
  if (!(stemA instanceof Float32Array) || !(stemB instanceof Float32Array) ||
      stemA.length !== stemB.length || stemA.length < rate || stemA.length % frame) {
    throw new RangeError('Expected equal aligned frames covering at least one second');
  }
  return [stemA, stemB].map((samples, expected) => {
    let passing = 0;
    const frames = samples.length / frame;
    for (let offset = 0; offset < samples.length; offset += frame) {
      const wanted = amplitude(samples, offset, projections[expected]);
      const leakage = amplitude(samples, offset, projections[1 - expected]);
      if (Number.isFinite(wanted) && Number.isFinite(leakage) &&
          wanted >= 0.01 && leakage <= wanted * 0.1) passing++;
    }
    return {frames, passing, pass: passing === frames};
  });
}
