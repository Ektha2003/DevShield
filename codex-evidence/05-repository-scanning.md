# Repository scanning evidence

Date 2026-12-09 in the project timezone. Stages covered are Build, Test and Document. The full prompt is in the originating chat. Verbatim excerpts:

> Implement the DevShield repository scanning and indexing engine.

> Do not execute repository scripts, package installation commands or application code during static analysis.

> Run actual tests and record results in the evidence pack.

Codex inspected the repository and architecture, read official GitHub, Roslyn, TypeScript and Node documentation, edited the scanner and APIs, generated an EF migration, and ran local fixtures and PostgreSQL verification. Exact model and reasoning effort require manual confirmation.

## Changed areas

- GitHub scoped scan tokens, pinned source retrieval, tree fallback and selection limits.
- Roslyn and a trusted in-memory TypeScript Compiler API tool, OpenAPI operation indexing, and explicit graph evidence.
- Durable Hangfire processing, migration and persistence, authorized scan APIs, SignalR progress and bounded reverse traversal.
- Controlled C# and React fixtures, mocked provider tests, schema and scope tests, documentation and Docker packaging.

## Observed verification

| Command or action | Observed outcome |
| --- | --- |
| `npm --prefix tools/typescript-analyzer install --ignore-scripts` | Installed the trusted analyzer's pinned TypeScript package and produced a lockfile. No scanned repository commands ran. |
| `dotnet build backend/DevShield.sln -c Release` | Seven projects built with zero warnings or errors. |
| `dotnet test backend/DevShield.sln -c Release --no-build --logger 'console;verbosity=minimal'` with `DEVSHIELD_TEST_POSTGRES` set to temporary PostgreSQL 17 | 17 unit and 12 integration tests passed, zero skipped. Tests covered GitHub scoped-token payloads, truncated tree fallback, prefetch exclusions, Roslyn bindings, TypeScript/React indexing using the actual Node subprocess, OpenAPI JSON/YAML, migration metadata, graph traversal, deduplication, authorization, revocation and progress callbacks. |
| `dotnet backend/DevShield.API/bin/Release/net10.0/DevShield.API.dll migrate` | Applied `20261209100417_RepositoryScanning` to the temporary PostgreSQL database. |
| `dotnet ef migrations has-pending-model-changes --project backend/DevShield.Infrastructure --startup-project backend/DevShield.API --configuration Release --no-build` | No model changes reported. |
| Local Release API startup using `Hangfire__Enabled=true` | Hangfire PostgreSQL storage and dispatchers started, and EF logs showed the recurring job polling due scan rows. |
| Standalone Compose `config --quiet` and `git diff --check` | Passed. Git emitted working-copy line-ending warnings. |

The scanner was verified with fixture repositories and mocked GitHub transport. A PowerShell link scan found zero broken links in 31 Markdown documents. Live GitHub retrieval, Docker image execution and browser SignalR delivery remain pending. No production deployment was run. See [repository scanning](../docs/repository-scanning.md) for supported patterns and limitations.
