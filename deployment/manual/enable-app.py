"""Activate a private production App from the verified release directory, as root."""
import base64
from hashlib import sha256
import hmac
import http.client
import json
import os
from pathlib import Path
import re
import shutil
import subprocess as sp
import sys
import tempfile
import time
from urllib.parse import parse_qs, urlsplit
import uuid

from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import padding

BASE = Path("/opt/devshield")
SECRETS = BASE / "secrets"
GITHUB = SECRETS / "github.env"
PEM = SECRETS / "github.pem"
REGISTRATION = SECRETS / "registration.key"
PENDING = SECRETS / "registration.pending"
OVERRIDE = Path("https.yaml")


def require(condition):
    if not condition:
        raise ValueError()


def private_file(path, data):
    with path.open("xb") as file:
        file.write(data)
        file.flush()
        os.fsync(file.fileno())


def request(host, method, path, headers=None, data=None):
    connection = http.client.HTTPSConnection(host, timeout=15)
    try:
        connection.request(method, path, data, headers or {})
        result = connection.getresponse()
        return result.status, result.headers, result.read(131072)
    finally:
        connection.close()


def github(path, jwt=None):
    headers = {"User-Agent": "DevShield-Registration", "Accept": "application/vnd.github+json"}
    if jwt:
        headers["Authorization"] = "Bearer " + jwt
    status, _, data = request("api.github.com", "GET" if jwt else "POST", path, headers)
    require(status == (200 if jwt else 201))
    return data


def token(app):
    def encode(value):
        return base64.urlsafe_b64encode(value).rstrip(b"=")
    now = int(time.time())
    claims = json.dumps(dict(iss=str(app["id"]), iat=now - 30, exp=now + 240)).encode()
    message = encode(b'{"alg":"RS256","typ":"JWT"}') + b"." + encode(claims)
    key = serialization.load_pem_private_key(app["pem"].encode(), password=None)
    return (message + b"." + encode(key.sign(message, padding.PKCS1v15(), hashes.SHA256()))).decode()


def validate(app, owner, slug, host):
    require(app["owner"]["login"].lower() == owner.lower() and app["slug"] == slug)
    require(re.fullmatch("[a-z0-9-]{1,34}", slug) and type(app["id"]) is int and app["id"] > 0)
    require(app["external_url"].rstrip("/") == "https://" + host)
    require({"pull_request", "workflow_run", "push"} <= set(app["events"]))
    permissions = dict(contents="read", pull_requests="read", actions="read", checks="write")
    require({k: v for k, v in app["permissions"].items() if k != "metadata"} == permissions)


def config(app):
    values = dict(APP_ID=str(app["id"]), APP_SLUG=app["slug"], APP_CLIENT_ID=app["client_id"],
                  APP_CLIENT_SECRET=app["client_secret"], WEBHOOK_SECRET=app["webhook_secret"])
    for value in values.values():
        require(re.fullmatch(r"[a-zA-Z0-9_+=./-]{1,256}", value))
    require(len(values["WEBHOOK_SECRET"]) >= 20 and len(values["APP_CLIENT_SECRET"]) >= 20)
    return "".join(f"{k}={v}\n" for k, v in values.items()).encode() + b"PUBLISH_CHECKS=false\n"


def compose(enable):
    dc = ["docker", "compose", "--env-file", BASE / ".env", "--env-file", SECRETS / "runtime.env"]
    if enable:
        dc += ["--env-file", GITHUB]
    dc += ["-f", "compose.yaml"]
    if enable:
        dc += ["-f", OVERRIDE]
    for args in (["config", "--quiet"], ["up", "-d", "--no-build", "--no-deps", "api"]):
        sp.run(dc + args, check=True, capture_output=True, env={"PATH": "/usr/sbin:/usr/bin:/sbin:/bin"})
    sp.run(["bash", "verify.sh", "api"], check=True)


