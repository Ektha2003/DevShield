# Owner credential rotation and HTTPS cutover

Neither operation runs during HTTP deployment. Each needs separate operator approval. Do not paste credentials into chat, shell commands, version control or screenshots.

## Rotate the exposed database owner password

Schedule the rotation before enabling production traffic. Confirm all jobs using the owner account, especially any external backup tool. The API uses a separate login. Preserve the original volume, database container, local development connection string and role ownership. Updating a Compose env file alone cannot change a password in an initialized cluster.

1. Use a password manager on the administrator's machine to generate and retain a random 64-character hexadecimal password. Use the aaPanel root terminal with command tracing off. Confirm the existing local socket login works and prepare a protected backup and replacement file. This block uses hidden input and rejects ambiguous .env files.

```bash
set +x
cd /opt/devshield
umask 077
(
set -eu
test "$(stat -c %u:%a .env)" = 0:600
test ! -e .env.next
backup=$(mktemp -d /opt/devshield/backups/owner-XXXXXXXX)
cp -p .env "$backup/"
docker exec devshield-postgres pg_dump -U devshield -d devshield -Fc > "$backup/db.dump"
docker exec -i devshield-postgres pg_restore -l < "$backup/db.dump" > "$backup/catalog"
python3 - <<'PY'
from getpass import getpass
from pathlib import Path
import os, re
os.umask(0o077)
old = Path(".env").read_bytes()
new = getpass("New database owner password (hidden): ")
if not re.fullmatch("[0-9a-fA-F]{64}", new) or new != getpass("Confirm (hidden): "):
    raise SystemExit("Password format or confirmation failed")
data, n = re.subn(rb"(?m)^POSTGRES_PASSWORD=[^\r\n]*", b"POSTGRES_PASSWORD=" + new.encode(), old)
if n != 1 or data == old:
    raise SystemExit("Review .env structure or choose a new password")
with open(".env.next", "xb") as target:
    target.write(data)
PY
)
```

