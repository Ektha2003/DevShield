# GitHub authentication and App integration evidence

Date 2026-12-09. Stages covered are Understand, Plan, Build, Test and Document. Full prompt in the originating Codex chat. Verbatim excerpts:

> Implement secure GitHub authentication and GitHub App integration for DevShield.

> Mock GitHub APIs for automated tests.

> Do not fabricate successful GitHub authentication or installation. If credentials or manual configuration are required, report the blocker.

Codex read the architecture and EF Core model, consulted GitHub primary documentation, edited the API and persistence, generated a migration, and used PowerShell to run mocked tests and local PostgreSQL/Hangfire verification. Exact model and reasoning effort require manual confirmation.

Changes cover API integration routes and job registration, GitHub gateway and storage in Infrastructure, contracts and shared entities in Application and Domain, the GitHubIntegration migration, integration tests, local proxy settings, environment templates, and the [GitHub App setup guide](../docs/github-app-setup.md). The GitHub adapter uses a typed HTTP gateway to centralize paging, rate limits, and credential handling. Webhook processing creates queued inputs and records workflow observations independently of later trusted regression evidence.

## Observed commands and results

| Command or action | Result |
| --- | --- |
| `dotnet build backend/DevShield.sln -c Release` | Seven projects built with zero warnings and errors. |
| `dotnet test backend/DevShield.sln -c Release --no-build --logger 'console;verbosity=minimal'` with `DEVSHIELD_TEST_POSTGRES` set to temporary PostgreSQL 17 | 3 unit plus 10 integration tests passed, zero skipped. Mocked GitHub tests exercised valid and invalid state, replay, expiry, refresh reuse, logout, installation authorization, webhook signature and deduplication, PR queueing, workflow observations, revocation, RSA signing, caching, paging and backoff. |
| `dotnet backend/DevShield.API/bin/Release/net10.0/DevShield.API.dll migrate` | Applied GitHubIntegration migration to the temporary PostgreSQL database. |
| `dotnet ef migrations has-pending-model-changes --project backend/DevShield.Infrastructure --startup-project backend/DevShield.API --configuration Release --no-build` | No model changes reported. |
| Start Release API with Development and Hangfire enabled | PostgreSQL Hangfire storage initialized and dispatchers started. |
| Local `Invoke-WebRequest` against Release API without GitHub settings | Health 200, OAuth start 503, user endpoint 401 and webhook 503. |
| Standalone Compose `config --quiet` and `git diff --check` | Passed. Git emitted local line-ending warnings. |

Live GitHub OAuth, installation, and delivery remain pending App credentials and an authorized HTTPS endpoint. No commit or deployment was performed.
