import test from 'node:test';
import assert from 'node:assert/strict';
import { detectKey, extractChroma } from '../web/js/key-detect.js';

const SR = 22050;

function hz(midi) {
  return 440 * 2 ** ((midi - 69) / 12);
}

function chordTrack(tonic, mode, seconds = 10) {
  // Major: I–IV–V–I. Minor: i–iv–V–i, with the raised leading tone in V.
  const chordOffsets = [0, 5, 7, 0];
  const chordQualities = mode === 'major'
    ? [[0, 4, 7, 12], [0, 4, 7, 12], [0, 4, 7, 12], [0, 4, 7, 12]]
    : [[0, 3, 7, 12], [0, 3, 7, 12], [0, 4, 7, 12], [0, 3, 7, 12]];
  const out = new Float32Array(Math.round(seconds * SR));
  const segment = seconds / 8;
  for (let i = 0; i < out.length; i++) {
    const t = i / SR;
    const chordIndex = Math.floor(t / segment) % 4;
    const beatEnv = 0.72 + 0.28 * Math.exp(-((t % 0.42) * 9));
    let sample = 0;
    for (let voice = 0; voice < chordQualities[0].length; voice++) {
      const freq = hz(48 + tonic + chordOffsets[chordIndex] + chordQualities[chordIndex][voice]);
      const amp = voice === 3 ? 0.16 : 0.24;
      sample += amp * (Math.sin(2 * Math.PI * freq * t) + 0.22 * Math.sin(4 * Math.PI * freq * t));
    }
    out[i] = sample * beatEnv * 0.72;
  }
  return out;
}

test('chroma is normalized', () => {
  const { chroma, frames } = extractChroma(chordTrack(0, 'major'), SR);
  assert.ok(frames > 50);
  assert.ok(Math.abs(chroma.reduce((a, b) => a + b, 0) - 1) < 1e-8);
});

for (const [tonic, mode] of [[0, 'major'], [7, 'major'], [5, 'major'], [9, 'minor'], [4, 'minor'], [2, 'minor'], [10, 'minor']]) {
  test(`triadic progression is identified: ${tonic} ${mode}`, () => {
    const result = detectKey(chordTrack(tonic, mode), SR);
    assert.equal(result.tonic, tonic, `got ${result.root} ${result.mode}`);
    assert.equal(result.mode, mode, `got ${result.root} ${result.mode}`);
    assert.ok(result.fit > 0.7, `fit ${result.fit}`);
  });
}

test('silence produces no reliable key', () => {
  const result = detectKey(new Float32Array(SR * 2), SR);
  assert.equal(result.reliable, false);
});
