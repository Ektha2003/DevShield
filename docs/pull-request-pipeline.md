# Unified pull request analysis

DevShield creates one current run per supported open, same-repository, non-draft pull request and its pinned inputs. A signed webhook is acknowledged after the delivery is stored. The Hangfire inbox rereads the live PR, authorizes the installation, and commits the PR projection and queued run together. An identical delivery or an unchanged projection reuses the current run.

The run pins the base and head commits, target branch, approved intent revision, repository policy version, head-bound overrides, authorized consumer mappings, and risk settings. A relevant completed workflow notification can create a new generation for the same head. A webhook is a scheduling signal. Verification rechecks the workflow and artefact with the GitHub API.

## Processing and recovery

1. A database lease allows one worker to process each run. The worker requests an in-progress GitHub Check, compares pinned Git data once, evaluates IntentLock with verified regression evidence, and passes the same comparison to CodeRipple.
2. IntentLock and CodeRipple retain distinct findings. The final transaction checks the lease, current PR revision and active repository access before writing evidence and the summary. Historical reports retain their original inputs. A superseded worker cannot replace the current report.
3. SignalR sends `AnalysisProgress` via `/hubs/analysis` with workspace, repository, run ID, head, status, and percentage. It targets currently authorized repository users. Clients can refresh the report and match the active run ID and head after connecting or reconnecting.
4. Transient comparison failures retry up to four attempts with backoff. Restarted workers can reclaim an expired lease. A partial engine can still produce findings the other engine can use. Cancellation invalidates the commit lease. In-flight HTTP requests can finish while the worker unwinds.
5. Check publication has its own persisted retry state and up to six attempts. The publisher rereads GitHub's open PR, base branch and exact SHAs before each write. A publishing failure leaves the stored analysis available. A manual retry creates a fresh generation for the current PR.

## Risk and checks

| Evidence | Risk treatment |
| --- | --- |
| Confirmed violations | Use the highest severity with the configured confirmed floor. |
| Potential impacts | Use the highest severity up to the advisory ceiling. |
| Informational and approved overrides | Retain them in the report at Low. |
| Incomplete verification | Apply the incomplete floor. Missing approved intent, missing trusted required evidence and incomplete IntentLock coverage leave required verification incomplete. |

The combined risk is the highest contributing level. The levels are Low, Medium, High and Critical. The report shows per-category counts and the policy reason for each level. The levels describe evidence severity and coverage.

| Configuration | Default |
| --- | --- |
| `Risk__ConfirmedFloor` | `Medium` |
| `Risk__PotentialCeiling` | `High` |
| `Risk__IncompleteFloor` | `Medium` |
| `Checks__Enabled` | `true` |
| `Checks__AutomaticRepositoryId` | Optional exclusive DevShield repository UUID. Leave unset to use the global default. |
| `GitHub__PublicOrigin` | Set to the public HTTPS origin to enable report links and Check Runs. |

The check is named **DevShield** and is published by the installed GitHub App. A clean complete run yields `success`. Advisory findings or CodeRipple coverage gaps yield `neutral` when required IntentLock verification passes. Unoverridden confirmed IntentLock findings or incomplete required verification yield `failure`. Cancelled runs use `cancelled` when the revision is still current. The check shows counts by evidence category, an engine and severity breakdown, up to 20 head-side diff annotations for confirmed scope or protected-path findings, and an authenticated report URL.

GitHub checks attach to commits. Once DevShield knows that distinct open PRs share a head in the repository, it publishes a generic failure for that head. Use distinct head commits and retry the remaining PR after resolving the ambiguity.

Retrying an analysis after its check has completed starts a new Check Run even when the commit is unchanged. This preserves the previous conclusion, timestamps and annotations in GitHub history. The external ID includes the repository, head and analysis ID so a network retry of the same publication can reconcile the existing check. A successor can take over a pending check on the same head, for example when test evidence arrives. The database tracks the latest check for the head. The publisher verifies the App, head, external ID, status, conclusion and report URL before recording success. To verify a rerun, match GitHub's details link to the new report and compare the head SHA.

