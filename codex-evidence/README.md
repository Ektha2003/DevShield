# Competition evidence

[Manual VPS deployment](07-ship/manual-vps.md) records the clean release, isolated database rehearsal, SSH staging, operator handoff and live verification status.

[Public homepage](04-test/homepage.md) covers layout, readability and navigation tests.

[Workspace and pull request layout](04-test/pull-request-design.md) covers responsive rendering, keyboard navigation and report actions.

[Guided intent registration](04-test/intent-registration.md) records discovery, approval safety, SmartStock inspection and automated tests.

The [existing installation callback investigation](04-test/installation-callback.md) covers GitHub client credential rejection, the recovery screen and local checks.

| Lifecycle stage | Capture | Status |
| --- | --- | --- |
| Understand | Actual prompts and requirements decisions | [GitHub OAuth 503 root cause](01-understand/github-credentials.md), [Detailed planning research](01-understand/README.md), [initial architecture](01-architecture.md) |
| Plan | Design, acceptance gates and approval | [Detailed planning](02-plan/README.md), [initial architecture](01-architecture.md) |
| Build | Implementation, changed files and commits | [Workspace route fix](03-build/workspace-route.md), [GitHub credentials and local HTTPS](03-build/github-credentials.md), [API Dev Tunnel](14-api-dev-tunnel.md), [Frontend/backend verification](13-frontend-backend-verification.md), [Database startup migrations](12-startup-migrations.md), [Frontend/backend integration](11-frontend-backend-integration.md), [Light theme default](10-light-theme.md), [Frontend](09-frontend.md), [Unified PR pipeline](08-unified-pipeline.md), [CodeRipple](07-code-ripple.md), [IntentLock](06-intent-lock.md), [Repository scanning](05-repository-scanning.md), [GitHub integration](04-github-integration.md), [backend foundation](03-backend-foundation.md), [local foundation](02-foundation.md) |
| Test | Commands, fixtures, results and CI links | [GitHub credential verification](04-test/github-credentials.md), [API Dev Tunnel](14-api-dev-tunnel.md), [Frontend/backend verification](13-frontend-backend-verification.md), [Independent QA evidence](04-test/README.md), [test report](../docs/test-report.md), [benchmark results](../docs/benchmark-results.md), [Frontend/backend integration](11-frontend-backend-integration.md), [Light theme default](10-light-theme.md), [Frontend](09-frontend.md), [Unified PR pipeline](08-unified-pipeline.md), [CodeRipple](07-code-ripple.md), [IntentLock](06-intent-lock.md), [Repository scanning](05-repository-scanning.md), [GitHub integration](04-github-integration.md), [backend foundation](03-backend-foundation.md), [local foundation](02-foundation.md) |
| Review | Findings, fixes and human approval | [GitHub credential security review](05-review/github-credentials.md), [Independent security review evidence](05-review/README.md), [security review](../docs/security-review.md), [known limitations](../docs/known-limitations.md); human review pending |
| Document | Design, runbooks and demo instructions | [Test report](../docs/test-report.md), [benchmark results](../docs/benchmark-results.md), [security review](../docs/security-review.md), [known limitations](../docs/known-limitations.md), [Frontend/backend integration matrix](../docs/frontend-backend-integration-matrix.md), [verification report](../docs/frontend-backend-integration-verification.md), [Unified PR pipeline](08-unified-pipeline.md), [Architecture phase](01-architecture.md), [foundation](02-foundation.md) |
| Ship | Release digests, smoke checks and recovery logs | [Manual VPS](07-ship/manual-vps.md), [production release](08-automate/production-releases.md) |
| Automate | Workflow runs, schedules and backup evidence | [GitHub Actions and rollback testing](08-automate/production-releases.md) |

For each milestone record date, stage, exact prompt or verbatim excerpt with chat reference, capabilities used, model and reasoning settings, decisions, changed files, verification commands and actual results, Git commits, human review, deployment and automation evidence and remaining limitations. Mark unknown model or reasoning settings as requiring manual confirmation. Redact secrets before attaching evidence.

The [December workspace review](04-test/application-review.md) covers application fixes and verification across the API, database and browser.

The [Phase 1 demo workflow record](04-test/phase-1-demo-flows.md) compares the maintainer’s review with the baseline and records the test outcomes.

## Core verification, 14–15 December 2026

[Understand](01-understand/core-verification.md) · [Plan](02-plan/core-verification.md) · [Build](03-build/core-verification.md) · [Test](04-test/core-verification.md) · [Review](05-review/core-verification.md) · [Document](06-document/core-verification.md) · [Ship](07-ship/core-verification.md) · [Automate](08-automate/core-verification.md)
