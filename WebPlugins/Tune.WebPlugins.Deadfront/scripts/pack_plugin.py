"""Build the deterministic Tune WebView2 package from plugin.json + web/."""
from __future__ import annotations

import hashlib
import json
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DIST = ROOT.parent / "dist"


def main() -> int:
    manifest = json.loads((ROOT / "plugin.json").read_text(encoding="utf-8-sig"))
    if manifest["type"] not in ("web", "webview2"):
        raise SystemExit("plugin.json is not a WebView2 manifest")
    output = DIST / f"{manifest['id']}-{manifest['version']}.zip"
    DIST.mkdir(parents=True, exist_ok=True)
    files = [ROOT / "plugin.json"]
    for path in sorted((ROOT / "web").rglob("*")):
        rel = path.relative_to(ROOT).as_posix()
        if path.is_file() and not any(part.startswith(".") for part in path.relative_to(ROOT).parts):
            files.append(path)
    with zipfile.ZipFile(output, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for path in files:
            rel = path.relative_to(ROOT).as_posix()
            info = zipfile.ZipInfo(rel, date_time=(2026, 12, 24, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o100644 << 16
            info.create_system = 0
            archive.writestr(info, path.read_bytes(), compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    with zipfile.ZipFile(output) as archive:
        bad = archive.testzip()
        if bad:
            raise SystemExit(f"CRC failure: {bad}")
        packed = archive.infolist()
        expanded = sum(i.file_size for i in packed)
        if len(packed) > 1024 or expanded > 128 * 1024 * 1024:
            raise SystemExit("Archive exceeds Tune's WebView2 package limits")
        names = archive.namelist()
        if "plugin.json" not in names or manifest["web"]["entry"] not in names:
            raise SystemExit("Archive is missing its manifest or entry document")
        digest = hashlib.sha256(output.read_bytes()).hexdigest()
        print(f"{output}")
        print(f"bytes={output.stat().st_size} entries={len(packed)} expanded={expanded} sha256={digest}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
