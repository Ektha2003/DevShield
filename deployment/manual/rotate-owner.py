"""Run with python3 -I from the verified, root-owned release in aaPanel."""
import argparse
from hashlib import sha256
import os
from pathlib import Path
import re
import secrets
import shutil
import stat
import subprocess as sp
import sys
import tempfile

BASE = Path("/opt/devshield")
DB = "devshield-postgres"
NETWORK = "devshield_devshield_network"


def replace_owner(data, password):
    keys = re.findall(rb"(?m)^[ \t]*(?:export[ \t]+)?POSTGRES_PASSWORD\b", data)
    if len(keys) != 1 or not re.fullmatch("[0-9a-f]{64}", password):
        raise ValueError()
    new, count = re.subn(rb"(?m)^POSTGRES_PASSWORD=[^\r\n]*", b"POSTGRES_PASSWORD=" + password.encode(), data)
    if count != 1 or new == data or b"\x00" in data:
        raise ValueError()
    return new


def run(*args, **kwargs):
    return sp.run(args, check=True, stderr=sp.DEVNULL, **kwargs)


def probe(image, password, expect_success):
    command = """IFS= read -r PGPASSWORD
export PGPASSWORD PGCONNECT_TIMEOUT=6
exec psql -XAtw -h postgres -U devshield -d devshield -c 'SELECT current_user,current_database()'"""
    result = sp.run(["docker", "run", "--rm", "-i", "--network", NETWORK,
                     "--entrypoint", "sh", image, "-ec", command],
                    input=(password + "\n").encode(), capture_output=True, timeout=45)
    if expect_success:
        if result.returncode or result.stdout.strip() != b"devshield|devshield":
            raise RuntimeError()
    elif result.returncode == 0 or b"password authentication failed" not in result.stderr:
        raise RuntimeError()


def save(path, content):
    with path.open("xb") as target:
        target.write(content)
        target.flush()
        os.fsync(target.fileno())


def sync_directory():
    fd = os.open(BASE, os.O_RDONLY | os.O_DIRECTORY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)


def check_path(item, directory=False, mode=None, allow_archive_mode=False):
    info = item.lstat()
    kind = stat.S_ISDIR if directory else stat.S_ISREG
    if not kind(info.st_mode) or info.st_uid or (not directory and info.st_nlink != 1):
        raise ValueError()
    actual = stat.S_IMODE(info.st_mode)
    if mode is not None and actual != mode:
        raise ValueError()
    if actual & 0o7022 and not (allow_archive_mode and actual in (0o666, 0o664)):
        raise ValueError()
    return actual


def check_helpers(cwd, hashes, check_only):
    global stage
    changes = []
    for index, name in enumerate(("role.py", "verify.sh")):
        item = cwd / name
        stage = name + " ownership, type or mode"
        mode = check_path(item, allow_archive_mode=bool(hashes))
        if hashes:
            stage = name + " checksum"
            if sha256(item.read_bytes()).hexdigest() != hashes[index]:
                raise ValueError()
        if mode & 0o022:
            print(f"{name} verified, mode {mode:04o} requires tightening.", flush=True)
            changes.append(item)
    if changes:
        if check_only:
            stage = "helper permissions (read-only check)"
            raise ValueError()
        stage = "helper backup and mode repair"
        backup = Path(tempfile.mkdtemp(prefix="helpers-", dir=BASE / "backups"))
        for item in changes:
            shutil.copy2(item, backup)
        for item in changes:
            item.chmod(0o600)
            check_path(item, mode=0o600)
        print("Verified helpers backed up and restricted to root.", flush=True)


