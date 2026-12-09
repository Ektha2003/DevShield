# Unified pull request pipeline

**Date:** 2026-12-09
**Lifecycle stages:** Build, Test, Document, Automate
**Prompt:** “Integrate IntentLock and CodeRipple into a unified DevShield pull request analysis pipeline.” The request specified webhook scheduling, revision pinning, GitHub Checks, trusted regression evidence, risk categories, APIs, failure cases and a controlled .NET/React demo.
**Human review:** Pending
**Live GitHub App and Actions verification:** Pending authorized fixture credentials and repository

## Implementation

- PipelineQueue fingerprints base/head revisions, approved intent and policy versions, consumer mappings, risk policy and completed workflow observations. PostgreSQL locks serialize enqueue, cancellation and retry.
- PipelineProcessor leases a run, compares pinned Git revisions once, runs IntentLock and CodeRipple, retrieves verified workflow evidence, and saves findings and combined risk in a guarded transaction. It rechecks repository access, pull request revisions and lease ownership before commit. A newer webhook supersedes the old run.
- Transient comparison errors retry with bounded backoff. Expired leases are recoverable. Engine failures can yield partial results with incomplete-verification findings. Authorized users can retry finished runs or cancel active runs.
- PipelineCheckPublisher publishes in-progress and final Check Runs with findings, verification status, report link and supported annotations. Publication retries are persisted and uncertain writes are reconciled. The final success, failure or neutral conclusion blocks merging only when an administrator requires the DevShield App check.
- Workflow completion is re-queried from GitHub. Workflow, repository, job, attempt and tested SHA must match. Artifact size, digest, ZIP path and structure, JSON schema and counters are validated. Repository code is never executed on the DevShield server.
- Authenticated APIs expose PR projections, analysis history and findings, regression results, retry, cancellation, and dashboard totals and trends. SignalR progress is filtered to current workspace members with repository access.
- The controlled checkout demo has a pinned workflow_dispatch workflow. It checks out the reviewed harness from protected main and tests the requested commit separately on an isolated GitHub-hosted runner with contents: read and no deployment secrets.

## Verification

Observed on 2026-12-09:

- dotnet build backend/DevShield.sln -c Release — passed with zero warnings and errors.
- dotnet test backend/DevShield.sln -c Release --no-build --logger 'console;verbosity=minimal' with a temporary PostgreSQL 17 test connection — 42 unit tests and 28 integration tests passed; no skips.
- dotnet ef migrations has-pending-model-changes --project backend/DevShield.Infrastructure --startup-project backend/DevShield.API --configuration Release --no-build — no model changes pending.
- dotnet test demo-projects/checkout/tests/Checkout.Tests.csproj -c Release — 3 passed.
- npm --prefix demo-projects/checkout/web ci --ignore-scripts — completed; npm reported 0 vulnerabilities. npm --prefix demo-projects/checkout/web test — 1 passed.
- The report generator was run against the actual local .NET TRX and Node TAP outputs. It emitted a schema-shaped report with 4 total, 4 passed, 0 failed and 0 skipped. This validates the local report transformation, not a GitHub-hosted workflow run.
- The initial full test run exposed a missing GitHub client ID in the Check Run gateway test configuration. The fixture was corrected, and the final full run passed.

Live GitHub Check publication, hosted workflow execution and branch protection were not exercised with real credentials.

## Decisions and limitations

- Risk levels describe severity and verification completeness; they are not calibrated production-failure probabilities.
- CodeRipple impacts remain potential unless supported evidence establishes a confirmed violation.
- Missing trusted tests and incomplete engine coverage remain visible as incomplete verification.
- Artifacts establish run provenance and validated format. Their value still depends on reviewed test code and meaningful assertions.
- The exact model build and reasoning-effort selection were not exposed; manual confirmation is required. Human review and real GitHub execution remain pending.

## Suggested commit message

feat: integrate unified pull request analysis pipeline