2. Only after success, run `docker exec -it devshield-postgres psql -X -v ON_ERROR_STOP=1 -U devshield -d devshield`. At the psql prompt use the following commands. Enter the same new password twice at the hidden prompts. The [psql password command](https://www.postgresql.org/docs/17/app-psql.html) avoids plaintext password SQL in history.

```sql
SET password_encryption = 'scram-sha-256';
\password devshield
\q
```

3. Test over the existing private Docker network using the staged value. The ephemeral psql client uses the current PostgreSQL image. This assumes host connections require password authentication. Verify the authentication policy separately if a trust rule exists.

```bash
(
set -euo pipefail
cd /opt/devshield
test "$(stat -c %u:%a .env.next)" = 0:600
image=$(docker inspect --format '{{.Image}}' devshield-postgres)
sed -n 's/^POSTGRES_PASSWORD=//p' .env.next | tr -d '\r' | docker run --rm -i --network devshield_devshield_network --entrypoint sh "$image" -ec '
  IFS= read -r PGPASSWORD
  export PGPASSWORD
  exec psql -Xw -h postgres -U devshield -d devshield -Atc "SELECT current_database(),current_user"
'
mv -T .env.next .env
)
```

If the check fails, keep the admin socket available, repeat the password step with the intended new password, then retest. Do not reset the cluster or revert to the exposed password. Protect the old backups, update dependent consumers, verify the restricted API remains healthy and invalidate stale credentials. The existing PostgreSQL container retains its original startup environment until separately replaced during a planned maintenance window. The original value no longer authenticates after successful rotation. Do not recreate the container during this task.

## Trusted HTTPS without buying a domain

### Dedicated hostname on the existing aaPanel host

For a verified DNS name already pointing at the host, the release includes an interactive `https-site.sh` operator script. Use it **instead of** the manual vhost templates below. Run only after hostname approval and a successful HTTP smoke test. From the root-owned release directory, run `bash https-site.sh HOST`. If the release predates this script, verify a root-owned copy against its release checksum and pass its absolute path to Bash from the same directory. Review Certbot account and terms prompts in the root terminal. Never paste account information into public evidence.

- The script checks Apache's active names, aliases and existing default sites on 80 and 443. Run `bash deployment/manual/test-https-guards.sh` on Linux to exercise these checks with synthetic vhost listings. The script refuses existing names and compares the defaults before each graceful reload.
- The script uses a pinned [Certbot container](https://eff-certbot.readthedocs.io/en/stable/install.html#running-with-docker) and a separate webroot. A temporary file must be accessible on all DNS addresses, including [IPv6](https://letsencrypt.org/docs/ipv6-support/). Certificate material stays under `/opt/devshield/tls`. Only the challenge folder is public. The root-only backup includes the runtime settings, hostname, HTTP test vhost and main Apache configuration.
- The script changes only the API's accepted hostname and restarts the API through the app-only Compose project. After trusted HTTPS, SPA and anonymous API checks, the dedicated port 80 vhost redirects to HTTPS except for ACME challenges. The DevShield 8081 listener is removed. Failure triggers recovery of the affected DevShield files and a validated graceful reload. Check the reported stage before retrying. A root terminal disconnect or an unsuccessful recovery requires operator review.
- Verify externally using `curl -fsS https://HOST/health`, direct refresh on `https://HOST/app/repositories`, and an anonymous GET to `https://HOST/api/v1/auth/me` expecting 401. Confirm that HTTP redirects. Do not enter credentials before confirming that the certificate is trusted and identity settings are ready.

The script does not install a renewal timer. Before certificate expiry, verify renewal with the same storage and a dry run. Use the following in a root shell from the release directory with the reviewed script. For a real renewal, remove `--dry-run`, validate Apache with `/www/server/apache/bin/apachectl -t` and gracefully reload with `/www/server/apache/bin/apachectl -k graceful`. Keep the webroot and review certificate expiration regularly.

```bash
docker run --rm \
  -v /opt/devshield/tls/conf:/etc/letsencrypt \
  -v /opt/devshield/tls/work:/var/lib/letsencrypt \
  -v /opt/devshield/tls/log:/var/log/letsencrypt \
  -v /opt/devshield/acme:/webroot \
  certbot/certbot@sha256:dcbbd3a80e18b7f36b2c901ccacf48902a6403feab191f8cc9807a106bd0b52c \
  renew --dry-run
```

To roll back after a successful cutover, first isolate login and webhooks. Move only the dedicated `zzzz-devshield-acme.conf` and `zzzz-devshield-https.conf` out of the Apache include directory. Restore the saved hostname and runtime settings from the matching HTTPS backup. Keep the API private and recreate only the API using the base Compose configuration. Restore the archived test vhost only with approval for temporary HTTP testing. Validate Apache and compare the previous default sites before a graceful reload. Preserve the database and certificates.

### Other certificate options

- A maintainer-controlled free name from [Duck DNS](https://www.duckdns.org/) pointing to the VPS allows a dedicated name-based Apache vhost. Verify A and any AAAA records, existing vhosts and ownership before choosing a name. Keep the DNS update token private. This is the preferred option on a shared Apache server.
- A [Let's Encrypt IP certificate](https://letsencrypt.org/2026/03/11/shorter-certs-certbot) needs Certbot 5.4 or newer for webroot, the shortlived profile, frequent automated renewal and a validated reload hook. The challenge requires public port 80. Raw IP clients may hit the default TLS vhost on a shared address. Do not change the default site or interrupt existing listeners. Use this only if the operator can isolate IP validation and TLS selection.

For the free hostname, create a dedicated HTTP challenge vhost only after checking that the name is unused and the file will not change default host selection. Replace HOST with the actual registered name. Back up target configurations first. Use a separate empty challenge directory owned by root with read access for Apache.

```apache
<VirtualHost *:80>
    ServerName HOST
    DocumentRoot "/opt/devshield/acme"
    <Directory "/opt/devshield/acme">
        Options -Indexes
        AllowOverride None
        Require all granted
    </Directory>
</VirtualHost>
```

After approval, run `install -d -m 755 /opt/devshield/acme`, save the dedicated file under the existing aaPanel Apache include directory, validate with `/www/server/apache/bin/apachectl -t`, compare `apachectl -S` against the original default hosts and only then use `/www/server/apache/bin/apachectl -k graceful`. Check an HTTP challenge probe externally. Use the panel's trusted ACME client or, if installed, use Certbot with the following command.

```bash
certbot certonly --webroot -w /opt/devshield/acme -d HOST
```

For the IP option only, use `certbot certonly --staging --preferred-profile shortlived --webroot -w /opt/devshield/acme --ip-address IP` after proving the dedicated IP challenge path. Repeat without staging using a separate production certificate name. Never enable GitHub on a staging certificate.

Confirm the actual fullchain and key paths. Replace both __HOST__ and path placeholders in `https.conf` and review the dedicated new vhost. Disable only the DevShield temporary 8081 vhost. Validate and gracefully reload as above. Verify certificate name, chain, expiration and renewal with `curl -fsS https://HOST/`, `certbot renew --dry-run` and the existing renewal timer. Use an approved renewal hook that validates Apache before graceful reload. Do not disable certificate validation. Review existing Apache logging for query strings and avoid recording callback arguments.

## GitHub enablement after successful TLS verification

Use [the registration guide](../../docs/github-app-setup.md) for least-privilege permissions and event subscriptions. The existing App is shared. Coordinate the change to setup and webhook delivery with affected installation owners. Prefer a dedicated production OAuth registration. Keep the development registration intact.

| Field | Production value |
| --- | --- |
| Homepage and public origin | `https://HOST` |
| OAuth App login callback and GitHub App user callback | `https://HOST/api/v1/auth/github/callback` |
| GitHub App installation setup | `https://HOST/api/v1/github/setup` |
| GitHub App signed webhook | `https://HOST/api/webhooks/github` |
| Existing installation claim | Starts with authenticated POST to `/api/v1/github/claims/start`, returns through the App callback |

1. Use a new production signing key already generated for this server. Never reuse exposed OAuth, JWT or webhook secrets. Verify the local App ID and slug match the override. Provision a dedicated GitHub App PEM at `/opt/devshield/secrets/github.pem` with mode 0400, readable by container UID 1654. Never send the PEM through chat. Keep the secrets directory root-only.
2. Back up `runtime.env` and change only PUBLIC_HOST to the verified hostname without a scheme or slash. Keep BRIDGE_GATEWAY aligned with the actual Docker proxy. Store OAUTH_ID, OAUTH_SECRET, APP_CLIENT_ID, APP_CLIENT_SECRET and WEBHOOK_SECRET in root-only `/opt/devshield/secrets/github.env` mode 0600. The first pair is for login and the second for installation claims. Use PUBLISH_CHECKS=false until check publishing is approved. The override maps these values onto the actual application keys. Do not print Compose configuration.
3. In the release directory, validate and apply the override only for the API.

```bash
secure_dc() {
  docker compose --env-file /opt/devshield/.env --env-file /opt/devshield/secrets/runtime.env \
    --env-file /opt/devshield/secrets/github.env -f compose.yaml -f https.yaml "$@"
}
secure_dc config --quiet && secure_dc up -d --no-build --no-deps api
bash verify.sh api
```

4. Verify HTTPS health, anonymous 401, session cookies, the actual login with a consenting user, SignalR upgrade on `/hubs/analysis`, installation callback and the authorized repository list. Use a controlled demo for sync, scan, PR sync, approved intent, CodeRipple and workflow tests. Verify a signed webhook returns 202 and that missing or altered signatures return 401. Confirm a repeat delivery is deduplicated. After check publication approval, enable PUBLISH_CHECKS and reapply the override. Compare the reported revision with GitHub. Never claim merge enforcement without confirming the required check rule.
