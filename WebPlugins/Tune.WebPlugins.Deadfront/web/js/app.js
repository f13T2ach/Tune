/* DEADFRONT — follows Tune's current track, uses Tune's native ONNX host,
   and renders progress from the host playback clock. No local audio playback. */
import { HostAnalysisClient } from './host-analysis.js';
import { scoreChroma, describeCandidate } from './key-detect.js';

const SAMPLE_RATE = 22050;
const FPS = 50;
const CHUNK_SIZE = 1500;
const BORDER_SIZE = 6;
const STRIDE = CHUNK_SIZE - 2 * BORDER_SIZE;
const MEL_BINS = 128;
const $ = (id) => document.getElementById(id);

const app = $('deadfront');
const readout = $('readout');
const canvas = $('rhythmCanvas');
const ctx = canvas.getContext('2d');
const rpc = new HostAnalysisClient();
const host = { playback: null, receivedAt: 0 };
const state = {
  phase: 'idle',
  activeRun: null,
  runSequence: 0,
  observedTrackRevision: null,
  result: null,
  error: null,
  beatCursor: -1,
  lastTriggeredBeat: -1,
  downbeatSet: new Set(),
  hitTimer: 0,
  playhead: 0,
  canvasW: 0,
  canvasH: 0,
  animationFrame: 0,
  click: {
    context: null,
    enabled: true,
    strong: 0,
    weak: 0,
    lastAt: 0,
    error: null,
  },
};

/* ───────────────────────── EP-133 readout ───────────────────────── */
function readoutMarkup(text) {
  const data = window.EP133_READOUT;
  if (!data) return '';
  const [originX, originY] = data.meta.origin;
  const glyphs = /^[0-9A-Z-]{3}$/.test(text) ? text : '   ';
  let body = '';
  for (let cell = 0; cell < 3; cell++) {
    const character = glyphs[cell];
    const active = new Set(data.glyphs[character] || []);
    let beds = '';
    let lives = '';
    for (const key of data.meta.segmentOrder) {
      beds += `<path class="seg-bed" d="${data.segments[key]}"/>`;
      if (active.has(key)) lives += `<path class="seg-live" d="${data.segments[key]}"/>`;
    }
    if (character === '-') lives += '<path class="dash-live" d="M15.5 35.5H34.5"/>';
    body += `<g transform="translate(${cell * data.meta.advance} 0)"><g transform="translate(${-originX} ${-originY})">${beds}${lives}</g></g>`;
  }
  // Decimal-point dies stay dark: the tube shows a whole-number BPM.
  for (const dot of data.dots) body += `<path class="seg-bed dot-bed" d="${dot}"/>`;
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 140 72" role="img" aria-label="BPM ${text}"><g>${body}</g></svg>`;
}

function renderReadout(text) {
  readout.innerHTML = readoutMarkup(text);
  readout.dataset.value = text.trim();
}

/* ───────────────────────── small UI helpers ───────────────────────── */
function setProgress(value) {
  const clamped = Math.max(0, Math.min(1, Number(value) || 0));
  $('progressBar').style.width = `${clamped * 100}%`;
  $('progressTrack').style.setProperty('--progress', `${clamped * 100}%`);
  const percent = Math.round(clamped * 100);
  const label = `${String(percent).padStart(2, '0')}%`;
  $('progressValue').textContent = label;
  $('progressValueOn').textContent = label;
  $('progressTrack').setAttribute('aria-valuenow', String(percent));
}

function setStatus(text, isError = false) {
  const node = $('statusText');
  node.textContent = text;
  node.title = text;
  $('statusTextOn').textContent = text;
  $('progressTrack').classList.toggle('is-error', isError);
  node.classList.toggle('is-error', isError);
}

function setPhase(phase) {
  state.phase = phase;
  app.dataset.phase = phase;
  const busy = phase === 'analyzing';
  const button = $('analyzeBtn');
  button.classList.toggle('is-cancel', busy);
  button.disabled = !busy && !(host.playback && host.playback.hasTrack);
  $('analyzeLabel').textContent = busy ? 'CANCEL' : phase === 'done' ? 'RE-ANALYZE' : phase === 'error' ? 'RETRY' : 'ANALYZE';
  $('analyzeSub').textContent = busy ? 'ABORT JOB' : 'HOST ONNX';
  updateTransportLabel();
}

function formatTime(seconds) {
  if (!Number.isFinite(seconds) || seconds < 0) return '--:--.--';
  const mins = Math.floor(seconds / 60);
  const secs = Math.floor(seconds % 60);
  return `${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}.${String(Math.floor((seconds % 1) * 100)).padStart(2, '0')}`;
}

function trackName(playback) {
  if (!playback) return '';
  const title = (playback.title || '').trim();
  if (title && title !== '--') return playback.artist && playback.artist !== '--' ? `${title} — ${playback.artist}` : title;
  return playback.fileName || 'Untitled track';
}

