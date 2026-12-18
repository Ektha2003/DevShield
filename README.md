# DevShield

DevShield analyzes what a pull request is allowed to change and what else the change may affect. IntentLock verifies approved intent and policy. CodeRipple traces dependencies and evaluates compatibility.

## Production releases

The [release workflow](.github/workflows/release.yml) tests changes on `fix/bugs` and `main`. Only qualifying pushes to `main` or a manual run on `main` can deploy to the VPS. Each cutover requires a verified backup and checks the live API, SPA and assets. See the [production release and rollback guide](docs/production-releases.md) for recovery commands and schema restrictions.

The local foundation includes a React, TypeScript and Vite frontend and the .NET 10 backend. See the [frontend implementation notes](docs/frontend-implementation.md) for current views, API coverage and known UI gaps, and the [backend schema and setup guide](docs/backend-foundation.md) for migrations, API and worker configuration. The [detailed architecture and MVP proposal](docs/planning/README.md) records the broader product scope.

## Register an intent

Open **Intents → Register intent** to browse the connected GitHub repository, review PR path suggestions, select protected API operations and choose trusted workflow jobs. Save an unlinked draft or link a PR for reviewer approval. Read the [registration guide and SmartStock example](docs/intent-registration.md) for matching rules, supported formats and verification limits. [GitHub App setup](docs/github-app-setup.md) covers installation access.

## Run locally

Copy `.env.example` to `.env` and set a local PostgreSQL password. From the repository root, build the local API and frontend images, then start the stack.

```sh
docker compose build migrate frontend
docker compose up --no-build
```

Open http://localhost:8080. The frontend proxies `/health` to the API. Compose waits for PostgreSQL, applies migrations in a one-shot service, then starts the API. PostgreSQL data persists in a named volume.

For native development, store the PostgreSQL connection in .NET User Secrets and enable startup migrations. When the API starts, it applies pending EF Core migrations before accepting requests. For a local PostgreSQL server, use `Host=localhost`; the Compose API already uses its internal `db` hostname.

```sh
dotnet user-secrets set "ConnectionStrings:DevShield" "Host=localhost;Port=5432;Database=devshield;Username=postgres;Password=<your-local-password>" --project backend/DevShield.API
dotnet user-secrets set "Database:ApplyMigrationsOnStartup" "true" --project backend/DevShield.API
dotnet run --project backend/DevShield.API
```

The explicit `migrate` command remains available for deployment or manual migration steps.

In a second shell, run `npm --prefix frontend ci` and `npm --prefix frontend run dev`.

## Verify

```sh
dotnet test backend/DevShield.sln
npm --prefix frontend run lint
npm --prefix frontend run build
```

| Design | Document |
| --- | --- |
| Product requirements | [Requirements](docs/product-requirements.md) |
| System and analysis design | [Architecture](docs/system-architecture.md) |
| Implemented backend foundation | [Schema and setup](docs/backend-foundation.md) |
| GitHub OAuth and App | [Registration and live verification](docs/github-app-setup.md) |
| Repository scanning | [Scan setup, API and analysis boundaries](docs/repository-scanning.md) |
| IntentLock | [Intent approval, rule configuration and evidence](docs/intent-lock.md) |
| CodeRipple | [Impact analysis, contract comparison and provider mappings](docs/code-ripple.md) |
| Unified PR analysis | [Pipeline, regression evidence and GitHub Checks](docs/pull-request-pipeline.md) and [checkout demo](demo-projects/checkout/README.md) |
| Persistence | [Database design](docs/database-design.md) |
| HTTP and events | [API specification](docs/api-specification.md) |
| UI | [Frontend inventory](docs/frontend-pages.md) |
| Security | [Threat model](docs/threat-model.md) |
| Infrastructure | [VPS architecture](deployment/README.md) and [Compose design](deployment/compose-design.md) |
| Delivery and verification | [Roadmap](docs/roadmap.md), [acceptance](docs/mvp-acceptance.md) and [progress](docs/progress.md) |
| Competition | [Evidence](codex-evidence/README.md) |

For an existing aaPanel Apache host and a pre-provisioned PostgreSQL container, use the [manual deployment guide](deployment/manual/README.md). This path preserves the database and requires an operator for privileged steps. See [manual deployment verification](codex-evidence/07-ship/manual-vps.md) for the observed status.

## Delivery and regression diagnostics

See [core verification](docs/remaining-issues-resolution.md) for signed webhook setup, the trusted job approval flow, coverage limitations, local restart instructions and the single-VPS preflight. The [verification matrix](codex-evidence/04-test/core-verification.md) distinguishes the live demo from controlled fixtures. Use the standalone production Compose file only after provisioning its required environment and TLS edge.
