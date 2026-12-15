"""Emit a psql transaction on a pipe. Accept only the generated ASCII runtime password."""
import base64
import hashlib
import hmac
from pathlib import Path
import re
import secrets
import sys


def verifier(password):
    salt = secrets.token_bytes(16)
    iterations = 4096
    salted = hashlib.pbkdf2_hmac("sha256", password.encode("ascii"), salt, iterations)
    stored = hashlib.sha256(hmac.digest(salted, b"Client Key", "sha256")).digest()
    server = hmac.digest(salted, b"Server Key", "sha256")

    def encode(data):
        return base64.b64encode(data).decode("ascii")

    return f"SCRAM-SHA-256${iterations}:{encode(salt)}${encode(stored)}:{encode(server)}"


if __name__ == "__main__":
    if sys.stdout.isatty():
        sys.exit("Output must go directly to psql.")
    values = re.findall(r"^RUNTIME_PASSWORD=([0-9a-f]{64})$", Path(sys.argv[1]).read_text(), re.M)
    if len(values) != 1:
        sys.exit("Invalid runtime configuration.")
    print(r"\set verifier '" + verifier(values[0]) + "'")
    print(Path(__file__).with_name("grants.sql").read_text())