function resetReading() {
  state.result = null;
  state.error = null;
  state.playhead = 0;
  state.beatCursor = -1;
  state.lastTriggeredBeat = -1;
  state.downbeatSet = new Set();
  renderReadout('---');
  readout.setAttribute('aria-label', 'BPM unavailable');
  $('tempoFine').textContent = '---.--';
  $('keyRoot').textContent = '—';
  $('keyMode').textContent = 'STANDBY';
  $('keyFit').textContent = '—';
  $('keyFit').classList.remove('low');
  $('camelot').textContent = '—';
  $('beatCount').textContent = '—';
  $('barCount').textContent = '—';
  $('meterValue').textContent = '—';
  $('stability').textContent = '—';
  $('keyAlt').textContent = '';
  drawRhythm(0);
}

/* ───────────────────────── host playback clock ───────────────────────── */
function positionAt(playback, now) {
  if (!playback) return 0;
  let position = Number.isFinite(playback.positionSeconds) ? playback.positionSeconds : 0;
  if (playback.isPlaying) position += (now - host.receivedAt) / 1000;
  const duration = Number.isFinite(playback.durationSeconds) ? playback.durationSeconds : 0;
  if (duration > 0) position = Math.min(position, duration);
  return Math.max(0, position);
}

function updateTransportLabel() {
  const playback = host.playback;
  const node = $('rhythmStatus');
  if (!playback || !playback.hasTrack) {
    node.textContent = 'NO TRACK';
    node.classList.remove('is-playing');
    return;
  }
  if (state.phase === 'analyzing') {
    node.textContent = 'ANALYZING';
    node.classList.remove('is-playing');
    return;
  }
  node.textContent = playback.isPlaying ? 'PLAYING' : 'PAUSED';
  node.classList.toggle('is-playing', playback.isPlaying);
}

function lastBeatAtOrBefore(beats, position) {
  let low = 0;
  let high = beats.length - 1;
  let found = -1;
  while (low <= high) {
    const mid = (low + high) >> 1;
    if (beats[mid] <= position + 0.012) {
      found = mid;
      low = mid + 1;
    } else {
      high = mid - 1;
    }
  }
  return found;
}

function resyncBeatCursor(position) {
  if (!state.result) return;
  state.beatCursor = lastBeatAtOrBefore(state.result.beats, position);
  state.lastTriggeredBeat = state.beatCursor;
  state.playhead = position;
  drawRhythm(position);
}

/* Metronome audio is created lazily by a user gesture on ANALYZE or CLICK ON.
   Two short triangle-wave ticks: high/louder for downbeats, lower/softer for other beats. */
async function unlockMetronomeAudio() {
  if (!state.click.enabled) return;
  try {
    const AudioContextClass = window.AudioContext || window.webkitAudioContext;
    if (!AudioContextClass) throw new Error('Web Audio is not available in this WebView2 runtime.');
    if (!state.click.context) state.click.context = new AudioContextClass({ latencyHint: 'interactive' });
    if (state.click.context.state === 'suspended') await state.click.context.resume();
    state.click.error = null;
  } catch (error) {
    state.click.error = error instanceof Error ? error.message : String(error);
  }
}

function playMetronomeClick(strong, leadSeconds = 0) {
  const click = state.click;
  if (!click.enabled || !click.context || click.context.state !== 'running') return;
  const audio = click.context;
  const startAt = audio.currentTime + Math.max(0, Math.min(0.05, leadSeconds));
  const oscillator = audio.createOscillator();
  const gain = audio.createGain();
  const frequency = strong ? 1760 : 1047;
  const peak = strong ? 0.19 : 0.085;
  const decay = strong ? 0.058 : 0.040;
  oscillator.type = 'triangle';
  oscillator.frequency.setValueAtTime(frequency, startAt);
  gain.gain.setValueAtTime(0.0001, startAt);
  gain.gain.exponentialRampToValueAtTime(peak, startAt + 0.0015);
  gain.gain.exponentialRampToValueAtTime(0.0001, startAt + decay);
  oscillator.connect(gain);
  gain.connect(audio.destination);
  oscillator.start(startAt);
  oscillator.stop(startAt + decay + 0.012);
  if (strong) click.strong++;
  else click.weak++;
  click.lastAt = performance.now();
}

function syncMetronomeButton() {
  const button = $('clickBtn');
  button.classList.toggle('is-on', state.click.enabled);
  button.setAttribute('aria-pressed', String(state.click.enabled));
  $('clickLabel').textContent = state.click.enabled ? 'CLICK ON' : 'CLICK OFF';
}

async function toggleMetronome() {
  state.click.enabled = !state.click.enabled;
  syncMetronomeButton();
  if (state.click.enabled) await unlockMetronomeAudio();
}

function triggerBeat(index, leadSeconds = 0) {
  if (!state.result) return;
  const time = state.result.beats[index];
  const down = state.downbeatSet.has(time.toFixed(4));
  playMetronomeClick(down, leadSeconds);
  app.classList.remove('beat-hit', 'downbeat-hit');
  void app.offsetWidth;
  app.classList.add('beat-hit');
  if (down) app.classList.add('downbeat-hit');
  if (state.hitTimer) clearTimeout(state.hitTimer);
  state.hitTimer = setTimeout(() => {
    app.classList.remove('beat-hit', 'downbeat-hit');
    state.hitTimer = 0;
  }, down ? 210 : 135);
}

