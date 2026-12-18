#!/usr/bin/python3 -I
"""Root-owned receiver. Only stdin is available to the restricted SSH key."""
import ctypes
import fcntl
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import signal
import stat
import subprocess as sp
import sys
import tempfile
import time
import urllib.request
import zipfile

BASE = Path("/opt/devshield")
RELEASE = BASE / "backend/a757fb16b4e4"
BACKUPS = BASE / "backups/releases"
SITE = Path("/www/wwwroot/devshield")
RUNTIME = BASE / "secrets/runtime.env"
APP = BASE / "secrets/github.env"
RECIPE = BASE / "delivery/Dockerfile"
HOST = "srv970847.hstgr.cloud"
REPO = "Ektha2003/DevShield"
SCHEMA = "7fbf16adffef040eefca02ed9a8bf69e82c5d1b7"
LIMIT = 96 * 1024 * 1024
stage = "preflight"


def require(ok, reason):
    if not ok:
        raise RuntimeError(reason)


def validate(root, sha):
    require(re.fullmatch("[0-9a-f]{40}", sha), "invalid revision")
    require((root / "schema.txt").read_text().strip() == SCHEMA, "migration review required")
    require((root / "site/release.txt").read_text().strip() == sha, "wrong bundle")
    for name in ("api/DevShield.API.dll", "api/DevShield.Infrastructure.dll", "analyzer/index.mjs",
                 "analyzer/node_modules/typescript/lib/typescript.js", "site/index.html"):
        require((root / name).stat().st_size > 0, "missing runtime files")
    settings = json.loads((root / "api/appsettings.json").read_bytes())
    require(set(settings) <= {"Logging", "AllowedHosts"}, "review appsettings")
    target = json.loads((root / "api/DevShield.API.deps.json").read_bytes())["runtimeTarget"]["name"]
    require(target == ".NETCoreApp,Version=v10.0/linux-x64", "wrong runtime")
    for p in root.rglob("*"):
        require(not p.is_symlink(), "unexpected link")
        if p.is_dir():
            continue
        name = p.relative_to(root).as_posix()
        require(re.fullmatch(r"schema\.txt|api/(?:[\w./+-]+\.dll|appsettings\.json|DevShield\.API\.[\w.]+\.json)"
                             r"|site/(?:index\.html|release\.txt|assets/[\w./+-]+\.(?:css|js|woff2?|svg|png|ico|webp|jpg))"
                             r"|analyzer/(?:index\.mjs|node_modules/typescript/[\w./+-]+)", name), "unexpected file")
        require(not any(part.startswith(".") for part in name.split("/")), "hidden file")
        if name.startswith("site/") and p.suffix in {".html", ".js"}:
            require(not re.search(rb"localhost:\d+|devtunnels\.ms", p.read_bytes()), "development URL")
    require(any((root / "site/assets").glob("index-*.js")), "missing SPA entry")


def unpack(archive, dest):
    with zipfile.ZipFile(archive) as z:
        require(len(z.infolist()) <= 5000, "too many files")
        total = 0
        for item in z.infolist():
            name = item.filename
            require(len(name) <= 240 and re.fullmatch(r"[\w./+-]+", name) and
                    all(part and not part.startswith(".") for part in name.rstrip("/").split("/")), "invalid path")
            require(stat.S_IFMT(item.external_attr >> 16) in (0, stat.S_IFREG, stat.S_IFDIR), "invalid type")
            total += item.file_size
            require(total <= 384 * 1024 * 1024 and item.file_size <= LIMIT, "oversized bundle")
            if item.is_dir():
                continue
            path = dest / name
            path.parent.mkdir(parents=True, exist_ok=True)
            with z.open(item) as src, path.open("xb") as out:
                shutil.copyfileobj(src, out)
            path.chmod(0o644)
        for path in dest.rglob("*"):
            if path.is_dir():
                path.chmod(0o755)


