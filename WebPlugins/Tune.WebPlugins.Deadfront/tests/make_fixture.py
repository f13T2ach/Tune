"""Create a deterministic 120 BPM / A-minor integration fixture (no third-party audio assets)."""
from pathlib import Path
import wave
import numpy as np

SR = 44100
BPM = 120.0
BEAT = 60.0 / BPM
DURATION = 32.0
N = int(SR * DURATION)
t = np.arange(N) / SR
rng = np.random.default_rng(1337)


def hz(midi: float) -> float:
    return 440.0 * 2 ** ((midi - 69) / 12)


# A harmonic-minor cadence: the raised G-sharp in E major distinguishes it from C major.
progression = [
    ("A", 57, [0, 3, 7, 12]), ("D", 62, [0, 3, 7, 12]), ("E", 64, [0, 4, 7, 12]), ("A", 57, [0, 3, 7, 12]),
    ("F", 65, [0, 4, 7, 12]), ("D", 62, [0, 3, 7, 12]), ("E", 64, [0, 4, 7, 12]), ("A", 57, [0, 3, 7, 12]),
    ("D", 62, [0, 3, 7, 12]), ("E", 64, [0, 4, 7, 12]), ("A", 57, [0, 3, 7, 12]), ("A", 57, [0, 3, 7, 12]),
    ("F", 65, [0, 4, 7, 12]), ("D", 62, [0, 3, 7, 12]), ("E", 64, [0, 4, 7, 12]), ("A", 57, [0, 3, 7, 12]),
]
left = np.zeros(N, dtype=np.float64)
right = np.zeros(N, dtype=np.float64)

for bar, (_, root, intervals) in enumerate(progression):
    start = int(round(bar * 4 * BEAT * SR))
    length = int(round(4 * BEAT * SR))
    tt = np.arange(length) / SR
    # Soft electric-piano / reed pad; start/end crossfades keep transitions click-free.
    envelope = np.minimum(1, tt / 0.025) * np.minimum(1, (tt[-1] - tt) / 0.035)
    pad_l = np.zeros(length)
    pad_r = np.zeros(length)
    for i, interval in enumerate(intervals):
        f = hz(root + interval)
        tone = np.sin(2 * np.pi * f * tt) + 0.28 * np.sin(2 * np.pi * 2 * f * tt) + 0.08 * np.sin(2 * np.pi * 3 * f * tt)
        tone *= envelope * (0.095 if i < 3 else 0.058)
        pan = [-0.32, 0.22, -0.12, 0.3][i]
        pad_l += tone * (1 - max(0, pan))
        pad_r += tone * (1 + min(0, pan))
    left[start:start + length] += pad_l
    right[start:start + length] += pad_r

    # Root bass gives the chroma estimator a clear tonal anchor.
    bass_f = hz(root - 12)
    bass_env = envelope * (0.78 + 0.22 * np.exp(-((tt % (2 * BEAT)) / 0.19)))
    bass = 0.19 * bass_env * (np.sin(2 * np.pi * bass_f * tt) + 0.24 * np.sin(2 * np.pi * 2 * bass_f * tt))
    left[start:start + length] += bass
    right[start:start + length] += bass

    # Sparse chord-tone arpeggio, one note per eighth.
    for step in range(8):
        note_start = start + int(round(step * BEAT / 2 * SR))
        note_len = min(int(round(0.23 * SR)), N - note_start)
        if note_len <= 0:
            continue
        nt = np.arange(note_len) / SR
        note_midi = root + intervals[(step * 2 + bar) % len(intervals)] + (12 if step % 3 == 2 else 0)
        f = hz(note_midi)
        env = np.exp(-nt / 0.085) * np.minimum(1, nt / 0.004)
        tone = 0.068 * env * (np.sin(2 * np.pi * f * nt) + 0.38 * np.sin(2 * np.pi * 2 * f * nt) + 0.12 * np.sin(2 * np.pi * 3 * f * nt))
        pan = 0.27 if step % 2 else -0.27
        left[note_start:note_start + note_len] += tone * (1 - max(0, pan))
        right[note_start:note_start + note_len] += tone * (1 + min(0, pan))

# Four-on-the-floor kick.
kick_times = np.arange(0, DURATION, BEAT)
for i, when in enumerate(kick_times):
    start = int(round(when * SR))
    tt = np.arange(int(0.23 * SR)) / SR
    phase = 2 * np.pi * (46 * tt + 112 * 0.036 * (1 - np.exp(-tt / 0.036)))
    body = np.sin(phase) * np.exp(-tt / 0.085)
    click = 0.22 * np.sin(2 * np.pi * 1800 * tt) * np.exp(-tt / 0.004)
    amplitude = 0.68 if i % 4 == 0 else 0.53
    hit = amplitude * (body + click)
    end = min(start + len(hit), N)
    left[start:end] += hit[:end - start]
    right[start:end] += hit[:end - start]

# Snare on two and four.
for i in range(len(kick_times)):
    if i % 4 not in (1, 3):
        continue
    start = int(round((kick_times[i]) * SR))
    tt = np.arange(int(0.17 * SR)) / SR
    env = np.exp(-tt / 0.046) * np.minimum(1, tt / 0.002)
    noise_l = rng.normal(0, 1, len(tt))
    noise_r = rng.normal(0, 1, len(tt))
    noise_l = np.concatenate(([0.0], np.diff(noise_l)))  # brighten broadband hits
    noise_r = np.concatenate(([0.0], np.diff(noise_r)))
    body = np.sin(2 * np.pi * 186 * tt) * np.exp(-tt / 0.052)
    hit_l = 0.22 * env * (0.8 * noise_l + 1.25 * body)
    hit_r = 0.22 * env * (0.8 * noise_r + 1.25 * body)
    end = min(start + len(tt), N)
    left[start:end] += hit_l[:end - start]
    right[start:end] += hit_r[:end - start]

# Closed-hat offbeats, quiet and airy.
for i in range(len(kick_times)):
    start = int(round((kick_times[i] + BEAT / 2) * SR))
    tt = np.arange(int(0.062 * SR)) / SR
    noise = rng.normal(0, 1, len(tt))
    noise = np.concatenate(([0.0], np.diff(noise)))
    hit = 0.056 * noise * np.exp(-tt / 0.014)
    end = min(start + len(hit), N)
    left[start:end] += hit[:end - start] * 0.85
    right[start:end] += hit[:end - start] * 1.05

stereo = np.stack([left, right], axis=1)
fade = int(0.025 * SR)
ramp = np.linspace(0, 1, fade)
stereo[:fade] *= ramp[:, None]
stereo[-fade:] *= ramp[::-1, None]
stereo *= 0.86 / np.max(np.abs(stereo))
pcm = np.round(stereo * 32767).astype("<i2")
destination = Path(__file__).resolve().parent / "fixtures" / "deadfront-120-am.wav"
destination.parent.mkdir(parents=True, exist_ok=True)
with wave.open(str(destination), "wb") as output:
    output.setnchannels(2)
    output.setsampwidth(2)
    output.setframerate(SR)
    output.writeframes(pcm.tobytes())
print(f"{destination} | {DURATION:.1f}s | {BPM:.0f} BPM | A minor | {destination.stat().st_size} bytes")