function animationFrame(now) {
  const playback = host.playback;
  if (!playback || !playback.hasTrack) {
    $('rhythmClock').textContent = '--:--.-- / --:--.--';
    state.animationFrame = requestAnimationFrame(animationFrame);
    return;
  }
  const position = positionAt(playback, now);
  const duration = playback.durationSeconds > 0 ? playback.durationSeconds : (state.result?.duration || 0);
  $('rhythmClock').textContent = `${formatTime(position)} / ${formatTime(duration)}`;
  state.playhead = position;
  if (state.result) {
    const beats = state.result.beats;
    if (playback.isPlaying) {
      while (state.beatCursor + 1 < beats.length && beats[state.beatCursor + 1] <= position + 0.012) state.beatCursor++;
      if (state.beatCursor >= 0 && state.beatCursor > state.lastTriggeredBeat) {
        state.lastTriggeredBeat = state.beatCursor;
        triggerBeat(state.beatCursor, Math.max(0, beats[state.beatCursor] - position));
      }
    }
    drawRhythm(position);
  }
  state.animationFrame = requestAnimationFrame(animationFrame);
}

function onHostState(payload) {
  const playback = payload && payload.playback;
  if (!playback) return;
  const previous = host.playback;
  const now = performance.now();
  const predicted = previous ? positionAt(previous, now) : null;
  host.playback = { ...playback };
  host.receivedAt = now;

  const hasTrack = Boolean(playback.hasTrack);
  if (hasTrack) {
    const revision = playback.trackRevision ?? 0;
    if (state.observedTrackRevision !== revision) {
      state.observedTrackRevision = revision;
      // Track changes only prepare the instrument. Analysis is user-initiated.
      cancelCurrentAnalysis();
      resetReading();
      app.classList.remove('has-reading', 'reading-reveal', 'beat-hit', 'downbeat-hit');
      setPhase('idle');
      setProgress(0);
      $('engineTag').textContent = 'HOST ONNX · IDLE';
      setStatus('TRACK LOADED — Press ANALYZE');
    } else if (state.phase === 'idle' || state.phase === 'error') {
      setPhase(state.phase);
    }
  } else if (!hasTrack) {
    if (previous && previous.hasTrack) {
      state.observedTrackRevision = null;
      cancelCurrentAnalysis();
      resetReading();
      setPhase('idle');
      setProgress(0);
      $('engineTag').textContent = 'HOST ONNX · IDLE';
      setStatus('WAITING FOR TUNE TRACK');
    }
  }

  if (state.result) {
    const jumped = !previous ||
      previous.trackRevision !== playback.trackRevision ||
      !playback.isPlaying || !previous.isPlaying ||
      playback.positionSeconds < previous.positionSeconds - 0.02 ||
      Math.abs(playback.positionSeconds - predicted) > 0.18;
    if (jumped) resyncBeatCursor(positionAt(host.playback, now));
  }
  updateTransportLabel();
  setPhase(state.phase);
}

/* ───────────────────────── Beat This! small decoding ───────────────────────── */
function sigmoid(x) {
  if (x >= 0) return 1 / (1 + Math.exp(-x));
  const e = Math.exp(x);
  return e / (1 + e);
}

function median(values) {
  if (!values.length) return NaN;
  const sorted = values.slice().sort((a, b) => a - b);
  const mid = sorted.length >> 1;
  return sorted.length % 2 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
}

function generateStarts(fullTime) {
  const starts = [];
  let pos = -BORDER_SIZE;
  while (pos < fullTime - BORDER_SIZE) {
    starts.push(pos);
    pos += STRIDE;
  }
  if (fullTime > STRIDE && starts.length) starts[starts.length - 1] = fullTime - (CHUNK_SIZE - BORDER_SIZE);
  return starts;
}

function findPeaks(logits) {
  const peaks = [];
  for (let i = 0; i < logits.length; i++) {
    if (!(logits[i] > 0)) continue;
    const start = Math.max(0, i - 3);
    const end = Math.min(logits.length, i + 4);
    let isPeak = true;
    for (let j = start; j < end; j++) {
      if (logits[j] > logits[i]) {
        isPeak = false;
        break;
      }
    }
    if (isPeak) peaks.push(i);
  }
  const merged = [];
  if (!peaks.length) return merged;
  let p = peaks[0];
  let count = 1;
  for (let k = 1; k < peaks.length; k++) {
    const next = peaks[k];
    if (next - p <= 1) {
      count += 1;
      p += (next - p) / count;
    } else {
      merged.push(p);
      p = next;
      count = 1;
    }
  }
  merged.push(p);
  return merged;
}