def github(endpoint):
    url = f"https://api.github.com/repos/{REPO}/{endpoint}"
    req = urllib.request.Request(url, headers={"User-Agent": "DevShield-release", "Cache-Control": "no-cache"})
    with urllib.request.urlopen(req, timeout=15) as res:
        return json.loads(res.read(1024 * 1024))


def current(sha):
    require(github("git/ref/heads/main")["object"]["sha"] == sha, "stale main commit")


def authorize(sha, run, artifact):
    current(sha)
    meta = github(f"actions/runs/{run}")
    require(meta["head_sha"] == sha and meta["head_branch"] == "main" and
            meta["head_repository"]["id"] == 1489403122 and meta["event"] in ("push", "workflow_dispatch") and
            meta["path"] == ".github/workflows/release.yml" and meta["status"] == "in_progress", "wrong workflow")
    art = github(f"actions/artifacts/{artifact}")
    require(art["workflow_run"]["id"] == int(run) and art["workflow_run"]["head_sha"] == sha and
            art["name"] == f"devshield-{sha}-{meta['run_attempt']}" and not art["expired"] and
            0 < art["size_in_bytes"] <= LIMIT and re.fullmatch("sha256:[a-f0-9]{64}", art["digest"]), "wrong artifact")
    return art["digest"]


def receive(stream, archive):
    line = stream.readline(100)
    require(re.fullmatch(rb"[0-9a-f]{40} [0-9]{1,18} [0-9]{1,18}\n", line), "invalid request")
    sha, run, artifact = line.decode().split()
    expected = authorize(sha, run, artifact)
    digest = hashlib.sha256()
    with archive.open("xb") as out:
        while block := stream.read(65536):
            require(out.tell() + len(block) <= LIMIT, "archive limit")
            digest.update(block)
            out.write(block)
    require("sha256:" + digest.hexdigest() == expected, "artifact digest mismatch")
    return sha


def call(*args, timeout=120, stdin=None, stdout=sp.PIPE):
    return sp.run(args, check=True, timeout=timeout, stdin=stdin, stdout=stdout,
                  stderr=sp.DEVNULL, cwd=RELEASE).stdout


def compose(*args):
    call("docker", "compose", "--env-file", BASE / ".env", "--env-file", RUNTIME,
         "--env-file", APP, "-f", "compose.yaml", "-f", "https.yaml", *args, timeout=180)


def tag():
    tags = re.findall(r"^RELEASE=([a-f0-9]{12,40})$", RUNTIME.read_text(), re.M)
    require(len(tags) == 1, "invalid active release")
    return tags[0]


def select_image(revision):
    require(re.fullmatch("[a-f0-9]{12,40}", revision), "bad image tag")
    old = tag()
    if old != revision:
        data = RUNTIME.read_bytes().replace(b"RELEASE=" + old.encode() + b"\n", b"RELEASE=" + revision.encode() + b"\n")
        with tempfile.NamedTemporaryFile(dir=RUNTIME.parent, delete=False) as tmp:
            tmp.write(data)
            tmp.flush()
            os.fsync(tmp.fileno())
        os.replace(tmp.name, RUNTIME)
    require(tag() == revision, "image selection failed")
    compose("config", "--quiet")
    compose("up", "-d", "--no-build", "--no-deps", "--pull", "never", "api")


def exchange(a, b):
    # Same-filesystem atomic directory exchange. Apache never sees a missing document root.
    require(all(p.is_dir() and not p.is_symlink() and p.stat().st_uid == os.geteuid() for p in (a, b)), "unsafe site")
    result = ctypes.CDLL(None, use_errno=True).renameat2(-100, os.fsencode(a), -100, os.fsencode(b), 2)
    if result:
        raise OSError(ctypes.get_errno(), "site exchange failed")


