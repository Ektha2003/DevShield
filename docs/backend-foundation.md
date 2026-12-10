# Backend foundation

The solution contains API, Application, Domain, Infrastructure, Analysis, UnitTests and IntegrationTests. Domain owns data types and statuses. Application defines repository and service contracts and paginates catalog reads. Infrastructure uses EF Core and PostgreSQL to implement the catalog and unit of work. API hosts the HTTP and SignalR entry points. Analysis provides a stable fingerprint helper for ordered input revisions.

## Schema

All tables use UUID primary keys and UTC creation and update timestamps. ApplicationDbContext stamps writes, and UUIDv7 IDs are created in the application. GitHub IDs are bigint. Composite foreign keys verify workspace and repository ownership, and graph edge endpoints also share one scan. Mutable records such as repositories, PRs, scans, intents and runs use PostgreSQL xmin for optimistic concurrency. Relationships use restricted deletes. JSONB is used for rule configuration, evidence, scan coverage and audit metadata.

| Tables | Ownership and constraints |
| --- | --- |
| users, workspaces, workspace_members | Global GitHub user ID unique. Membership unique by workspace and user, with a workspace role. |
| refresh_tokens | User-owned. Unique token hash, session and expiry indexes, revocation timestamp. |
| github_installations, repositories, repository_grants | Unique installation ID. Repository identity unique within a workspace. Composite keys prevent cross-workspace installation and grant references. Grants reference a workspace membership. |
| repository_scans, branches, pull_requests, pull_request_files | Unique scan inputs, branch names per repository, PR numbers per repository and paths per PR head. |
| development_intents, intent_scopes, protection_rules | Intent revision unique per PR, path pattern per intent, and rule key per repository policy revision. |
| code_symbols, dependency_nodes, dependency_edges | Scan-scoped keys, snapshot-consistent symbol/node links, and distinct typed edges with reverse traversal index. |
| api_contracts, behaviour_snapshots | Repository scan ownership. Contract path and behaviour rule keys unique per scan. |
| analysis_runs, analysis_findings | PR-scoped fingerprints, optional pinned intent and policy revision, head and base revisions, and category/severity indexes on findings. |
| regression_test_runs, regression_test_results | Analysis-run ownership, distinct GitHub run attempts and unique job results per attempt. |
| github_check_runs | Analysis-run ownership, unique publication per repository/head/engine and distinct provider check identity. |
| webhook_deliveries, notifications, audit_logs | Globally unique delivery identifier, member-scoped notifications, workspace audit history and optional repository ownership. |

The migration chain starts with `InitialTenants`. `BackendFoundation` renames the table to `workspaces`, preserves existing IDs and creation times, and initializes update timestamps from those times before creating dependent tables. Subsequent down migrations can remove foundation data. This phase only applies forward migrations to a local temporary database.

## Local setup

From the repository root, copy `.env.example` to `.env`, set `POSTGRES_PASSWORD`, and run:

```sh
docker compose build migrate frontend
docker compose up --no-build
```

The one-shot migrator waits for PostgreSQL. The Development API runs the Hangfire server in a dedicated schema, and PostgreSQL and the API have no published host port. The frontend serves `http://localhost:8080` and proxies health, API, hubs and OpenAPI locally.

For native development, use PostgreSQL and store the connection with development user secrets. Enable `Database:ApplyMigrationsOnStartup` to apply pending migrations before the API begins serving requests. The setting defaults to `false`; Compose continues to use its dedicated one-shot migration service.

```sh
dotnet user-secrets set "ConnectionStrings:DevShield" "Host=localhost;Port=5432;Database=devshield;Username=postgres;Password=<your-local-password>" --project backend/DevShield.API
dotnet user-secrets set "Database:ApplyMigrationsOnStartup" "true" --project backend/DevShield.API
dotnet run --project backend/DevShield.API -- seed
dotnet run --project backend/DevShield.API
```

The explicit `dotnet run --project backend/DevShield.API -- migrate` command remains available for a standalone migration step. User Secrets keep local credentials outside tracked files. In Compose, the API connects to the `db` service and the migration job runs before the API container starts.

Use the Development environment for user secrets, sample seeding and `/openapi/v1.json`. The seed is explicit and repeatable. It creates a sample workspace, member and pending repository. It does not create tokens, scans or analysis outcomes.

To enable native Hangfire, set `Hangfire__Enabled=true` and provide a PostgreSQL connection via `ConnectionStrings__Hangfire` or user secrets. Development can provision the `hangfire` schema. Outside Development, provision the schema in a separate release step. The dashboard is disabled.

## API and verification

Versioned routes use `/api/v1`. Workspace owners see connected repositories in their workspace. Other members require an explicit grant. Both require a live installation. The SignalR foundation authorizes each run lookup against the same repository query. [GitHub App setup](github-app-setup.md) covers OAuth login, session revocation, repository management and webhook ingestion. Analyzer execution and push notifications remain future phases.

```sh
dotnet build backend/DevShield.sln -c Release
dotnet test backend/DevShield.sln -c Release --no-build
dotnet ef migrations has-pending-model-changes --project backend/DevShield.Infrastructure --startup-project backend/DevShield.API
```

Set `DEVSHIELD_TEST_POSTGRES` to a disposable PostgreSQL database to run the database integration tests. They create isolated schemas and leave them in place. Without the variable, those tests report skipped. See the [evidence record](../codex-evidence/03-backend-foundation.md) for observed verification.
