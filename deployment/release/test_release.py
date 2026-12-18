import hashlib
import importlib.util
import io
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile

spec = importlib.util.spec_from_file_location("receiver", Path(__file__).with_name("receiver.py"))
r = importlib.util.module_from_spec(spec)
spec.loader.exec_module(r)
SHA = "a" * 40


class ReceiverTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)
        self.folder = self.root / ("20261218T000000Z-" + SHA)
        self.folder.mkdir()
        setting = patch.object(r, "BACKUPS", self.root)
        setting.start()
        self.addCleanup(setting.stop)

    def test_unsafe_archives(self):
        for path in ["../a", "/a", ".env", "api/../x", "a\\b", "a//b", "site/.htaccess"]:
            f = io.BytesIO()
            with zipfile.ZipFile(f, "w") as z:
                z.writestr(path, "test")
            with self.subTest(path=path), self.assertRaises(RuntimeError):
                r.unpack(f, self.root / "temp")
        f = io.BytesIO()
        with zipfile.ZipFile(f, "w") as z:
            item = zipfile.ZipInfo("api/link")
            item.external_attr = 0o120777 << 16
            z.writestr(item, "target")
        with self.assertRaises(RuntimeError):
            r.unpack(f, self.root / "temp")

    def test_wrong_migrations_and_revision(self):
        (self.root / "schema.txt").write_text("other")
        with self.assertRaisesRegex(RuntimeError, "migration"):
            r.validate(self.root, SHA)
        (self.root / "schema.txt").write_text(r.SCHEMA)
        (self.root / "site").mkdir()
        (self.root / "site/release.txt").write_text("other")
        with self.assertRaisesRegex(RuntimeError, "wrong bundle"):
            r.validate(self.root, SHA)

    def test_only_main_and_correct_run(self):
        source = {"object": {"sha": SHA}}
        info = dict(head_branch="main", head_sha=SHA, head_repository={"id": 1489403122},
                    event="push", path=".github/workflows/release.yml", status="in_progress", run_attempt=1)
        art = dict(workflow_run=dict(id=1, head_sha=SHA), digest="sha256:" + "a" * 64,
                   name=f"devshield-{SHA}-1", expired=False, size_in_bytes=10)
        with patch.object(r, "github", side_effect=[source, info, art]):
            self.assertEqual(art["digest"], r.authorize(SHA, "1", "2"))
        for change in [dict(head_branch="fix/bugs"), dict(event="pull_request"), dict(head_sha="b"*40),
                       dict(path="other.yml"), dict(status="completed"), dict(head_repository={"id": 1})]:
            with patch.object(r, "github", side_effect=[source, info | change, art]), self.assertRaises(RuntimeError):
                r.authorize(SHA, "1", "2")
        with patch.object(r, "github", side_effect=[source, info, art]), self.assertRaises(RuntimeError):
            r.authorize(SHA, "2", "2")
        with patch.object(r, "github", return_value=source), self.assertRaises(RuntimeError):
            r.current("b" * 40)

    def test_stream_digest_and_bounds(self):
        header = f"{SHA} 1 2\n".encode()
        with patch.object(r, "authorize", return_value="sha256:" + hashlib.sha256(b"test").hexdigest()):
            self.assertEqual(SHA, r.receive(io.BytesIO(header + b"test"), self.root / "valid"))
            with self.assertRaises(RuntimeError):
                r.receive(io.BytesIO(header + b"invalid"), self.root / "invalid")
            with patch.object(r, "LIMIT", 2), self.assertRaises(RuntimeError):
                r.receive(io.BytesIO(header + b"test"), self.root / "oversize")

    def test_cutover_and_recovery(self):
        for failure in ["api", "site", None]:
            with self.subTest(failure=failure), patch.object(r, "select_image"), patch.object(r, "exchange"), \
                    patch.object(r, "verify_api") as api, patch.object(r, "verify_site") as site, \
                    patch.object(r, "restore") as restore:
                if failure:
                    (api if failure == "api" else site).side_effect = RuntimeError("injected failure")
                    with self.assertRaises(RuntimeError):
                        r.cutover(self.folder, self.root / "site", SHA)
                    restore.assert_called_once_with(self.folder)
                else:
                    r.cutover(self.folder, self.root / "site", SHA)
                    restore.assert_not_called()
                self.assertFalse((self.root / "pending").exists())

    def test_rollback_failure_keeps_recovery_marker(self):
        with patch.object(r, "select_image", side_effect=RuntimeError), \
                patch.object(r, "restore", side_effect=RuntimeError), self.assertRaises(RuntimeError):
            r.cutover(self.folder, self.root, SHA)
        self.assertEqual(self.folder.name, (self.root / "pending").read_text())

    def test_atomic_exchange(self):
        a, b = self.root / "a", self.root / "b"
        a.mkdir()
        b.mkdir()
        (a / "old").touch()
        (b / "new").touch()
        r.exchange(a, b)
        self.assertTrue((a / "new").exists() and (b / "old").exists())


if __name__ == "__main__":
    unittest.main()
