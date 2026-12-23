"""Small dependency-free client for Tune's loopback Streamable-HTTP MCP server.

Usage:
  python tune_mcp_client.py list
  python tune_mcp_client.py call plugins_list
  python tune_mcp_client.py call plugin_install '{"packagePath":"D:\\abs\\plugin.zip"}'
"""
from __future__ import annotations

import json
import sys
import urllib.error
import urllib.request


class TuneMcp:
    def __init__(self, url: str = "http://127.0.0.1:37821/mcp"):
        self.url = url
        self.session: str | None = None
        self.next_id = 0
        self.request("initialize", {
            "protocolVersion": "2025-03-26",
            "capabilities": {},
            "clientInfo": {"name": "TunePluginBuilder", "version": "1.0"},
        })
        self.notify("notifications/initialized")

    def _post(self, payload: dict) -> tuple[int, str]:
        headers = {
            "Content-Type": "application/json",
            "Accept": "application/json, text/event-stream",
        }
        if self.session:
            headers["Mcp-Session-Id"] = self.session
        req = urllib.request.Request(
            self.url,
            data=json.dumps(payload, ensure_ascii=False).encode("utf-8"),
            headers=headers,
            method="POST",
        )
        try:
            with urllib.request.urlopen(req, timeout=180) as response:
                if response.headers.get("Mcp-Session-Id"):
                    self.session = response.headers["Mcp-Session-Id"]
                return response.status, response.read().decode("utf-8", errors="replace")
        except urllib.error.HTTPError as exc:
            body = exc.read().decode("utf-8", errors="replace")
            raise RuntimeError(f"HTTP {exc.code}: {body}") from exc

    @staticmethod
    def _decode(body: str) -> dict:
        if not body.strip():
            return {}
        if body.lstrip().startswith("{"):
            return json.loads(body)
        messages = []
        for line in body.splitlines():
            if line.startswith("data:"):
                data = line[5:].strip()
                if data:
                    messages.append(json.loads(data))
        if not messages:
            raise RuntimeError(f"Unrecognised MCP response: {body!r}")
        return messages[-1]

    def request(self, method: str, params: dict | None = None) -> dict:
        self.next_id += 1
        payload = {"jsonrpc": "2.0", "id": self.next_id, "method": method}
        if params is not None:
            payload["params"] = params
        _, body = self._post(payload)
        decoded = self._decode(body)
        if "error" in decoded:
            raise RuntimeError(json.dumps(decoded["error"], ensure_ascii=False))
        return decoded.get("result", {})

    def notify(self, method: str, params: dict | None = None) -> None:
        payload = {"jsonrpc": "2.0", "method": method}
        if params is not None:
            payload["params"] = params
        self._post(payload)

    def call(self, name: str, arguments: dict | None = None) -> dict:
        result = self.request("tools/call", {"name": name, "arguments": arguments or {}})
        if result.get("isError"):
            raise RuntimeError(json.dumps(result, ensure_ascii=False))
        content = result.get("content", [])
        if not content:
            return result
        text = content[0].get("text", "")
        try:
            return json.loads(text)
        except json.JSONDecodeError:
            return {"unparsed": text, "result": result}


def main() -> int:
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    client = TuneMcp()
    if sys.argv[1] == "list":
        print(json.dumps(client.request("tools/list"), ensure_ascii=False, indent=2))
    elif sys.argv[1] == "call" and len(sys.argv) > 2:
        raw_args = sys.argv[3] if len(sys.argv) > 3 else "{}"
        args = json.loads(open(raw_args[1:], encoding="utf-8-sig").read() if raw_args.startswith("@") else raw_args)
        print(json.dumps(client.call(sys.argv[2], args), ensure_ascii=False, indent=2))
    else:
        print(__doc__)
        return 2
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
