"""Blink account and revisioned notebook API. Python 3.11+, no runtime dependencies."""

from contextlib import closing, contextmanager
from datetime import date, datetime, timezone
from email.message import EmailMessage
from hashlib import sha256
from http import HTTPStatus
from ipaddress import ip_address
from pathlib import Path
from urllib.parse import parse_qs
from wsgiref.simple_server import make_server
from zlib import crc32
import hmac
import json
import os
import re
import secrets
import smtplib
import sqlite3
import ssl
import time


SCHEMA = """
PRAGMA journal_mode=WAL;
CREATE TABLE IF NOT EXISTS accounts(
    id TEXT PRIMARY KEY, email TEXT UNIQUE NOT NULL, nickname TEXT NOT NULL, avatar TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS notebooks(
    account TEXT PRIMARY KEY REFERENCES accounts(id), revision INTEGER NOT NULL, items TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS sessions(
    id TEXT PRIMARY KEY, account TEXT NOT NULL REFERENCES accounts(id), name TEXT NOT NULL,
    digest BLOB UNIQUE NOT NULL, seen INTEGER NOT NULL, expires INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS by_account ON sessions(account,expires);
CREATE TABLE IF NOT EXISTS challenges(
    email TEXT PRIMARY KEY, nonce TEXT NOT NULL, digest BLOB NOT NULL,
    attempts INTEGER NOT NULL, expires INTEGER NOT NULL, active INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS rate_buckets(
    id BLOB PRIMARY KEY, hits INTEGER NOT NULL, until INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS images(
    account TEXT NOT NULL REFERENCES accounts(id), hash TEXT NOT NULL, png BLOB NOT NULL,
    pending_until INTEGER NOT NULL, PRIMARY KEY(account,hash)
);
"""
CODE_LIFETIME = 600
SESSION_LIFETIME = 30 * 86400
DIGEST = re.compile(r"[0-9a-f]{64}")
TIMESTAMP = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?Z")
NOTE_FIELDS = {"id", "title", "body", "day", "time", "createdUtc", "done", "important",
               "archived", "deletedUtc", "steps", "photos", "files"}


class Problem(Exception):
    def __init__(self, status, text):
        super().__init__(text)
        self.status = status


def require(condition, text="请求格式不正确。", status=400):
    if not condition:
        raise Problem(status, text)


def field(data, key, length=128):
    value = data.get(key)
    require(isinstance(value, str) and 0 < len(value.strip()) <= length and
            value.isprintable(), "请检查输入内容。")
    return value.strip()


def email_of(data):
    email = field(data, "email", 254).lower()
    local, _, domain = email.partition("@")
    require(re.fullmatch(r"[a-z0-9_+.%'-]{1,64}", local) and not local.startswith(".")
            and not local.endswith(".") and ".." not in local and "." in domain
            and all(re.fullmatch(r"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?", part)
                    for part in domain.split(".")), "请输入有效邮箱。")
    return email


def content(env, small=False):
    length = env.get("CONTENT_LENGTH", "")
    require(length.isdigit(), "请提供请求长度。", 411)
    size = int(length)
    if small:
        require(size <= 4096, "账号请求过长。", 413)
    data = env["wsgi.input"].read(size)
    require(len(data) == size, "请求不完整。")
    return data


def request_json(env, small=True):
    try:
        data = json.loads(content(env, small).decode("utf-8"))
        require(isinstance(data, dict))
        return data
    except (ValueError, RecursionError):
        raise Problem(400, "无法读取 JSON。") from None


def utc(seconds):
    return datetime.fromtimestamp(seconds, timezone.utc).isoformat().replace("+00:00", "Z")


def check_image(data, digest):
    """Verify PNG framing, chunk checksums and content address without decoding pixel data."""
    error = "图片格式或校验值无效。"
    require(data.startswith(b"\x89PNG\r\n\x1a\n") and sha256(data).hexdigest() == digest, error)
    view = memoryview(data)
    pos, has_data = 8, False
    while pos + 12 <= len(data):
        size = int.from_bytes(view[pos:pos+4], "big")
        kind = data[pos+4:pos+8]
        end = pos + 8 + size
        require(end + 4 <= len(data) and crc32(view[pos+4:end]) == int.from_bytes(view[end:end+4], "big"), error)
        if pos == 8:
            require(kind == b"IHDR" and size == 13, error)
        elif kind == b"IDAT" and size:
            has_data = True
        elif kind == b"IEND":
            require(has_data and size == 0 and end + 4 == len(data), error)
            return
        pos = end + 4
    raise Problem(400, error)


