"""Dev server: serve src/Assets and proxy /api/* to the in-game DashboardWeb server.

Usage: python -B tools/devserver.py [--port 8850] [--api http://127.0.0.1:18440]
"""
from __future__ import annotations

import argparse
import http.server
import socketserver
import urllib.error
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1] / "src" / "Assets"
API = "http://127.0.0.1:18440"


class Handler(http.server.SimpleHTTPRequestHandler):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=str(ROOT), **kwargs)

    def log_message(self, fmt, *args):
        print("[dev]", fmt % args)

    def do_GET(self):
        if self.path.startswith("/api/"):
            self.proxy()
            return
        super().do_GET()

    def proxy(self):
        url = API + self.path
        try:
            with urllib.request.urlopen(url, timeout=20) as response:
                body = response.read()
                self.send_response(response.status)
                self.send_header("Content-Type", response.headers.get("Content-Type", "application/json"))
                self.send_header("Content-Length", str(len(body)))
                self.send_header("Cache-Control", "no-store")
                self.end_headers()
                self.wfile.write(body)
        except urllib.error.HTTPError as exc:
            body = exc.read()
            self.send_response(exc.code)
            self.send_header("Content-Type", exc.headers.get("Content-Type", "text/plain"))
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Retry-After", exc.headers.get("Retry-After", "1"))
            self.end_headers()
            self.wfile.write(body)
        except Exception as exc:  # noqa: BLE001
            message = str(exc).encode("utf-8", "replace")
            self.send_response(502)
            self.send_header("Content-Type", "text/plain; charset=utf-8")
            self.send_header("Content-Length", str(len(message)))
            self.end_headers()
            self.wfile.write(message)


class ThreadingServer(socketserver.ThreadingMixIn, http.server.HTTPServer):
    daemon_threads = True
    allow_reuse_address = True


def main() -> int:
    global API
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=8850)
    parser.add_argument("--api", default=API)
    args = parser.parse_args()
    API = args.api.rstrip("/")

    with ThreadingServer(("127.0.0.1", args.port), Handler) as httpd:
        print(f"[dev] serving {ROOT} on http://127.0.0.1:{args.port}/ (api -> {API})")
        httpd.serve_forever()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
