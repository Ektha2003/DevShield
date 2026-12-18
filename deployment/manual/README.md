# Manual installation on the existing aaPanel VPS

This path is for a single Ubuntu x86-64 server with an existing private PostgreSQL 17 container. The top-level Compose definitions provision their own databases. **Do not use them for this installation.** This package adds only a migration task and an API service. No automated release, Docker group membership, sudo grant, firewall change, OS change or host restart is required.

## Release and approvals

1. Verify the source commit, review these scripts and run the test suites. Build outside the checkout on Windows with PowerShell 7.4 or newer. Use a trusted repository revision and a fresh output directory. The packaged code and analyzer are DevShield software. Never put customer source, uploads or credentials in that directory.

   ```powershell
   $out = Join-Path $env:TEMP ("devshield-release-" + [guid]::NewGuid())
   pwsh -NoProfile -File deployment/manual/package.ps1 -OutputDirectory $out -PublicAddress <VPS-IP>
   pwsh -NoProfile -File deployment/manual/test-release.ps1 -Package "$out/package"
   scp -o BatchMode=yes "$out/devshield-<revision>.tar.gz" devshield-vps:staging/
   ssh devshield-vps "cd staging && sha256sum devshield-<revision>.tar.gz"
   ```

   Compare with the hash from the local build. The rehearsal uses PostgreSQL 18 tools on Windows, a fresh authenticated cluster on 127.0.0.1 port 55935 and temporary API port 55936. It stops both services. It leaves an isolated test directory under the user's temporary directory. It does not use the development connection string.

2. The operator must approve database migration, runtime role creation, service startup and the temporary public HTTP site. Run the following **only in the aaPanel root terminal**, replacing the three placeholders with the verified values. Copy the archive into root-controlled storage **before** verifying it. Review the installer and its SQL. Do not run as root directly from a deploy-user writable checkout.

   ```bash
   (
   set -eu
   umask 077
   cd /opt/devshield/backend
   mkdir -m 700 <revision>
   cd <revision>
   install -m 600 /home/devshield-deploy/staging/devshield-<revision>.tar.gz release.tgz
   echo '<local-sha256>  release.tgz' | sha256sum -c -
   tar --no-same-owner --no-same-permissions -xzf release.tgz
   chmod 700 .
   test "$(stat -c %u:%a role.py)" = 0:600
   test "$(stat -c %u:%a verify.sh)" = 0:600
   bash install.sh
   )
   ```