def validate_notes(items):
    """Validate the shared wire model; local paths and host preferences stay on the device."""
    require(isinstance(items, list), "缺少记录列表。")
    ids, photos = set(), set()
    for note in items:
        require(isinstance(note, dict) and note.keys() <= NOTE_FIELDS)
        key = field(note, "id")
        require(key == note["id"] and key not in ids, "记录编号重复或无效。")
        ids.add(key)
        for name in ("title", "body"):
            require(isinstance(note.setdefault(name, ""), str))
        for name in ("done", "important", "archived"):
            require(isinstance(note.setdefault(name, False), bool))
        for name in ("photos", "files", "steps"):
            require(isinstance(note.setdefault(name, []), list))
        for name in ("createdUtc", "deletedUtc"):
            value = note.get(name)
            if name == "deletedUtc" and value is None:
                continue
            require(isinstance(value, str) and TIMESTAMP.fullmatch(value), "请检查记录时间。")
            try:
                datetime.fromisoformat(value)
            except ValueError:
                raise Problem(400, "请检查记录时间。") from None
        if note.get("day") is not None:
            try:
                require(date.fromisoformat(note["day"]).isoformat() == note["day"])
            except (ValueError, TypeError):
                raise Problem(400, "请检查日期。") from None
        if note.get("time") is not None:
            require(isinstance(note["time"], str) and re.fullmatch(r"(?:[01][0-9]|2[0-3]):[0-5][0-9]",
                    note["time"]), "请检查具体时间。")
        for step in note["steps"]:
            require(isinstance(step, dict) and step.keys() <= {"text", "done"}
                    and isinstance(step.get("text"), str) and step["text"].strip()
                    and isinstance(step.setdefault("done", False), bool), "子任务格式不正确。")
        for digest in note["photos"]:
            require(isinstance(digest, str) and DIGEST.fullmatch(digest), "图片编号无效。")
            photos.add(digest)
        file_ids = set()
        for reference in note["files"]:
            require(isinstance(reference, dict) and reference.keys() == {"id", "name", "device"})
            fid = reference["id"]
            require(isinstance(fid, str) and DIGEST.fullmatch(fid) and fid not in file_ids,
                    "文件编号重复或无效。")
            file_ids.add(fid)
            for name in ("name", "device"):
                value = reference[name]
                require(isinstance(value, str) and value.strip() and value not in (".", "..")
                        and not re.search(r'[\x00-\x1f<>:"/\\|?*]', value), "请检查文件名和设备名称。")
    return photos


