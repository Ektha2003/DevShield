# Production releases

The live site uses the shared aaPanel Apache host and the existing private Compose network. The [initial deployment](../deployment/manual/README.md) and [HTTPS and credential setup](../deployment/manual/security.md) must already be complete. The separate Nginx topology is exercised only as an isolated smoke test.

## How a release starts

Push or merge reviewed changes to `main`. The [release workflow](../.github/workflows/release.yml) watches the frontend, backend, analyzer, tests, deployment files, production Compose and workflows. `fix/bugs` gets the same validation without the production job. Documentation-only commits outside those paths do not deploy. To build the current main revision explicitly, choose **Actions → DevShield release → Run workflow → main**. Use a new dispatch after a failed release rather than reusing an old artifact.

The tests run on GitHub-hosted Ubuntu workers with disposable PostgreSQL and no production credentials. The delivery job needs both the application build and the reusable [Compose smoke test](../.github/workflows/compose-smoke.yml). It downloads the GitHub artifact without checking out the repository or executing the archive. The bundle includes only Linux .NET publish files, production static assets, the TypeScript analyzer and the migration tree ID. Build artifacts expire after three days. This public repository must never include private settings in the bundle.

The GitHub environment `production` has a custom branch policy allowing only `main`. Its only SSH secret is `VPS_RELEASE_KEY`. Variables `VPS_HOST` and `VPS_HOST_KEY` specify the verified host and its pinned public host key. Keep private credentials on their respective platforms. Protect write access to main and review workflow files carefully. Anyone able to change trusted application code on main can affect production. A deployment branch policy alone does not enforce pull request review.

## Server boundaries

The [installer](../deployment/release/install.sh) sets up a dedicated system user with a root-owned home and one restricted SSH key. No shell, forwarding, Docker group or arbitrary sudo commands are granted by that key. The account can invoke only the no-argument [receiver](../deployment/release/receiver.py). Root-only options are deliberately unavailable over this connection.

The server checks the latest main ref, GitHub workflow path, repository ID, event, run status, artifact name, expiry and SHA-256 via the public GitHub API. If GitHub metadata is unavailable, release validation stops. Concurrent releases are serialized. Size, path, file type, schema and configuration checks happen before building the API image. The host uses a separately installed [Dockerfile](../deployment/release/Dockerfile). The workflow cannot update the privileged receiver, its build instructions or the SSH policy. Update those separately from a checksum-verified copy in a root-only directory, after review and backup.

The current release uses the existing root-owned Compose files and verification script in the initial release directory. Keep that directory, the TLS override, saved runtime settings and the last healthy image. Changing the runtime release tag preserves GitHub settings, the database role, session configuration, data protection keys and all existing database storage. No migration command runs on automatic deploy. Changes to the migration tree are refused until an operator reviews compatibility, backs up the database, applies the reviewed migrations, verifies the history and updates the approved schema and recovery baseline.

## Verification and recovery

The receiver validates the current API and site, builds a revision-tagged API image and snapshots the current release before changing the live service. Each snapshot in `/opt/devshield/backups/releases/` contains a custom-format PostgreSQL dump checked with `pg_restore -l`, the prior tag, static site, Compose settings, runtime and GitHub environment files, database environment and HTTPS site configuration. Treat the entire backup as sensitive. Keep it accessible only to root. Catalog validation is not a restore drill. Backups are pre-release and on this VPS only. Arrange off-host encryption and retention separately. Monitor space and retain the last healthy recovery point. Automatic cleanup is intentionally disabled. The receiver refuses deployment with less than 4 GiB free.

Only the API service is recreated. Brief API interruption is possible. The receiver checks the running image, EF history, tables, Hangfire schema, database runtime identity, private bindings, HTTPS, anonymous API and hub rejection, then exchanges the frontend directories atomically. It verifies the revision, JavaScript and CSS assets, landing page and SPA fallback. The runner separately checks the external HTTPS release marker and health. An external runner connectivity failure after a successful server-side cutover requires inspection.

A failed server-side check during cutover attempts to restore the previous site and image automatically and verify both. An interrupted switch or failed recovery leaves a pending marker that blocks subsequent deployments. Inspect the reported stage and verify the installed receiver in the aaPanel root terminal.

```bash
/usr/local/sbin/devshield-release --preflight
```

For an interrupted cutover or an explicitly approved rollback of the current release, pause deployments, inspect the most recent snapshot and run the following as root.

```bash
/usr/local/sbin/devshield-release --rollback
/usr/local/sbin/devshield-release --preflight
```

Rollback preserves database writes. Never restore the dump over the live database automatically. For data recovery, verify a separate restore before arranging a controlled cutover. After rollback, revert the offending changes in Git before the next deployment. If the job failed before switching, the existing release stays active. To stop future deliveries, disable the GitHub release workflow and revoke the release key if compromise is suspected. Do not disable PostgreSQL or the existing API.
