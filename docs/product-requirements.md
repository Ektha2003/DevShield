# Product requirements

## Users and workflow

A tenant owner links a GitHub App installation and grants repository access. A developer registers the intent for a PR, including allowed paths and the reason for the change. A repository reviewer approves the intent and configures protected paths, business-rule invariants and required test workflows. On PR events, DevShield analyzes immutable base and head revisions, publishes a GitHub check and shows evidence in a repository dashboard. A reviewer can follow a changed contract to a registered consumer and inspect the evidence behind the risk rating.

## MVP requirements

| ID | Requirement |
| --- | --- |
| IL-1 | Bind an approved intent revision to one repository and PR. Validate changed paths against approved scope and protected paths. Evaluate both paths on renames. |
| IL-2 | Check configured OpenAPI invariants and compare base and head contracts. Associate regression evidence with a configured GitHub workflow and exact analyzed revision. |
| IL-3 | Publish a required PR policy check with actionable evidence and explicit incomplete states. |
| CR-1 | Scan connected repositories and PRs. Extract C# and TypeScript dependencies with Roslyn and the TypeScript Compiler API. |
| CR-2 | Compare checked-in OpenAPI and supported PostgreSQL DDL migration files. Map changed operations to declared consumers and trace downstream dependencies. |
| CR-3 | Explain risk using deterministic rules, source locations and dependency paths. Publish a separate GitHub Check Run. |
| OPS-1 | Run the dashboard and API on one HTTPS domain with isolated tenant access, durable analysis jobs and tested backup and restore. |

Demo two repositories using the ecommerce API and frontend. Show an approved change, an out-of-scope change, an affected consumer and a missing verification case. MVP consumers are explicitly registered. Dynamic calls, arbitrary business logic, binary files, unsupported DDL and dependencies outside the indexed repositories can leave impact incomplete. Full semantic proof, automated fixes and automatic organization-wide discovery are deferred.