function snapDownbeats(beats, downbeats) {
  if (!beats.length || !downbeats.length) return [];
  const snapped = downbeats.map((d) => {
    let lo = 0;
    let hi = beats.length;
    while (lo < hi) {
      const mid = (lo + hi) >> 1;
      if (beats[mid] < d) lo = mid + 1;
      else hi = mid;
    }
    if (lo === 0) return beats[0];
    if (lo === beats.length) return beats[beats.length - 1];
    return Math.abs(d - beats[lo - 1]) <= Math.abs(beats[lo] - d) ? beats[lo - 1] : beats[lo];
  }).sort((a, b) => a - b);
  return snapped.filter((value, index) => index === 0 || value !== snapped[index - 1]);
}

function decodeRhythm(beatLogits, downbeatLogits) {
  const beatFrames = findPeaks(beatLogits);
  const rawDownbeatFrames = findPeaks(downbeatLogits);
  const downbeatFrames = snapDownbeats(beatFrames, rawDownbeatFrames);
  const beats = beatFrames.map((frame) => frame / FPS);
  const downbeats = downbeatFrames.map((frame) => frame / FPS);

  const intervals = [];
  for (let i = 1; i < beats.length; i++) {
    const interval = beats[i] - beats[i - 1];
    if (interval >= 0.16 && interval <= 2.5) intervals.push(interval);
  }
  let bpm = null;
  let stability = null;
  if (intervals.length) {
    const intervalMedian = median(intervals);
    // The model's own beat rate. Never octave-fold fast music into a "DJ range".
    bpm = 60 / intervalMedian;
    const mad = median(intervals.map((value) => Math.abs(value - intervalMedian)));
    stability = Math.max(0, Math.min(1, 1 - (1.4826 * mad) / intervalMedian));
  }

  let meter = null;
  let meterSource = 'unavailable';
  if (downbeatFrames.length >= 2) {
    const downbeatBeatIndices = downbeatFrames.map((frame) => {
      let nearest = 0;
      let distance = Infinity;
      for (let i = 0; i < beatFrames.length; i++) {
        const d = Math.abs(beatFrames[i] - frame);
        if (d < distance) {
          distance = d;
          nearest = i;
        }
      }
      return nearest;
    });
    const barLengths = [];
    for (let i = 1; i < downbeatBeatIndices.length; i++) {
      const diff = downbeatBeatIndices[i] - downbeatBeatIndices[i - 1];
      if (diff >= 2 && diff <= 8) barLengths.push(diff);
    }
    if (barLengths.length) {
      const rounded = Math.round(median(barLengths));
      if (rounded >= 2 && rounded <= 8) {
        meter = rounded;
        meterSource = 'downbeats';
      }
    }
  }

  const beatConfidence = beatFrames.length
    ? beatFrames.reduce((sum, frame) => sum + sigmoid(beatLogits[Math.round(frame)]), 0) / beatFrames.length
    : null;
  const downbeatConfidence = rawDownbeatFrames.length
    ? rawDownbeatFrames.reduce((sum, frame) => sum + sigmoid(downbeatLogits[Math.round(frame)]), 0) / rawDownbeatFrames.length
    : null;
  return { beats, downbeats, bpm, stability, meter, meterSource, beatConfidence, downbeatConfidence };
}

function scoreHostKey(response) {
  const ranked = scoreChroma(response.chroma).map(describeCandidate);
  const best = ranked[0];
  const runnerUp = ranked[1];
  const energy = response.chroma.reduce((sum, value) => sum + value, 0);
  return {
    tonic: best.tonic,
    root: best.root,
    mode: best.mode,
    modeLabel: best.modeLabel,
    modeZh: best.modeZh,
    zh: best.zh,
    camelot: best.camelot,
    fit: Math.max(0, Math.min(1, best.corr)),
    reliable: response.frames >= 8 && energy > 0,
    alternative: {
      tonic: runnerUp.tonic,
      root: runnerUp.root,
      mode: runnerUp.mode,
      modeLabel: runnerUp.modeLabel,
      zh: runnerUp.zh,
      camelot: runnerUp.camelot,
      fit: Math.max(0, Math.min(1, runnerUp.corr)),
    },
    chroma: response.chroma,
    frames: response.frames,
  };
}

/* ───────────────────────── native host analysis job ───────────────────────── */
function abortError() {
  const error = new Error('Analysis cancelled.');
  error.cancelled = true;
  return error;
}

function isCurrentRun(run) {
  return !run.cancelled && state.activeRun === run;
}

function cancelCurrentAnalysis() {
  const run = state.activeRun;
  if (!run) return;
  run.cancelled = true;
  state.activeRun = null;
  if (run.jobId) {
    run.cancelPromise = rpc.cancel(run.jobId).catch(() => {});
  }
}

function stage(run, percent, status, engine) {
  if (!isCurrentRun(run)) return;
  setProgress(percent);
  setStatus(status);
  $('engineTag').textContent = engine;
}

