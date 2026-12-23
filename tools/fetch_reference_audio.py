"""Fetch padenot/beat-this-rs's upstream integration-test MP3 as parallel byte ranges."""
import hashlib
import sys
import time
import urllib.request
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path
from urllib.parse import quote

DEST = Path(sys.argv[1] if len(sys.argv) > 1 else Path.home() / "AppData/Local/Temp/beatthis-ref/kings.mp3").resolve()
SHA = "96cd6e4149efb39ec29061060f347d1614485428"
SIZE = 6223412
CHUNK = 262144
RAW = "https://raw.githubusercontent.com/padenot/beat-this-rs/rekordbox-coreml/test_files/It%20Don%27t%20Mean%20A%20Thing%20-%20Kings%20of%20Swing.mp3"
MIRRORS = ["https://ghproxy.net/" + RAW, "https://gh-proxy.com/" + RAW]


def git_sha(data):
    return hashlib.sha1(b"blob " + str(len(data)).encode() + b"\0" + data).hexdigest()


if DEST.exists() and git_sha(DEST.read_bytes()) == SHA:
    print("cached", DEST)
    raise SystemExit(0)
parts = DEST.parent / (DEST.name + ".parts")
parts.mkdir(parents=True, exist_ok=True)


def fetch(index, start, end, attempt=0):
    target = parts / f"{index:04d}.bin"
    expected = end - start
    if target.exists() and target.stat().st_size == expected:
        return
    try:
        url = MIRRORS[(index + attempt) % len(MIRRORS)]
        req = urllib.request.Request(url, headers={"Range": f"bytes={start}-{end - 1}", "User-Agent": "Mozilla/5.0"})
        with urllib.request.urlopen(req, timeout=40) as response:
            if response.status != 206:
                raise RuntimeError(f"HTTP {response.status}")
            data = response.read()
        if len(data) != expected:
            raise RuntimeError(f"short read {len(data)}/{expected}")
        target.write_bytes(data)
    except Exception as exc:
        if attempt >= 24:
            raise RuntimeError(f"chunk {index}: {exc}")
        time.sleep(min(8, 2 + attempt))
        fetch(index, start, end, attempt + 1)


ranges = [(i, start, min(start + CHUNK, SIZE)) for i, start in enumerate(range(0, SIZE, CHUNK))]
with ThreadPoolExecutor(max_workers=24) as pool:
    futures = [pool.submit(fetch, *r) for r in ranges]
    for done, future in enumerate(as_completed(futures), 1):
        future.result()
        if done % 6 == 0 or done == len(futures):
            print(f"{done}/{len(futures)} ranges", flush=True)
assembled = b"".join((parts / f"{i:04d}.bin").read_bytes() for i, _, _ in ranges)
if git_sha(assembled) != SHA:
    raise SystemExit("assembled file does not match upstream git blob")
DEST.write_bytes(assembled)
print(DEST, len(assembled), hashlib.sha256(assembled).hexdigest())