A GitHub repository administrator can require **DevShield** through a branch rule or ruleset after the App has published it. Select the installed DevShield App as the expected source. Use strict status checks when the base must be current. GitHub accepts `success`, `neutral`, and `skipped` for required checks, so DevShield uses failure for incomplete required verification. [GitHub protected branches and required status checks](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-protected-branches/about-protected-branches) · [GitHub Check Runs API](https://docs.github.com/en/rest/checks/runs)

### Restrict publishing to one connection

Keep `Checks__Enabled=false` in the production API environment. To opt in a single repository, set `Checks__AutomaticRepositoryId` to the internal UUID from its workspace repository detail URL after verifying the installation and GitHub repository ID. Back up the Compose override, validate the configuration and recreate only the API. A configured selector replaces the global default. Empty or invalid values deny all publishing. The one-time command additionally requires its explicit enable switch and respects the same restriction.

Only new or pending reports are eligible. Recheck the head SHA and GitHub report link after analysis. To stop future publication, remove the selector with the global switch still off and recreate the API. Existing checks remain on GitHub.

## Trusted regression evidence

Approve the workflow's numeric ID, repository-relative path, SHA-256 of the UTF-8 recipe, and exact job name in the approved intent or repository rule. DevShield accepts same-repository `push` or `workflow_dispatch` jobs on GitHub-hosted runners. It verifies the same recipe digest at both revisions, the current completed run attempt, the job name, and the head SHA. The approved recipe should check out the event SHA, pin action revisions, use read-only permissions, and keep secrets and protected environments out of the job. Review changes to the tests and the recipe separately. GitHub's conclusion and the approved artifact are evidence of the configured job, whose coverage depends on its tests.

To require an artifact, set `artifactName` to the approved artifact name prefix. The workflow uploads an artifact named `<artifactName>-<run attempt>` containing one `devshield-tests.json` file at the archive root. The report schema has exactly these fields.

| Field | Requirement |
| --- | --- |
| `version` | Integer `1` |
| `runId`, `attempt` | Exact provider run and attempt |
| `job`, `headSha` | Exact configured job and tested head SHA |
| `total`, `passed`, `failed`, `skipped` | Non-negative integers with at least one executed check and counts that add to total |

The download is bounded to 2 MiB and one regular entry with at most 256 KiB after decompression. DevShield validates repository and run metadata, the SHA-256 digest, the ZIP structure and the exact JSON schema. It keeps only selected IDs, digest and counts. It follows an HTTPS redirect to an approved GitHub storage host without forwarding the installation credential. A missing, invalid or contradictory artifact leaves a successful job unverified. An independently verified failed job still counts as failure. [GitHub Actions artifacts API](https://docs.github.com/en/rest/actions/artifacts)

## API

All requests below use `/api/v1` and the authorized `workspaceId` query parameter. Same-origin writes require `X-DevShield-CSRF: 1`.

| Method and path | Result |
| --- | --- |
| GET `/repositories/{id}/pull-requests` | Open pull requests |
| GET `/pull-requests/{id}` | Projected PR, exact revisions and active analysis ID |
| POST `/pull-requests/{id}/analyse` | Queue or return the existing unified generation |
| GET `/analyses` | Cursor-paged reports, with optional `repositoryId`, `cursor`, and `pageSize` |
| GET `/analyses/{id}` | Status, revisions, risk and publication state |
| GET `/analyses/{id}/findings` | Cursor-paged evidence from both engines |
| GET `/analyses/{id}/regression-results` | Verified job records and unresolved required checks |
| POST `/analyses/{id}/retry` | Fresh generation for the current finished run |
| POST `/analyses/{id}/cancel` | Cancel the current queued or running generation |
| GET `/dashboard/summary` | Current runs grouped by status and risk for accessible repositories |
| GET `/dashboard/trends` | UTC daily totals by risk and incomplete status over `days`, from 1 to 90 |

The existing CodeRipple impact, graph, API-change and schema-change endpoints accept the unified report ID. Cross-repository graph paths are filtered by the caller's current repository access. The shared risk and Check summary use repository-local findings.

Run the [controlled checkout demo](../demo-projects/checkout/README.md) for the live GitHub procedure. See the [phase evidence](../codex-evidence/08-unified-pipeline.md) for observed local results.

The demo workflow is manually dispatched with an exact commit SHA and is checked in on the protected default branch. It checks out the reviewed harness from main, places the requested source revision in a separate directory, and runs the .NET and React tests on an Ubuntu GitHub-hosted runner. Its token has contents: read; checkout does not persist credentials, package lifecycle scripts are disabled, and the job receives no DevShield or deployment secrets. The harness derives artifact counts from the .NET TRX and Node TAP outputs, records the actual checked-out SHA, and uploads only the fixed JSON report. A failed suite still fails the workflow. The workflow intentionally does not use pull_request_target. The DevShield integration validates artifact schema and provenance, but test code still needs human review for meaningful coverage.
