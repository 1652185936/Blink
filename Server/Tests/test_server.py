"""Isolated loopback fixture. Never deploy the Tests directory."""

import json
from pathlib import Path
import secrets
import sys
from tempfile import TemporaryDirectory
from time import time
from urllib.parse import parse_qs
from wsgiref.simple_server import make_server, WSGIRequestHandler

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from blink import Blink


class QuietHandler(WSGIRequestHandler):
    def log_message(self, *args):
        pass


def run():
    with TemporaryDirectory(prefix="blink-test-") as tmp:
        outbox = {}
        now = int(time())
        app = Blink(Path(tmp) / "test.db", secrets.token_bytes(32), outbox.__setitem__, lambda: now)
        running = True
        offline = False

        def fixture(env, start_response):
            nonlocal now, running, offline
            route = env["REQUEST_METHOD"], env["PATH_INFO"]
            if offline and route[1].startswith("/v1/"):
                start_response("503 Service Unavailable", [("Content-Type", "application/json")])
                return [b'{"error":"offline"}']
            if route == ("POST", "/v1/auth/code"):
                now += 61  # Allow repeated test logins without waiting for resend cooldown.
            if route == ("GET", "/_test/outbox"):
                email = parse_qs(env["QUERY_STRING"]).get("email", [""])[0].strip().lower()
                payload = {"code": outbox.pop(email, None)}
            elif route == ("POST", "/_test/stop"):
                running, payload = False, {"ok": True}
            elif route in (("POST", "/_test/online"), ("POST", "/_test/offline")):
                offline = route[1].endswith("/offline")
                payload = {"ok": True}
            else:
                return app(env, start_response)
            start_response("200 OK", [("Content-Type", "application/json"), ("Cache-Control", "no-store")])
            return [json.dumps(payload).encode()]

        with make_server("127.0.0.1", 0, fixture, handler_class=QuietHandler) as server:
            print(f"http://127.0.0.1:{server.server_port}", flush=True)
            while running:
                server.handle_request()


if __name__ == "__main__":
    run()
