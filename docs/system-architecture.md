# System architecture

```mermaid
flowchart LR
  U[Browser] --> N[Host Nginx]
  G[GitHub] --> N
  N --> F[React frontend]
  N --> A[ASP.NET Core API and Hangfire]
  A --> P[(PostgreSQL)]
  A --> T[Bounded TypeScript parser]
  A --> G
  G --> R[GitHub-hosted test runners]
```

## Boundaries

`DevShield.Domain` defines intent, policies, findings and run states. `DevShield.Application` holds use cases, interfaces and orchestration. `DevShield.Analysis` implements the pure analysis contracts and owns Roslyn, rule evaluation, graph construction and contract comparison. `DevShield.Infrastructure` implements EF Core repositories, GitHub via Octokit.NET, jobs and the TypeScript adapter. `DevShield.API` composes dependencies and exposes HTTP and SignalR. Keep domain dependencies pointing inward. The TypeScript tool is a parser invoked through a bounded subprocess interface in the backend image.

## Analysis lifecycle

1. Validate and durably record the webhook. Persist an analysis request in the same transaction. A Hangfire dispatcher claims pending requests and recovers interrupted dispatch.
2. Resolve tenant, repository, installation and PR. Pin the base/head SHAs, policy and intent revisions, analyzer version and consumer snapshot revisions. Fetch only supported artifacts under size, time and page limits. Reconfirm installation and repository access before fetch and publication.
3. IntentLock checks path rules and configured contract invariants. It associates provider-reported test results with the pinned head and trusted workflow identity. A passing job verifies the configured test evidence, while behaviour beyond the configured assertions stays outside its coverage.
4. CodeRipple extracts C# declaration and resolvable reference edges and TypeScript imports and resolvable references. Compare OpenAPI methods, paths and supported request/response compatibility rules. Detect supported destructive PostgreSQL changes such as dropping or renaming a table or column. Use configured operation-to-consumer edges and bounded traversal with cycle detection. Attach the path, source range and rule ID to findings.
5. Store each engine result independently. Record evidence as confirmed violation, potential impact or incomplete verification. Use high risk for supported breaking changes with mapped consumers, medium for plausible downstream impact and low for completed analysis without high or medium signals. Track completeness independently. Publish checks on the pinned head and persist external IDs. Retry transient failures using stable check identifiers and reconcile uncertain writes before creating a check again.
6. Emit run status via SignalR after persistence. The client refetches canonical results and catches up after reconnect. Changed policy, intent, consumer snapshots or PR head trigger fresh analysis. Old runs stay auditable and the UI marks them superseded.

IntentLock succeeds when required verification passes and no blocking finding exists. A confirmed violation or failed required test fails it. Missing required evidence leaves it pending until a bounded deadline, then fails with an incomplete reason. Late evidence can trigger a fresh evaluation. CodeRipple is advisory in the MVP. Configure branch protection to require IntentLock from the DevShield GitHub App.

Serialize publication by repository, PR and head SHA. Reuse the per-engine check for the head and discard stale publication attempts after comparing the active run version. Refresh the check to pending as soon as the policy or intent revision changes. GitHub and DevShield cannot update atomically, so a previously successful same-head check may remain visible until GitHub accepts the update. Include this limitation in the branch-protection demo and reconcile pending publications after transient failures.
