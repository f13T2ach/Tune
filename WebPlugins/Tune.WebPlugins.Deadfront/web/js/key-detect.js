/*
 * DEADFRONT tonal centre estimator.
 * Pure ES module with no DOM or network dependencies, so the same code runs in
 * the WebView2 analysis worker and in the Node regression tests.
 *
 * Method: 8192-point Hann-windowed FFT -> semitone-binned power chroma ->
 * Pearson correlation against the 24 rotated Krumhansl-Kessler profiles.
 * This is an independent estimate, not a ground-truth transcription.
 */

export const PITCH_CLASSES = Object.freeze(['C', 'C♯', 'D', 'E♭', 'E', 'F', 'F♯', 'G', 'G♯', 'A', 'B♭', 'B']);
export const PITCH_CLASSES_ZH = Object.freeze(['C', '升C', 'D', '降E', 'E', 'F', '升F', 'G', '升G', 'A', '降B', 'B']);

// Krumhansl & Kessler (1982), pitch-class profiles starting on the tonic.
export const KK_MAJOR = Object.freeze([6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88]);
export const KK_MINOR = Object.freeze([6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17]);

// Camelot wheel numbers indexed by pitch class (C=0 ... B=11).
const CAMELOT_MAJOR = Object.freeze([8, 3, 10, 5, 12, 7, 2, 9, 4, 11, 6, 1]);
const CAMELOT_MINOR = Object.freeze([5, 12, 7, 2, 9, 4, 11, 6, 1, 8, 3, 10]);

const FFT_SIZE = 8192;
const HOP_SIZE = 2048;
const MIN_FREQ = 55.0;
const MAX_FREQ = 2093.01;

let cachedPlan = null;

function buildPlan(n) {
  const stages = Math.log2(n);
  const reverse = new Uint32Array(n);
  for (let i = 0; i < n; i++) {
    let x = i;
    let r = 0;
    for (let bit = 0; bit < stages; bit++) {
      r = (r << 1) | (x & 1);
      x >>>= 1;
    }
    reverse[i] = r >>> 0;
  }
  const cos = new Float64Array(n >> 1);
  const sin = new Float64Array(n >> 1);
  for (let i = 0; i < (n >> 1); i++) {
    const angle = (Math.PI * 2 * i) / n;
    cos[i] = Math.cos(angle);
    sin[i] = -Math.sin(angle);
  }
  return { n, reverse, cos, sin };
}

function fftInPlace(real, imag, plan) {
  const n = plan.n;
  const reverse = plan.reverse;
  for (let i = 0; i < n; i++) {
    const j = reverse[i];
    if (j > i) {
      const tr = real[i];
      real[i] = real[j];
      real[j] = tr;
      const ti = imag[i];
      imag[i] = imag[j];
      imag[j] = ti;
    }
  }
  const cosTable = plan.cos;
  const sinTable = plan.sin;
  for (let size = 2; size <= n; size <<= 1) {
    const half = size >> 1;
    const twiddleStep = n / size;
    for (let offset = 0; offset < n; offset += size) {
      for (let j = 0, k = 0; j < half; j++, k += twiddleStep) {
        const even = offset + j;
        const odd = even + half;
        const wr = cosTable[k];
        const wi = sinTable[k];
        const xr = real[odd];
        const xi = imag[odd];
        const tr = xr * wr - xi * wi;
        const ti = xr * wi + xi * wr;
        real[odd] = real[even] - tr;
        imag[odd] = imag[even] - ti;
        real[even] += tr;
        imag[even] += ti;
      }
    }
  }
}

function pearson(a, b) {
  const n = a.length;
  let meanA = 0;
  let meanB = 0;
  for (let i = 0; i < n; i++) {
    meanA += a[i];
    meanB += b[i];
  }
  meanA /= n;
  meanB /= n;
  let dot = 0;
  let normA = 0;
  let normB = 0;
  for (let i = 0; i < n; i++) {
    const da = a[i] - meanA;
    const db = b[i] - meanB;
    dot += da * db;
    normA += da * da;
    normB += db * db;
  }
  return normA > 0 && normB > 0 ? dot / Math.sqrt(normA * normB) : 0;
}

