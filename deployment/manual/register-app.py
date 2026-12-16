"""Operator workstation. Send only an encrypted, short-lived GitHub manifest code to staging."""
import hashlib
from html import escape
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import sys
import tempfile
import time
from urllib.parse import parse_qs, urlsplit

SSH = ["ssh", "-oBatchMode=yes", "-oStrictHostKeyChecking=yes", "devshield-vps"]


def manifest(host, name, port):
    if not re.fullmatch(r"[a-z0-9.-]+", host) or not re.fullmatch(r"[\w-]{1,34}", name, re.ASCII):
        raise ValueError()
    origin = "https://" + host
    return dict(name=name, public=False, url=origin,
                redirect_url=f"http://127.0.0.1:{port}/finish",
                callback_urls=[origin + "/api/v1/auth/github/callback"],
                hook_attributes=dict(url=origin + "/api/webhooks/github", active=True),
                setup_url=origin + "/api/v1/github/setup", setup_on_update=False,
                request_oauth_on_install=False,
                default_permissions=dict(contents="read", pull_requests="read", actions="read", checks="write"),
                default_events=["pull_request", "push", "workflow_run"])


def code_from(query, expected):
    args = parse_qs(query, keep_blank_values=True, max_num_fields=5)
    state = args.get("state", [])
    codes = args.get("code", [])
    if (len(state) != 1 or not state[0].isascii() or not secrets.compare_digest(state[0], expected)
            or len(codes) != 1 or not re.fullmatch(r"[a-zA-Z0-9_-]{16,200}", codes[0])):
        raise ValueError()
    return codes[0].encode()


def command(args, payload=None):
    return subprocess.run(args, input=payload, capture_output=True, timeout=30, check=True).stdout


def encrypt(key, code):
    openssl = shutil.which("openssl") or "C:/Program Files/Git/usr/bin/openssl.exe"
    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder) / "registration.pub"
        path.write_bytes(key)
        return command([openssl, "pkeyutl", "-encrypt", "-pubin", "-inkey", path,
                        "-pkeyopt", "rsa_padding_mode:oaep", "-pkeyopt", "rsa_oaep_md:sha256"], code)


class Registration(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        app = self.server
        if self.headers.get("Host") != f"127.0.0.1:{app.server_port}":
            return self.send_error(403)
        self.send_response_only(200 if self.path in ("/", "/ready") else 303)
        self.send_header("Cache-Control", "no-store")
        self.send_header("Referrer-Policy", "no-referrer")
        self.send_header("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'; base-uri 'none'")
        self.send_header("Content-Type", "text/html; charset=utf-8")
        if self.path == "/":
            self.end_headers()
            data = escape(json.dumps(app.manifest))
            self.wfile.write(("<title>Register DevShield</title><h1>Private production GitHub App</h1>"
                              f"<p>{escape(app.manifest['name'])} for {escape(app.manifest['url'])}</p>"
                              "<p>Read repository contents, pull requests and Actions. Read and write checks.</p>"
                              f'<form action="https://github.com/settings/apps/new?state={app.state}" method="post">'
                              f'<input type="hidden" name="manifest" value="{data}">'
                              "<button>Review on GitHub</button></form>").encode())
            return
        if self.path == "/ready":
            self.end_headers()
            if app.envelope:
                self.wfile.write(b"<h1>Registration received</h1>Wait for VPS activation before installing.")
                app.done = True
            else:
                self.wfile.write(b"Registration not received. Do not share the callback URL.")
            return
        if self.path.startswith("/finish?") and not app.envelope:
            try:
                app.envelope = encrypt(app.key, code_from(urlsplit(self.path).query, app.state))
            except ValueError:
                pass
        self.send_header("Location", "/ready")
        self.end_headers()


def serve(host, name, key, port=0, state=None):
    app = HTTPServer(("127.0.0.1", port), Registration)
    app.key = key
    app.manifest = manifest(host, name, app.server_port)
    app.state = state or secrets.token_hex(32)
    app.timeout = 2
    app.envelope = None
    app.done = False
    return app


def main(host, name, port=0, state=None):
    key = command(SSH + ["test ! -e staging/registration.enc && cat /opt/devshield/backend/registration.pub"])
    if len(encrypt(key, secrets.token_bytes(32))) != 384:
        raise ValueError()
    with serve(host, name, key, port, state) as app:
        print(f"http://127.0.0.1:{app.server_port}/", flush=True)
        deadline = time.monotonic() + 1200
        while time.monotonic() < deadline and not app.done:
            app.handle_request()
        if not app.envelope:
            sys.exit("Expired without a valid callback.")
        digest = hashlib.sha256(app.envelope).hexdigest()
        print("Encrypted transfer checksum", digest, flush=True)
        command(SSH + ["umask 077; set -C; cat > staging/registration.enc"], app.envelope)
        print("Staged encrypted registration.")


if __name__ == "__main__":
    try:
        host, name = sys.argv[1:]
        main(host, name)
    except Exception:
        sys.exit("Registration failed. Check the public key, SSH and OpenSSL before retrying.")