function startHostAnalysis() {
  const playback = host.playback;
  if (!playback || !playback.hasTrack) return;
  cancelCurrentAnalysis();
  const run = {
    id: ++state.runSequence,
    trackRevision: playback.trackRevision,
    cancelled: false,
    jobId: null,
    cancelPromise: null,
  };
  state.activeRun = run;
  resetReading();
  setPhase('analyzing');
  setProgress(0.01);
  setStatus('STARTING — Native host analysis job');
  $('engineTag').textContent = 'HOST ONNX · START';
  run.promise = executeHostAnalysis(run).catch((error) => {
    if (run.cancelled || state.activeRun !== run || error.cancelled) return;
    state.activeRun = null;
    failAnalysis(error instanceof Error ? error.message : String(error));
  });
}

async function executeHostAnalysis(run) {
  let jobId = null;
  const timing = { startedAt: performance.now() };
  try {
    const begun = await rpc.begin();
    jobId = begun.jobId;
    run.jobId = jobId;
    if (!isCurrentRun(run)) {
      await rpc.cancel(jobId).catch(() => {});
      throw abortError();
    }

    stage(run, 0.025, 'DECODING — Host analysis buffer', 'HOST ONNX · DECODE');
    const attachedStart = performance.now();
    const attached = await rpc.attachCurrent(jobId);
    timing.decodeMs = performance.now() - attachedStart;
    if (!isCurrentRun(run)) throw abortError();

    stage(run, 0.075, 'RESAMPLING — 22.05 kHz mono', 'HOST ONNX · PCM');
    const resampled = await rpc.resample(jobId, attached.handle, SAMPLE_RATE);
    timing.resampleMs = performance.now() - attachedStart - timing.decodeMs;
    await rpc.disposeHandle(jobId, attached.handle).catch(() => {});
    if (!isCurrentRun(run)) throw abortError();
    const pcmHandle = resampled.handle;

    stage(run, 0.13, 'LOADING — Host ONNX sessions', 'HOST ONNX · LOAD');
    const modelsStart = performance.now();
    const melModel = await rpc.openModel(jobId, 'web/models/mel_spectrogram.onnx');
    const beatModel = await rpc.openModel(jobId, 'web/models/beat_this_small.onnx');
    timing.modelsMs = performance.now() - modelsStart;
    if (!isCurrentRun(run)) throw abortError();

    stage(run, 0.18, 'MEL — Native ONNX front end', 'HOST ONNX · MEL');
    const melStart = performance.now();
    const melInference = await rpc.infer(jobId, melModel.handle, { [melModel.inputs[0].name]: pcmHandle });
    const melOutput = melInference.outputs.find((output) => output.name === 'mel_spectrogram') || melInference.outputs[0];
    if (!melOutput || melOutput.dimensions.length !== 3 || melOutput.dimensions[2] !== MEL_BINS) {
      throw new Error('Mel model returned an unexpected tensor shape.');
    }
    timing.melMs = performance.now() - melStart;
    await rpc.disposeHandle(jobId, melModel.handle).catch(() => {});
    if (!isCurrentRun(run)) throw abortError();
    const fullTime = melOutput.dimensions[1];

    stage(run, 0.25, 'KEY — Host chroma extraction', 'HOST ONNX · KEY');
    const keyStart = performance.now();
    const chroma = await rpc.chroma(jobId, pcmHandle);
    timing.keyMs = performance.now() - keyStart;
    const key = scoreHostKey(chroma);
    await rpc.disposeHandle(jobId, pcmHandle).catch(() => {});
    if (!isCurrentRun(run)) throw abortError();

    const starts = generateStarts(fullTime);
    const beatLogits = new Float32Array(fullTime).fill(-1000);
    const downbeatLogits = new Float32Array(fullTime).fill(-1000);
    const beatInputName = beatModel.inputs[0].name;
    const beatStart = performance.now();
    let processed = 0;
    // Match upstream "keep_first" overlap priority by visiting later windows first.
    for (let si = starts.length - 1; si >= 0; si--) {
      if (!isCurrentRun(run)) throw abortError();
      const start = starts[si];
      stage(
        run,
        0.29 + (processed / starts.length) * 0.61,
        `BEAT THIS! SMALL — Window ${processed + 1} of ${starts.length} on host`,
        `HOST ONNX · ${processed + 1}/${starts.length}`,
      );
      const chunk = await rpc.sliceChunk(jobId, melOutput.handle, start, CHUNK_SIZE, BORDER_SIZE);
      if (!isCurrentRun(run)) throw abortError();
      const inference = await rpc.infer(jobId, beatModel.handle, { [beatInputName]: chunk.handle });
      if (!isCurrentRun(run)) throw abortError();
      const beatOutput = inference.outputs.find((output) => output.name === 'beat' || output.name === 'beat_logits') || inference.outputs[0];
      const downOutput = inference.outputs.find((output) => output.name === 'downbeat' || output.name === 'downbeat_logits') || inference.outputs[1];
      const [beatValues, downValues] = await Promise.all([
        rpc.getFloatValues(jobId, beatOutput.handle),
        rpc.getFloatValues(jobId, downOutput.handle),
      ]);
      if (!isCurrentRun(run)) throw abortError();
      const chunkTime = chunk.dimensions[1];
      const validLength = chunkTime - 2 * BORDER_SIZE;
      const beatData = beatValues.values;
      const downData = downValues.values;
      if (beatData.length < validLength || downData.length < validLength) {
        throw new Error(`Beat model output mismatch: ${beatData.length}/${downData.length} for ${validLength} valid frames.`);
      }
      const writeStart = start + BORDER_SIZE;
      for (let j = 0; j < validLength; j++) {
        const destination = writeStart + j;
        if (destination >= 0 && destination < fullTime) {
          beatLogits[destination] = beatData[BORDER_SIZE + j];
          downbeatLogits[destination] = downData[BORDER_SIZE + j];
        }
      }
      processed++;
      // Let the WebView paint the progress before posting the next host request.
      await new Promise((resolve) => requestAnimationFrame(resolve));
    }
    timing.beatMs = performance.now() - beatStart;
    stage(run, 0.93, 'DECODING — Peaks and downbeats', 'HOST ONNX · DECODE');
    const decodeStart = performance.now();
    const rhythm = decodeRhythm(beatLogits, downbeatLogits);
    timing.decodeMs += performance.now() - decodeStart;
    timing.totalMs = performance.now() - timing.startedAt;
    if (!isCurrentRun(run)) throw abortError();

    const clampProbability = (value) => value == null ? null : Math.max(0, Math.min(1, value));
    const duration = resampled.durationSeconds;
    const result = {
      duration,
      sampleRate: SAMPLE_RATE,
      samples: resampled.sampleCount,
      trackRevision: run.trackRevision,
      bpm: rhythm.bpm,
      bpmDisplay: rhythm.bpm == null ? null : Math.max(0, Math.min(999, Math.round(rhythm.bpm))),
      stability: rhythm.stability,
      meter: rhythm.meter,
      meterSource: rhythm.meterSource,
      beats: rhythm.beats,
      downbeats: rhythm.downbeats,
      beatConfidence: clampProbability(rhythm.beatConfidence),
      downbeatConfidence: clampProbability(rhythm.downbeatConfidence),
      key,
      model: {
        name: 'Beat This! small',
        variant: 'small',
        runtime: 'Tune native ONNX Runtime (host)',
        execution: 'Host analysis queue',
        precision: 'float32',
        chunkFrames: CHUNK_SIZE,
        fps: FPS,
        inputNames: beatModel.inputs.map((input) => input.name),
        outputNames: beatModel.outputs.map((output) => output.name),
        melInputName: melModel.inputs[0].name,
        melOutputName: melOutput.name,
      },
      timing,
      track: { ...host.playback },
    };
    state.activeRun = null;
    state.result = result;
    app.classList.add('has-reading');
    setPhase('done');
    renderResult(result);
    void app.offsetWidth;
    app.classList.add('reading-reveal');
    setTimeout(() => app.classList.remove('reading-reveal'), 800);
  } finally {
    if (jobId) {
      if (run.cancelPromise) await run.cancelPromise.catch(() => {});
      try { await rpc.release(jobId); } catch { /* job may already be gone on unload */ }
      run.jobId = null;
    }
  }
}

