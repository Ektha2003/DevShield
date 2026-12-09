# IntentLock evidence

Date 2026-12-09 in the project timezone. Stages covered are Understand, Plan, Build, Test and Document. Full prompt in the originating Codex chat. Verbatim excerpts:

> Implement the IntentLock engine.

> Business behaviour assertions must be executable checks or mapped tests, not merely natural-language assumptions.

> Do not implement fake AI-generated findings.

Codex inspected the existing architecture, schema, repository authorization and shared analysis pipeline. It researched GitHub's primary comparison and workflow API documentation, edited API, domain, persistence and analysis code, generated an EF migration, and used deterministic fixtures and local PostgreSQL to verify the integration. Exact model and reasoning effort require manual confirmation.

Changes include immutable intent and rule revisions, reviewer approval, head- and policy-bound exceptions with audit events, pinned GitHub comparison and job verification, deterministic rule evaluation, durable Hangfire jobs, finding APIs, and the [IntentLock setup guide](../docs/intent-lock.md).

| Command or action | Observed result |
| --- | --- |
| `dotnet build backend/DevShield.sln -c Release` | Seven projects built with zero warnings and errors. |
| `dotnet test backend/DevShield.sln -c Release --no-build --logger 'console;verbosity=minimal'` with `DEVSHIELD_TEST_POSTGRES` set to temporary PostgreSQL 17 | 35 unit and 16 integration tests passed, zero skipped. Coverage included allowed and forbidden paths, glob semantics, renames, missing approvals/tests, exceptions, executable assertion failures, methods and contracts, authenticated API approval, persisted findings and GitHub HTTP fixtures. |
| `dotnet backend/DevShield.API/bin/Release/net10.0/DevShield.API.dll migrate` | Applied `20261209102917_IntentLock` to the temporary PostgreSQL database. |
| `dotnet ef migrations has-pending-model-changes --project backend/DevShield.Infrastructure --startup-project backend/DevShield.API --configuration Release --no-build` | No model changes reported. |
| Local Release API startup with Hangfire enabled | Dispatchers started and EF logs showed the recurring IntentLock job polling its queued runs. |
| Local HTTP requests to `/health` and `/openapi/v1.json` | Health returned 200 Healthy and the OpenAPI document returned 200 and included the analysis route. |

Live GitHub workflow verification and Check Run publication remain pending. GitHub tests used mocked HTTP data. No repository code or external deployment was executed.
