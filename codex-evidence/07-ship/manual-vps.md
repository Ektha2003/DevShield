# Manual VPS deployment verification

15 December 2026. Codex, GPT-6. Exact model variant and reasoning effort require manual confirmation. [Application source a757fb1](https://github.com/Ektha2003/DevShield/commit/a757fb16b4e4bdfb23882da75bb73941cfee8714). The assembly scripts were developed in the same deployment session, after that application revision.

## User prompt excerpts

> I want you to perform the deployment, not simply explain how to do it.

> Do not modify or replace my existing local development database connection string.

> Do not execute password rotation or privileged changes without my approval.

## Scope and evidence

The Windows checkout was clean. The SSH alias returned the expected account and hostname with BatchMode. The VPS runs Ubuntu 24.04.2 x86-64, Apache 2.4.62 and Compose 5.8.1. The Apache configuration loads HTTP proxy, WebSocket, headers, rewrite, directory and SSL modules and includes aaPanel vhosts. Ports 80 and 443 were in use. The deployment account can stage files but cannot read the root-only database configuration or use the Docker socket. No SSH, group, sudo, firewall or shared website settings were changed by Codex.

Reviewed the existing solution, Program.cs, DbContext and migration snapshot. The checkout had local build outputs and no complete deployable Linux publish. The two tracked appsettings files contain logging and host settings. There was no tracked appsettings.Production.json. Checked local User Secrets by name and confirmed the App ID and slug match, the key path exists, login and claim clients differ and the origin points to local HTTPS. No secrets were transferred. Development configuration was preserved.

The existing standalone Compose definition owns a database and uses a different service name. The new [manual package](../../deployment/manual/README.md) targets the existing external network. It separates the one-shot migration identity from runtime. The API health check tests connectivity and pending migrations. The production build uses relative URLs. No URL with a localhost port or development tunnel was found in the generated JavaScript. The temporary Apache file permits only anonymous identity and health probes to reach the API, with no GitHub authorization. A separate TLS override is dormant.

## Observed commands and outcomes

Commands used an isolated source archive and temporary directories. Paths, host details and generated credentials are omitted from public evidence.

| Command | Outcome |
| --- | --- |
| `ssh -o BatchMode=yes -o ConnectTimeout=10 devshield-vps "whoami && hostname"` | Identity matched. Read-only checks included `stat`, `ss -lnt`, `docker compose version` and `httpd -v`. Docker daemon access denied as expected. |
| `git archive -o "$work/src.tar" HEAD backend frontend tools tests demo-projects dotnet-tools.json` | Clean tracked input, separate from active local services |
| `npm --prefix tools/typescript-analyzer ci --ignore-scripts` | Installed the pinned TypeScript dependency |
| `dotnet build backend/DevShield.sln -c Release --nologo -v:q` | 0 warnings, 0 errors |
| `dotnet test backend/DevShield.sln -c Release --no-restore --no-build` | 60 unit and 47 integration tests passed, none skipped. Disposable PostgreSQL 18 with SCRAM on loopback, stopped afterward. Initial initdb attempt did not support stdin for the password file. A temporary generated file was removed after initialization. |
| `dotnet publish backend/DevShield.API -c Release -r linux-x64 --self-contained false -p:UseAppHost=false -p:DebugType=None -o "$release/api" -v:q` | Linux x64 target confirmed in the dependency manifest. Existing migrate command provisions EF Core and Hangfire, so no duplicate migration bundle. |
| `npm --prefix frontend ci --no-fund --no-audit`, `npm --prefix frontend run typecheck`, `npm --prefix frontend run lint` | Passed |
| `npm --prefix frontend run test`, `npm --prefix frontend run build`, `npm --prefix frontend run test:e2e` | 45 unit tests, successful production build with bundler warnings, 23 Playwright tests passed. Controlled responses and intercepted SignalR requests do not establish live GitHub or WebSocket readiness. |
| `pwsh -NoProfile -File deployment/manual/test-release.ps1 -Package $release` | On Windows with a separate PostgreSQL 18 cluster, ran the managed publish, verified all 7 migration IDs, 33 tables, runtime login and active sessions. Hangfire dispatchers started. Health Healthy, anonymous identity 401, OAuth start 503. Stopped test services. |
| `scp -q -o BatchMode=yes "$work/$file" "devshield-vps:staging/$file"`, `sha256sum` | Matched local Get-FileHash. Archive 10,831,623 bytes, SHA-256 `e56fe52f6a0a58fcc6f0ee9f24b3fef521837f48a8621e800dc8187ba5df9b7b`. |
| `bash -n` on staged scripts, `docker compose --profile maintenance config --services` and combined HTTPS override rendered with synthetic values | Passed. Only migrate and api. Validated API loopback binding, runtime password isolation, external network and TLS origin. No Docker build or production password retrieval by the SSH account. |

## Human approval and production checks

The maintainer approved initial deployment and reported success. Independent SSH checks still showed an empty backend directory, no installed site directory and no listeners for API or HTTP testing. Loopback requests were refused. The external HTTP health request timed out. A shorter checksum-checked launcher was staged for the operator. No live backup, migration, least-privilege database login, API startup or Apache reload can be confirmed from this observation. The pre-existing PostgreSQL version and health are operator-reported. Port 5432 was absent from host listening sockets. Docker publication still needs privileged verification.

Live landing, SPA refresh, health, API, WebSocket, OAuth, installation, sync, IntentLock, CodeRipple, webhook and Check Run tests remain pending. Do not reuse this rehearsal as evidence of live deployment. See [credential rotation and TLS prerequisites](../../deployment/manual/security.md). No password rotation, site replacement, CI/CD changes or shared GitHub changes were made.

## 16 December 2026 · operator retry and live deployment

Prompt excerpt from the maintainer

> done, I ran the command in aaPanel root terminal. Please check now and continue the VPS deployment.

The operator's transcript confirmed the preflight, archive hash, database dump and configuration snapshots. The first installation stopped after backup. The outer launcher only reported its own line number. The original private build log later matched the missing shared library name. A checksum-verified Linux Node 26.15.0 executable listed `libatomic.so.1` in `readelf -d`. A read-only inspection of the six Linux amd64 ASP.NET 10.0.16 image layers found no matching library.

[Repair 37b1309](https://github.com/Ektha2003/DevShield/commit/37b130936bf03d9e0afd81585bb6d1522aa218db) updated both Dockerfiles to copy the Node runtime dependency and run an actual TypeScript analyzer fixture under the image user. The manual installer reports the failed stage, rechecks that the database is empty and supports an explicit retry with a verified backup. The changed scripts and tests are under `deployment/manual`. No application schema, credential or workflow changes were needed.

| Check | Observed result |
| --- | --- |
| `bash deployment/manual/test-resume.sh` | Valid backup passed. Migration already started, changed .env, invalid dump and absent dump were rejected using isolated fixtures. |
| `bash -n`, `scp`, `sha256sum` | Verified the repair and the original release inputs before root execution. |
| `bash ./install.sh --resume-build` in the operator's verified release | Existing backups checked, runtime image built, seven EF migrations and 33 public application tables matched the original manifests. Hangfire job table verified. The operator's output confirmed a connection as the restricted runtime user, no published PostgreSQL port and a validated graceful Apache reload. No raw DB records were collected. |
| `ss -lnt`, `curl` on VPS loopback and `sha256sum` compared with `Get-FileHash` | API bound to 127.0.0.1 port 5080. No listener on 5432. HTTP testing site returned 200 for the landing page, docs and direct workspace URLs. All ten served files matched the release. Both health paths returned Healthy. Anonymous identity returned 401. HTTP login, webhook POST and SignalR negotiation returned 403. |
| `curl.exe` from outside the VPS | Temporary 8081 health request timed out twice. No firewall rules changed. A local SSH forwarding test was rejected by execution policy. |
| Local Playwright Chromium rendering of the matching release | Landing, docs navigation, refresh and signed-out route passed with controlled HTTP responses. No page errors. |
| `gh run watch 49733274602 --exit-status --interval 10` | [Existing isolated CI run passed](https://github.com/Ektha2003/DevShield/actions/runs/49733274602) in 72 seconds with a checkout action runtime warning. This tests the repository's separate disposable topology. |

The operator approved a dedicated HTTPS vhost on the existing DNS name only if unused. The site installer checks the existing name mappings, backs up DevShield files and checks Apache configuration and default sites before reloads. `bash deployment/manual/test-https-guards.sh` passed with synthetic exact names, aliases, wildcards and changed defaults. The first interactive attempt passed the HTTP challenge path probes. The operator entered cancel at the email prompt. The script restored the temporary test configuration and the public hostname continued to present an expired, mismatched certificate at that point.

### HTTPS verification after retry

The operator reran the verified `https-site.sh` from the release directory, registered with Certbot and obtained a trusted certificate. Apache syntax, API health, migration history, the low-privilege connection and the closed temporary listener were confirmed in the operator transcript. The HTTPS operation is manual. It did not add a deployment workflow or a certificate renewal timer.

| Check | Result |
| --- | --- |
| `openssl s_client -verify_hostname HOST -verify_return_error` with SNI and `openssl x509 -noout -dates -issuer` | Let's Encrypt issuer, valid through 16 March 2027 05:26 UTC |
| `curl --resolve HOST:443:ADDRESS https://HOST/health` on the VPS | Healthy, 200 over both IPv4 and IPv6 with certificate verification enabled |
| `curl.exe --noproxy "*"` from the external Windows machine | 308 from HTTP to HTTPS. HTTPS health, landing page, docs and direct repository route returned 200. Identity returned 401. |
| Playwright Chromium against the public HTTPS hostname, without request interception or TLS exceptions | Landing and login link rendered. Docs navigation and reload passed. Direct PR route required a session. No page errors. |
| `ss -lnt` after cutover | The API remained on loopback, with neither 8081 nor 5432 listening on the host. |
| Initial pre-credential probes | OAuth start and webhook endpoint returned 503. Same-origin SignalR negotiation returned 403 with no GitHub public origin configured. No active session was available. |

A signed read-only GitHub App request verified the existing App identity and client pairing, three active installations, subscribed events and repository permissions. The shared webhook was still pointed to the development tunnel at that time. No tokens, webhook bodies or account details are included here.

## 16 December 2026 · Separate production identity

The operator chose “Keep the shared App unchanged and use a separate production App” and “Approve owner password rotation through aaPanel”. Codex (GPT-6, exact variant and reasoning effort require manual confirmation) checked GitHub's App list and verified that the registration action was available. The existing development installation and tunnel remain unchanged. [HTTPS revision 89dfab2](https://github.com/Ektha2003/DevShield/commit/89dfab26aa75805f2a7abedcbeaeee7b8c8b600c) passed [Compose smoke](https://github.com/Ektha2003/DevShield/actions/runs/49735149108).

Under `deployment/manual`, `rotate-owner.py` prepares the approved root-only operation with a dump, SCRAM verifier, private login probe and atomic settings replacement. `register-app.py`, `enable-app.py` and `https.yaml` separate production from development. The intended browser handoff carries an encrypted registration code. Only the server exchanges it for credentials. See [operator and recovery steps](../../deployment/manual/security.md).

| Command or check | Observed result |
| --- | --- |
| `ssh -o BatchMode=yes devshield-vps` with identity and HTTPS health probes | Expected limited account and host, health returned Healthy |
| `Get-FileHash` and server `sha256sum` after SCP | Matched for the rotation helper, activation helper and override |
| `python -IB deployment/manual/test-operations.py -v` on Windows | 10 passed |
| `cd staging && python3 -IB test-operations.py` as the limited VPS user | 10 passed |

The tests exercised synthetic data, real RSA encryption and decryption, env parsing, OAuth state, permission checks and mocked network and Compose behavior. They did not submit GitHub registration, change the production role, start a container, verify real delivery or publish a Check Run. Operator confirmation and live integration outcomes must be recorded separately.

### Owner rotation and release permissions

The operator reported “Stopped during preflight. Do not retry automatically.” from the [first rotation helper](https://github.com/Ektha2003/DevShield/commit/99115d5741d921b85a763152badb1d5cc5ffb233). No pending replacement file was present. The limited account could inspect the uploaded archive but could not inspect the installed helpers inside the private release. The original archive recorded 0666 for both helpers. Independent workstation hashes matched the archive entries.

The operator ran the corrected, checksum-verified script with `--prepare-app --secure-helpers ROLE_SHA256 VERIFY_SHA256`. The aaPanel transcript confirmed both installed files had mode 0666, their hashes matched, and they were backed up and restricted. The dump catalog passed. The new owner login succeeded on the private network. Schema, Hangfire, the restricted API login and port checks passed. The temporary registration public key was generated. No database recreation or local configuration change was required.

| Verification | Observed result |
| --- | --- |
| `python -IB deployment/manual/test-operations.py` | Windows passed 11, skipped the POSIX mode test |
| `python3 -IB` with the same suite pointing to the staged v2 script | Ubuntu passed all 12, including read-only refusal, mismatched digest refusal and backup before mode repair |
| `umask 077`, `tar --no-same-owner --no-same-permissions` on the two helper entries, then `stat` and `sha256sum` | Disposable limited-user extraction produced 0600 with both hashes unchanged |
| HTTPS health and `ss -lnt` | Healthy, loopback API only, no host listeners on the temporary HTTP or database ports |

The updated [installation](../../deployment/manual/README.md) and [recovery](../../deployment/manual/security.md) instructions cover this failure. The separate private GitHub App registration reached GitHub's account confirmation page. No production sign-in or App installation was verified at that point.

### Registration callback recovery

The [mode repair](https://github.com/Ektha2003/DevShield/commit/d53830a8a56b6f04d9162d6fba3043ed06180230) passed [Compose smoke](https://github.com/Ektha2003/DevShield/actions/runs/49739056010). The real local registration callback failed before upload. The HTTP server lacked the public key already loaded by the workstation helper. The earlier test exercised encryption without calling the HTTP handler. The corrected `register-app.py` attaches the key to the server. The revised `test-operations.py` sends requests over loopback, rejects invalid state, follows the valid redirect and decrypts the synthetic envelope. Windows `python -IB deployment/manual/test-operations.py` passed 11 with one POSIX-only skip. Ubuntu `cd staging && python3 -IB test-operations.py` passed all 12. Live encrypted receipt and credential activation remain unverified.

### Private production App activation and sign-in

After the operator retried the callback, the corrected workstation helper exited successfully. The ciphertext SHA-256 matched the staged file and its mode was 0600. The operator ran a checksum-verified wrapper for `python3 -IB enable-app.py OWNER SLUG DIGEST` in the release. The transcript confirmed API checks before and after activation, the redirect, secure cookie and synthetic ping responses of 401 for missing and invalid signatures and 202 for a valid signature. Publishing started disabled. SSH subsequently confirmed removal of the transfer public key. [Callback repair f38bf08](https://github.com/Ektha2003/DevShield/commit/f38bf08538b737706b805df701a6259685e56555) passed [Compose smoke](https://github.com/Ektha2003/DevShield/actions/runs/49739659937).

External HTTPS probes with Python `http.client` returned 200 for health and SPA routes, 302 for GitHub login with S256 and the expected callback, 400 for an empty callback, 401 for anonymous identity, 403 for missing CSRF protection and 401 for a same-origin refresh without a session. Anonymous hub negotiation returned 401 on the public origin and 403 on a foreign origin. This did not establish an authenticated WebSocket.

The owner approved sign-in and demo-only installation. Browser sign-in reached the owner workspace. The installation picker showed one selected demo. On returning to production the authorized demo was available, and connecting it succeeded. A scan was requested. Manual synchronization reported success for the open demo PR and its head matched GitHub. No shared App configuration was changed.

### Demo verification and publication boundary

The operator approved “Approve the demo intent and Check Run publication” and later asked “CONTINUE”. Codex (GPT-6, precise variant and reasoning effort require manual confirmation) used the production UI, GitHub CLI, PowerShell, SSH and the operator's sanitized aaPanel output. The production scan reached Partial. The approved PR-linked intent was saved and activated with the reviewed workflow, job and artifact prefix. Analysis queued automatically. The UI showed four trusted tests passed, zero confirmed violations, two potential impacts and two incomplete results. Base and head both reported `csharp-unresolved-invocations`. Overall risk was Medium, assessment Partial and publication Disabled.

The first operator preflight refused to enable publishing. The diagnostic returned two repository records and two installation records, with exactly one authorized demo match and the expected open PR. Neither attempt changed the service. The workspace list alone cannot establish instance-wide isolation. The additional records were left untouched. The production App had no check on the reviewed head when queried with `gh api` before publication.

The operator command in `backend/DevShield.API/Program.cs` and `backend/DevShield.Infrastructure/Pipeline/PipelineCheckPublisher.cs` uses a single report, no web listener and no job worker. It shares the current PR validation and normal GitHub publisher. [Manual procedure](../../deployment/manual/README.md). No database migration. Tests in `tests/IntegrationTests/UnifiedPipelineTests.cs` exercised approval, repository and PR isolation, stale revisions, disabled publication and repeated attempts.

| Command | Result |
| --- | --- |
| `dotnet build backend/DevShield.sln -c Release --no-restore -v:q` | Zero warnings or errors |
| `dotnet test backend/DevShield.sln -c Release --no-build --logger 'console;verbosity=minimal'` | Final run passed 60 unit and 49 integration tests, none skipped. The disposable loopback PostgreSQL 18 cluster was stopped. |
| `dotnet publish backend/DevShield.API -c Release -r linux-x64 --self-contained false -p:UseAppHost=false -p:DebugType=None -o <temporary-output> -v:q` | Linux target verified. Calling the published DLL with missing arguments and disabled checks on the workstation returned 2 and 1 respectively. |
| `scp`, `sha256sum`, `bash -n` | Two temporary assemblies and a single-report wrapper matched their staging hashes. Shell syntax passed. No site release or global configuration change. |

Verified [2907ab9](https://github.com/Ektha2003/DevShield/commit/2907ab9194b0338c5394aebe2952061468f20bb0) with `git ls-remote origin refs/heads/fix/bugs`. The [isolated Compose run](https://github.com/Ektha2003/DevShield/actions/runs/50240863632) passed via `gh run watch 50240863632 --interval 20 --exit-status`. GitHub warned about the Node 20 target of the pinned checkout action. This did not deploy the application. At the time of that run, the production App check was still awaiting the operator's one-time command.

### Production Check Run verified on 18 December 2026

The first single-report wrapper stopped during integrity checks because its generated source directory was undefined. GitHub still had no check from the production App. Correcting the staging path and running the file copy and digest section in a private test directory verified both assemblies. The operator then ran the checksum-verified replacement through aaPanel. The temporary container used read-only assembly mounts and ran `publish-check` once with both revisions pinned. It printed a missing `libgssapi_krb5.so.2` warning, published the check and exited successfully. The operator's verification found one persisted check, global publishing disabled and a healthy API. No permanent image replacement or site deployment took place.

Independent `gh api repos/<demo>/commits/<head>/check-runs` verification filtered by production App slug returned one completed neutral check on the expected head. The details URL matched the report. The authenticated report changed from Disabled to Neutral, with IntentLock and trusted regression passed and CodeRipple partial. The PR remained open according to `gh pr view`. Public HTTPS health returned Healthy. `ss -lnt` confirmed the loopback API and no host listener on the database or former test port. This exercise did not verify automatic publication, a new live PR webhook, merge enforcement or certificate renewal.
