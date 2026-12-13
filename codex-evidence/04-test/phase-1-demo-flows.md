# Phase 1 demo workflows

The maintainer supplied the [independent read-only review dated 12 December 2026](../DevShield-codex-prompt.md) and asked Codex to “read this file and do all work mention inside this file.” This phase used commit `a58fe78` as its baseline.

| Review item | What the baseline showed | Phase 1 outcome |
| --- | --- | --- |
| 1.1 Session expiry | The client already shared one refresh per tab. | The regression test now requires five simultaneous unauthorized requests to complete after one refresh. |
| 1.2 Open PR import | The gateway, owner sync endpoint and sync button existed. Connecting a repository did not schedule import. | Connection and reconnection now enqueue work in the same transaction as the repository update. The existing worker imports eligible open PRs by repository ID. Authorized reviewers can also sync manually. |
| 1.3 Existing installation | Only the post-install setup redirect could begin binding. | A workspace owner can select an existing installation after fresh GitHub App user authorization. The API scopes the selection to the signed-in user, workspace and session and rechecks administration before binding. |
| 1.4 Reinstall | Repository uniqueness prevented reconnection through a replacement installation. The UI already avoided suspended installations by default. | A replacement installation can reclaim the existing repository row after revocation. Active competing installations return 409. The UI displays connection errors and the API lists active installations first. |
| 1.5 Recent analyses | Newest-first order and stable paging existed. Superseded runs were included by default and PR labels were absent. | History and dashboard rows now identify the repository and PR. History offers an explicit option to include superseded runs. |
| 1.6 Empty workspace | Pull requests, intents and rules already offered a repository connection link. | Browser coverage checks all three for the link and absence of a loading status. |
| 1.7 Report requests | Sections already handled loading and request failure separately. Failed sections lacked retry controls. | Each evidence section can retry independently. The browser test delays, fails and retries the findings request and checks the successful empty state. |
| 1.8 Badge colors | Report risk styling depended on converting multiple React children to a string. | An explicit tone selects the CSS class. The browser test verifies the High risk class on the rendered badge. |
| 1.9 Verdict | A pending required test could hide a confirmed IntentLock violation. | The report and check summary show Blocked for an enforceable violation even when required verification is incomplete. Cancelled runs retain their lifecycle status. |
| 1.10 Redirects | Sign-in already opened the workspace and check links already opened the report. Installation confirmation and readable callback failures were missing. | Binding shows confirmation in the intended workspace. Browser callback failures open a recovery page. Check links support a validated HTTPS frontend origin. |
| 1.11 Unknown routes | An unknown workspace route displayed the dashboard. | A dedicated page explains the missing route and links to the overview. |
| 1.12 Internal navigation | Disconnect and analyze already used the router. | Sign-out now uses the router after clearing the session cache. |
| 1.13 Analyze errors | The PR row already rendered an inline action error. | The API error helper also exposes actionable forbidden, missing resource and expired claim details. |

## Verification on Windows

The .NET commands used Release configuration and a separate PostgreSQL 18 cluster on loopback. The integration suite created isolated test schemas and used a fake GitHub gateway. The worker test invoked the same inbox drain method Hangfire schedules. The browser tests used controlled API responses.

| Command | Observed outcome |
| --- | --- |
| `dotnet build backend/DevShield.sln` | Succeeded with zero warnings and zero errors |
| `dotnet test backend/DevShield.sln` | 48 unit tests and 34 integration tests passed, zero skipped |
| `npm --prefix frontend run typecheck` | Passed |
| `npm --prefix frontend run lint` | Passed |
| `npm --prefix frontend test` | 16 tests passed |
| `npm --prefix frontend run build` | Passed with a bundler warning for a React compiler runtime directive |
| `npm --prefix frontend run test:e2e` | 16 Chromium tests passed |

An early build caught a conflicting LINQ range variable. A browser run caught an ambiguous assertion that matched both the transient loading status and the confirmation. Both were corrected before the passing runs.

The commit containing this record includes the GitHub API routes, gateway and installation service, pipeline query and verdict changes, frontend client and pages, regression tests, configuration templates and setup instructions. No schema migration was needed. Codex used source inspection, edits, PowerShell, Git, .NET, PostgreSQL, npm and Playwright. Exact model variant and reasoning setting require manual confirmation. Live GitHub consent, live webhook delivery and maintainer acceptance require separate verification. See the [GitHub App setup guide](../../docs/github-app-setup.md).
