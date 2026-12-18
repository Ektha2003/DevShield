# Production delivery · 18 December 2026

The user requested “Please deploy all the latest frontend and backend changes to my VPS and configure automatic deployment using GitHub Actions with backups, health checks and rollback protection.” The user chose “Approve main-only automation and merge the tested release”. Codex used GPT-6. Exact variant and reasoning effort require manual confirmation. Tools included Git, GitHub CLI, PowerShell, Python, SSH, SCP and GitHub-hosted Actions.

## Investigation and controls

The live application previously had the original manual API and site. The newer repository UI and single-report publisher were on `fix/bugs`. Main-only history consisted of two merge commits. Integrating the history in [04e5c3f](https://github.com/Ektha2003/DevShield/commit/04e5c3f4f8c7fa9587b37b81453c0cf660f93851) produced no independent file changes. `git rev-parse <ref>:backend/DevShield.Infrastructure/Persistence/Migrations` returned identical migration trees. No migration was needed.

[Release implementation](https://github.com/Ektha2003/DevShield/commit/d5fd403f4e013c7f475953094aeddb57ba3165c7) changed the Compose smoke workflow to be reusable, added the release workflow and added the receiver, Dockerfile and tests under `deployment/release`. [Installer and first release](https://github.com/Ektha2003/DevShield/commit/87f4b797e58dffe40c24a6e812d0d0f8c56aa92e) includes the restricted account installer. The operator ran the hash-verified installation in aaPanel. `gh api` confirmed the environment branch policy permits main only. No production secret values were recorded. See [operations and recovery](../../docs/production-releases.md).

## Tests and live results

| Verification | Observed result |
| --- | --- |
| `python3 -IB test_release.py` in isolated VPS staging | Seven passed, including rejected unsafe archives, stale refs, digest and schema mismatches, simulated failed releases and recovery markers. |
| [Branch validation](https://github.com/Ektha2003/DevShield/actions/runs/50243344357) | Application build and Compose passed. Production skipped. The downloaded checkout artifact SHA-256 matched GitHub. Windows lacks Linux fcntl, so only the archive validation routines ran locally with that import stubbed. The Linux receiver ran without stubs. |
| `git push --atomic origin HEAD:refs/heads/fix/bugs HEAD:refs/heads/main` | Both heads matched the reviewed commit. No history rewrite. |
| `gh run watch 50244019772 --exit-status --interval 25` and `gh run view 50244019772 --log` | [Production push](https://github.com/Ektha2003/DevShield/actions/runs/50244019772) succeeded. Seven release tests, 60 .NET unit tests, 49 PostgreSQL integration tests, 45 Vitest tests and 24 Playwright tests passed. The production job confirmed backup, API, HTTPS, SPA, assets and access controls. |
| GitHub artifact metadata | First production ZIP SHA-256 `0d6b1f9a938920c90ddb6ebcc7de59cb2b23905f96fd493e894e70da9c61244d`. The receiver checks the digest against GitHub before extraction. |
| Python HTTPS probes and `ss -lnt` | Revision matched. Landing page, repository and PR routes, main JS/CSS and health returned 200. The grouped buttons and scan progress markers were present. Anonymous identity and hub negotiation returned 401. Login returned 302 with the expected callback and secure HttpOnly cookie. API was loopback-only, with no host database or temporary site listener. |
| Ubuntu isolated recovery drill | Injected a site verification error with simulated Docker commands. Real directory exchange, backup copy and runtime tag reversal restored the prior files and removed the pending marker. No live outage or database restore was induced. |

After the first release, a read-only process check found that the newly allocated system UID overlapped the container's PostgreSQL process UID. The operator backed up account files and assigned the release user a separate free ID. The installation guard now checks for occupied IDs. No database ownership change was requested. The root preflight passed afterward. This exercise verified pre-release on-host backup with catalog checking. Off-host retention, a complete database restore drill and certificate renewal are separate work.
