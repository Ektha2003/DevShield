# Core build

Used shell operations, patch editing, Git, GitHub CLI, installation-scoped API requests, local .NET probes, read-only PostgreSQL diagnostics and the signed-in application UI. Demo CI ran only on hosted runners.

- `08dc830` added signed push projection, repository delivery history, recipe validation, richer workflow states, revised graph matching, v3 file diagnostics, pipeline publication, the React details panel, tests and isolated Compose configuration.
- `05220ae` prepared the production worker schema in the one-shot migrator after an observed 502.
- `5868615` kept polling while a check publication was pending after analysis completion. The user-facing confirmation test moved from 19 to 20 Playwright cases.

Use `git diff --name-only 3cbefb7 5868615` for the exact tracked implementation file list. EF tables were unchanged. Existing JSONB report columns store optional coverage fields and older results remain readable. The [demo recipe](../../demo-projects/checkout/.github/workflows/devshield-regression.yml) and separate [target proposal](../../docs/proposals/smartstock/README.md) serve different repositories.
