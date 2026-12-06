import assert from 'node:assert/strict';
import test from 'node:test';
import {inspectStems} from './stem-check.mjs';

const generate = hz => Float32Array.from({length:48000}, (_, i) => 0.1 * Math.sin(2*Math.PI*hz*i/48000 + 0.7));
const a = generate(600);
const b = generate(1500);
const verdict = (left, right) => inspectStems(left, right).map(result => result.pass);

test('separate concurrent speaker signals pass for all 50 frames', () => {
  assert.deepEqual(inspectStems(a,b), Array(2).fill({frames:50,passing:50,pass:true}));
});
test('a duplicated mix fails for both IDs', () => {
  const mix = a.map((value, i) => value + b[i]);
  assert.deepEqual(verdict(mix,mix),[false,false]);
});
test('swapped IDs fail', () => assert.deepEqual(verdict(b,a),[false,false]));
test('silence and a single missing frame fail on the affected bus', () => {
  const dropout = a.slice();
  dropout.fill(0, 960, 1920);
  assert.deepEqual(verdict(dropout,b),[false,true]);
  assert.deepEqual(verdict(a,new Float32Array(b.length)),[true,false]);
});
test('nonfinite data and unmatched time windows cannot pass', () => {
  const corrupt = a.slice();
  corrupt[400] = NaN;
  assert.deepEqual(verdict(corrupt,b),[false,true]);
  assert.throws(()=>inspectStems(a,b.subarray(960)),RangeError);
});
