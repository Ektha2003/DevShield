"""Offline tests only. Never connect to SSH, GitHub, Docker or a database."""
import importlib.util
import http.client
import os
from pathlib import Path
import secrets
import stat
import tempfile
import threading
import unittest
from unittest.mock import patch
from urllib.parse import urlencode

from cryptography.hazmat.primitives.asymmetric import padding, rsa
from cryptography.hazmat.primitives import serialization, hashes


def load(name):
    path = Path(__file__).with_name(name + ".py")
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


owner = load("rotate-owner")
register = load("register-app")
enable = load("enable-app")


class OperatorTests(unittest.TestCase):
    def test_helper_path_guards(self):
        with patch.object(Path, "lstat") as info:
            for mode, uid, links in [(stat.S_IFREG | 0o600, 1, 1), (stat.S_IFLNK | 0o600, 0, 1),
                                     (stat.S_IFREG | 0o600, 0, 2), (stat.S_IFREG | 0o777, 0, 1)]:
                info.return_value = os.stat_result((mode, 1, 1, links, uid, 0, 1, 1, 1, 1))
                with self.assertRaises(ValueError):
                    owner.check_path(Path("role.py"), allow_archive_mode=True)

    @unittest.skipUnless(os.name == "posix", "requires POSIX file modes")
    def test_archive_mode_recovery(self):
        with tempfile.TemporaryDirectory() as root, patch.object(owner, "BASE", Path(root)):
            cwd = Path(root)
            (cwd / "backups").mkdir()
            helpers = [cwd / name for name in ("role.py", "verify.sh")]
            for item in helpers:
                item.write_bytes(item.name.encode())
                item.chmod(0o666)
            hashes = [owner.sha256(item.read_bytes()).hexdigest() for item in helpers]
            original = Path.lstat

            def root_owned(path):
                fields = list(original(path))
                fields[stat.ST_UID] = 0
                return os.stat_result(fields)

            with patch.object(Path, "lstat", root_owned):
                for expected, dry in [(None, False), (hashes, True), ([hashes[0], "wrong"], False)]:
                    with self.assertRaises(ValueError):
                        owner.check_helpers(cwd, expected, dry)
                    self.assertFalse(list((cwd / "backups").iterdir()))
                    self.assertTrue(all(stat.S_IMODE(p.stat().st_mode) == 0o666 for p in helpers))
                owner.check_helpers(cwd, hashes, False)
                owner.check_helpers(cwd, None, True)
                backup, = (cwd / "backups").iterdir()
                for path in helpers:
                    self.assertEqual(stat.S_IMODE(path.stat().st_mode), 0o600)
                    self.assertEqual(path.read_bytes(), (backup / path.name).read_bytes())

    def test_owner_only(self):
        password = secrets.token_hex(32)
        source = b"POSTGRES_DB=devshield\r\nPOSTGRES_PASSWORD=before\r\nPOSTGRES_USER=devshield\n"
        self.assertTrue(owner.replace_owner(source, password) == source.replace(b"before", password.encode()))

    def test_invalid_owner(self):
        for source in (b"", b"POSTGRES_PASSWORD=a\nPOSTGRES_PASSWORD=b", b"POSTGRES_PASSWORD=a\n export POSTGRES_PASSWORD=b"):
            with self.assertRaises(ValueError):
                owner.replace_owner(source, secrets.token_hex(32))

    def test_probe_does_not_accept_network_failure_or_trust(self):
        for status, err in [(0, b""), (1, b"timeout")]:
            with patch.object(owner.sp, "run") as run:
                run.return_value.returncode = status
                run.return_value.stderr = err
                with self.assertRaises(RuntimeError):
                    owner.probe("image", secrets.token_hex(32), False)

    def test_manifest(self):
        data = register.manifest("example.com", "Production", 44200)
        self.assertFalse(data["public"])
        self.assertEqual(data["callback_urls"], ["https://example.com/api/v1/auth/github/callback"])
        self.assertFalse(data["request_oauth_on_install"])
        self.assertEqual(data["redirect_url"], "http://127.0.0.1:44200/finish")
        self.assertEqual(data["hook_attributes"]["url"], "https://example.com/api/webhooks/github")
        self.assertEqual(data["setup_url"], "https://example.com/api/v1/github/setup")

    def test_state(self):
        code = secrets.token_hex(20)
        for query in ["", "state=wrong", "state=ok&state=ok", "state=ok&code=evil"]:
            with self.assertRaises(ValueError):
                register.code_from(query + "&code=" + code, "ok")
        self.assertTrue(register.code_from("state=ok&code=" + code, "ok") == code.encode())

    def test_envelope(self):
        key = rsa.generate_private_key(public_exponent=65537, key_size=3072)
        pub = key.public_key().public_bytes(serialization.Encoding.PEM, serialization.PublicFormat.SubjectPublicKeyInfo)
        code = secrets.token_hex(20).encode()
        with register.serve("example.com", "Production", pub) as server:
            client = http.client.HTTPConnection("127.0.0.1", server.server_port, timeout=5)
            def get(path):
                thread = threading.Thread(target=server.handle_request)
                thread.start()
                try:
                    client.request("GET", path)
                    response = client.getresponse()
                    response.read()
                    return response.status, response.getheader("Location")
                finally:
                    client.close()
                    thread.join(5)
            self.assertEqual(get("/")[0], 200)
            get("/finish?state=wrong&code=" + code.decode())
            self.assertIsNone(server.envelope)
            query = urlencode(dict(state=server.state, code=code.decode()))
            self.assertEqual(get("/finish?" + query), (303, "/ready"))
            envelope = server.envelope
            self.assertEqual(get("/ready")[0], 200)
            self.assertTrue(server.done)
        self.assertEqual(len(envelope), 384)
        self.assertTrue(key.decrypt(envelope, padding.OAEP(
            mgf=padding.MGF1(hashes.SHA256()), algorithm=hashes.SHA256(), label=None)) == code)

    def test_unexpected_identity_and_permissions(self):
        data = register.manifest("example.com", "Production", 44200)
        app = dict(id=1, slug="production", owner={"login": "owner"}, external_url=data["url"],
                   events=data["default_events"], permissions=data["default_permissions"])
        enable.validate(app, "Owner", "production", "example.com")
        for changes in [dict(owner={"login": "wrong"}), dict(slug="shared"), dict(events=[]),
                        dict(permissions={**app["permissions"], "contents": "write"})]:
            with self.assertRaises(ValueError):
                enable.validate({**app, **changes}, "Owner", "production", "example.com")

    def test_unsafe_env(self):
        app = dict(id=1, slug="production", client_id="test", client_secret=secrets.token_hex(20),
                   webhook_secret=secrets.token_hex(24))
        self.assertTrue(enable.config(app).endswith(b"PUBLISH_CHECKS=false\n"))
        for char in ("\n", "$", "#", '"'):
            with self.assertRaises(ValueError):
                enable.config({**app, "client_secret": app["client_secret"] + char})

    def test_oauth_and_ping_expectations(self):
        app = dict(client_id="client", webhook_secret=secrets.token_hex(32))
        redirect = "https://github.com/login/oauth/authorize?" + urlencode(dict(
            client_id="client", code_challenge_method="S256",
            redirect_uri="https://example.com/api/v1/auth/github/callback"))
        headers = {"Location": redirect, "Set-Cookie": "state=test; Secure; HttpOnly; SameSite=Lax"}
        with patch.object(enable, "request") as request:
            request.side_effect = [(302, headers, b""), (401,), (401,), (202,)]
            enable.smoke("example.com", app)
            self.assertEqual(request.call_count, 4)
            self.assertNotIn("X-Hub-Signature-256", request.call_args_list[1].args[3])
            self.assertNotEqual(request.call_args_list[2].args[3]["X-Hub-Signature-256"],
                                request.call_args_list[3].args[3]["X-Hub-Signature-256"])
            request.side_effect = [(302, headers, b""), (202,)]
            with self.assertRaises(ValueError):
                enable.smoke("example.com", app)
            request.side_effect = [(302, headers, b"")]
            with self.assertRaises(ValueError):
                enable.smoke("other.example.com", app)

    def test_runtime_only_compose(self):
        with patch.object(enable.sp, "run") as run:
            for enabled in (True, False):
                run.reset_mock()
                enable.compose(enabled)
                validate, up, verify = [entry.args[0] for entry in run.call_args_list]
                self.assertEqual(validate[-2:], ["config", "--quiet"])
                self.assertEqual(up[-5:], ["up", "-d", "--no-build", "--no-deps", "api"])
                self.assertEqual(enable.GITHUB in up, enabled)
                self.assertEqual(enable.OVERRIDE in up, enabled)
                self.assertEqual(verify, ["bash", "verify.sh", "api"])


if __name__ == "__main__":
    unittest.main()