def probe(path, status=200, method="GET", external=False):
    args = [] if external else ["--resolve", HOST + ":443:127.0.0.1"]
    result = call("curl", "-q", "-sS", "--max-time", "15", "--max-filesize", "8388608",
                  *args, "-X", method, "-w", "%{http_code}", "https://" + HOST + path, timeout=20)
    require(result[-3:] == str(status).encode(), "response status")
    return result[:-3]


def verify_api(revision):
    call("bash", "verify.sh", "api", timeout=160)
    actual = call("docker", "inspect", "--format", "{{.Image}}", "devshield-manual-api-1")
    expected = call("docker", "image", "inspect", "--format", "{{.Id}}", "devshield-api:" + revision)
    require(actual == expected and tag() == revision, "wrong running image")
    require(probe("/health").strip() == b"Healthy", "HTTPS health check")
    probe("/api/v1/auth/me", 401)
    probe("/hubs/analysis/negotiate?negotiateVersion=1", 401, "POST")


def verify_site(revision):
    index = (SITE / "index.html").read_bytes()
    require(probe("/") == index == probe("/app/repositories"), "SPA mismatch")
    if len(revision) == 40:
        require(probe("/release.txt").strip() == revision.encode(), "wrong frontend revision")
    assets = re.findall(rb'(?:src|href)="(/assets/index-[\w-]+\.(?:js|css))"', index)
    require(len(assets) >= 2, "asset list")
    for path in assets:
        name = path.decode()
        require(probe(name) == (SITE / name[1:]).read_bytes(), "asset mismatch")
    require(probe("/health", external=True).strip() == b"Healthy" and
            probe("/", external=True) == index, "public health")


def snapshot(folder, revision):
    # Never run a restore on the live database.
    folder.mkdir(mode=0o700)
    for src in (RUNTIME, APP, BASE / ".env", RELEASE / "compose.yaml", RELEASE / "https.yaml",
                Path("/www/server/panel/vhost/apache/zzzz-devshield-https.conf")):
        shutil.copyfile(src, folder / src.name)
    require(SITE.stat().st_uid == 0 and not SITE.is_symlink() and
            set(p.name for p in SITE.iterdir()) <= {"assets", "index.html", "release.txt"} and
            not any(p.is_symlink() for p in SITE.rglob("*")), "unexpected website content")
    shutil.copytree(SITE, folder / "site", symlinks=True)
    with (folder / "db.dump").open("xb") as dump:
        call("docker", "exec", "devshield-postgres", "pg_dump", "-U", "devshield", "-d", "devshield", "-Fc",
             stdout=dump, timeout=240)
    with (folder / "db.dump").open("rb") as dump:
        catalog = call("docker", "exec", "-i", "devshield-postgres", "pg_restore", "-l", stdin=dump)
    require(b"TABLE DATA public" in catalog and b"__EFMigrationsHistory" in catalog, "invalid backup catalog")
    (folder / "previous").write_text(revision)


def restore(folder):
    prior = (folder / "previous").read_text()
    require(re.fullmatch("[0-9a-f]{12,40}", prior), "bad previous tag")
    call("docker", "image", "inspect", "--format", "{{.Id}}", "devshield-api:" + prior)
    with tempfile.TemporaryDirectory(dir=BASE) as work:
        copy = Path(work) / "site"
        shutil.copytree(folder / "site", copy, symlinks=True)
        exchange(SITE, copy)
    select_image(prior)
    verify_api(prior)
    verify_site(prior)


def cutover(folder, site, sha):
    global stage
    pending = BACKUPS / "pending"
    pending.write_text(folder.name)
    try:
        stage = "API switch"
        select_image(sha)
        stage = "API verification"
        verify_api(sha)
        stage = "website switch"
        exchange(SITE, site)
        stage = "website verification"
        verify_site(sha)
        (folder / "deployed").write_text(sha)
    except BaseException:
        failure = stage
        stage = "rollback requires operator review"
        restore(folder)
        pending.unlink()
        stage = failure + " failed, previous release restored and verified"
        raise
    pending.unlink()