def smoke(host, app):
    status, headers, _ = request(host, "GET", "/api/v1/auth/github")
    require(status == 302)
    redirect = urlsplit(headers["Location"])
    args = parse_qs(redirect.query)
    require(redirect.netloc == "github.com" and redirect.scheme == "https")
    require(args["client_id"] == [app["client_id"]] and args["code_challenge_method"] == ["S256"])
    require(args["redirect_uri"] == [f"https://{host}/api/v1/auth/github/callback"])
    cookie = headers["Set-Cookie"].lower()
    require("secure" in cookie and "httponly" in cookie and "samesite=lax" in cookie)
    body = b"{}"
    digest = hmac.new(app["webhook_secret"].encode(), body, sha256).hexdigest()
    for signature, expected in [(None, 401), ("0" * 64, 401), (digest, 202)]:
        hook = {"X-GitHub-Event": "ping", "X-GitHub-Delivery": str(uuid.uuid4()), "Content-Type": "application/json"}
        if signature:
            hook["X-Hub-Signature-256"] = "sha256=" + signature
        require(request(host, "POST", "/api/webhooks/github", hook, body)[0] == expected)


def enable(owner, slug, ciphertext_hash):
    global stage
    os.umask(0o077)
    require(os.getuid() == 0 and Path.cwd().parent == BASE / "backend")
    require(not GITHUB.exists() and not PEM.exists())
    require(SECRETS.stat().st_uid == 0 and SECRETS.stat().st_mode & 0o777 == 0o700)
    host = Path("public-host").read_text().strip()
    require(re.fullmatch(r"[a-z0-9.-]+", host))
    require(request(host, "GET", "/health")[2] == b"Healthy")
    require(request(host, "GET", "/api/v1/auth/github")[0] == 503)
    sp.run(["bash", "verify.sh", "api"], check=True)
    updated = Path(__file__).with_name("https.yaml").read_bytes()
    require(b"APP_SLUG:?" in updated)
    backup = Path(tempfile.mkdtemp(prefix="github-", dir=BASE / "backups"))
    shutil.copy2(OVERRIDE, backup)
    if not PENDING.exists():
        stage = "registration decryption"
        encrypted = Path(__file__).with_name("registration.enc").read_bytes()
        require(sha256(encrypted).hexdigest() == ciphertext_hash)
        private = serialization.load_pem_private_key(REGISTRATION.read_bytes(), password=None)
        code = private.decrypt(encrypted, padding.OAEP(
            mgf=padding.MGF1(hashes.SHA256()), algorithm=hashes.SHA256(), label=None)).decode("ascii")
        require(re.fullmatch("[a-zA-Z0-9_-]{16,200}", code))
        stage = "GitHub manifest conversion"
        private_file(PENDING, github("/app-manifests/" + code + "/conversions"))
    stage = "new App identity, permission and webhook checks"
    app = json.loads(PENDING.read_bytes())
    jwt = token(app)
    identity = json.loads(github("/app", jwt))
    require(identity["id"] == app["id"] and identity["client_id"] == app["client_id"])
    validate(identity, owner, slug, host)
    require(app["slug"] == slug)
    hook = json.loads(github("/app/hook/config", jwt))
    require(hook["url"] == "https://" + host + "/api/webhooks/github")
    require(str(hook["insecure_ssl"]) == "0" and hook["content_type"] == "json")
    settings = config(app)
    stage = "secret installation"
    try:
        private_file(GITHUB, settings)
        private_file(PEM, app["pem"].encode())
        PEM.chmod(0o400)
        os.chown(PEM, 1654, -1)
        OVERRIDE.write_bytes(updated)
        stage = "API activation"
        compose(True)
        stage = "OAuth redirect, cookie and signed ping checks"
        smoke(host, app)
    except Exception:
        failed = stage
        stage = "API rollback"
        shutil.copy2(backup / OVERRIDE, OVERRIDE)
        compose(False)
        for path in (PEM, GITHUB):
            if path.exists():
                path.rename(backup / path.name)
        stage = failed + " (API reverted)"
        raise
    stage = "temporary registration key retirement"
    REGISTRATION.unlink()
    PENDING.unlink()
    (BASE / "backend/registration.pub").unlink()
    print("Production App active. OAuth redirect and secure state cookie verified. Ping tests 401/401/202. Checks off.")


if __name__ == "__main__":
    stage = "preflight"
    try:
        enable(*sys.argv[1:])
    except Exception:
        sys.exit("Stopped during " + stage + ". Keep root-only recovery files.")