function failAnalysis(message) {
  resetReading();
  state.error = message;
  app.classList.remove('has-reading', 'reading-reveal', 'beat-hit', 'downbeat-hit');
  setPhase('error');
  setProgress(0);
  $('engineTag').textContent = 'HOST ONNX · FAULT';
  setStatus(`FAULT — ${message}`, true);
  console.error('[DEADFRONT]', message);
}

function cancelByUser() {
  if (state.phase !== 'analyzing') return;
  cancelCurrentAnalysis();
  resetReading();
  setPhase('idle');
  setProgress(0);
  $('engineTag').textContent = 'HOST ONNX · IDLE';
  setStatus(`CANCELLED — ${trackName(host.playback)}`);
}

/* ───────────────────────── render result ───────────────────────── */
function renderResult(result) {
  if (result.bpmDisplay == null) {
    renderReadout('---');
    readout.setAttribute('aria-label', 'No stable pulse detected');
    $('tempoFine').textContent = 'NO PULSE';
    app.classList.add('no-pulse');
  } else {
    renderReadout(String(result.bpmDisplay).padStart(3, '0'));
    readout.setAttribute('aria-label', `BPM ${result.bpmDisplay}`);
    $('tempoFine').textContent = result.bpm.toFixed(2);
    app.classList.remove('no-pulse');
  }
  const key = result.key;
  $('keyRoot').textContent = key.root;
  $('keyMode').textContent = key.modeLabel;
  $('camelot').textContent = key.camelot;
  $('keyFit').textContent = `${Math.round(key.fit * 100)}%`;
  $('keyFit').classList.toggle('low', key.fit < 0.6);
  $('keyAlt').textContent = key.alternative
    ? `Closest alternative: ${key.alternative.root} ${key.alternative.modeLabel}, Camelot ${key.alternative.camelot}. Fit is template correlation, not a probability.`
    : '';
  $('keyFit').title = $('keyAlt').textContent;
  $('beatCount').textContent = String(result.beats.length);
  $('barCount').textContent = String(result.downbeats.length);
  $('meterValue').textContent = result.meter == null ? '—' : `${result.meter}/4`;
  $('stability').textContent = result.stability == null ? '—' : `${Math.round(result.stability * 100)}%`;
  state.downbeatSet = new Set(result.downbeats.map((time) => time.toFixed(4)));
  const currentPosition = positionAt(host.playback, performance.now());
  resyncBeatCursor(currentPosition);
  $('engineTag').textContent = 'HOST ONNX · READY';
  setProgress(1);
  const noPulse = result.beats.length === 0;
  setStatus(noPulse ? `DONE — ${trackName(result.track)} · No stable pulse` : `READY — ${trackName(result.track)}`);
  updateTransportLabel();
  setPhase('done');
}

