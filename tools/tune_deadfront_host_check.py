"""Observe DEADFRONT's host-clock progress and beat LEDs while Tune is playing."""
import json
import sys
from pathlib import Path
from tune_mcp_client import TuneMcp

client = TuneMcp()
expression = r"""
new Promise(resolve => {
  const app = document.getElementById('deadfront');
  let beats = 0, downbeats = 0, last = app.className;
  const pulses = [];
  const observer = new MutationObserver(() => {
    const cls = app.className;
    if (cls.includes('beat-hit') && !last.includes('beat-hit')) {
      beats++;
      const strong = cls.includes('downbeat-hit');
      if (strong) downbeats++;
      requestAnimationFrame(() => requestAnimationFrame(() => {
        const icon = document.querySelector('.icon-metronome');
        pulses.push({strong, iconTransform:getComputedStyle(icon).transform, iconFilter:getComputedStyle(icon).filter});
      }));
    }
    last = cls;
  });
  observer.observe(app, {attributes:true, attributeFilter:['class']});
  const snapshots = [];
  const sample = () => {
    const s = window.__deadfront.snapshot;
    snapshots.push({at: performance.now(), clock: s.rhythmClock, status: s.rhythmStatus, position: s.hostPlayback.positionSeconds, playing: s.hostPlayback.isPlaying});
  };
  sample();
  const interval = setInterval(sample, 220);
  setTimeout(() => {
    clearInterval(interval); sample(); observer.disconnect();
    const s = window.__deadfront.snapshot;
    resolve(JSON.stringify({beats, downbeats, pulses, snapshots, result: s.result, hostPlayback: s.hostPlayback, phase: s.phase, click:s.click, progress:s.progress,
      status: s.status, button: s.button, engineTag: s.engineTag, readout: s.readout,
      dom: {masthead: !!document.querySelector('.masthead'), fileInput: !!document.querySelector('input[type=file]'), audio: !!document.querySelector('audio'),
        buttons: Array.from(document.querySelectorAll('button')).map(b => b.id),
        statsFont: getComputedStyle(document.querySelector('.cell-value strong')).fontSize,
        labelFont: getComputedStyle(document.querySelector('.cell-label')).fontSize,
        fitFont: getComputedStyle(document.getElementById('keyFit')).fontSize,
        statusFont: getComputedStyle(document.getElementById('statusText')).fontSize,
        progressBackground: getComputedStyle(document.getElementById('progressBar')).backgroundImage,
        progressColor: getComputedStyle(document.getElementById('progressBar')).backgroundColor,
        progressHeight: getComputedStyle(document.getElementById('progressTrack')).height,
        progressTextColor: getComputedStyle(document.getElementById('statusText')).color,
        progressInverseColor: getComputedStyle(document.getElementById('statusTextOn')).color,
        progressInverseClip: getComputedStyle(document.querySelector('.progress-text-dark')).clipPath}}));
  }, 2300);
})
"""
response = client.call("webview_devtools_call", {
    "targetId": "tune.web.deadfront::view",
    "method": "Runtime.evaluate",
    "parametersJson": json.dumps({"expression": expression, "awaitPromise": True, "returnByValue": True}),
})
if "exceptionDetails" in response:
    raise SystemExit(json.dumps(response, ensure_ascii=False, indent=2))
report = json.loads(response["result"]["value"])
if len(sys.argv) > 1:
    Path(sys.argv[1]).write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
summary = {
    "hostPlaying": report["hostPlayback"]["isPlaying"],
    "samples": len(report["snapshots"]),
    "clockStart": report["snapshots"][0]["clock"],
    "clockEnd": report["snapshots"][-1]["clock"],
    "hostPositionDelta": report["snapshots"][-1]["position"] - report["snapshots"][0]["position"],
    "beatPulses": report["beats"],
    "downbeatPulses": report["downbeats"],
    "metronomePulses": report["pulses"],
    "click": report["click"],
    "progress": report["progress"],
    "phase": report["phase"], "readout": report["readout"],
    "runtime": report["result"]["model"]["runtime"] if report.get("result") else None,
    "button": report["button"], "dom": report["dom"],
}
print(json.dumps(summary, ensure_ascii=False, indent=2))