class Blink:
    def __init__(self, database, secret, send_code, clock=time.time, trust_proxy=False):
        if len(secret) < 32:
            raise ValueError("BLINK_SECRET must contain at least 32 random bytes")
        self.database = Path(database)
        self.database.parent.mkdir(parents=True, exist_ok=True)
        self.secret = secret
        self.send_code = send_code
        self.clock = clock
        self.trust_proxy = trust_proxy
        with closing(sqlite3.connect(self.database)) as db:
            db.executescript(SCHEMA)

    @contextmanager
    def transaction(self):
        with closing(sqlite3.connect(self.database, timeout=10, isolation_level=None)) as db:
            db.row_factory = sqlite3.Row
            db.execute("PRAGMA foreign_keys=ON")
            with db:
                db.execute("BEGIN IMMEDIATE")
                yield db

    def digest(self, text):
        return hmac.digest(self.secret, text.encode("utf-8"), "sha256")

    def rate(self, db, key, maximum, period, now):
        ident = self.digest(key)
        row = db.execute("SELECT hits,until FROM rate_buckets WHERE id=?", (ident,)).fetchone()
        if row and row["until"] > now:
            require(row["hits"] < maximum, "请求过于频繁，请稍后重试。", 429)
            db.execute("UPDATE rate_buckets SET hits=hits+1 WHERE id=?", (ident,))
        else:
            db.execute("INSERT OR REPLACE INTO rate_buckets VALUES(?,1,?)", (ident, now+period))

    def challenge(self, data, address, now):
        email = email_of(data)
        nonce = secrets.token_hex(16)
        code = f"{secrets.randbelow(1000000):06d}"
        digest = self.digest(f"code:{email}:{nonce}:{code}")
        with self.transaction() as db:
            db.execute("DELETE FROM rate_buckets WHERE until<=?", (now,))
            db.execute("DELETE FROM challenges WHERE expires<=?", (now,))
            db.execute("DELETE FROM sessions WHERE expires<=?", (now,))
            self.rate(db, "email:"+email, 1, 60, now)
            self.rate(db, "delivery:"+email, 10, 3600, now)
            self.rate(db, "send:"+address, 20, 600, now)
            db.execute("INSERT OR REPLACE INTO challenges VALUES(?,?,?,5,?,0)",
                       (email, nonce, digest, now+CODE_LIFETIME))
        # Release SQLite before network I/O. Only the newest delivered challenge is usable.
        try:
            self.send_code(email, code)
        except Exception:
            with self.transaction() as db:
                db.execute("DELETE FROM challenges WHERE email=? AND nonce=?", (email, nonce))
            raise Problem(503, "验证码发送失败，请稍后重试。") from None
        with self.transaction() as db:
            db.execute("UPDATE challenges SET active=1 WHERE email=? AND nonce=?", (email, nonce))
        return {"ok": True}

    def verify(self, data, address, now):
        email = email_of(data)
        device = field(data, "device")
        code = data.get("code")
        require(isinstance(code, str) and re.fullmatch("[0-9]{6}", code), "请输入六位验证码。")
        with self.transaction() as db:
            self.rate(db, "verify:"+address, 100, 600, now)
            row = db.execute("SELECT * FROM challenges WHERE email=? AND active=1 "
                             "AND expires>? AND attempts>0", (email, now)).fetchone()
            if row:
                digest = self.digest(f"code:{email}:{row['nonce']}:{code}")
                if hmac.compare_digest(digest, row["digest"]):
                    db.execute("DELETE FROM challenges WHERE email=?", (email,))
                    account = db.execute("SELECT * FROM accounts WHERE email=?", (email,)).fetchone()
                    if not account:
                        uid = secrets.token_hex(16)
                        db.execute("INSERT INTO accounts VALUES(?,?,?,?)",
                                   (uid, email, "闪记用户", "face"))
                        db.execute("INSERT INTO notebooks VALUES(?,0,'[]')", (uid,))
                        account = db.execute("SELECT * FROM accounts WHERE id=?", (uid,)).fetchone()
                    token, device_id = secrets.token_urlsafe(32), secrets.token_hex(16)
                    db.execute("INSERT INTO sessions VALUES(?,?,?,?,?,?)",
                               (device_id, account["id"], device, sha256(token.encode()).digest(),
                                now, now+SESSION_LIFETIME))
                    return {"token": token, "deviceId": device_id, "account": dict(account)}
                db.execute("UPDATE challenges SET attempts=attempts-1 WHERE email=?", (email,))
        # Raise after committing the consumed attempt.
        raise Problem(401, "验证码不正确或已失效。")

    def session(self, db, auth, now):
        match = re.fullmatch(r"Bearer ([a-zA-Z0-9_-]{43})", auth)
        require(match, "请先登录。", 401)
        row = db.execute("SELECT id,account,seen FROM sessions WHERE digest=? AND expires>?",
                         (sha256(match[1].encode()).digest(), now)).fetchone()
        require(row, "登录已失效，请重新登录。", 401)
        if now-row["seen"] >= 60:
            db.execute("UPDATE sessions SET seen=? WHERE id=?", (now, row["id"]))
        return row["account"], row["id"]

    def sync(self, db, uid, account, method, query, data, now):
        row = db.execute("SELECT revision FROM notebooks WHERE account=?", (uid,)).fetchone()
        revision = row["revision"]
        if method == "GET":
            since = parse_qs(query).get("since", ["-1"])[0]
            result = {"revision": revision, "account": account}
            if since != str(revision):
                items = db.execute("SELECT items FROM notebooks WHERE account=?", (uid,)).fetchone()[0]
                result["items"] = json.loads(items)
            return result
        require(method == "PUT", "请求方法不正确。", 405)
        require(type(data.get("revision")) is int and revision == data["revision"],
                "其他设备已同步，请获取最新记录。", 409)
        wanted = validate_notes(data.get("items"))
        stored = dict(db.execute("SELECT hash,pending_until FROM images WHERE account=?", (uid,)))
        require(wanted.issubset(stored), "请先上传缺少的图片。", 422)
        # Protect uploads from another in-progress client. Retired references are removed on commit.
        db.executemany("UPDATE images SET pending_until=0 WHERE account=? AND hash=?",
                       ((uid, key) for key in wanted if stored[key]))
        db.executemany("DELETE FROM images WHERE account=? AND hash=?",
                       ((uid, key) for key, pending in stored.items() if key not in wanted and pending<=now))
        db.execute("UPDATE notebooks SET items=?,revision=revision+1 WHERE account=?",
                   (json.dumps(data["items"], ensure_ascii=False, separators=(",", ":"), allow_nan=False), uid))
        return {"revision": revision+1, "account": account}

    def dispatch(self, env):
        method, path = env["REQUEST_METHOD"], env["PATH_INFO"]
        address = env.get("REMOTE_ADDR", "")
        if self.trust_proxy and address in ("127.0.0.1", "::1") and env.get("HTTP_X_REAL_IP"):
            address = str(ip_address(env["HTTP_X_REAL_IP"]))
        now = int(self.clock())
        if method == "POST" and path == "/v1/auth/code":
            return self.challenge(request_json(env), address, now)
        if method == "POST" and path == "/v1/auth/verify":
            return self.verify(request_json(env), address, now)
        image = re.fullmatch("/v1/images/([0-9a-f]{64})", path)
        auth = env.get("HTTP_AUTHORIZATION", "")
        if method in ("PATCH", "PUT"):
            # Authenticate before receiving a potentially large file, then re-check inside the write.
            with self.transaction() as db:
                self.session(db, auth, now)
            if image:
                data = content(env)
                check_image(data, image[1])
            else:
                data = request_json(env, small=path != "/v1/sync")
        with self.transaction() as db:
            now = int(self.clock())
            uid, current = self.session(db, auth, now)
            if image and method in ("GET", "PUT"):
                if method == "PUT":
                    db.execute("INSERT INTO images VALUES(?,?,?,?) ON CONFLICT(account,hash) "
                               "DO UPDATE SET pending_until=excluded.pending_until",
                               (uid, image[1], data, now+86400))
                    return {"ok": True}
                found = db.execute("SELECT png FROM images WHERE account=? AND hash=?",
                                   (uid, image[1])).fetchone()
                require(found, "找不到图片。", 404)
                return found["png"]
            if path == "/v1/devices" and method == "GET":
                devices = db.execute("SELECT id,name,seen FROM sessions WHERE account=? AND expires>? "
                                     "ORDER BY seen DESC,id", (uid, now))
                return {"devices": [{"id": d["id"], "name": d["name"], "current": current == d["id"],
                                     "lastSeen": utc(d["seen"])} for d in devices]}
            device = re.fullmatch("/v1/devices/([0-9a-f]{32})", path)
            if device and method == "DELETE":
                db.execute("DELETE FROM sessions WHERE id=? AND account=?", (device[1], uid))
                return {"ok": True}
            if path == "/v1/me" and method == "PATCH":
                nickname = field(data, "nickname", 64)
                require(data.get("avatar") in ("face", "flight", "acorn"), "请选择有效头像。")
                db.execute("UPDATE accounts SET nickname=?, avatar=? WHERE id=?",
                           (nickname, data["avatar"], uid))
            account = dict(db.execute("SELECT * FROM accounts WHERE id=?", (uid,)).fetchone())
            if path == "/v1/me" and method in ("GET", "PATCH"):
                return account
            if path == "/v1/sync":
                return self.sync(db, uid, account, method, env.get("QUERY_STRING", ""),
                                 data if method == "PUT" else None, now)
        raise Problem(404, "未找到该接口。")

    def __call__(self, env, start_response):
        try:
            value = self.dispatch(env)
            status = 200
        except Problem as problem:
            status, value = problem.status, {"error": str(problem)}
        except (ValueError, RecursionError):
            status, value = 400, {"error": "请求内容无效。"}
        except Exception:
            status, value = 500, {"error": "服务暂不可用，请稍后重试。"}
        binary = isinstance(value, bytes)
        payload = value if binary else json.dumps(value, ensure_ascii=False, separators=(",", ":")).encode()
        start_response(f"{status} {HTTPStatus(status).phrase}", [
            ("Content-Type", "image/png" if binary else "application/json; charset=utf-8"),
            ("Content-Length", str(len(payload))), ("Cache-Control", "no-store"),
            ("X-Content-Type-Options", "nosniff")])
        return [payload]