/** Return a normalized 12-bin chroma vector and the number of frames used. */
export function extractChroma(samples, sampleRate = 22050) {
  if (!(samples instanceof Float32Array) || samples.length === 0) throw new Error('extractChroma: samples must be a non-empty Float32Array');
  if (!(sampleRate > 0)) throw new Error('extractChroma: invalid sample rate');
  if (!cachedPlan) cachedPlan = buildPlan(FFT_SIZE);
  const plan = cachedPlan;
  const real = new Float64Array(FFT_SIZE);
  const imag = new Float64Array(FFT_SIZE);
  const window = new Float64Array(FFT_SIZE);
  for (let i = 0; i < FFT_SIZE; i++) window[i] = 0.5 - 0.5 * Math.cos((2 * Math.PI * i) / (FFT_SIZE - 1));

  // Only bins that can land inside the chosen semitone range need pitch mapping.
  const minBin = Math.max(1, Math.floor((MIN_FREQ * FFT_SIZE) / sampleRate));
  const maxBin = Math.min((FFT_SIZE >> 1) - 1, Math.ceil((MAX_FREQ * FFT_SIZE) / sampleRate));
  const binPitch = new Int8Array(maxBin + 1).fill(-1);
  for (let k = minBin; k <= maxBin; k++) {
    const freq = (k * sampleRate) / FFT_SIZE;
    const midi = 69 + 12 * Math.log2(freq / 440);
    const nearest = Math.round(midi);
    if (Math.abs(midi - nearest) <= 0.41) binPitch[k] = ((nearest % 12) + 12) % 12;
  }

  const chroma = new Float64Array(12);
  const frameChroma = new Float64Array(12);
  const frameCount = Math.max(1, Math.ceil(samples.length / HOP_SIZE));
  let usedFrames = 0;
  for (let frame = 0; frame < frameCount; frame++) {
    const offset = frame * HOP_SIZE;
    for (let i = 0; i < FFT_SIZE; i++) {
      const at = offset + i;
      real[i] = (at < samples.length ? samples[at] : 0) * window[i];
      imag[i] = 0;
    }
    fftInPlace(real, imag, plan);
    frameChroma.fill(0);
    let frameEnergy = 0;
    for (let k = minBin; k <= maxBin; k++) {
      const pitch = binPitch[k];
      if (pitch < 0) continue;
      const power = real[k] * real[k] + imag[k] * imag[k];
      frameChroma[pitch] += power;
      frameEnergy += power;
    }
    if (!(frameEnergy > 1e-10) || !Number.isFinite(frameEnergy)) continue;
    // Normalize each frame so a few loud drum hits do not dominate the chroma.
    for (let pc = 0; pc < 12; pc++) chroma[pc] += frameChroma[pc] / frameEnergy;
    usedFrames++;
  }
  const total = chroma.reduce((sum, value) => sum + value, 0);
  if (total > 0) {
    for (let pc = 0; pc < 12; pc++) chroma[pc] /= total;
  }
  return { chroma: Array.from(chroma), frames: usedFrames };
}

/** Score a 12-bin chroma vector against all 24 major/minor profiles. */
export function scoreChroma(chroma) {
  if (!chroma || chroma.length !== 12) throw new Error('scoreChroma: expected 12 pitch classes');
  const candidates = [];
  for (let tonic = 0; tonic < 12; tonic++) {
    for (const [mode, profile] of [['major', KK_MAJOR], ['minor', KK_MINOR]]) {
      const rotated = new Array(12);
      for (let pc = 0; pc < 12; pc++) rotated[pc] = profile[(pc - tonic + 12) % 12];
      candidates.push({
        tonic,
        mode,
        corr: pearson(chroma, rotated),
        camelot: `${mode === 'major' ? CAMELOT_MAJOR[tonic] : CAMELOT_MINOR[tonic]}${mode === 'major' ? 'B' : 'A'}`,
      });
    }
  }
  candidates.sort((a, b) => b.corr - a.corr);
  return candidates;
}

export function describeCandidate(candidate) {
  const zhMode = candidate.mode === 'major' ? '大调' : '小调';
  return {
    ...candidate,
    root: PITCH_CLASSES[candidate.tonic],
    modeLabel: candidate.mode.toUpperCase(),
    modeZh: zhMode,
    zh: `${PITCH_CLASSES_ZH[candidate.tonic]} ${zhMode}`,
  };
}

/** Full key estimate: primary profile fit, confidence as profile correlation, runner-up. */
export function detectKey(samples, sampleRate = 22050) {
  const { chroma, frames } = extractChroma(samples, sampleRate);
  const ranked = scoreChroma(chroma).map(describeCandidate);
  const best = ranked[0];
  const alternative = ranked[1];
  const energy = chroma.reduce((sum, value) => sum + value, 0);
  return {
    ...best,
    // Correlation is a profile-fit coefficient, deliberately not called a probability.
    fit: Math.max(0, Math.min(1, best.corr)),
    alternative,
    chroma,
    frames,
    reliable: frames >= 8 && energy > 0,
  };
}