/* ───────────────────────── LED rail rendering ───────────────────────── */
function resizeCanvas() {
  const rect = canvas.getBoundingClientRect();
  const dpr = Math.min(2, window.devicePixelRatio || 1);
  const w = Math.max(1, Math.round(rect.width));
  const h = Math.max(1, Math.round(rect.height));
  if (state.canvasW === w && state.canvasH === h && canvas.width === Math.round(w * dpr)) return;
  state.canvasW = w;
  state.canvasH = h;
  canvas.width = Math.round(w * dpr);
  canvas.height = Math.round(h * dpr);
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  drawRhythm(state.result ? state.playhead : 0);
}

function drawIdleTrace(w, h) {
  const baseY = Math.round(h - 4) + 0.5;
  ctx.save();
  ctx.strokeStyle = '#232322';
  ctx.lineWidth = 1;
  ctx.beginPath();
  ctx.moveTo(5, baseY);
  ctx.lineTo(w - 5, baseY);
  ctx.stroke();
  for (let x = 10; x < w - 8; x += 9) {
    ctx.fillStyle = '#1d1d1c';
    ctx.fillRect(x, baseY - 3, 2, 2);
  }
  ctx.restore();
}

/* Lit LED rail: dim = upcoming, white = beat already passed, orange = downbeat.
   Every x coordinate comes from Tune's playback position, never a local media clock. */
function drawRhythm(time = 0) {
  const w = state.canvasW;
  const h = state.canvasH;
  if (!w || !h) return;
  ctx.clearRect(0, 0, w, h);
  const result = state.result;
  if (!result || !result.beats.length) {
    drawIdleTrace(w, h);
    return;
  }
  const pad = 6;
  const usable = w - pad * 2;
  const baseY = Math.round(h - 4) + 0.5;
  const duration = Math.max(result.duration, 0.001);
  const beats = result.beats;
  const downbeats = result.downbeats;
  const xOf = (t) => pad + Math.max(0, Math.min(1, t / duration)) * usable;
  const downbeatSpacing = usable / Math.max(1, downbeats.length);
  const compact = downbeatSpacing < 4.5;

  ctx.save();
  ctx.lineWidth = 1;
  ctx.strokeStyle = '#302f2c';
  ctx.beginPath();
  ctx.moveTo(pad, baseY);
  ctx.lineTo(w - pad, baseY);
  ctx.stroke();

  const headX = xOf(time);
  if (time > 0.01) {
    ctx.strokeStyle = '#f5efe4';
    ctx.shadowColor = 'rgba(255, 207, 145, 0.58)';
    ctx.shadowBlur = 5;
    ctx.beginPath();
    ctx.moveTo(pad, baseY);
    ctx.lineTo(headX, baseY);
    ctx.stroke();
    ctx.shadowBlur = 0;
  }

  if (!compact) {
    for (let i = 0; i < beats.length; i++) {
      const t = beats[i];
      if (state.downbeatSet.has(t.toFixed(4))) continue;
      const x = Math.round(xOf(t));
      const passed = t <= time + 0.012;
      const height = Math.max(3, Math.round(h * (0.17 + (i % 2 === 0 ? 0.085 : 0))));
      if (passed) {
        ctx.save();
        ctx.fillStyle = '#fbf6eb';
        ctx.shadowColor = 'rgba(255, 232, 194, 0.54)';
        ctx.shadowBlur = 5;
        ctx.fillRect(x - 0.8, baseY - height, 1.6, height);
        ctx.restore();
      } else {
        ctx.fillStyle = '#5d5a53';
        ctx.fillRect(x - 0.7, baseY - height, 1.4, height);
      }
    }
  }

  if (compact) {
    const stride = downbeatSpacing < 1.55 ? Math.ceil(1.65 / downbeatSpacing) : 1;
    for (let i = 0; i < downbeats.length; i += stride) {
      const t = downbeats[i];
      const x = xOf(t);
      const passed = t <= time + 0.012;
      const height = Math.round(h * 0.60);
      const stem = passed ? 1.35 : 0.9;
      const r = passed ? 1.65 : 1.28;
      ctx.save();
      ctx.fillStyle = passed ? '#ff9a65' : '#d65a2d';
      ctx.shadowColor = passed ? 'rgba(255, 138, 82, 0.76)' : 'rgba(241, 90, 34, 0.35)';
      ctx.shadowBlur = passed ? 3 : 1.3;
      ctx.fillRect(x - stem / 2, baseY - height, stem, height);
      ctx.fillStyle = passed ? '#ffe0bd' : '#f28a54';
      ctx.beginPath();
      ctx.moveTo(x, baseY - height - r * 2.15);
      ctx.lineTo(x + r, baseY - height - r * 0.94);
      ctx.lineTo(x, baseY - height + r * 0.27);
      ctx.lineTo(x - r, baseY - height - r * 0.94);
      ctx.closePath();
      ctx.fill();
      ctx.restore();
    }
  } else {
    for (const t of downbeats) {
      const x = Math.round(xOf(t));
      const passed = t <= time + 0.012;
      const height = Math.max(12, Math.round(h * 0.64));
      ctx.save();
      ctx.fillStyle = passed ? '#ff8b56' : '#e45e2c';
      ctx.shadowColor = passed ? 'rgba(255, 131, 76, 0.8)' : 'rgba(241, 90, 34, 0.5)';
      ctx.shadowBlur = passed ? 6 : 4;
      ctx.fillRect(x - 0.9, baseY - height, 1.8, height);
      ctx.fillStyle = passed ? '#ffd6ad' : '#ff925f';
      ctx.beginPath();
      ctx.moveTo(x, baseY - height - 5.1);
      ctx.lineTo(x + 2.5, baseY - height - 2.3);
      ctx.lineTo(x, baseY - height + 0.5);
      ctx.lineTo(x - 2.5, baseY - height - 2.3);
      ctx.closePath();
      ctx.fill();
      ctx.restore();
    }
  }

  // Host-synchronised playback head.
  ctx.save();
  ctx.strokeStyle = time > 0.01 ? '#fff7e8' : '#807c72';
  ctx.lineWidth = 1;
  ctx.shadowColor = 'rgba(255, 210, 150, 0.56)';
  ctx.shadowBlur = time > 0.01 ? 6 : 2;
  ctx.beginPath();
  ctx.moveTo(headX + 0.5, 1);
  ctx.lineTo(headX + 0.5, baseY + 2);
  ctx.stroke();
  ctx.fillStyle = time > 0.01 ? '#fff3dc' : '#8d897e';
  ctx.fillRect(headX - 1.5, 0, 4, 1.4);
  ctx.restore();
  ctx.restore();
}

