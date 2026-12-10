# Database startup migrations — 10 December 2026

Prompt excerpt: “update the database connection string with my username - postgres and password - [redacted] and update the backend program.cs to automate update the database when run the api”.

- `backend/DevShield.API/Program.cs` now applies pending EF Core migrations before the API accepts requests when `Database:ApplyMigrationsOnStartup=true`. It uses a two-minute timeout, application-stop cancellation, and fails fast if the setting is enabled without `ConnectionStrings:DevShield`.
- The existing explicit `migrate` command and Compose one-shot migrator remain available. Integration test hosts explicitly disable startup migration to avoid dependence on a developer's User Secrets.
- The local connection was stored using .NET User Secrets for `backend/DevShield.API`; the connection value is intentionally excluded from source, logs and this evidence. `dotnet user-secrets list` was inspected with the connection value redacted and showed the startup-migration flag enabled.
- Docs updated: `README.md`, `docs/backend-foundation.md`, `docs/progress.md`.

## Verification

- `.NET 10.0.405 dotnet build backend/DevShield.sln -m:1` — passed, 0 warnings and 0 errors.
- `.NET 10.0.405 dotnet test backend/DevShield.sln -m:1 --logger "console;verbosity=quiet"` — integration 19 passed / 11 skipped; unit 43 passed; 0 failed. The 11 skipped tests require a disposable PostgreSQL instance.
- `Test-NetConnection postgres -Port 5432 -InformationLevel Quiet` — returned `False`; startup migration could not be run against the configured host in this environment.
- Model and reasoning settings require manual confirmation. No password is recorded in tracked files.
