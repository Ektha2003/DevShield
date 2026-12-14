# Checkout PR verification

14 December 2026. Starting DevShield revision `3828c77`. The maintainer requested “please test the remaining flow from linking a PR and activating the intent to IntentLock and CodeRipple analysis and GitHub check publishing using a demo repository. Do not modify SmartStock.”

## Live GitHub setup

Codex used PowerShell, Git, GitHub CLI, read-only installation metadata and the GitHub settings UI. The demo uses a new private repository populated from the tracked checkout fixture in `demo-projects/checkout`. Only the API, tests, web client and Git control files went into its baseline. No workflow was added or run.

The same-repository PR was opened ready for review because DevShield excludes draft PRs. `gh pr view 1 --json state,baseRefOid,headRefOid,isDraft,files` in the demo confirmed an open PR from `f9f0bf839dfaa3569044f3fb07e2ed15c6c8fc82` against `ab4a9eb20e3b58d9290889f2e890afa6e181840c`. Only `web/Checkout.js` changed. The PR remains unmerged. No SmartStock changes were made.

The App installation uses selected repositories with Checks write access. GitHub CLI received HTTP 403 when adding the new demo. GitHub settings required email verification. The installation inventory did not include the demo and the GitHub Check Runs API returned zero checks on its head. Live linking, approval, analysis and publication remain unverified pending access.

## Local integration test

Added `LinkingAndApprovingDraftAutomaticallyPublishesCombinedEvidenceForReviewedHead` to `tests/IntegrationTests/UnifiedPipelineTests.cs`. The test uses an isolated PostgreSQL instance, real policy and pipeline services, and a simulated GitHub provider. The provider models removal of an OpenAPI endpoint outside the approved web scope, independently of the live PR.

```powershell
dotnet test backend/DevShield.sln -c Release --no-restore --filter "FullyQualifiedName~IntentLockIntegrationTests|FullyQualifiedName~UnifiedPipelineTests|FullyQualifiedName~GitHubCheckGatewayTests|FullyQualifiedName~CodeRipple|FullyQualifiedName~IntentLockTests|FullyQualifiedName~PipelineRiskTests"
```

Initial PostgreSQL setup rejected `--pwfile=-`. Retried with a temporary password file removed immediately after initialization. Set `DEVSHIELD_TEST_POSTGRES` only for the disposable test instance. Baseline passed 36 unit and 8 integration tests. After adding the test, 36 unit and 9 integration tests passed with zero failures or skips. Both instances stopped normally.

The test linked revision 1 to a PR as revision 2, rejected activation against a stale head, then approved the matching revision. A fresh worker scope picked up the queued run without a manual analysis request. It recorded a confirmed IntentLock scope violation and a CodeRipple endpoint removal. The test gateway received in-progress and completed check messages with a failure conclusion for the reviewed head. These messages were local assertions only.

Changed files include the integration test, this record and `docs/progress.md`. Model selection, reasoning effort and independent human review require manual confirmation.
