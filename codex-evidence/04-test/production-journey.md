# Live production journey · December 18, 2026

## Request and scope

> Please test the complete application on my live VPS now, from GitHub login and repository connection to intent registration, PR analysis and GitHub check publishing. Fix any issues you find.

> Approve demo-only automatic checks and equivalent intent version

The operator approved a single demo connection. No branch protection, source, PR or installation changes were made in the demo. Other installations stayed out of scope. Codex used PowerShell, GitHub CLI, browser interaction, patches, Git, tests and restricted SSH staging. Model identifier and reasoning effort require manual confirmation.

## Production observations

- Started from `b1c5962`. Signed out, returned through GitHub, opened the owner dashboard and verified the existing App picker. A fresh login after the deployment also succeeded. The App was already installed.
- Manual PR sync returned the open PR and matched the base and head observed through GitHub CLI. No new signed delivery was shown for this demo. No test push or webhook replay was requested.
- Saved an equivalent draft in the intent wizard. Version 1 remained active. Compared the approved path, controller protection, contract, job, artifact prefix and matching recipe digest before activation.
- [Release 16fc422](https://github.com/Ektha2003/DevShield/commit/16fc422) added the exclusive server-owned repository selector and tests in PipelineCheckPublisher and UnifiedPipelineTests. App and Repositories now explain scan reuse and revalidate a single connection. The workflow browser suite and pipeline guide cover those changes.
- The live Refresh connection action verified the demo through the existing connection endpoint. This tested revalidation of an existing connection. It did not disconnect an active repository or grant additional access. Scan returned the existing partial snapshot for the unchanged default branch. The revised message and real endpoint and source inventory appeared.
- Activation superseded version 1 and triggered a new report for version 2. The browser showed Running followed by Partial, medium risk, zero confirmed violations, two potential impacts and two unresolved invocation findings. IntentLock passed. GitHub CLI confirmed the workflow and successful required job at the PR head and a non-expired artifact. The report showed four passes with no failures or skips. The graph displayed four nodes, two edges and four impact paths.
- The code indexer could not bind the test project calls across the project reference and external test package on each revision. See [coverage investigation](../../docs/remaining-issues-resolution.md). No external project builds were run on the VPS.
- The first version 2 run showed publishing disabled. The pre-existing neutral Check Run linked to an older report. It cannot establish that this deployment published the new report.
- One older tab showed the session unavailable screen. The precise cause of that live incident is unconfirmed. A controlled two-tab expiry test reproduced two simultaneous refresh submissions. [Change 4dae980](https://github.com/Ektha2003/DevShield/commit/4dae980) coordinates those requests through Web Locks in the API client and adds a browser regression test and frontend guide. Browsers without Web Locks retain per-tab coordination.

## Verification

| Command or procedure | Observed outcome |
| --- | --- |
| `dotnet build backend/DevShield.sln -c Release --no-restore` | No warnings or errors. |
| `dotnet test backend/DevShield.sln -c Release --no-build --logger 'console;verbosity=minimal'` | 60 unit and 51 integration tests passed with no skips on disposable local PostgreSQL. Included separate workspace connections with matching GitHub IDs and invalid selectors. Stopped the disposable instance. |
| In frontend, `npm run typecheck`, `npm run lint`, `npm test`, `npm run build` | Passed for the initial deployment, including 45 Vitest tests. |
| `npm run test:e2e -- --grep 'repeated scan\|repository actions'` and `npm run test:e2e -- --grep 'revalidate a single connection'` | Two scan tests and one connection test passed. These tests intercept API calls and deliberately abort SignalR. |
| [Main release run](https://github.com/Ektha2003/DevShield/actions/runs/50247145649) | Seven release tests, 60 unit, 51 integration, 45 frontend unit and 26 browser tests passed. Compose smoke and deployment passed. Receiver reported verified backup, API, HTTPS, SPA, assets and access controls. |
| Public TLS probes with Python urllib, redirects disabled | Release marker matched. Root, SPA routes, assets and health returned 200. Anonymous identity and hub negotiation returned 401. Login returned 302 to GitHub with the HTTPS callback and a Secure HttpOnly cookie. |
| `npm run test:e2e -- --grep 'two tabs'` before correction | Failed with two refresh requests instead of one. |
| `npm run typecheck`, `npm run lint`, `npm test`, `npm run test:e2e -- --grep 'two tabs\|revalidate a single connection\|repeated scan\|sign-in'` | Passed after correction. 45 unit tests and five selected Playwright tests. |
| `gh pr view`, `gh api` for runs, jobs, artifacts and commit checks, `gh run view`, `git ls-remote` | Compared revision, job and report identity independently of the SPA. No cookies or secrets recorded. |
| [Session fix branch build](https://github.com/Ektha2003/DevShield/actions/runs/50277983437) and [production release](https://github.com/Ektha2003/DevShield/actions/runs/50278201017) | Branch deployment skipped. Main passed 7 release, 60 unit, 51 integration, 45 Vitest and 27 Playwright tests, Compose smoke and verified deployment. A probe during rollout still saw the prior revision. After deployment the public marker, client bundle, health and protected routes matched the new release. The signed-in report reloaded with its trusted test totals after the API restart. |

## Operator handoff

The deployment identity cannot change root-owned Compose settings. The scoped helper for `4dae980` was staged using SCP and checked using `bash -n`, `Get-FileHash` and `sha256sum`. It verifies the running image and exact demo revisions, backs up the API override and checks service health. The first script was bound to the previous release. Use only the current revision. A root confirmation and a fresh retry with the GitHub details URL matching the new report remain necessary for live automatic publication evidence.