3. Keep the restrictive umask and [GNU tar permission option](https://man7.org/linux/man-pages/man1/tar.1.html) together. Windows archives can record group and other write permissions. Check the modes before running any helper. For an existing installation, see [helper recovery](security.md#operator-script).

4. This installer is deliberately for the **first deployment to an empty database**. Stop if guards fail. Do not overwrite another release or assume an interrupted migration can be rolled back by deleting its files. Keep backups and logs private. No need to paste passwords, raw logs, Compose renderings or Docker inspect output. The commands below are run from the root-owned release directory.

## Configuration and database

- Existing `/opt/devshield/.env` stays root-only, mode 600. It supplies `POSTGRES_DB`, `POSTGRES_USER` and `POSTGRES_PASSWORD` through Compose interpolation. The existing server database Compose file is never invoked or changed. The external network must be a bridge named `devshield_devshield_network`, with `postgres` resolving to the healthy container `devshield-postgres` on `devshield_postgres_data`. No port publishing for PostgreSQL. Docker Engine 28+ is required for the [loopback binding protection](https://docs.docker.com/engine/network/port-publishing/). Only the API binds 127.0.0.1 port 5080 to container port 8080.
- `backend/DevShield.API/Program.cs` reads `ConnectionStrings:DevShield` and `ConnectionStrings:Hangfire`. Environment variables use double underscores. Compose sets Host=postgres, Port=5432 and Database=devshield. Npgsql reads the password through PGPASSWORD, avoiding connection string delimiter problems. Only the one-shot migrator receives the existing owner password. The owner needs schema creation and migration rights. The owner must be able to create the runtime role via the existing container's local administrator socket.
- Before migration, the installer saves a private custom-format dump and configuration copies under `/opt/devshield/backups/pre-<revision>`. It checks the dump catalog using `pg_restore -l`. A catalog check is not a restore drill. Encrypt and copy the backup off-host under the maintainer's control.
- The Release image uses the Linux x64 framework-dependent .NET 10 publish, ASP.NET Core 10 runtime and the trusted Node/TypeScript tool. The existing `dotnet DevShield.API.dll migrate` mode provisions EF and Hangfire. It avoids a second bundle or new migrations. `verify.sh schema` compares every migration ID and public table with build manifests and checks the Hangfire job table.
- `/opt/devshield/secrets/runtime.env` contains the release identifier, public host, trusted Docker gateway, generated runtime password and independent production session signing key. Preserve this file across releases. Production auto-migration is off. Runtime uses `devshield_runtime` with schema usage, data access, sequence access and read-only migration history. No schema creation or superuser privileges. Review additional grants explicitly for future migrations. The app uses `Auth__SigningKey`, `Auth__Issuer` and `Auth__Audience`. ASP.NET Data Protection keys persist in a restricted bind mount owned by the container UID. Restrict access to Docker, which can inspect container environments.
- Use `bash verify.sh` to check healthy DB connection, recorded migrations, active runtime sessions, port exposure, landing page, SPA refresh and anonymous access. The aaPanel Apache site has a dedicated new file and document root. No other sites or listeners are replaced. The temporary rule permits only health and anonymous identity through the proxy. Login, callbacks, webhook delivery and hubs are blocked on HTTP. No sensitive data should be entered. If the host firewall blocks 8081, use SSH forwarding for local verification and request a separate access decision.

## Diagnosis and rollback

### Before the first migration

The bootstrap line number belongs to the wrapper. For example, the last message about configuration snapshots puts the failure between the backup and migration stages. Keep raw logs in the root-only backup directory. A build error can occur while resolving an image, fetching dependencies or running the final analyzer check. The Node executable needs `libatomic.so.1`. Both API Dockerfiles copy the library from the same Node build stage, refresh the loader cache and run a small TypeScript fixture as the unprivileged runtime user.

If the installer stopped after backup but before creating `runtime.env`, correct the failed prerequisite and run `bash install.sh --resume-build` **from the already verified root-owned release**. Older releases require the reviewed installer and Dockerfile repair first. Do not repeat the initial archive launcher. The retry requires the original backup catalog, checks the dump with pg_restore, compares configuration snapshots, checks for a fresh database and refuses prior migration or grant logs. Logs go to a separate retry directory. Existing backup files are preserved. A failed backup or a changed configuration needs separate review.

Run `bash deployment/manual/test-resume.sh` in the checkout to exercise backup guards against disposable fixtures without a Docker daemon.

### After runtime settings exist

Use this helper in the root release directory. Never display interpolated configuration.

```bash
dc() {
  docker compose --env-file /opt/devshield/.env --env-file /opt/devshield/secrets/runtime.env -f compose.yaml "$@"
}
dc ps
bash verify.sh schema
bash verify.sh api
bash verify.sh
```

Review root-only build, migration and grant logs in the backup folder or the reported retry directory. Review API logs locally with `dc logs --tail 60 api`. Do not share raw logs. Inspect migration state before any retry. Preserve the runtime file. Only resume migration after review with `dc --profile maintenance run --rm --no-deps migrate`. Never run seed or reset.

For initial rollback, move only the new test vhost out of the Apache include directory. Validate then gracefully reload. If validation fails, restore the file and investigate. Stop only this release's API. Preserve PostgreSQL, the new schema, runtime credentials, site files and backups.

```bash
(
set -eu
ctl=/www/server/apache/bin/apachectl
conf=/www/server/panel/vhost/apache/zz-devshield-test.conf
saved=/opt/devshield/backups/disabled-$(date -u +%Y%m%dT%H%M%SZ).conf
mv -n "$conf" "$saved"
if ! "$ctl" -t || ! "$ctl" -k graceful; then
  mv -n "$saved" "$conf"
  exit 1
fi
dc stop api
)
```

For later releases, restore the prior verified static files and image only if schema-compatible. For incompatible schema, pause writes, preserve another dump, restore the reviewed backup to a separate isolated database and verify before an approved cutover. Never run `down -v`, drop the live database, or use a destructive restore on this volume.

See [owner rotation and HTTPS cutover](security.md) and [deployment evidence](../../codex-evidence/07-ship/manual-vps.md). After HTTPS cutover the temporary vhost is disabled. Use `bash verify.sh api` for private probes, then check the public HTTPS URLs. The full HTTP test requires the temporary listener.

### Publish one reviewed report while automatic checks are disabled

The running API's `Checks__Enabled` setting applies to every connected repository. Keep it false when approval covers only a single result. Verify the report ID, numeric GitHub repository ID, PR number and full base and head revisions against the authorized PR. With explicit approval and a verified release that includes the command, run a disposable API container using the same HTTPS Compose files, restricted database role and private App settings. Use no additional ports.

```sh
env -i PATH=/usr/sbin:/usr/bin:/sbin:/bin docker compose \
  --env-file /opt/devshield/.env --env-file /opt/devshield/secrets/runtime.env \
  --env-file /opt/devshield/secrets/github.env -f compose.yaml -f https.yaml \
  run --rm -T --no-deps --pull never -e Hangfire__Enabled=false -e Checks__Enabled=true api \
  publish-check "$analysis_id" "$github_repo_id" "$pr_number" "$base_sha" "$head_sha"
```

Never run that command with an older API image that does not recognize `publish-check`. The command starts no server or job worker. It locks the repository, validates the active approved intent, open PR and live GitHub revisions, then uses the regular publisher and stores the check identity. It only accepts a current completed or partial report with publication disabled and no pending workflow. Repeating a successful publication is refused.

Check GitHub for the production App identity, report link and conclusion before considering a retry. A network failure after GitHub accepted the request can leave an external check even if the database transaction rolled back. Publishing is externally visible. Removing the temporary container does not remove the check. Verify the live API still has publishing disabled.