def rotate(prepare_app, hashes=None, check_only=False):
    global stage
    os.umask(0o077)
    env = BASE / ".env"
    pending = BASE / ".env.next"
    cwd = Path.cwd()
    stage = "root and release directory check"
    if os.getuid() or cwd.parent != BASE / "backend" or not re.fullmatch("[a-f0-9]{12}", cwd.name):
        raise ValueError()
    for folder in (BASE, cwd.parent, cwd, BASE / "backups", BASE / "secrets"):
        stage = folder.name + " directory ownership or mode"
        check_path(folder, directory=True, mode=None if folder in (BASE, cwd.parent) else 0o700)
    stage = "existing .env.next (inspect previous rotation)"
    if os.path.lexists(pending):
        raise ValueError()
    stage = ".env ownership, type or mode"
    check_path(env, mode=0o600)
    if prepare_app:
        stage = "registration key already present"
        if any(os.path.lexists(p) for p in (BASE / "secrets/registration.key", BASE / "backend/registration.pub")):
            raise ValueError()
        stage = "OpenSSL availability"
        run("openssl", "version", stdout=sp.DEVNULL)
    check_helpers(cwd, hashes, check_only)
    stage = "SCRAM helper import"
    sys.path.insert(0, str(cwd))
    from role import verifier

    stage = "schema, API or private port verification"
    run("bash", "verify.sh", "api", stdout=sp.DEVNULL)
    stage = "database environment format"
    old = env.read_bytes()
    password = secrets.token_hex(32)
    replacement = replace_owner(old, password)
    if check_only:
        print("Read-only preflight passed. No password change attempted.")
        return
    stage = "private network authentication preflight"
    image = run("docker", "inspect", "--format", "{{.Image}}", DB, stdout=sp.PIPE).stdout.decode().strip()
    probe(image, secrets.token_hex(32), False)
    stage = "database backup"
    backup = Path(tempfile.mkdtemp(prefix="owner-", dir=BASE / "backups"))
    save(backup / ".env", old)
    with (backup / "db.dump").open("xb") as dump:
        run("docker", "exec", DB, "pg_dump", "-U", "devshield", "-d", "devshield", "-Fc", stdout=dump)
        os.fsync(dump.fileno())
    with (backup / "db.dump").open("rb") as dump:
        run("docker", "exec", "-i", DB, "pg_restore", "-l", stdin=dump, stdout=sp.DEVNULL)
    print("Backup catalog verified.", flush=True)
    stage = "staging"
    if env.read_bytes() != old:
        raise ValueError()
    save(pending, replacement)
    sync_directory()
    stage = "role update or validation (preserve .env.next for recovery)"
    sql = f"ALTER ROLE devshield PASSWORD '{verifier(password)}';\n"
    run("docker", "exec", "-i", DB, "psql", "-Xqw", "-v", "ON_ERROR_STOP=1",
        "-U", "devshield", "-d", "devshield", input=sql.encode(), stdout=sp.DEVNULL)
    probe(image, password, True)
    if env.read_bytes() != old or pending.read_bytes() != replacement:
        raise RuntimeError()
    os.replace(pending, env)
    stage = "post-rotation API check"
    sync_directory()
    run("bash", "verify.sh", "api")
    print("Owner rotated and private login verified. Runtime healthy.", flush=True)
    if prepare_app:
        stage = "separate App transfer key (rotation already complete)"
        key = BASE / "secrets/registration.key"
        public = BASE / "backend/registration.pub"
        with key.open("xb") as target:
            run("openssl", "genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:3072", stdout=target)
        with public.open("xb") as target:
            run("openssl", "pkey", "-in", key, "-pubout", stdout=target)
        public.chmod(0o644)
        print("Production registration public key ready.")


if __name__ == "__main__":
    stage = "preflight"
    try:
        parser = argparse.ArgumentParser(allow_abbrev=False)
        parser.add_argument("--prepare-app", action="store_true")
        parser.add_argument("--check", action="store_true")
        parser.add_argument("--secure-helpers", nargs=2, metavar=("ROLE_SHA256", "VERIFY_SHA256"))
        options = parser.parse_args()
        rotate(options.prepare_app, options.secure_helpers, options.check)
    except Exception:
        sys.exit("Stopped during " + stage + ". Do not retry automatically.")