def deploy(work):
    global stage
    stage = "GitHub provenance and upload"
    archive = work / "bundle.zip"
    signal.alarm(180)
    sha = receive(sys.stdin.buffer, archive)
    signal.alarm(0)
    stage = "bundle validation"
    bundle = work / "bundle"
    unpack(archive, bundle)
    validate(bundle, sha)
    previous = tag()
    stage = "current service verification"
    verify_api(previous)
    verify_site(previous)
    if previous == sha:
        print("Already running the verified revision.")
        return
    stage = "candidate build"
    shutil.copyfile(RECIPE, bundle / "Dockerfile")
    # Never accept uploaded Compose files, Dockerfiles, migrations or host scripts.
    if not call("docker", "image", "ls", "--quiet", "devshield-api:" + sha).strip():
        with (work / "build.log").open("wb") as log:
            try:
                sp.run(["docker", "build", "--label", "org.opencontainers.image.revision=" + sha,
                        "-t", "devshield-api:" + sha, "."], cwd=bundle, stdout=log, stderr=log,
                       check=True, timeout=360)
            except Exception:
                shutil.copyfile(log.name, BACKUPS / "last-build.log")
                raise
    require(call("docker", "image", "inspect", "--format",
                 '{{index .Config.Labels "org.opencontainers.image.revision"}}', "devshield-api:" + sha
                 ).decode().strip() == sha, "candidate identity")
    stage = "database and release backup"
    folder = BACKUPS / (time.strftime("%Y%m%dT%H%M%SZ", time.gmtime()) + "-" + sha)
    snapshot(folder, previous)
    stage = "last main check"
    current(sha)
    cutover(folder, bundle / "site", sha)
    print("Verified backup, API, HTTPS, SPA, assets and access controls for", sha)


def main():
    global stage
    if len(sys.argv) == 3 and sys.argv[1] == "--validate-bundle":
        validate(Path.cwd(), sys.argv[2])
        return
    require(os.geteuid() == 0, "root required")
    os.environ.clear()
    os.environ.update(PATH="/usr/sbin:/usr/bin:/sbin:/bin", HOME="/root", LANG="C.UTF-8")
    os.umask(0o077)
    signal.signal(signal.SIGHUP, signal.SIG_IGN)
    require(not BACKUPS.is_symlink() and not RELEASE.is_symlink() and
            RELEASE.stat().st_uid == 0 and RELEASE.stat().st_mode & 0o077 == 0, "insecure release")
    BACKUPS.mkdir(mode=0o700, exist_ok=True)
    require(BACKUPS.stat().st_uid == 0 and BACKUPS.stat().st_mode & 0o077 == 0, "insecure backup directory")
    with (BACKUPS / "lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        pending = BACKUPS / "pending"
        if sys.argv[1:] == ["--preflight"]:
            require(SITE.stat().st_dev == BASE.stat().st_dev and not pending.exists(), "preflight refused")
            verify_api(tag())
            verify_site(tag())
            print("Current release and TLS verified.")
            return
        if sys.argv[1:] == ["--rollback"]:
            stage = "operator rollback"
            if pending.exists():
                selected = pending.read_text()
                require(re.fullmatch(r"\d{8}T\d{6}Z-[a-f0-9]{40}", selected), "invalid recovery point")
                folder = BACKUPS / selected
            else:
                folder = max(p.parent for p in BACKUPS.glob("*/deployed") if p.read_text() == tag())
            restore(folder)
            pending.unlink(missing_ok=True)
            print("Previous release verified. Database unchanged.")
            return
        require(len(sys.argv) == 1 and not pending.exists() and shutil.disk_usage(BASE).free >= 4 * 1024**3,
                "invalid arguments, pending recovery or insufficient disk space")
        with tempfile.TemporaryDirectory(dir=BASE) as work:
            deploy(Path(work))


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print("Stopped during", stage, "(" + type(exc).__name__ + ")", file=sys.stderr)
        sys.exit(1)
