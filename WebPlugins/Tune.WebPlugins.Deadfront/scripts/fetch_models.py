"""Fetch the pinned upstream Beat This! small + mel ONNX models.

The origin/API connections were slow and reset-prone from the build machine, so the
small model is fetched as independent byte ranges through public GitHub mirrors.
Every assembled file is checked against the upstream immutable Git blob SHA-1.
"""
from __future__ import annotations

import hashlib
import sys
import threading
import time
import urllib.request
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "web" / "models"
RAW = "https://raw.githubusercontent.com/padenot/beat-this-rs/rekordbox-coreml/models/"
MIRRORS = ["https://ghproxy.net/" + RAW, "https://gh-proxy.com/" + RAW]
BLOBS = {
    "beat_this_small.onnx": ("4f43223f38751cdb40ed1d7cff44acccaf7e3794", 10555592),
    "mel_spectrogram.onnx": ("d54915ce662785df07343af176cb61be61283448", 270742),
}
CHUNK = 262144
WORKERS = 24
print_lock = threading.Lock()


def log(message: str) -> None:
    with print_lock:
        print(message, flush=True)


def git_blob_sha(data: bytes) -> str:
    return hashlib.sha1(b"blob " + str(len(data)).encode() + b"\0" + data).hexdigest()


def fetch_range(url: str, start: int, end: int, target: Path, attempt: int = 0) -> int:
    expected = end - start
    if target.exists() and target.stat().st_size == expected:
        return expected
    try:
        req = urllib.request.Request(url, headers={"Range": f"bytes={start}-{end - 1}", "User-Agent": "Mozilla/5.0"})
        with urllib.request.urlopen(req, timeout=35) as response:
            if response.status != 206:
                raise RuntimeError(f"range unsupported: HTTP {response.status}")
            with target.open("wb") as stream:
                while True:
                    block = response.read(32768)
                    if not block:
                        break
                    stream.write(block)
        if target.stat().st_size != expected:
            raise RuntimeError(f"short range {target.name}: {target.stat().st_size}/{expected}")
        return expected
    except Exception as exc:
        if attempt >= 24:
            raise RuntimeError(f"failed {target.name} after {attempt + 1} attempts: {exc}") from exc
        time.sleep(min(2 + attempt, 8))
        mirror = MIRRORS[(attempt + 1 + int(target.stem)) % len(MIRRORS)]
        return fetch_range(mirror + url.rsplit("/", 1)[-1], start, end, target, attempt + 1)


def main() -> int:
    OUT.mkdir(parents=True, exist_ok=True)
    for filename, (sha, size) in BLOBS.items():
        dest = OUT / filename
        if dest.exists() and dest.stat().st_size == size and git_blob_sha(dest.read_bytes()) == sha:
            print(f"cached {filename} {size} bytes sha256 {hashlib.sha256(dest.read_bytes()).hexdigest()}", flush=True)
            continue
        parts = OUT / (".parts-" + filename)
        parts.mkdir(exist_ok=True)
        ranges = []
        for index, start in enumerate(range(0, size, CHUNK)):
            end = min(start + CHUNK, size)
            ranges.append((index, start, end))
        print(f"{filename}: {len(ranges)} ranges, {WORKERS} workers", flush=True)
        with ThreadPoolExecutor(max_workers=WORKERS) as pool:
            futures = {
                pool.submit(fetch_range, MIRRORS[index % len(MIRRORS)] + filename, start, end, parts / f"{index:04d}.bin"): index
                for index, start, end in ranges
            }
            done = 0
            for future in as_completed(futures):
                future.result()
                done += 1
                if done % 8 == 0 or done == len(ranges):
                    log(f"{filename}: {done}/{len(ranges)} ranges")
        assembled = OUT / (filename + ".assembling")
        with assembled.open("wb") as stream:
            for index, _, _ in ranges:
                stream.write((parts / f"{index:04d}.bin").read_bytes())
        raw = assembled.read_bytes()
        actual = git_blob_sha(raw)
        if actual != sha:
            raise RuntimeError(f"git blob mismatch for {filename}: {actual} != {sha}")
        assembled.replace(dest)
        print(f"{filename}: {len(raw)} bytes, blob {actual}, sha256 {hashlib.sha256(raw).hexdigest()}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