/* ───────────────────────── events & boot ───────────────────────── */
$('analyzeBtn').addEventListener('click', async () => {
  if (state.phase === 'analyzing') {
    cancelByUser();
  } else if (host.playback && host.playback.hasTrack) {
    await unlockMetronomeAudio();
    startHostAnalysis();
  }
});
$('clickBtn').addEventListener('click', toggleMetronome);

window.chrome.webview.addEventListener('message', (event) => {
  const message = event.data;
  if (message && message.source === 'tune-host' && message.type === 'state') onHostState(message.payload);
});

if ('ResizeObserver' in window) new ResizeObserver(resizeCanvas).observe(canvas);
window.addEventListener('resize', resizeCanvas);

resetReading();
setPhase('idle');
setProgress(0);
syncMetronomeButton();
setStatus('WAITING FOR TUNE TRACK');
$('engineTag').textContent = 'HOST ONNX · IDLE';
$('rhythmStatus').textContent = 'NO TRACK';
resizeCanvas();
state.animationFrame = requestAnimationFrame(animationFrame);
if (window.tuneHost && typeof window.tuneHost.requestState === 'function') window.tuneHost.requestState();

// Local verification hook for Tune's MCP developer tools.
window.__deadfront = {
  get snapshot() {
    return {
      phase: state.phase,
      result: state.result,
      error: state.error,
      readout: readout.dataset.value || '',
      status: $('statusText').textContent,
      engineTag: $('engineTag').textContent,
      rhythmStatus: $('rhythmStatus').textContent,
      rhythmClock: $('rhythmClock').textContent,
      button: { disabled: $('analyzeBtn').disabled, label: $('analyzeLabel').textContent },
      click: {
        enabled: state.click.enabled,
        context: state.click.context ? state.click.context.state : 'uninitialized',
        strong: state.click.strong,
        weak: state.click.weak,
        total: state.click.strong + state.click.weak,
        lastAt: state.click.lastAt,
        error: state.click.error,
      },
      progress: {
        value: $('progressValue').textContent,
        fill: $('progressBar').style.width,
        textLight: $('statusText').textContent,
        textDark: $('statusTextOn').textContent,
      },
      hostPlayback: host.playback,
      viewport: { width: window.innerWidth, height: window.innerHeight, dpr: window.devicePixelRatio },
    };
  },
  analyzeCurrent: async () => { await unlockMetronomeAudio(); startHostAnalysis(); },
  toggleClick: toggleMetronome,
  cancel: cancelByUser,
};
