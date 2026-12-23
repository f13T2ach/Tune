"""Save a full-resolution PNG of Tune's currently visible WebView2 surface."""
import base64
import json
import sys
from pathlib import Path

from tune_mcp_client import TuneMcp

out = Path(sys.argv[1]).resolve()
client = TuneMcp()
response = client.call("webview_devtools_call", {
    "method": "Page.captureScreenshot",
    "parametersJson": json.dumps({"format": "png", "fromSurface": True, "captureBeyondViewport": False}),
})
if "data" not in response:
    raise SystemExit(f"Screenshot failed: {response}")
out.parent.mkdir(parents=True, exist_ok=True)
out.write_bytes(base64.b64decode(response["data"]))
print(f"{out} {out.stat().st_size} bytes")
