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
