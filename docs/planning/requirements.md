# Requirements and release scope

## Mandatory 15-day MVP

| ID | Functional requirement | Acceptance |
| --- | --- | --- |
| F01 | GitHub OAuth identity, personal tenant bootstrap, owner-managed membership for existing GitHub identities, revocable JWT cookie session and repository grants | A01 |
| F02 | Verified GitHub App installation binding and scoped repository connection, with removal and suspension handling | A02 |
| F03 | Bounded baseline scan, revisioned graphs, C# and TypeScript source parsing and graph/table views | A03 |
| F04 | PR-bound immutable intent revisions, approved scope, protected paths, supported OpenAPI invariants and required workflow configuration | A04 |
| F05 | Signed PR events plus manual rerun, durable dispatch, deduplication, retry and supersession | A05 |
| F06 | IntentLock path, approval and policy evaluation with independent evidence classes | A04, A06 |
| F07 | CodeRipple OpenAPI compatibility, narrowly supported PostgreSQL DDL, explicit two-repository consumer mapping and bounded traversal | A07 |
| F08 | Regression evidence from GitHub-hosted tests with trusted workflow identity, provenance and exact analyzed head | A08 |
| F09 | Combined deterministic risk, separate completeness and policy verdict, required IntentLock and advisory CodeRipple Check Runs | A09 |
| F10 | Review deep links, actionable evidence, live status and paginated history and reports | A10 |
| F11 | Two ecommerce demo repos, GHCR images, CI, one-domain Ubuntu VPS, documented deploy, backup and rollback drills and genuine competition evidence | A11–A13 |

## Optional enhancements

CSV export, richer charts, graph clustering, email notifications, inline GitHub annotations, automated rerun UI shortcuts, additional compatibility rules and path presets. Implement only after mandatory gates pass.

## Future commercial release

Organization-scale onboarding and discovery, SSO/SCIM, fine-grained custom roles, organization policy inheritance, approval delegation with audit, more providers and languages, richer semantic/runtime evidence, fork and merge queue support, private reporting exports and integrations, configurable retention and governance, high availability and commercial support. Billing, SLAs and compliance claims require separate discovery and validation.

## Non-functional requirements

| ID | Proposed target | How to verify |
| --- | --- | --- |
| N01 Security | Cross-tenant requests and subscriptions return zero protected records. OAuth state is single-use, writes require anti-CSRF, and only HTTPS exposes app routes. | Negative API/hub matrix and VPS smoke test |
| N02 Resource bounds | Per scan cap of 1,000 eligible files, 512 KiB per file and 20 MiB aggregate. 120-second analyzer budget and 10,000-node graph cap. | Fixture at and above each cap. Cap produces incomplete evidence. |
| N03 Responsiveness | On demo VPS over 20 sequential warm samples, 95th-percentile webhook acknowledgement under 1 second and run-summary response under 500 ms. Static analysis under 120 seconds on each of five demo PR runs, excluding GitHub runner wait. | Log conditions, host specs, raw timings and observed targets |
| N04 Reliability | Replay ten deliveries and restart a worker mid-job. One logical evaluation per input/evidence revision and no lost work. | Integration and restart drill |
| N05 Recoverability | Daily encrypted off-host backups. Targets are RPO ≤24 hours and RTO ≤2 hours. | Measure backup age and distinct-database restore timing |
| N06 Accessibility | Core sign-in, review and history flows operable by keyboard with visible focus. Graph content also available in a table. | Playwright and manual keyboard review |
| N07 Audit and privacy | Every decision includes source revisions, rule/analyzer versions and evidence class. No tokens, raw webhook payloads or full source stored in logs. Proposed 30-day finding/graph retention with active-run exception. | Audit fixtures, log inspection and retention dry run |
| N08 Observability | Correlate delivery, job and result by IDs. Expose queue age, attempt count and redacted failure categories internally. Minimal public health payload. | Follow a successful and failed demo run across logs |

API errors use ProblemDetails, cursor pagination and conditional policy/approval writes. Repository removal denies viewing and new work immediately after reconciliation. Retained audit data remains governed by tenant access and retention.
