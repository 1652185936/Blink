from base64 import b64decode
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha256
from io import BytesIO
import json
import os
from pathlib import Path
import secrets
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from blink import Blink, CODE_LIFETIME, SESSION_LIFETIME, smtp_sender


EMAIL = "a@example.test"
PNG = b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
HASH = sha256(PNG).hexdigest()
IMAGE = "/v1/images/" + HASH
NOTE = {
    "id": "测试", "createdUtc": "2026-12-05T10:11:12.1234567Z", "title": "", "body": "测试\n正文",
    "day": "2026-12-07", "time": "16:00", "deletedUtc": None, "steps": [{"text": "步骤", "done": False}],
    "done": True, "important": False, "archived": False, "photos": [HASH],
    "files": [{"id": "b" * 64, "name": "文档.pdf", "device": "Windows"}]
}


class ApiTest(unittest.TestCase):
    def setUp(self):
        path = self.enterContext(TemporaryDirectory())
        self.now, self.outbox = 1800000000, {}
        self.api = Blink(Path(path) / "test.db", secrets.token_bytes(32),
                         self.outbox.__setitem__, lambda: self.now)

    def call(self, method, path, data=None, token="", status=200):
        body = data if isinstance(data, bytes) else json.dumps(data).encode()
        route, _, query = path.partition("?")
        env = {"REQUEST_METHOD": method, "PATH_INFO": route, "QUERY_STRING": query,
               "HTTP_AUTHORIZATION": "Bearer " + token, "REMOTE_ADDR": "127.0.0.1",
               "CONTENT_LENGTH": str(len(body)), "wsgi.input": BytesIO(body)}
        response = {}
        def start_response(code, headers):
            response.update(dict(headers), status=int(code.split()[0]))
        result = b"".join(self.api(env, start_response))
        self.assertEqual(response["Cache-Control"], "no-store")
        self.assertIn(response["status"], status if isinstance(status, tuple) else (status,), path)
        if response["Content-Type"] == "image/png":
            return result
        result = json.loads(result)
        if response["status"] != 200:
            self.assertEqual(set(result), {"error"})
        return result

    def code(self, email=EMAIL):
        self.assertEqual(self.call("POST", "/v1/auth/code", {"email": email}), {"ok": True})
        return self.outbox[email.lower()]

    def login(self, email=EMAIL):
        self.now += 61
        return self.call("POST", "/v1/auth/verify",
                         {"email": email, "device": "笔记本", "code": self.code(email)})

    def test_code_protection(self):
        with patch("blink.secrets.randbelow", return_value=1):
            code = self.code()
        self.assertEqual(code, "000001")
        self.call("GET", "/_test/outbox?email=" + EMAIL, status=401)
        self.call("POST", "/v1/auth/code", {"email": EMAIL.upper()}, status=429)
        form = {"email": EMAIL, "device": "设备", "code": "000002"}
        for _ in range(5):
            self.call("POST", "/v1/auth/verify", form, status=401)
        self.call("POST", "/v1/auth/verify", dict(form, code=code), status=401)
        self.now += 61
        form["code"] = self.code()
        self.now += CODE_LIFETIME
        self.call("POST", "/v1/auth/verify", form, status=401)
        self.login()
        self.call("POST", "/v1/auth/verify", dict(form, code=self.outbox[EMAIL]), status=401)

    def test_mail_failure_does_not_expose_code(self):
        def fail(email, code):
            self.outbox[email] = code
            raise OSError("failure " + code)
        self.api.send_code = fail
        error = self.call("POST", "/v1/auth/code", {"email": EMAIL}, status=503)
        self.assertNotIn(self.outbox[EMAIL], error["error"])
        self.call("POST", "/v1/auth/verify",
                  {"email": EMAIL, "device": "Windows", "code": self.outbox[EMAIL]}, status=401)

    def test_tls_mail_adapter(self):
        config = dict(BLINK_SMTP_HOST="smtp.example.test", BLINK_SMTP_USER=EMAIL, BLINK_SMTP_PASSWORD="fake")
        for mode, client in (("ssl", "SMTP_SSL"), ("starttls", "SMTP")):
            with patch.dict(os.environ, dict(config, BLINK_SMTP_MODE=mode)), patch("blink.smtplib." + client) as smtp:
                smtp_sender()(EMAIL, "012345")
                conn = smtp.return_value
                if mode == "starttls":
                    self.assertEqual(conn.method_calls[0][0], "starttls")
                else:
                    self.assertTrue(smtp.call_args.kwargs["context"].check_hostname)
                conn.login.assert_called_once_with(EMAIL, "fake")
                self.assertIn("012345", conn.send_message.call_args.args[0].get_content())

    def test_profile_devices_and_expiry(self):
        a, b = self.login(EMAIL.upper()), self.login()
        c = self.login("c@example.test")
        self.assertEqual(a["account"], b["account"])
        self.assertEqual(a["account"]["avatar"], "face")
        token = a["token"]
        with self.api.transaction() as db:
            stored = db.execute("SELECT digest FROM sessions WHERE id=?", (a["deviceId"],)).fetchone()[0]
        self.assertEqual(sha256(token.encode()).digest(), stored)
        profile = {"nickname": "阿闪", "avatar": "flight"}
        self.call("PATCH", "/v1/me", dict(profile, avatar="wrong"), token, 400)
        updated = self.call("PATCH", "/v1/me", profile, token)
        self.assertEqual(updated, dict(a["account"], **profile))
        self.assertEqual(self.call("GET", "/v1/me", token=b["token"]), updated)
        self.assertEqual(self.call("GET", "/v1/sync?since=0", token=b["token"]),
                         {"revision": 0, "account": updated})
        devices = self.call("GET", "/v1/devices", token=token)["devices"]
        self.assertEqual({d["id"]: d["current"] for d in devices}, {a["deviceId"]: True, b["deviceId"]: False})
        self.assertTrue(devices[0]["lastSeen"].endswith("Z"))
        self.call("DELETE", "/v1/devices/" + a["deviceId"], token=c["token"])
        for device in (b, a):
            self.call("DELETE", "/v1/devices/" + device["deviceId"], token=token)
            self.call("GET", "/v1/me", token=device["token"], status=401)
        self.now += SESSION_LIFETIME
        self.call("GET", "/v1/devices", token=c["token"], status=401)

    def test_sync_isolation_and_revision(self):
        a, b = self.login()["token"], self.login("b@example.test")["token"]
        invalid = PNG[:-4]
        self.call("PUT", IMAGE, invalid, a, 400)
        self.call("PUT", "/v1/images/" + sha256(invalid).hexdigest(), invalid, a, 400)
        self.call("PUT", IMAGE, PNG, a)
        self.assertEqual(self.call("GET", IMAGE, token=a), PNG)
        self.call("GET", IMAGE, token=b, status=404)
        batch = {"revision": 0, "items": [NOTE]}
        self.call("PUT", "/v1/sync", batch, b, 422)
        self.assertEqual(self.call("PUT", "/v1/sync", batch, a)["revision"], 1)
        self.assertEqual(self.call("GET", "/v1/sync?since=-1", token=a)["items"], [NOTE])
        self.assertEqual(self.call("GET", "/v1/sync?since=-1", token=b)["items"], [])
        self.call("PUT", "/v1/sync", {"revision": 0, "items": None}, a, 409)
        self.call("PUT", "/v1/sync", {"revision": 1, "items": []}, a)
        self.call("GET", IMAGE, token=a, status=404)

    def test_inflight_photos_and_racing_updates(self):
        token = self.login()["token"]
        self.call("PUT", IMAGE, PNG, token)
        def write(index):
            note = {"id": str(index), "createdUtc": NOTE["createdUtc"]}
            return self.call("PUT", "/v1/sync", {"revision": 0, "items": [note]}, token, (200, 409))
        with ThreadPoolExecutor(max_workers=2) as pool:
            results = list(pool.map(write, range(2)))
        self.assertEqual(sum("error" in r for r in results), 1)
        self.assertEqual(self.call("GET", IMAGE, token=token), PNG)
        self.now += 86401
        self.call("PUT", "/v1/sync", {"revision": 1, "items": []}, token)
        self.call("GET", IMAGE, token=token, status=404)

    def test_invalid_snapshots_are_atomic(self):
        token = self.login()["token"]
        bad_file = dict(NOTE["files"][0], name=r"C:\private.pdf")
        for invalid in ([NOTE, NOTE], [dict(NOTE, files=[bad_file])], [dict(NOTE, createdUtc="x")],
                        [dict(NOTE, steps=[{"text": ""}])], [dict(NOTE, files=[dict(bad_file, path="x")])]):
            self.call("PUT", "/v1/sync", {"revision": 0, "items": invalid}, token, 400)
        self.assertEqual(self.call("GET", "/v1/sync", token=token)["revision"], 0)


if __name__ == "__main__":
    unittest.main()