def smtp_sender():
    host = os.environ["BLINK_SMTP_HOST"]
    mode = os.environ.get("BLINK_SMTP_MODE", "ssl")
    if mode not in ("ssl", "starttls"):
        raise ValueError("BLINK_SMTP_MODE must be ssl or starttls")
    port = int(os.environ.get("BLINK_SMTP_PORT", "465" if mode == "ssl" else "587"))
    user, password = os.environ["BLINK_SMTP_USER"], os.environ["BLINK_SMTP_PASSWORD"]
    sender = os.environ.get("BLINK_SMTP_FROM") or user

    def deliver(email, code):
        message = EmailMessage()
        message["From"], message["To"] = sender, email
        message["Subject"] = "闪记 Blink 登录验证码"
        message.set_content(f"你的闪记验证码为 {code}，10 分钟内有效。请勿分享。\n若非本人操作，请忽略此邮件。")
        context = ssl.create_default_context()
        connection = (smtplib.SMTP_SSL(host, port, timeout=15, context=context)
                      if mode == "ssl" else smtplib.SMTP(host, port, timeout=15))
        with connection:
            if mode == "starttls":
                connection.starttls(context=context)
            connection.login(user, password)
            connection.send_message(message)

    return deliver


def from_env():
    return Blink(os.environ["BLINK_DB"], os.environ["BLINK_SECRET"].encode(),
                 smtp_sender(), trust_proxy=os.environ.get("BLINK_TRUST_PROXY") == "1")


if __name__ == "__main__":
    with make_server("127.0.0.1", int(os.environ.get("BLINK_PORT", "8721")), from_env()) as server:
        server.serve_forever()
