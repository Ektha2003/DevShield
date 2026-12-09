# Database design

Use PostgreSQL and EF Core migrations. Store internal IDs as UUIDs, provider IDs as bigint, and timestamps as timestamptz. Tenant-scoped foreign keys include tenant_id. Repository-scoped children also carry repository_id where needed to enforce ownership in composite foreign keys. Use JSONB for revisioned rule configuration and bounded evidence details with validated schemas.

| Table | Key relationships and fields |
| --- | --- |
| tenants, users, memberships | Global user unique by GitHub user ID. Membership unique by tenant and user, with Owner, Reviewer or Developer role. |
| installations, repositories, repository_grants | Installation unique by GitHub installation ID and owned by one tenant. Repository unique by tenant and GitHub repository ID. Grants bind tenant membership to a repository. |
| sessions | User, session ID, expiry and revocation. Store no raw JWT. |
| pull_requests | Repository and GitHub PR number unique together. Store latest known base/head projection. |
| intents, intent_revisions | One intent per PR. Immutable revisions contain scope and rationale. Approval records approver, approved revision and time. |
| policies, policy_revisions | One active policy pointer per repository. Immutable revisions contain protected paths, invariants and workflow requirements. |
| consumer_mappings, graph_snapshots | Tenant-local producer/consumer repos and operation identifier. Snapshots preserve pinned commit provenance and mapping versions. |
| graph_nodes, graph_edges | Snapshot, stable symbol key, path and location. Edge stores source, target and kind. Both endpoints belong to the same snapshot. |
| webhook_deliveries, pending_work | Unique provider delivery ID, event metadata and receipt time. Pending work stores lease, attempts, next attempt and last error category. |
| analysis_runs, engine_results | Run ties to repository/PR and normalized input fingerprint. Unique fingerprint per PR, with same-input retries converging on one row. Engine results unique by run and engine. |
| findings, test_evidence, check_publications | Attach rule/classification, sanitized sources, and graph references. Test evidence stores workflow/run/attempt and head provenance. Publications store engine, head SHA, stable external correlation and GitHub check ID. |
| audit_events | Tenant, actor, action, target, timestamp and redacted metadata. |

Index PR history by repository and time, findings by run and class, graph edges by source and target, and pending jobs by state and next attempt. Use optimistic concurrency for active revision changes. Apply migrations as a release step under a dedicated migrator role. Keep Hangfire in a separate PostgreSQL schema. Start with 30-day finding and graph retention subject to maintainer approval, retaining records referenced by active runs. Keep production secrets and repository contents out of the database where inputs can be fetched again from GitHub.
